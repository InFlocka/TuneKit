# TuneKit — обновления и драйвер встроенных датчиков.
# Подключается из TuneKit.ps1 (dot-source) после TuneKit.Tools.ps1.
#
# Обновление: при запуске TuneKit в фоне спрашивает GitHub (последний выпуск InFlocka/TuneKit).
# Есть версия новее — скачивает TuneKit-Setup.exe в %LOCALAPPDATA%\TuneKit\update, сверяет SHA256
# с файлом TuneKit-Setup.exe.sha256 из того же выпуска и показывает полосу сверху окна.
# Установка — тихая (/VERYSILENT): по кнопке «Перезапустить и обновить» или сама при закрытии TuneKit.
# Установщик ставит TuneKit поверх старого в ту же папку, настройки и замеры не трогает.

$script:UpdRepo = 'InFlocka/TuneKit'
$script:AppRoot = Join-Path $env:LOCALAPPDATA 'TuneKit'
$script:UpdDir = Join-Path $script:AppRoot 'update'
$script:SettingsFile = Join-Path $script:AppRoot 'settings.json'
$script:Upd = $null          # @{ State; Version; Path; Error }
$script:UpdJob = $null
$script:UpdApplied = $false
$script:DrvJob = $null

function Get-TkSettings {
    $s = @{ AutoUpdate = $true }
    try {
        if (Test-Path -LiteralPath $script:SettingsFile) {
            $j = Get-Content -LiteralPath $script:SettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($null -ne $j.AutoUpdate) { $s.AutoUpdate = [bool]$j.AutoUpdate }
        }
    }
    catch { }
    $s
}

function Save-TkSettings($s) {
    try {
        New-Item -ItemType Directory -Path $script:AppRoot -Force | Out-Null
        [IO.File]::WriteAllText($script:SettingsFile, ([pscustomobject]$s | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
    }
    catch { }
}

# Установлен ли TuneKit установщиком (а не запущен как отдельный exe) и куда
function Get-TkInstallDir {
    foreach ($root in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall') {
        try {
            $k = Get-ItemProperty -LiteralPath (Join-Path $root '{8C4D2B0E-6F1A-4E57-9B3C-2A7D5E9F1C40}_is1') -ErrorAction Stop
            if ($k.InstallLocation) { return $k.InstallLocation.TrimEnd('\') }
        }
        catch { }
    }
    $null
}

function Start-UpdateCheck([switch]$Manual) {
    if ($script:UpdJob) { return }
    if ($script:Upd -and $script:Upd.State -eq 'ready') { return }
    # для проверки установки обновления без выпуска на GitHub: путь к собранному TuneKit-Setup.exe
    if ($env:TUNEKIT_UPDATE_TEST -and (Test-Path -LiteralPath $env:TUNEKIT_UPDATE_TEST)) {
        $script:Upd = @{ State = 'ready'; Version = 'проверочное'; Path = $env:TUNEKIT_UPDATE_TEST }
        $ui.TxtUpd.Text = 'Обновление (проверка) скачано — установится при закрытии TuneKit'; $ui.UpdBar.Visibility = 'Visible'
        return
    }
    $script:UpdJob = Start-Job -ArgumentList $script:UpdRepo, $script:UpdDir, $Version -ScriptBlock {
        param($repo, $dir, $cur)
        $ErrorActionPreference = 'Stop'
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            $h = @{ 'User-Agent' = "TuneKit/$cur" }
            $rel = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers $h -TimeoutSec 25
            $ver = ([string]$rel.tag_name).TrimStart('v', 'V')
            $nv = $null; $cv = $null
            if (-not [version]::TryParse($ver, [ref]$nv) -or -not [version]::TryParse($cur, [ref]$cv)) { return @{ State = 'error'; Error = "непонятный номер версии: $ver" } }
            if ($nv -le $cv) { return @{ State = 'latest'; Version = $ver } }
            $a = @($rel.assets | Where-Object { $_.name -eq 'TuneKit-Setup.exe' })[0]
            $s = @($rel.assets | Where-Object { $_.name -eq 'TuneKit-Setup.exe.sha256' })[0]
            if (-not $a -or -not $s) { return @{ State = 'noasset'; Version = $ver } }
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
            $out = Join-Path $dir "TuneKit-Setup-$ver.exe"
            $shaFile = "$out.sha256"
            Invoke-WebRequest $s.browser_download_url -OutFile $shaFile -UseBasicParsing -Headers $h -TimeoutSec 60
            $want = [regex]::Match([IO.File]::ReadAllText($shaFile), '\b[0-9a-fA-F]{64}\b').Value.ToLower()
            if (-not $want) { return @{ State = 'error'; Version = $ver; Error = 'в выпуске нет контрольной суммы' } }
            if (-not ((Test-Path -LiteralPath $out) -and (Get-FileHash -LiteralPath $out -Algorithm SHA256).Hash.ToLower() -eq $want)) {
                Invoke-WebRequest $a.browser_download_url -OutFile "$out.part" -UseBasicParsing -Headers $h -TimeoutSec 600
                $got = (Get-FileHash -LiteralPath "$out.part" -Algorithm SHA256).Hash.ToLower()
                if ($got -ne $want) { Remove-Item -LiteralPath "$out.part" -Force; return @{ State = 'error'; Version = $ver; Error = 'контрольная сумма не совпала — файл удалён' } }
                Move-Item -LiteralPath "$out.part" -Destination $out -Force
            }
            # старые скачанные установщики больше не нужны
            Get-ChildItem -LiteralPath $dir -Filter 'TuneKit-Setup-*' | Where-Object { $_.FullName -ne $out -and $_.FullName -ne $shaFile } | Remove-Item -Force -ErrorAction SilentlyContinue
            @{ State = 'ready'; Version = $ver; Path = $out }
        }
        catch { @{ State = 'error'; Error = $_.Exception.Message } }
    }
    $script:UpdManual = [bool]$Manual
    if ($Manual) { Set-UpdText 'Проверяю обновления…' }
}

function Set-UpdText([string]$t) { if ($ui.TxtUpdState) { $ui.TxtUpdState.Text = $t } }

# вызывается из таймера раз в секунду
function Update-UpdTick {
    if ($script:UpdJob -and $script:UpdJob.State -ne 'Running') {
        $r = $null
        try { $r = @(Receive-Job $script:UpdJob -ErrorAction SilentlyContinue)[-1] } catch { }
        Remove-Job $script:UpdJob -Force -ErrorAction SilentlyContinue
        $script:UpdJob = $null
        if (-not $r) { $r = @{ State = 'error'; Error = 'проверка не вернула ответа' } }
        $script:Upd = $r
        switch ($r.State) {
            'ready' {
                $ui.TxtUpd.Text = "Обновление $($r.Version) скачано — установится при закрытии TuneKit"
                $ui.UpdBar.Visibility = 'Visible'
                Set-UpdText "Скачана версия $($r.Version). Установится сама при закрытии TuneKit или кнопкой «Перезапустить и обновить» сверху."
                Set-Status "Скачано обновление TuneKit $($r.Version)."
            }
            'latest' { Set-UpdText "У вас последняя версия ($Version). Проверено $((Get-Date).ToString('HH:mm'))." }
            'noasset' { Set-UpdText "Вышла версия $($r.Version), но установщик ещё собирается на GitHub — TuneKit проверит позже." }
            default { Set-UpdText "Не удалось проверить обновления: $($r.Error)"; if ($script:UpdManual) { Set-Status "Обновления: $($r.Error)" } }
        }
    }
    if ($script:DrvJob -and $script:DrvJob.State -ne 'Running') { Complete-DriverInstall }
}

# Тихая установка скачанного обновления. -Relaunch: после установки TuneKit откроется снова.
function Invoke-UpdateInstall([switch]$Relaunch) {
    if ($script:UpdApplied -or -not $script:Upd -or $script:Upd.State -ne 'ready') { return $false }
    if (-not (Test-Path -LiteralPath $script:Upd.Path)) { return $false }
    New-Item -ItemType Directory -Path $script:UpdDir -Force | Out-Null   # там журнал установки
    $sargs = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS', "/LOG=`"$(Join-Path $script:UpdDir 'install.log')`"")
    if ($Relaunch) { $sargs += '/RELAUNCH=1' }
    try { Start-Process -FilePath $script:Upd.Path -ArgumentList $sargs | Out-Null; $script:UpdApplied = $true; $true }
    catch { Set-Status "Не удалось запустить установку обновления: $($_.Exception.Message)"; $false }
}

# ---- драйвер встроенных датчиков (PawnIO) ----
# Ставит установщик TuneKit. Если TuneKit запущен отдельным exe или драйвер удалили — ставим через winget
# (официальный пакет namazso.PawnIO, подписанный драйвер).
function Start-DriverInstall {
    if ($script:DrvJob) { return }
    $script:DrvJob = Start-Job -ScriptBlock {
        $w = Get-Command winget -ErrorAction SilentlyContinue
        if (-not $w) { return 'нет winget' }
        $o = & winget install --id namazso.PawnIO -e --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity 2>&1 | Out-String
        "код $LASTEXITCODE`n$o"
    }
    Set-Status 'Устанавливаю драйвер датчиков PawnIO (официальный пакет, около минуты)…'
}

function Complete-DriverInstall {
    $o = ''
    try { $o = [string](@(Receive-Job $script:DrvJob -ErrorAction SilentlyContinue) -join "`n") } catch { }
    Remove-Job $script:DrvJob -Force -ErrorAction SilentlyContinue
    $script:DrvJob = $null
    if ($script:LhmState -eq 'ok' -and [TuneKit.LhmSensors]::PawnIoInstalled()) {
        [TuneKit.LhmSensors]::Stop(); [TuneKit.LhmSensors]::Start()
        Set-Status 'Драйвер датчиков установлен — датчики перезапущены.'
    }
    else { Set-Status "Драйвер датчиков установить не удалось. $(($o -split "`n" | Where-Object { $_.Trim() } | Select-Object -Last 2) -join ' ')" }
    $script:HintKey = $null
}
