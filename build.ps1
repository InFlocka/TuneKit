# Собирает dist\TuneKit.exe: один файл, внутри все скрипты TuneKit.
# Нужен только Windows (компилятор C# из .NET Framework 4 есть в каждой Windows 10/11).
#   powershell -ExecutionPolicy Bypass -File build.ps1
param([string]$Out = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# 1. версия — из TuneKit.ps1 ($Version = 'x.y.z')
$m = Select-String -LiteralPath (Join-Path $root 'TuneKit.ps1') -Pattern "^\`$Version = '([\d.]+)'" | Select-Object -First 1
if (-not $m) { throw 'не найдена строка $Version в TuneKit.ps1' }
$ver = $m.Matches[0].Groups[1].Value
$ver4 = (($ver.Split('.') + @('0', '0', '0', '0'))[0..3]) -join '.'
Write-Host "TuneKit $ver"

# 2. проверка синтаксиса всех .ps1 (ошибка здесь = exe не собираем)
foreach ($f in Get-ChildItem -LiteralPath $root -Filter *.ps1) {
    $tok = $null; $err = $null
    [void][Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$tok, [ref]$err)
    if ($err) { throw "$($f.Name): $($err[0].Message) (строка $($err[0].Extent.StartLineNumber))" }
}
# 3. проверка, что C#-части TuneKit компилируются
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
$tmpAsm = Join-Path ([IO.Path]::GetTempPath()) ("tk-check-" + [guid]::NewGuid().ToString('N'))
Add-Type -Path (Join-Path $root 'TuneKit.Engine.cs') -OutputAssembly "$tmpAsm-engine.dll" -OutputType Library
Add-Type -Path (Join-Path $root 'TuneKit.Tools.cs') -ReferencedAssemblies UIAutomationClient, UIAutomationTypes, WindowsBase -OutputAssembly "$tmpAsm-tools.dll" -OutputType Library
Remove-Item "$tmpAsm-*" -ErrorAction SilentlyContinue
Write-Host 'Проверка кода: OK'

# 4. сборка exe
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'не найден csc.exe (.NET Framework 4)' }
New-Item -ItemType Directory -Path $Out -Force | Out-Null
$obj = Join-Path $Out 'obj'; New-Item -ItemType Directory -Path $obj -Force | Out-Null
$src = Join-Path $obj 'TuneKit.Launcher.cs'
$code = [IO.File]::ReadAllText((Join-Path $root 'launcher\TuneKit.Launcher.cs'))
$code = $code.Replace('public const string Version = "0.0.0.0";', "public const string Version = `"$ver4`";")
[IO.File]::WriteAllText($src, $code, (New-Object Text.UTF8Encoding $true))

# 4a. ZenTimings (GPL-3) встраивается в exe: последний выпуск автора, проверка SHA256
$cache = Join-Path $root 'build-cache'; New-Item -ItemType Directory -Path $cache -Force | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$hdr = @{ 'User-Agent' = 'TuneKit-build' }
if ($env:GITHUB_TOKEN) { $hdr.Authorization = "Bearer $env:GITHUB_TOKEN" }
$bundle = @()
try {
    $rel = Invoke-RestMethod 'https://api.github.com/repos/irusanov/ZenTimings/releases/latest' -Headers $hdr -TimeoutSec 30
    $a = @($rel.assets | Where-Object { $_.name -match '^ZenTimings[^/]*\.zip$' })[0]
    $zip = Join-Path $cache 'ZenTimings.zip'; $verFile = Join-Path $cache 'ZenTimings.version'
    $have = if (Test-Path $verFile) { (Get-Content $verFile -Raw).Trim() } else { '' }
    if ($have -ne $rel.tag_name -or -not (Test-Path $zip)) {
        Invoke-WebRequest $a.browser_download_url -OutFile $zip -UseBasicParsing -Headers $hdr
        $sha = @($rel.assets | Where-Object { $_.name -eq "$($a.name).sha256" })[0]
        if ($sha) {
            # .sha256 отдаётся как двоичный файл — читаем его с диска как текст
            Invoke-WebRequest $sha.browser_download_url -OutFile "$zip.sha256" -UseBasicParsing -Headers $hdr
            $m = [regex]::Match([IO.File]::ReadAllText("$zip.sha256"), '\b[0-9a-fA-F]{64}\b')
            if (-not $m.Success -or $m.Value.ToLower() -ne (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()) { Remove-Item $zip; throw 'SHA256 ZenTimings не совпал' }
            Write-Host "SHA256 ZenTimings совпал: $($m.Value.ToLower())"
        }
        Set-Content -LiteralPath $verFile -Value $rel.tag_name -Encoding ASCII
    }
    $bundle = @("/resource:`"$zip`",ZenTimings.zip", "/resource:`"$verFile`",ZenTimings.version")
    Write-Host "ZenTimings $($rel.tag_name) встроен"
}
catch {
    if ($env:GITHUB_ACTIONS) { throw "не удалось получить ZenTimings: $($_.Exception.Message)" }
    Write-Warning "ZenTimings не встроен ($($_.Exception.Message)) — TuneKit скачает его сам при первом запуске"
}

$files = 'TuneKit.ps1', 'TuneKit.Engine.cs', 'TuneKit.Tools.cs', 'TuneKit.Tools.ps1', 'TuneKit.Optimize.ps1', 'TuneKit.Measure.ps1', 'README.txt'
$res = foreach ($f in $files) { $p = Join-Path $root $f; if (-not (Test-Path -LiteralPath $p)) { throw "нет файла $f" }; "/resource:`"$p`",$f" }
$exe = Join-Path $Out 'TuneKit.exe'
$cargs = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', "/out:`"$exe`"",
    "/win32icon:`"$(Join-Path $root 'launcher\TuneKit.ico')`"", "/win32manifest:`"$(Join-Path $root 'launcher\app.manifest')`"",
    '/reference:System.Windows.Forms.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll') + $res + $bundle + "`"$src`""
$p = Start-Process -FilePath $csc -ArgumentList $cargs -NoNewWindow -Wait -PassThru -RedirectStandardOutput (Join-Path $obj 'csc.txt')
Get-Content (Join-Path $obj 'csc.txt') | Where-Object { $_ } | ForEach-Object { Write-Host $_ }
if ($p.ExitCode -ne 0) { throw "csc завершился с кодом $($p.ExitCode)" }
Remove-Item $obj -Recurse -Force

$h = (Get-FileHash $exe -Algorithm SHA256).Hash
Set-Content -LiteralPath "$exe.sha256" -Value "$($h.ToLower())  TuneKit.exe" -Encoding ASCII
Write-Host ("Готово: {0}  ({1:N0} КБ)  SHA256 {2}" -f $exe, ((Get-Item $exe).Length / 1KB), $h)
