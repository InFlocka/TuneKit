# Собирает dist\TuneKit.exe (C# / WPF, .NET Framework 4.8 — встроен в Windows 10 1903+ и 11; один файл,
# внутри библиотека датчиков и ZenTimings) и dist\TuneKit-Setup.exe (Inno Setup: Program Files, ярлыки, драйвер PawnIO).
# Нужны: .NET SDK (dotnet; на GitHub Actions уже есть) и Inno Setup 6.
#   powershell -ExecutionPolicy Bypass -File build.ps1
param([string]$Out = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# 1. версия — из app\App.cs (public const string Version = "x.y.z";)
$m = Select-String -LiteralPath (Join-Path $root 'app\App.cs') -Pattern 'public const string Version = "([\d.]+)";' | Select-Object -First 1
if (-not $m) { throw 'не найдена строка Version в app\App.cs' }
$ver = $m.Matches[0].Groups[1].Value
$ver4 = (($ver.Split('.') + @('0', '0', '0', '0'))[0..3]) -join '.'
Write-Host "TuneKit $ver"
New-Item -ItemType Directory -Path $Out -Force | Out-Null

# 2. зависимости: ZenTimings (GPL-3, встраивается в exe), LibreHardwareMonitorLib (MPL-2.0), драйвер PawnIO (для установщика)
$cache = Join-Path $root 'build-cache'; New-Item -ItemType Directory -Path $cache -Force | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$hdr = @{ 'User-Agent' = 'TuneKit-build' }
if ($env:GITHUB_TOKEN) { $hdr.Authorization = "Bearer $env:GITHUB_TOKEN" }

# Скачать файл выпуска GitHub и сверить SHA256 с тем, что GitHub сам считает для файла (поле digest)
function Get-GhAsset([string]$Repo, [string]$Tag, [string]$Name, [string]$Dest) {
    $u = if ($Tag) { "https://api.github.com/repos/$Repo/releases/tags/$Tag" } else { "https://api.github.com/repos/$Repo/releases/latest" }
    $rel = Invoke-RestMethod $u -Headers $hdr -TimeoutSec 30
    $a = @($rel.assets | Where-Object { $_.name -eq $Name })[0]
    if (-not $a) { throw "в выпуске $Repo $($rel.tag_name) нет файла $Name" }
    $want = ([string]$a.digest) -replace '^sha256:', ''
    if ($want -notmatch '^[0-9a-f]{64}$') { throw "у файла $Name нет контрольной суммы на GitHub" }
    if (-not ((Test-Path -LiteralPath $Dest) -and (Get-FileHash -LiteralPath $Dest -Algorithm SHA256).Hash.ToLower() -eq $want)) {
        Invoke-WebRequest $a.browser_download_url -OutFile $Dest -UseBasicParsing -Headers $hdr
        $got = (Get-FileHash -LiteralPath $Dest -Algorithm SHA256).Hash.ToLower()
        if ($got -ne $want) { Remove-Item -LiteralPath $Dest -Force; throw "SHA256 $Name не совпал" }
    }
    Write-Host "SHA256 $Name ($Repo $($rel.tag_name)) совпал: $want"
    $rel.tag_name
}

# 4b. Встроенные датчики: LibreHardwareMonitorLib (MPL-2.0) и зависимости — версия закреплена,
#     потому что TuneKit читает лимиты PBO из её внутреннего объекта (app\\Core\\Sensors.cs)
$LhmTag = 'v0.9.6'
$LhmDlls = 'LibreHardwareMonitorLib', 'HidSharp', 'BlackSharp.Core', 'DiskInfoToolkit', 'RAMSPDToolkit-NDD', 'System.Buffers', 'System.Memory', 'System.Numerics.Vectors', 'System.Runtime.CompilerServices.Unsafe'
$libDir = Join-Path $cache 'lib'
try {
    $lz = Join-Path $cache "LibreHardwareMonitor-$LhmTag.zip"
    [void](Get-GhAsset 'LibreHardwareMonitor/LibreHardwareMonitor' $LhmTag 'LibreHardwareMonitor.zip' $lz)
    $x = Join-Path $cache 'lhm-x'; Remove-Item $x -Recurse -Force -ErrorAction SilentlyContinue
    Expand-Archive -LiteralPath $lz -DestinationPath $x
    Remove-Item $libDir -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Path $libDir | Out-Null
    foreach ($d in $LhmDlls) { Copy-Item -LiteralPath (Join-Path $x "$d.dll") -Destination $libDir }
    Remove-Item $x -Recurse -Force
    Write-Host "Библиотека датчиков LibreHardwareMonitor $LhmTag встроена ($($LhmDlls.Count) файлов)"
}
catch {
    if ($env:GITHUB_ACTIONS -or -not (Test-Path (Join-Path $libDir 'LibreHardwareMonitorLib.dll'))) { throw "библиотека датчиков: $($_.Exception.Message)" }
    Write-Warning "Библиотека датчиков не обновлена, беру из кэша: $($_.Exception.Message)"
}

# 4d. PresentMon (Intel, MIT) — FPS, время кадра и задержки при записи игровой сессии. Версия закреплена:
#     TuneKit читает колонки его CSV (app\Core\GameCapture.cs). Лицензию берём из репозитория на том же теге.
$PmTag = 'v2.6.1'
try {
    $pm = Join-Path $cache 'PresentMon.exe'
    [void](Get-GhAsset 'GameTechDev/PresentMon' $PmTag "PresentMon-$($PmTag.TrimStart('v'))-x64.exe" $pm)
    $lic = Invoke-RestMethod "https://api.github.com/repos/GameTechDev/PresentMon/license?ref=$PmTag" -Headers $hdr -TimeoutSec 30
    [IO.File]::WriteAllBytes((Join-Path $cache 'PresentMon.LICENSE.txt'), [Convert]::FromBase64String(($lic.content -replace '\s', '')))
    Set-Content -LiteralPath (Join-Path $cache 'PresentMon.version') -Value $PmTag -Encoding ASCII
    Write-Host "PresentMon $PmTag встроен (лицензия $($lic.license.spdx_id))"
}
catch {
    if ($env:GITHUB_ACTIONS) { throw "PresentMon: $($_.Exception.Message)" }
    Write-Warning "PresentMon не встроен ($($_.Exception.Message)) — запись FPS в этой сборке работать не будет"
}

# 4c. Драйвер датчиков PawnIO (GPL-2, подписанный) — для установщика, последний выпуск автора
$pawn = Join-Path $cache 'PawnIO_setup.exe'
try { $pawnTag = Get-GhAsset 'namazso/PawnIO.Setup' '' 'PawnIO_setup.exe' $pawn; Set-Content -LiteralPath (Join-Path $cache 'PawnIO.version') -Value $pawnTag -Encoding ASCII }
catch {
    if ($env:GITHUB_ACTIONS) { throw "PawnIO: $($_.Exception.Message)" }
    Write-Warning "PawnIO не скачан: $($_.Exception.Message)"
}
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
    Write-Host "ZenTimings $($rel.tag_name) встроен"
}
catch {
    if ($env:GITHUB_ACTIONS) { throw "не удалось получить ZenTimings: $($_.Exception.Message)" }
    Write-Warning "ZenTimings не встроен ($($_.Exception.Message)) — TuneKit скачает его сам при первом запуске"
}

# 3. сборка exe: dotnet build (ресурсы и библиотеки описаны в app\TuneKit.csproj)
$dotnet = @((Get-Command dotnet.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source), "$env:ProgramFiles\dotnet\dotnet.exe") | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $dotnet) { throw 'не найден .NET SDK (dotnet.exe): winget install Microsoft.DotNet.SDK.8' }
$bin = Join-Path $Out 'bin'
& $dotnet build (Join-Path $root 'app\TuneKit.csproj') -c Release -nologo -v minimal "-p:Version=$ver" "-p:FileVersion=$ver4" "-p:OutputPath=$bin\"
if ($LASTEXITCODE -ne 0) { throw "dotnet build завершился с кодом $LASTEXITCODE" }
$exe = Join-Path $Out 'TuneKit.exe'
Copy-Item -LiteralPath (Join-Path $bin 'TuneKit.exe') -Destination $exe -Force
Remove-Item $bin -Recurse -Force -ErrorAction SilentlyContinue

# 4. самопроверка собранного exe: сканирование, рекомендации, гайд по BIOS, список оптимизации (ничего не меняет)
$st = Join-Path $Out 'selftest.txt'
$env:__COMPAT_LAYER = 'RunAsInvoker'   # без запроса прав администратора, если сборка идёт не от администратора
$p = Start-Process -FilePath $exe -ArgumentList @('--selftest', "`"$st`"") -Wait -PassThru
Remove-Item Env:\__COMPAT_LAYER
if (Test-Path -LiteralPath $st) { Get-Content -LiteralPath $st -Encoding UTF8 | Select-String -Pattern '^(===|ИТОГ)' | ForEach-Object { Write-Host $_.Line } }
if ($p.ExitCode -ne 0) { throw "самопроверка не прошла (код $($p.ExitCode)), подробности: $st" }
Remove-Item -LiteralPath $st -Force

$h = (Get-FileHash $exe -Algorithm SHA256).Hash
Set-Content -LiteralPath "$exe.sha256" -Value "$($h.ToLower())  TuneKit.exe" -Encoding ASCII
Write-Host ("Готово: {0}  ({1:N0} КБ)  SHA256 {2}" -f $exe, ((Get-Item $exe).Length / 1KB), $h)

# 5. установщик (Inno Setup 6)
$iscc = @($env:ISCC, (Get-Command iscc.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
    Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $iscc -or -not (Test-Path -LiteralPath $pawn)) {
    if ($env:GITHUB_ACTIONS) { throw 'нет Inno Setup (ISCC.exe) или PawnIO_setup.exe — установщик не собран' }
    Write-Warning 'Установщик не собран: нет Inno Setup (winget install JRSoftware.InnoSetup) или PawnIO_setup.exe'
    return
}
$p = Start-Process -FilePath $iscc -ArgumentList @('/Q', "/DAppVer=$ver", "/DAppVer4=$ver4", "/DDist=`"$Out`"", "/DCache=`"$cache`"", "`"$(Join-Path $root 'installer\TuneKit.iss')`"") -NoNewWindow -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "ISCC завершился с кодом $($p.ExitCode)" }
$setup = Join-Path $Out 'TuneKit-Setup.exe'
$h2 = (Get-FileHash $setup -Algorithm SHA256).Hash
Set-Content -LiteralPath "$setup.sha256" -Value "$($h2.ToLower())  TuneKit-Setup.exe" -Encoding ASCII
Write-Host ("Готово: {0}  ({1:N0} КБ)  SHA256 {2}" -f $setup, ((Get-Item $setup).Length / 1KB), $h2)
