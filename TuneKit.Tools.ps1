# TuneKit — внешние программы: ZenTimings (тайминги), TestMem5 (тест памяти), HWiNFO (датчики и запись сессии).
# Подключается из TuneKit.ps1 (dot-source). Нужны $Here и $DataDir.

# ---------- где лежат программы ----------
function Get-ToolPath([string]$Name) {
    # для проверки: TUNEKIT_HIDE_TOOLS=HWiNFO,ZenTimings,TM5 — TuneKit ведёт себя так, будто программ нет
    if ($env:TUNEKIT_HIDE_TOOLS -and (($env:TUNEKIT_HIDE_TOOLS -split ',') -contains $Name)) { return $null }
    $cands = switch ($Name) {
        'ZenTimings' { @("$ToolsDir\ZenTimings\ZenTimings.exe", "$Here\tools\ZenTimings\ZenTimings.exe", "$Here\..\RAM\ZenTimings\ZenTimings.exe") }
        'TM5' { @("$ToolsDir\TestMem5\TM5.exe", "$Here\tools\TestMem5\TM5.exe", "$Here\..\RAM\TestMem5\TM5.exe") }
        'HWiNFO' { @("$ToolsDir\HWiNFO64\HWiNFO64.EXE", "$Here\tools\HWiNFO64\HWiNFO64.EXE", "$env:ProgramFiles\HWiNFO64\HWiNFO64.EXE", "${env:ProgramFiles(x86)}\HWiNFO64\HWiNFO64.EXE", "${env:ProgramFiles(x86)}\HWiNFO\HWiNFO64.EXE") }
    }
    foreach ($c in $cands) { if ($c -and (Test-Path $c)) { return (Resolve-Path $c).Path } }
    $null
}

# ---------- ZenTimings ----------
$script:ZenGroups = [ordered]@{
    'Частоты'       = @('MCLK', 'FCLK', 'UCLK')
    'Основные'      = @('tCL', 'tRCDRD', 'tRCDWR', 'tRP', 'tRAS', 'tRC', 'Cmd2T', 'GDM')
    'Вторичные'     = @('tRFC', 'tRFC (ns)', 'tRRDS', 'tRRDL', 'tFAW', 'tWTRS', 'tWTRL', 'tWR', 'tRTP', 'tCWL', 'tREFI')
    'Третичные'     = @('tRDRDSCL', 'tWRWRSCL', 'tRDWR', 'tWRRD', 'tRDRDSC', 'tRDRDSD', 'tRDRDDD', 'tWRWRSC', 'tWRWRSD', 'tWRWRDD', 'tCKE')
    'Напряжения'    = @('VDIMM', 'VSOC (SVI2)', 'VDDG CCD', 'VDDG IOD', 'CLDO VDDP', 'MEM VTT')
    'Сопротивления' = @('ProcOdt', 'RttNom', 'RttWr', 'RttPark', 'ClkDrvStr', 'AddrCmdDrvStr', 'CsOdtDrvStr', 'CkeDrvStr')
}
$script:ZenLabels = @('MCLK', 'FCLK', 'UCLK', 'tCL', 'tRCDRD', 'tRCDWR', 'tRP', 'tRAS', 'tRC', 'Cmd2T', 'GDM', 'BGS', 'BGS Alt', 'PowerDown', 'Capacity',
    'tRFC', 'tRFC (ns)', 'tRFC2', 'tRFC4', 'tRRDS', 'tRRDL', 'tFAW', 'tWTRS', 'tWTRL', 'tWR', 'tRTP', 'tCWL', 'tREFI', 'Refresh', 'tSTAG', 'tMRD', 'tMRDPDA',
    'tMOD', 'tMODPDA', 'tPHYWRD', 'tPHYWRL', 'tPHYRDL', 'tRDRDSCL', 'tWRWRSCL', 'tRDWR', 'tWRRD', 'tRDRDSC', 'tRDRDSD', 'tRDRDDD', 'tWRWRSC', 'tWRWRSD', 'tWRWRDD', 'tCKE',
    'VDIMM', 'VSOC (SVI2)', 'VSOC', 'VDDG CCD', 'VDDG IOD', 'CLDO VDDP', 'MEM VTT', 'ProcOdt', 'RttNom', 'RttWr', 'RttPark', 'ClkDrvStr', 'AddrCmdDrvStr', 'CsOdtDrvStr', 'CkeDrvStr',
    'AddrCmdSetup', 'CsOdtSetup', 'CkeSetup')

function ConvertFrom-ZenTexts([string[]]$Tx) {
    $t = [ordered]@{}
    for ($i = 0; $i -lt $Tx.Count - 1; $i++) {
        $k = $Tx[$i]
        if ($script:ZenLabels -contains $k -and -not $t.Contains($k)) {
            $v = $Tx[$i + 1]
            if ($script:ZenLabels -notcontains $v) { $t[$k] = $v }
        }
    }
    $cpu = $Tx | Where-Object { $_ -match 'Ryzen|Threadripper|EPYC|Athlon' } | Select-Object -First 1
    $board = $Tx | Where-Object { $_ -match 'BIOS' -and $_ -match '\|' } | Select-Object -First 1
    $speed = $Tx | Where-Object { $_ -match '^\d{4} MT/s$' } | Select-Object -First 1
    $type = $Tx | Where-Object { $_ -match '^DDR\d$' } | Select-Object -First 1
    [pscustomobject]@{ Time = (Get-Date).ToString('yyyy-MM-dd HH:mm'); Cpu = $cpu; Board = $board; Speed = $speed; Type = $type; T = $t }
}

function Get-ZenNum($Snap, [string]$Key) {
    if (-not $Snap -or -not $Snap.T) { return $null }
    $v = $Snap.T.$Key; if ($null -eq $v) { return $null }
    $m = [regex]::Match([string]$v, '[-+]?\d+(?:[.,]\d+)?')
    if (-not $m.Success) { return $null }
    [double]::Parse($m.Value.Replace(',', '.'), [Globalization.CultureInfo]::InvariantCulture)
}

function Save-ZenSnapshot($Snap) {
    $f = Join-Path $DataDir ("timings-{0}.json" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
    $Snap | ConvertTo-Json -Depth 4 | Out-File -FilePath $f -Encoding utf8
    $f
}

function Get-ZenSnapshots {
    @(Get-ChildItem $DataDir -Filter 'timings-*.json' -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object {
            try { Get-Content $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json } catch { }
        })
}

function Compare-ZenSnapshots($Old, $New) {
    $out = @()
    if (-not $Old -or -not $New) { return $out }
    foreach ($p in $New.T.PSObject.Properties) {
        $o = $Old.T.($p.Name)
        if ($null -ne $o -and "$o" -ne "$($p.Value)" -and $p.Name -notmatch '^(VSOC|VDDG|CLDO|MEM VTT|VDIMM)') { $out += "$($p.Name): $o → $($p.Value)" }
    }
    $out
}

function Get-TimingNotes($S) {
    $n = @()
    if (-not $S) { return $n }
    # DDR5 у ZenTimings: тип в шапке; на всякий случай — по частоте (DDR5 начинается с 4000 МТ/с)
    $mclk = Get-ZenNum $S 'MCLK'; $fclk = Get-ZenNum $S 'FCLK'; $uclk = Get-ZenNum $S 'UCLK'
    $ddr5 = ("$($S.Type)" -eq 'DDR5') -or (-not $S.Type -and $mclk -and $mclk -ge 2200)
    if ($mclk -and $fclk -and $uclk) {
        if ($ddr5) {
            # Ryzen 7000/9000: UCLK = MCLK важнее всего; FCLK независим (обычно 1800–2200 МГц)
            if ([math]::Abs($mclk - $uclk) -lt 5) { $n += "✔ UCLK = MCLK ($([int]$mclk) МГц) — контроллер памяти в режиме 1:1. FCLK $([int]$fclk) МГц (для DDR5 он независимый; обычно 2000–2100 МГц)." }
            else { $n += "⚠ UCLK ($([int]$uclk)) ≠ MCLK ($([int]$mclk)) — контроллер памяти в режиме 1:2, задержки выше. На DDR5 до ~6000–6400 МТ/с обычно можно UCLK = MCLK (в BIOS: UCLK DIV1 MODE = UCLK=MEMCLK)." }
        }
        elseif ([math]::Abs($mclk - $fclk) -lt 5 -and [math]::Abs($mclk - $uclk) -lt 5) { $n += "✔ Частоты синхронны 1:1:1 (MCLK = FCLK = UCLK = $([int]$mclk) МГц) — так и нужно для Ryzen с DDR4." }
        else { $n += "⚠ Частоты не синхронны: MCLK $([int]$mclk), FCLK $([int]$fclk), UCLK $([int]$uclk). Для Ryzen 3000/5000 с DDR4 лучше FCLK = MCLK (обычно до 1800–1900 МГц) и UCLK = MCLK." }
    }
    $gdm = $S.T.GDM; $cr = $S.T.Cmd2T
    if ($gdm -eq 'Enabled') { $n += "• GDM включён ($cr): стабильнее, особенно с нечётным tCL. Выключать — только вместе с 2T или тонкой настройкой сопротивлений." }
    $tcl = Get-ZenNum $S 'tCL'
    if ($tcl -and $mclk) { $n += "• Первичная задержка tCL: $([math]::Round($tcl * 1000 / $mclk, 2)) нс." }
    $rfcns = Get-ZenNum $S 'tRFC (ns)'; $rfc = Get-ZenNum $S 'tRFC'
    if ($rfc -and $mclk -and -not $rfcns) { $rfcns = $rfc * 1000 / $mclk }
    if ($rfcns -and $mclk -and $rfc) {
        $cur = "tRFC = $([int]$rfc) ($([math]::Round($rfcns)) нс)"
        if ($ddr5) {
            # JEDEC для DDR5 16 Гбит: 295 нс; запас зависит от чипов (Hynix A/M-die обычно 160–200 нс)
            if ($rfcns -gt 250) { $n += "⬇ $cur — это заводское значение (JEDEC ~295 нс). Обычно его можно снижать; сколько — зависит от чипов памяти (оценка: Hynix A/M-die 160–200 нс, Samsung/Micron — выше). Снижайте шагами по 20–40 тактов с TestMem5 после каждого шага." }
            else { $n += "✔ $cur — уже подтянут. Дальше — только маленькими шагами с тестом." }
        }
        elseif ($rfcns -gt 330) {
            $target = [int]([math]::Round(322 * $mclk / 1000 / 2) * 2)
            $n += "⬇ $cur — большой запас (заводские 350 нс). Осторожный первый шаг: tRFC = $target (≈322 нс), затем TestMem5. Это оценка, а не гарантия: предел зависит от чипов (примерно: Hynix/Micron 16 Гбит 260–320 нс, Samsung B-die 160–200 нс)."
        }
        elseif ($rfcns -gt 250) { $n += "✔ $cur — уже подтянут. Ниже — только с тестом после каждого шага." }
        else { $n += "✔ $cur — очень плотно (уровень B-die)." }
    }
    $vdimm = Get-ZenNum $S 'VDIMM'
    if ($vdimm) {
        $vmax = if ($ddr5) { 1.45 } else { 1.5 }
        if ($vdimm -gt $vmax) { $n += "⚠ VDIMM $vdimm В — высоко для повседневной работы (обычно до $(if ($ddr5) {'1,40–1,45'} else {'1,45–1,50'}) В с хорошим обдувом)." }
        else { $n += "• VDIMM $vdimm В." }
    }
    $vsoc = Get-ZenNum $S 'VSOC (SVI2)'; if (-not $vsoc) { $vsoc = Get-ZenNum $S 'VSOC' }
    if ($vsoc) {
        # Ryzen 7000/9000 (DDR5): AMD ограничила VSOC 1,3 В; Ryzen 3000/5000: разумный потолок ~1,2 В
        $smax = if ($ddr5) { 1.3 } else { 1.2 }
        if ($vsoc -gt $smax) { $n += "⚠ VSOC $vsoc В — выше $($smax.ToString('0.0#')) В на этом поколении Ryzen держать не стоит." }
    }
    $n += "Порядок: меняйте один параметр за раз → TestMem5 (Extreme @ anta777, 0 ошибок) → «Считать тайминги» → следующий шаг."
    $n
}

# ---------- где скачать, если программы нет ----------
$script:ToolUrls = @{
    ZenTimings = 'https://github.com/irusanov/ZenTimings/releases'
    TM5        = 'https://github.com/CoolCmd/TestMem5/releases'
    HWiNFO     = 'https://www.hwinfo.com/download/'
}

# ---------- автоматическая установка ZenTimings / TestMem5 с официальных страниц GitHub ----------
$script:ToolRepos = @{
    ZenTimings = @{ Repo = 'irusanov/ZenTimings'; Asset = '^ZenTimings[^/]*\.zip$'; Folder = 'ZenTimings'; Exe = 'ZenTimings.exe' }
    TM5        = @{ Repo = 'CoolCmd/TestMem5'; Asset = '\.(zip|7z)$'; Folder = 'TestMem5'; Exe = 'TM5.exe' }
}

function Install-Tool([string]$Name) {
    # Скачивает последний выпуск, проверяет SHA256 (если автор его публикует), распаковывает в $ToolsDir\<папка>.
    $t = $script:ToolRepos[$Name]
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $hdr = @{ 'User-Agent' = "TuneKit/$Version" }
    $rel = Invoke-RestMethod "https://api.github.com/repos/$($t.Repo)/releases/latest" -Headers $hdr -TimeoutSec 20
    $asset = @($rel.assets | Where-Object { $_.name -match $t.Asset }) | Select-Object -First 1
    if (-not $asset) { throw "в выпуске $($rel.tag_name) нет архива программы" }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("TuneKit-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    try {
        $file = Join-Path $tmp $asset.name
        Invoke-WebRequest $asset.browser_download_url -OutFile $file -UseBasicParsing -Headers $hdr -TimeoutSec 120
        $shaAsset = @($rel.assets | Where-Object { $_.name -eq "$($asset.name).sha256" }) | Select-Object -First 1
        if ($shaAsset) {
            # .sha256 отдаётся как двоичный файл — читаем его с диска как текст
            Invoke-WebRequest $shaAsset.browser_download_url -OutFile "$file.sha256" -UseBasicParsing -Headers $hdr -TimeoutSec 20
            $m = [regex]::Match([IO.File]::ReadAllText("$file.sha256"), '\b[0-9a-fA-F]{64}\b')
            if (-not $m.Success) { throw 'не удалось прочитать контрольную сумму архива — скачивание отменено' }
            if ($m.Value.ToLower() -ne (Get-FileHash $file -Algorithm SHA256).Hash.ToLower()) { throw 'контрольная сумма архива не совпала — файл повреждён, скачивание отменено' }
        }
        $out = Join-Path $tmp 'x'; New-Item -ItemType Directory -Path $out -Force | Out-Null
        if ($asset.name -match '\.zip$') { Expand-Archive -LiteralPath $file -DestinationPath $out -Force }
        else {
            $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
            if (-not (Test-Path $tar)) { throw 'для распаковки .7z нужен tar.exe из Windows 11' }
            & $tar -xf $file -C $out 2>$null
            if ($LASTEXITCODE -ne 0) { throw 'эта версия Windows не умеет распаковывать .7z' }
        }
        $exe = Get-ChildItem -LiteralPath $out -Recurse -File -Filter $t.Exe | Select-Object -First 1
        if (-not $exe) { throw "в архиве нет $($t.Exe)" }
        $dest = Join-Path $ToolsDir $t.Folder
        New-Item -ItemType Directory -Path $dest -Force | Out-Null
        Copy-Item -Path (Join-Path $exe.DirectoryName '*') -Destination $dest -Recurse -Force
        "$($t.Repo) $($rel.tag_name)"
    }
    finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

# ---------- фоновая установка при первом запуске: пользователю ничего не нужно нажимать ----------
$script:ToolJobs = @{}
$script:ToolNames = @{ ZenTimings = 'ZenTimings'; TM5 = 'TestMem5'; HWiNFO = 'HWiNFO' }

function Test-ToolJob([string]$Name) { [bool]($script:ToolJobs[$Name] -and $script:ToolJobs[$Name].State -eq 'Running') }

function Start-ToolJob([string]$Name) {
    if (Test-ToolJob $Name) { return }
    if ($Name -eq 'HWiNFO') {
        # HWiNFO нельзя распространять внутри TuneKit (лицензия), ставим официальный пакет через winget
        $script:ToolJobs[$Name] = Start-Job -ScriptBlock {
            $w = Get-Command winget.exe -ErrorAction SilentlyContinue
            if (-not $w) { $w = Get-Item "$env:LOCALAPPDATA\Microsoft\WindowsApps\winget.exe" -ErrorAction SilentlyContinue }
            if (-not $w) { throw 'в Windows нет winget (Установщик приложений)' }
            # уже установлен (например, в другую папку) — не переустанавливаем: установщик закрыл бы запущенный HWiNFO
            $l = & $w.Source list --id REALiX.HWiNFO -e --accept-source-agreements --disable-interactivity 2>&1 | Out-String
            if ($l -match 'REALiX\.HWiNFO') { return 'HWiNFO уже установлен — переустановка не нужна' }
            $o = & $w.Source install --id REALiX.HWiNFO -e --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity 2>&1 | Out-String
            "winget: код $LASTEXITCODE"
        }
    }
    else {
        $script:ToolJobs[$Name] = Start-Job -ScriptBlock {
            param($h, $t, $v, $n)
            $Here = $h; $ToolsDir = $t; $Version = $v; $DataDir = [IO.Path]::GetTempPath()
            . (Join-Path $h 'TuneKit.Tools.ps1')
            Install-Tool $n
        } -ArgumentList $Here, $ToolsDir, $Version, $Name
    }
}

function Start-ToolAutoInstall {
    # Вызывается после первого сканирования. ZenTimings в TuneKit.exe уже встроен; здесь — то, что встроить нельзя.
    $isRyzen = "$((Get-CimInstance Win32_Processor -ErrorAction SilentlyContinue | Select-Object -First 1).Name)" -match 'Ryzen|Threadripper|EPYC|Athlon'
    if (-not (Get-ToolPath 'TM5')) { Start-ToolJob 'TM5' }
    if ($isRyzen -and -not (Get-ToolPath 'ZenTimings')) { Start-ToolJob 'ZenTimings' }
    # HWiNFO: никаких всплывающих окон при запуске (окно перехватывало клавиатуру — случайная буква отвечала «Да»).
    # Предложение — кнопкой «Установить HWiNFO» на вкладке «Датчики» и строкой состояния.
    if (-not (Get-ToolPath 'HWiNFO')) { Set-Status 'HWiNFO не установлен: для температуры и мощности процессора нажмите «Установить HWiNFO» на вкладке «Датчики».' }
}

function Update-ToolJobs {
    foreach ($n in @($script:ToolJobs.Keys)) {
        $j = $script:ToolJobs[$n]
        if (-not $j -or $j.State -eq 'Running' -or $j.State -eq 'NotStarted') { continue }
        $msg = ''
        try { $r = Receive-Job $j -ErrorAction Stop; $msg = "$($r | Select-Object -Last 1)" } catch { $msg = $_.Exception.Message }
        Remove-Job $j -Force -ErrorAction SilentlyContinue
        $script:ToolJobs.Remove($n)
        $ok = [bool](Get-ToolPath $n)
        $label = $script:ToolNames[$n]
        if ($n -eq 'HWiNFO') {
            $script:HwInstalled = $null; try { Update-HwHint } catch { }
            if ($ok) { Set-Status 'HWiNFO установлен. Нажмите «Запустить HWiNFO» на вкладке «Датчики».' }
            else { Set-Status "HWiNFO установить не удалось ($msg). Нажмите кнопку ещё раз — откроется официальный сайт." }
        }
        else {
            try { Update-MemTools } catch { }
            if ($ok) { Set-Status "$label готов ($msg)." }
            else { Set-Status "$label не скачался ($msg). На вкладке «3. Память» есть кнопка «Скачать $label»." }
        }
    }
}

function Install-ToolUi([string]$Name, $StatusBlock) {
    $t = $script:ToolRepos[$Name]
    $StatusBlock.Text = "Скачиваю $($t.Folder) с GitHub ($($t.Repo))…"
    try { $win.Dispatcher.Invoke([Action] {}, [Windows.Threading.DispatcherPriority]::Render) } catch { }
    $old = [Windows.Input.Mouse]::OverrideCursor; [Windows.Input.Mouse]::OverrideCursor = [Windows.Input.Cursors]::Wait
    try {
        $got = Install-Tool $Name
        [Windows.Input.Mouse]::OverrideCursor = $old
        Update-MemTools
        $StatusBlock.Text = "$($t.Folder) установлен ($got) в $ToolsDir\$($t.Folder). " + $StatusBlock.Text
    }
    catch {
        [Windows.Input.Mouse]::OverrideCursor = $old
        $StatusBlock.Text = "Не удалось скачать $($t.Folder) автоматически: $($_.Exception.Message).`nОткрываю страницу загрузки: распакуйте архив в папку $ToolsDir\$($t.Folder) и снова откройте эту вкладку."
        New-Item -ItemType Directory -Path (Join-Path $ToolsDir $t.Folder) -Force -ErrorAction SilentlyContinue | Out-Null
        Start-Process $script:ToolUrls[$Name]
    }
}

# ---------- TestMem5 ----------
# Конфиг «Extreme @ anta777» встроен в TuneKit (3,4 КБ текста): если TestMem5 есть, а конфига нет
# (например, скачана другая сборка), TuneKit сам кладёт его в папку bin.
$script:Tm5ExtremeName = 'Extreme @ anta777.cfg'
$script:Tm5ExtremeB64 = 'TWVtb3J5IFRlc3QgY29uZmlnIGZpbGUgdjAuMDINCkNvcHlyaWdodHMgdG8gdGhlIHByb2dyYW0gYmVsb25nIHRvIG1lLg0KU2Vyag0KdGVzdG1lbS50ei5ydQ0Kc2Vyal9tQGhvdG1haWwuY29tDQoNCltNYWluIFNlY3Rpb25dDQpDb25maWcgTmFtZT1FeHRyZW1lMQ0KQ29uZmlnIEF1dGhvcj1hbnRhNzc3DQpDb3Jlcz0wDQpUZXN0cz0xNg0KVGltZSAoJSk9NTAwDQpDeWNsZXM9Mw0KTGFuZ3VhZ2U9LTENClRlc3QgU2VxdWVuY2U9NCw2LDEsMTIsMiw0LDEyLDIsNSw3LDEsMTMsMiw1LDEzLDIsOCw5LDEsMTQsMiw4LDE0LDIsMTAsMTEsMSwxNSwyLDEwLDMNCg0KW0dsb2JhbCBNZW1vcnkgU2V0dXBdDQpDaGFubmVscz0yDQpJbnRlcmxlYXZlIFR5cGU9MQ0KU2luZ2xlIERJTU0gd2lkdGgsIGJpdHM9NjQNCk9wZXJhdGlvbiBCbG9jaywgYnl0cz02NA0KVGVzdGluZyBXaW5kb3cgU2l6ZSAoTWIpPTEwMjQNCkxvY2sgTWVtb3J5IEdyYW51bGFyaXR5IChNYik9MTYNClJlc2VydmVkIE1lbW9yeSBmb3IgV2luZG93cyAoTWIpPTI1Ng0KQ2FwYWJsZT0weDANCkRlYnVnIExldmVsPTENCg0KW1dpbmRvdyBQb3NpdGlvbl0NCldpbmRvd1Bvc1g9MjAwDQpXaW5kb3dQb3NZPTEwMA0KDQpbVGVzdDBdDQpFbmFibGU9MQ0KVGltZSAoJSk9MTAwDQpGdW5jdGlvbj1SZWZyZXNoU3RhYmxlDQpETEwgTmFtZT1iaW5cTVQwLmRsbA0KUGF0dGVybiBNb2RlPTANClBhdHRlcm4gUGFyYW0wPTB4MA0KUGF0dGVybiBQYXJhbTE9MHgwDQpQYXJhbWV0ZXI9MA0KVGVzdCBCbG9jayBTaXplIChNYik9MA0KDQpbVGVzdDFdDQpFbmFibGU9MQ0KVGltZSAoJSk9MjANCkZ1bmN0aW9uPU1pcnJvck1vdmUNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9MA0KUGF0dGVybiBQYXJhbTA9MHgwDQpQYXR0ZXJuIFBhcmFtMT0weDANClBhcmFtZXRlcj00DQpUZXN0IEJsb2NrIFNpemUgKE1iKT0wDQoNCltUZXN0Ml0NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPU1pcnJvck1vdmUxMjgNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9MA0KUGF0dGVybiBQYXJhbTA9MHgwDQpQYXR0ZXJuIFBhcmFtMT0weDANClBhcmFtZXRlcj0yDQpUZXN0IEJsb2NrIFNpemUgKE1iKT0wDQoNCltUZXN0M10NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPVNpbXBsZVRlc3QNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9MQ0KUGF0dGVybiBQYXJhbTA9MHgxRTVGDQpQYXR0ZXJuIFBhcmFtMT0weDQ1MzU3MzU0DQpQYXJhbWV0ZXI9MjU2DQpUZXN0IEJsb2NrIFNpemUgKE1iKT00DQoNCltUZXN0NF0NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPVNpbXBsZVRlc3QNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9MA0KUGF0dGVybiBQYXJhbTA9MHgwDQpQYXR0ZXJuIFBhcmFtMT0weDANClBhcmFtZXRlcj0wDQpUZXN0IEJsb2NrIFNpemUgKE1iKT00DQoNCltUZXN0NV0NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPVNpbXBsZVRlc3QNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9MA0KUGF0dGVybiBQYXJhbTA9MHgwDQpQYXR0ZXJuIFBhcmFtMT0weDANClBhcmFtZXRlcj0wDQpUZXN0IEJsb2NrIFNpemUgKE1iKT0wDQoNCltUZXN0Nl0NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPVNpbXBsZVRlc3QNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9MA0KUGF0dGVybiBQYXJhbTA9MHgwDQpQYXR0ZXJuIFBhcmFtMT0weDANClBhcmFtZXRlcj0yDQpUZXN0IEJsb2NrIFNpemUgKE1iKT00DQoNCltUZXN0N10NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPVNpbXBsZVRlc3QNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9MA0KUGF0dGVybiBQYXJhbTA9MHgwDQpQYXR0ZXJuIFBhcmFtMT0weDANClBhcmFtZXRlcj0yDQpUZXN0IEJsb2NrIFNpemUgKE1iKT0wDQoNCltUZXN0OF0NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPVNpbXBsZVRlc3QNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9Mg0KUGF0dGVybiBQYXJhbTA9MHgxRTVGDQpQYXR0ZXJuIFBhcmFtMT0weDQ1MzU3MzU0DQpQYXJhbWV0ZXI9MA0KVGVzdCBCbG9jayBTaXplIChNYik9NA0KDQpbVGVzdDldDQpFbmFibGU9MQ0KVGltZSAoJSk9MTAwDQpGdW5jdGlvbj1TaW1wbGVUZXN0DQpETEwgTmFtZT1iaW5cTVQwLmRsbA0KUGF0dGVybiBNb2RlPTINClBhdHRlcm4gUGFyYW0wPTB4MjMwNUINClBhdHRlcm4gUGFyYW0xPTB4OTc4OTNGQjINClBhcmFtZXRlcj0yDQpUZXN0IEJsb2NrIFNpemUgKE1iKT00DQoNCltUZXN0MTBdDQpFbmFibGU9MQ0KVGltZSAoJSk9MTAwDQpGdW5jdGlvbj1TaW1wbGVUZXN0DQpETEwgTmFtZT1iaW5cTVQwLmRsbA0KUGF0dGVybiBNb2RlPTINClBhdHRlcm4gUGFyYW0wPTB4OThGQg0KUGF0dGVybiBQYXJhbTE9MHg1NTJGRTU1Mg0KUGFyYW1ldGVyPTANClRlc3QgQmxvY2sgU2l6ZSAoTWIpPTANCg0KW1Rlc3QxMV0NCkVuYWJsZT0xDQpUaW1lICglKT0xMDANCkZ1bmN0aW9uPVNpbXBsZVRlc3QNCkRMTCBOYW1lPWJpblxNVDAuZGxsDQpQYXR0ZXJuIE1vZGU9Mg0KUGF0dGVybiBQYXJhbTA9MHhDNTFDDQpQYXR0ZXJuIFBhcmFtMT0weEM1MDUyRkU2DQpQYXJhbWV0ZXI9Mg0KVGVzdCBCbG9jayBTaXplIChNYik9MA0KDQpbVGVzdDEyXQ0KRW5hYmxlPTENClRpbWUgKCUpPTEwMA0KRnVuY3Rpb249U2ltcGxlVGVzdA0KRExMIE5hbWU9YmluXE1UMC5kbGwNClBhdHRlcm4gTW9kZT0wDQpQYXR0ZXJuIFBhcmFtMD0weDANClBhdHRlcm4gUGFyYW0xPTB4MA0KUGFyYW1ldGVyPTI1Ng0KVGVzdCBCbG9jayBTaXplIChNYik9NA0KDQpbVGVzdDEzXQ0KRW5hYmxlPTENClRpbWUgKCUpPTEwMA0KRnVuY3Rpb249U2ltcGxlVGVzdA0KRExMIE5hbWU9YmluXE1UMC5kbGwNClBhdHRlcm4gTW9kZT0wDQpQYXR0ZXJuIFBhcmFtMD0weDANClBhdHRlcm4gUGFyYW0xPTB4MA0KUGFyYW1ldGVyPTI1Ng0KVGVzdCBCbG9jayBTaXplIChNYik9MA0KDQpbVGVzdDE0XQ0KRW5hYmxlPTENClRpbWUgKCUpPTEwMA0KRnVuY3Rpb249U2ltcGxlVGVzdA0KRExMIE5hbWU9YmluXE1UMC5kbGwNClBhdHRlcm4gTW9kZT0yDQpQYXR0ZXJuIFBhcmFtMD0weEI3OUQ5DQpQYXR0ZXJuIFBhcmFtMT0weDI1M0I2OUQ0DQpQYXJhbWV0ZXI9MjU2DQpUZXN0IEJsb2NrIFNpemUgKE1iKT00DQoNCltUZXN0MTVdDQpFbmFibGU9MQ0KVGltZSAoJSk9MTAwDQpGdW5jdGlvbj1TaW1wbGVUZXN0DQpETEwgTmFtZT1iaW5cTVQwLmRsbA0KUGF0dGVybiBNb2RlPTINClBhdHRlcm4gUGFyYW0wPTB4MjMwNUENClBhdHRlcm4gUGFyYW0xPTB4MTc4OUFCNTQNClBhcmFtZXRlcj0yNTYNClRlc3QgQmxvY2sgU2l6ZSAoTWIpPTANCg=='

function Restore-Tm5Config {
    $exe = Get-ToolPath 'TM5'; if (-not $exe) { return $false }
    $bin = Join-Path (Split-Path $exe) 'bin'
    $f = Join-Path $bin $script:Tm5ExtremeName
    if (Test-Path -LiteralPath $f) { return $false }
    try {
        if (-not (Test-Path -LiteralPath $bin)) { New-Item -ItemType Directory -Path $bin -Force | Out-Null }
        [IO.File]::WriteAllBytes($f, [Convert]::FromBase64String($script:Tm5ExtremeB64))
        return $true
    }
    catch { return $false }   # нет прав на папку — покажем, что конфига нет
}

function Get-Tm5Configs {
    $exe = Get-ToolPath 'TM5'; if (-not $exe) { return @() }
    [void](Restore-Tm5Config)
    @(Get-ChildItem (Join-Path (Split-Path $exe) 'bin') -Filter '*.cfg' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name } | Sort-Object)
}

function Start-Tm5([string]$Config) {
    $exe = Get-ToolPath 'TM5'
    if (-not $exe) { throw 'TestMem5 не найден (ожидается в TuneKit\tools\TestMem5).' }
    if (Get-Process TM5 -ErrorAction SilentlyContinue) { throw 'TestMem5 уже запущен — закройте его окно или дождитесь окончания.' }
    $dir = Split-Path $exe
    $log = Join-Path $dir 'Log.txt'
    $pos = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
    $p = Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList "Config File=`"$Config`"" -PassThru
    [pscustomobject]@{ Process = $p; Log = $log; LogPos = $pos; Config = $Config; Started = Get-Date; Done = $false; Verdict = $null; StallWarned = $false; UserStopped = $false }
}

function Read-Tm5Log($Run) {
    if (-not (Test-Path $Run.Log)) { return @() }
    try {
        $fs = [IO.File]::Open($Run.Log, 'Open', 'Read', 'ReadWrite')
        $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
        $all = $sr.ReadToEnd(); $sr.Close()
    }
    catch { return @() }
    # Log.txt пишется в UTF-8 с BOM в начале файла; новый запуск дописывается в конец
    $start = $all.LastIndexOf('-------- TestMem5')
    if ($start -lt 0) { return @() }
    @($all.Substring($start) -split "`r?`n" | Where-Object { $_.Trim() })
}

function Get-Tm5Elapsed([string]$s) {
    $t = [TimeSpan]::Zero
    if ($s -and [TimeSpan]::TryParse($s, [ref]$t)) { return $t }
    [TimeSpan]::Zero
}

function Save-MemTestResult($R) {
    $f = Join-Path $DataDir 'memtests.json'
    $all = @()
    if (Test-Path $f) { try { $all = @(Get-Content $f -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ }) } catch { } }
    $all += $R
    ConvertTo-Json -InputObject @($all) -Depth 5 | Out-File -FilePath $f -Encoding utf8
}

function Get-MemTestHistory {
    $f = Join-Path $DataDir 'memtests.json'
    if (-not (Test-Path $f)) { return @() }
    try { @(Get-Content $f -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ }) } catch { @() }
}

# ---------- HWiNFO ----------
function Start-HwinfoForTuneKit {
    $exe = Get-ToolPath 'HWiNFO'
    if (-not $exe) { return 'HWiNFO не найден. Установите его с hwinfo.com и нажмите кнопку ещё раз.' }
    $run = @(Get-Process HWiNFO64, HWiNFO32 -ErrorAction SilentlyContinue)
    if ($run.Count) {
        # только что закрытый HWiNFO ещё завершается (окна уже нет) — даём ему до 5 секунд
        if (@($run | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero }).Count -eq 0) { foreach ($p in $run) { [void]$p.WaitForExit(5000) } }
        if (Get-Process HWiNFO64, HWiNFO32 -ErrorAction SilentlyContinue) { return 'HWiNFO уже запущен — TuneKit подключится к нему, как только в нём включена общая память.' }
    }
    # Режим «только датчики» ставим, только если пользователь сам его ещё не выбирал (ключа нет в INI);
    # свои настройки пользователя не перезаписываем
    $ini = Join-Path (Split-Path $exe) (([IO.Path]::GetFileNameWithoutExtension($exe)) + '.INI')
    try {
        $lines = @(); if (Test-Path $ini) { $lines = @(Get-Content $ini -Encoding Default) }
        if (-not ($lines -match '^SensorsOnly=')) {
            if (-not ($lines -match '^\[Settings\]')) { $lines = @('[Settings]') + $lines }
            $ix = [array]::IndexOf($lines, ($lines -match '^\[Settings\]')[0])
            $lines = @($lines[0..$ix]) + 'SensorsOnly=1' + @($lines | Select-Object -Skip ($ix + 1))
            Set-Content -Path $ini -Value $lines -Encoding Default
        }
    }
    catch { }   # нет прав на папку HWiNFO — просто запустим как есть
    Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe)
    'HWiNFO запущен.'
}
