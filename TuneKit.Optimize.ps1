# TuneKit.Optimize.ps1 — вкладка «Оптимизация»: телеметрия, службы, фоновые задачи, автозагрузка,
# проверка Windows (SFC/DISM), очистка диска, сетевые и системные твики, удаление встроенного мусора.
# Логика и списки взяты из PC-Optimizer (scripts 02, 03, 06, 07, 08, 10, 12, 14) и адаптированы:
# всё обратимое пишется в резервную копию TuneKit и откатывается кнопкой «Откатить».
# Подключается из TuneKit.ps1 (dot-source); использует Set-RegValue / Get-RegValue / $script:Backup оттуда.

# ---------------------------------------------------------------- списки
$script:NeverTouchServices = @(
    'Audiosrv', 'AudioEndpointBuilder', 'PlugPlay', 'Power', 'ProfSvc', 'Themes', 'UserManager', 'Winmgmt', 'RpcSs', 'DcomLaunch',
    'wuauserv', 'BITS', 'CryptSvc', 'TrustedInstaller', 'UsoSvc', 'WaaSMedicSvc', 'DoSvc',
    'WinDefend', 'WdNisSvc', 'Sense', 'mpssvc', 'SecurityHealthService', 'wscsvc', 'BFE',
    'Dhcp', 'Dnscache', 'NlaSvc', 'nsi', 'LanmanWorkstation', 'WlanSvc', 'bthserv', 'BluetoothUserService',
    'hidserv', 'DeviceInstall', 'DsmSvc', 'StorSvc', 'EventLog', 'Schedule', 'SENS', 'ShellHWDetection', 'SystemEventsBroker', 'TimeBrokerSvc',
    'WpnService', 'WpnUserService', 'StateRepository', 'AppXSvc', 'ClipSVC', 'LicenseManager', 'InstallService', 'camsvc',
    'TextInputManagementService', 'TabletInputService', 'MsKeyboardFilter',
    'RtkAudUService', 'NVDisplay.ContainerLocalSystem', 'AMD External Events Utility', 'igfxCUIService',
    'PcaSvc', 'serial', 'serenum', 'usbser', 'ftdibus', 'ftser2k', 'SysMain', 'WSearch', 'WbioSrv',
    'XblAuthManager', 'XblGameSave', 'XboxNetApiSvc', 'XboxGipSvc', 'GameInputSvc', 'GamingServices', 'GamingServicesNet',
    'SharedAccess', 'FrameServer', 'CDPSvc', 'BcastDVRUserService')

$script:SvcDisable = @('DiagTrack', 'dmwappushservice', 'diagnosticshub.standardcollector.service', 'RetailDemo', 'RemoteRegistry',
    'MapsBroker', 'WMPNetworkSvc', 'Fax', 'wisvc', 'AJRouter', 'NetTcpPortSharing', 'PNRPsvc', 'p2psvc', 'p2pimsvc', 'PNRPAutoReg')
$script:SvcManual = @('WerSvc', 'DiagSvc', 'WdiServiceHost', 'WdiSystemHost', 'PhoneSvc', 'lfsvc', 'WalletService', 'SCardSvr', 'ScDeviceEnum',
    'CscService', 'WpcMonSvc', 'TroubleshootingSvc', 'wercplsupport', 'SEMgrSvc', 'PerfHost', 'SSDPSRV', 'upnphost', 'fhsvc', 'icssvc',
    'RemoteAccess', 'SmsRouter', 'TapiSrv', 'edgeupdate', 'edgeupdatem', 'GoogleUpdaterService', 'gupdate', 'gupdatem',
    'MozillaMaintenance', 'AdobeARMservice')

$script:TelemetryTasks = @(
    '\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser',
    '\Microsoft\Windows\Application Experience\ProgramDataUpdater',
    '\Microsoft\Windows\Application Experience\StartupAppTask',
    '\Microsoft\Windows\Application Experience\MareBackup',
    '\Microsoft\Windows\Customer Experience Improvement Program\Consolidator',
    '\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip',
    '\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask',
    '\Microsoft\Windows\Autochk\Proxy',
    '\Microsoft\Windows\Feedback\Siuf\DmClient',
    '\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload',
    '\Microsoft\Windows\Windows Error Reporting\QueueReporting',
    '\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector',
    '\Microsoft\Windows\CloudExperienceHost\CreateObjectTask',
    '\Microsoft\Windows\Maps\MapsToastTask',
    '\Microsoft\Windows\Maps\MapsUpdateTask',
    '\Microsoft\Windows\Shell\FamilySafetyMonitor',
    '\Microsoft\Windows\Shell\FamilySafetyRefreshTask',
    '\Microsoft\Windows\Retail Demo\CleanupOfflineContent',
    '\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem')
$script:VendorTaskRx = 'NvTmRep|NvTmMon|NvProfileUpdater|NvDriverUpdateCheck|GFExperienceSelfUpdate|NvNodeLauncher|Adobe Acrobat Update Task|AdobeGCInvoker|CCleaner|OneDrive Standalone Update|Booking|MicrosoftEdgeUpdateBrowserReplacement'

$script:StartupDefaultRx = 'MicrosoftEdgeAutoLaunch|GoogleChromeAutoLaunch|BraveSoftware.*AutoLaunch|com\.squirrel\.Teams\.Teams|^Teams$|^Spotify|CCleaner|iTunesHelper|Booking|WildTangent|Adobe Creative Cloud|AdobeAAMUpdater|Acrobat Assistant|AdobeGCInvoker|CyberLink|McAfee|Norton|SupportAssist|TechHub|HP Support|HPSA|Lenovo Now|Lenovo Welcome|Acer Collection|MSI Companion|GlideX|Skype|Cortana|SunJavaUpdateSched|Logitech Download Assistant|Opera.*Assistant|Update\.exe --processStart|QuickDrop'
$script:StartupAskRx = 'Steam|EpicGamesLauncher|Discord|Battle\.net|EADesktop|EA app|Ubisoft|UplayWebCore|RiotClient|GalaxyClient|OneDrive|Dropbox|GoogleDrive|Google Drive|iCloud|Zoom|Slack|Telegram|WhatsApp|Signal|Wallpaper Engine|wallpaper32|MSIAfterburner|RTSS|OBS|Overwolf|Rainmeter|NZXT CAM|Corsair iCUE|SteelSeries|Razer Synapse|Armoury Crate|MyASUS|Lenovo Vantage|OMEN|Parsec|Plex|Everything|ShareX|f\.lux|Lively|ExitLag|Yandex|Opera'
$script:StartupNeverRx = 'SecurityHealth|Windows Defender|Realtek|RtkAud|RAVCpl|RAVBg|NVIDIA|NvBackend|RadeonSoftware|AMD|igfx|Intel|Synaptics|SynTP|ETD|ELAN|Alps|ApointTray|ATK|ASUS System|HP Hotkey|Lenovo Hotkey|Bluetooth|BTTray|Citrix|VMware|ctfmon|Dolby|Nahimic|Waves|Logitech G HUB|LGHUB|lghub|Elgato|Stream Deck|Fanatec|Thrustmaster|MOZA'

$script:AppxSafe = @('Microsoft.Copilot', 'Microsoft.Windows.Ai.Copilot.Provider', 'Microsoft.549981C3F5F10', 'Microsoft.BingNews', 'Microsoft.BingWeather',
    'Microsoft.BingFinance', 'Microsoft.BingSports', 'Microsoft.BingSearch', 'Microsoft.GetHelp', 'Microsoft.Getstarted', 'Microsoft.WindowsFeedbackHub',
    'Microsoft.MicrosoftSolitaireCollection', 'Microsoft.MixedReality.Portal', 'Microsoft.Microsoft3DViewer', 'Microsoft.MSPaint', 'Microsoft.People',
    'Microsoft.SkypeApp', 'Microsoft.PowerAutomateDesktop', 'Microsoft.MicrosoftOfficeHub', 'Microsoft.Windows.DevHome', 'Microsoft.LinkedIn',
    'MicrosoftCorporationII.MicrosoftFamily', 'MicrosoftCorporationII.QuickAssist', 'MicrosoftWindows.Client.WebExperience', 'Clipchamp.Clipchamp',
    'Amazon.com.Amazon', 'AmazonVideo.PrimeVideo', 'Disney.37853D22215B2', 'Netflix.Netflix', '4DF9E0F8.Netflix', '9E2F88E3.Twitter', 'TikTok.TikTok',
    'BytedancePte.Ltd.TikTok', 'Facebook.Facebook', 'Facebook.InstagramBeta', 'king.com.CandyCrushSaga', 'king.com.CandyCrushSodaSaga',
    'king.com.BubbleWitch3Saga', 'king.com.FarmHeroesSaga', 'A278AB0D.MarchofEmpires', 'GAMELOFTSA.Asphalt8Airborne', 'McAfee.McAfeeConsumerAppsSupport',
    'AdobeSystemsIncorporated.AdobePhotoshopExpress', 'Microsoft.BingTranslator', 'Microsoft.News', 'Microsoft.Office.Sway', 'Microsoft.Messaging',
    'Microsoft.OneConnect', 'Microsoft.Print3D', 'Microsoft.Wallet', 'Microsoft.NetworkSpeedTest', 'Spotify.Spotify', 'DolbyLaboratories.DolbyAccess.Trial',
    'WinZipComputing.WinZipUniversal', 'ExpressVPN.ExpressVPN', 'Booking.comBV.Booking.comforWindows')
$script:AppxOptional = @('microsoft.windowscommunicationsapps', 'Microsoft.OutlookForWindows', 'Microsoft.YourPhone', 'Microsoft.Todos',
    'Microsoft.Office.OneNote', 'Microsoft.WindowsMaps', 'Microsoft.ZuneVideo', 'SpotifyAB.SpotifyMusic', 'MSTeams', 'MicrosoftTeams',
    'Microsoft.MicrosoftJournal', 'Microsoft.Whiteboard')

# ---------------------------------------------------------------- помощники
function Test-HasPrinter {
    @(Get-Printer -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch 'PDF|XPS|OneNote|Fax|Факс' }).Count -gt 0
}

function Test-IsLaptop {
    $ch = (Get-CimInstance Win32_SystemEnclosure -ErrorAction SilentlyContinue).ChassisTypes
    foreach ($c in $ch) { if (@(8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32) -contains $c) { return $true } }
    [bool](Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue)
}

function Set-RegList($List) { foreach ($r in $List) { Set-RegValue $r[0] $r[1] $r[2] $(if ($r.Count -gt 3) { $r[3] } else { 'DWord' }) } }

function Set-ServiceStart([string]$Name, [int]$Start) {
    if ($script:NeverTouchServices -contains $Name) { return $false }
    $p = "HKLM:\SYSTEM\CurrentControlSet\Services\$Name"
    if (-not (Test-Path $p)) { return $false }
    $cur = Get-RegValue $p 'Start'
    if ($Start -eq 3 -and $cur -ne 2) { return $false }      # «вручную» — только для автоматических
    if ($cur -eq $Start) { return $false }
    if ($script:DryRun) { Add-DryRunDiff "служба $Name"; return $true }
    Set-RegValue $p 'Start' $Start 'DWord'
    if ($Start -eq 4) { Stop-Service -Name $Name -Force -ErrorAction SilentlyContinue }
    $true
}

function Disable-TaskWithBackup([string]$Path, [string]$Name) {
    $t = Get-ScheduledTask -TaskPath $Path -TaskName $Name -ErrorAction SilentlyContinue
    if (-not $t -or $t.State -eq 'Disabled') { return $false }
    if ($script:DryRun) { Add-DryRunDiff "задача $Name"; return $true }
    Disable-ScheduledTask -TaskPath $Path -TaskName $Name -ErrorAction Stop | Out-Null
    $script:Backup.Add([pscustomobject]@{ Type = 'task'; Path = $Path; Name = $Name })
    $true
}

function Get-StartupEntries {
    $out = @()
    $sources = @(
        @{ Run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; Approved = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' },
        @{ Run = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; Approved = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' },
        @{ Run = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; Approved = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32' })
    foreach ($s in $sources) {
        $props = Get-ItemProperty $s.Run -ErrorAction SilentlyContinue
        if (-not $props) { continue }
        foreach ($pr in ($props.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' })) {
            $out += [pscustomobject]@{ Name = $pr.Name; Command = [string]$pr.Value; Approved = $s.Approved; Hive = $s.Run.Substring(0, 4) }
        }
    }
    $folders = @(
        @{ Path = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup"; Approved = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder' },
        @{ Path = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Startup"; Approved = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder' })
    foreach ($f in $folders) {
        foreach ($it in (Get-ChildItem $f.Path -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'desktop.ini' })) {
            $out += [pscustomobject]@{ Name = $it.Name; Command = $it.FullName; Approved = $f.Approved; Hive = 'Папка' }
        }
    }
    foreach ($e in $out) {
        $cur = Get-RegValue $e.Approved $e.Name
        $b = @($cur)
        $dis = ($null -ne $cur -and $b.Count -gt 0 -and $b[0] -ne 2 -and $b[0] -ne 6)
        $txt = "$($e.Name) $($e.Command)"
        $tier = if ($txt -match $script:StartupNeverRx) { 'never' } elseif ($txt -match $script:StartupDefaultRx) { 'default' } elseif ($txt -match $script:StartupAskRx) { 'ask' } else { 'unknown' }
        $e | Add-Member -NotePropertyName Disabled -NotePropertyValue $dis
        $e | Add-Member -NotePropertyName Tier -NotePropertyValue $tier
    }
    $out
}

function ConvertTo-PsLiteral([string]$s) { "'" + $s.Replace("'", "''") + "'" }

# ---------------------------------------------------------------- пункты оптимизации
function New-OptItem($Group, $Title, $Detail, [bool]$Default, $Apply = $null, [string]$Job = $null, [bool]$Irreversible = $false, $Data = $null) {
    [pscustomobject]@{ Group = $Group; Title = $Title; Detail = $Detail; Default = $Default; Apply = $Apply; Job = $Job; Irreversible = $Irreversible; Data = $Data; Check = $null; Done = $false; Status = $null; Pending = $null }
}

function Get-OptItems($i) {
    $L = New-Object System.Collections.Generic.List[object]
    $laptop = Test-IsLaptop
    $printer = Test-HasPrinter

    # --- 1. Проверка Windows
    $g = 'Проверка Windows на повреждения (ничего не удаляет, идёт в фоне)'
    $L.Add((New-OptItem $g 'Проверка системных файлов — SFC /scannow' '5–15 минут. Находит и восстанавливает повреждённые файлы Windows.' $true -Job 'SFC'))
    $L.Add((New-OptItem $g 'Проверка хранилища компонентов — DISM, при повреждении восстановление' 'DISM /ScanHealth (5–10 мин); если найдены повреждения — /RestoreHealth (нужен интернет) и повторный SFC.' $true -Job 'DISM'))

    # --- 2. Телеметрия и реклама
    $g = 'Телеметрия, реклама, Copilot'
    $L.Add((New-OptItem $g 'Телеметрия Windows — минимум, без запросов отзывов' 'Политики DataCollection, «персонализированные возможности» выкл. Сеть и обновления не блокируются.' $true -Apply {
                Set-RegList @(
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection', 'AllowTelemetry', 0),
                    @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection', 'AllowTelemetry', 0),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection', 'DoNotShowFeedbackNotifications', 1),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection', 'LimitDiagnosticLogCollection', 1),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection', 'DisableOneSettingsDownloads', 1),
                    @('HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy', 'TailoredExperiencesWithDiagnosticDataEnabled', 0),
                    @('HKCU:\SOFTWARE\Microsoft\Siuf\Rules', 'NumberOfSIUFInPeriod', 0)) }))
    $L.Add((New-OptItem $g 'Реклама: рекламный ID, советы в Пуске и на экране блокировки, автоустановка промо-приложений' 'Чтобы Windows сама не ставила Candy Crush и подобное.' $true -Apply {
                $cdm = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'
                Set-RegList @(
                    @('HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\AdvertisingInfo', 'Enabled', 0),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo', 'DisabledByGroupPolicy', 1),
                    @('HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced', 'Start_IrisRecommendations', 0),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent', 'DisableWindowsConsumerFeatures', 1),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent', 'DisableSoftLanding', 1),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent', 'DisableThirdPartySuggestions', 1),
                    @('HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\UserProfileEngagement', 'ScoobeSystemSettingEnabled', 0))
                foreach ($v in 'SystemPaneSuggestionsEnabled', 'SubscribedContent-338388Enabled', 'SubscribedContent-338389Enabled', 'SubscribedContent-338393Enabled',
                    'SubscribedContent-353694Enabled', 'SubscribedContent-353696Enabled', 'SubscribedContent-310093Enabled', 'SubscribedContent-314559Enabled',
                    'RotatingLockScreenOverlayEnabled', 'SoftLandingEnabled', 'SilentInstalledAppsEnabled', 'PreInstalledAppsEnabled', 'OemPreInstalledAppsEnabled', 'ContentDeliveryAllowed') { Set-RegValue $cdm $v 0 'DWord' } }))
    $L.Add((New-OptItem $g 'Bing в поиске Пуска, Cortana, Copilot, Recall — выключить' 'Поиск в Пуске ищет только на компьютере. Боковая панель Copilot в Edge тоже выключается.' $true -Apply {
                Set-RegList @(
                    @('HKCU:\SOFTWARE\Policies\Microsoft\Windows\Explorer', 'DisableSearchBoxSuggestions', 1),
                    @('HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Search', 'BingSearchEnabled', 0),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Search', 'AllowCortana', 0),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot', 'TurnOffWindowsCopilot', 1),
                    @('HKCU:\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot', 'TurnOffWindowsCopilot', 1),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI', 'DisableAIDataAnalysis', 1),
                    @('HKCU:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI', 'DisableAIDataAnalysis', 1),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI', 'AllowRecallEnablement', 0),
                    @('HKLM:\SOFTWARE\Policies\Microsoft\Edge', 'HubsSidebarEnabled', 0)) }))
    $L.Add((New-OptItem $g 'Журнал действий (Timeline) — выключить' 'Windows перестаёт собирать и отправлять историю действий.' $true -Apply {
                foreach ($v in 'EnableActivityFeed', 'PublishUserActivities', 'UploadUserActivities') { Set-RegValue 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' $v 0 'DWord' } }))
    $L.Add((New-OptItem $g 'Оптимизация доставки — только локальная сеть' 'Windows не раздаёт обновления через интернет другим компьютерам (не тратит канал во время игры).' $true -Apply {
                Set-RegValue 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization' 'DODownloadMode' 1 'DWord' }))
    $L.Add((New-OptItem $g 'Скрыть кнопки «Виджеты» и Copilot на панели задач, рекламу OneDrive в Проводнике' 'Только внешний вид.' $true -Apply {
                Set-RegList @(
                    @('HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced', 'TaskbarDa', 0),
                    @('HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced', 'ShowCopilotButton', 0),
                    @('HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced', 'ShowSyncProviderNotifications', 0)) }))

    # --- 3. Службы и фоновые задачи
    $g = 'Службы и фоновые задачи'
    $dis = @($script:SvcDisable | Where-Object { Get-Service -Name $_ -ErrorAction SilentlyContinue | Where-Object { $_.StartType -ne 'Disabled' } })
    $L.Add((New-OptItem $g "Отключить службы телеметрии и ненужные ($($dis.Count) шт.)" "$(if ($dis) { $dis -join ', ' } else { 'уже отключены' }). Нужные для игр, сети, звука, Xbox, Bluetooth, Защитника и обновлений не трогаются." ($dis.Count -gt 0) -Apply {
                foreach ($s in $script:SvcDisable) { [void](Set-ServiceStart $s 4) } }))
    $man = @($script:SvcManual)
    if (-not $printer) { $man += 'Spooler', 'PrintNotify' }
    if (-not $laptop) { } else { $man = $man | Where-Object { $_ -ne 'lfsvc' } }
    $manNow = @($man | Where-Object { (Get-RegValue "HKLM:\SYSTEM\CurrentControlSet\Services\$_" 'Start') -eq 2 })
    $script:SvcManualEffective = $man
    $L.Add((New-OptItem $g "Редко нужные службы — «вручную» вместо автозапуска ($($manNow.Count) шт.)" "$(if ($manNow) { $manNow -join ', ' } else { 'менять нечего' }). Запустятся сами, когда понадобятся.$(if ($printer) { ' Принтер найден — диспетчер печати не трогаем.' })" ($manNow.Count -gt 0) -Apply {
                foreach ($s in $script:SvcManualEffective) { [void](Set-ServiceStart $s 3) } }))
    $tasksOn = @($script:TelemetryTasks | Where-Object { $t = Get-ScheduledTask -TaskPath ((Split-Path $_) + '\') -TaskName (Split-Path $_ -Leaf) -ErrorAction SilentlyContinue; $t -and $t.State -ne 'Disabled' })
    $vendorOn = @(Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -match $script:VendorTaskRx -and $_.State -ne 'Disabled' })
    $L.Add((New-OptItem $g "Фоновые задачи телеметрии Windows и NVIDIA/Adobe ($($tasksOn.Count + $vendorOn.Count) шт.)" 'Сбор данных о совместимости, программа улучшения качества, отчёты об ошибках, телеметрия драйвера NVIDIA. Задачи обновлений, Защитника и обслуживания не трогаются.' (($tasksOn.Count + $vendorOn.Count) -gt 0) -Apply {
                foreach ($t in $script:TelemetryTasks) { try { [void](Disable-TaskWithBackup ((Split-Path $t) + '\') (Split-Path $t -Leaf)) } catch {} }
                foreach ($o in @(Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -match $script:VendorTaskRx })) { try { [void](Disable-TaskWithBackup $o.TaskPath $o.TaskName) } catch {} } }))

    # --- 4. Автозагрузка
    $g = 'Автозагрузка — фоновые программы (как в Диспетчере задач, можно включить обратно там же)'
    $entries = @(Get-StartupEntries | Where-Object { -not $_.Disabled -and $_.Tier -ne 'never' })
    foreach ($e in $entries) {
        $why = switch ($e.Tier) { 'default' { 'Рекомендуется отключить: апдейтер/реклама/автозапуск браузера.' } 'ask' { 'Решите сами: программа запустится, когда вы её откроете.' } default { 'Неизвестная программа — отключайте, только если знаете, что это.' } }
        $L.Add((New-OptItem $g "Не запускать при старте: $($e.Name)" "$why  [$($e.Hive)] $($e.Command)" ($e.Tier -eq 'default') -Data $e -Apply {
                    param($t)
                    $flag = [byte[]](3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
                    Set-RegValue $t.Data.Approved $t.Data.Name $flag 'Binary' }))
    }
    $L.Add((New-OptItem $g 'Microsoft Edge: не держать в фоне и не предзагружать при входе' 'Политики StartupBoost и BackgroundMode.' $true -Apply {
                Set-RegList @(@('HKLM:\SOFTWARE\Policies\Microsoft\Edge', 'StartupBoostEnabled', 0), @('HKLM:\SOFTWARE\Policies\Microsoft\Edge', 'BackgroundModeEnabled', 0)) }))

    # --- 5. Игры и система
    $g = 'Игры, сеть и система'
    $hb = Get-RegValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HiberbootEnabled'
    $L.Add((New-OptItem $g "Быстрый запуск выкл$(if (-not $laptop) {' + гибернация выкл'})" "Сейчас быстрый запуск: $(if ($hb -eq 0) {'выкл'} else {'вкл'}). С ним «выключение» — это полу-гибернация: драйверы и настройки прерываний не перечитываются, накапливаются сбои.$(if (-not $laptop) {' Гибернация выкл освобождает hiberfil.sys (несколько ГБ на C:).'})" ($hb -ne 0) -Apply {
                Set-RegValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HiberbootEnabled' 0 'DWord'
                if (-not (Test-IsLaptop)) {
                    $was = Get-RegValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Power' 'HibernateEnabled'
                    if ($script:DryRun) { if ($was -eq 1) { Add-DryRunDiff 'гибернация включена' }; return }
                    $script:Backup.Add([pscustomobject]@{ Type = 'hibernate'; Was = ($was -eq 1) })
                    powercfg /hibernate off | Out-Null
                } }))
    $la = (fsutil behavior query disablelastaccess) -join ' '
    $laVal = if ($la -match '=\s*(\d+)') { [int]$Matches[1] } else { -1 }
    $L.Add((New-OptItem $g 'Отметки последнего доступа к файлам (NTFS) — выключить' "Меньше лишних записей на SSD. Сейчас: $laVal (1 или 3 — уже выкл)." ($laVal -in @(0, 2)) -Apply {
                $q = (fsutil behavior query disablelastaccess) -join ' '; $v = if ($q -match '=\s*(\d+)') { [int]$Matches[1] } else { 2 }
                if ($script:DryRun) { if ($v -in @(0, 2)) { Add-DryRunDiff "disablelastaccess = $v" }; return }
                $script:Backup.Add([pscustomobject]@{ Type = 'lastaccess'; Value = $v })
                fsutil behavior set disablelastaccess 1 | Out-Null }))
    $L.Add((New-OptItem $g 'Сеть: алгоритм Нейгла выкл на активных адаптерах' 'Пакеты уходят сразу, без склейки — ниже задержка в онлайн-играх.' $true -Apply {
                $ifs = 'HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces'
                foreach ($a in @(Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object Status -eq 'Up')) {
                    $k = Join-Path $ifs $a.InterfaceGuid
                    if (Test-Path $k) { Set-RegValue $k 'TcpAckFrequency' 1 'DWord'; Set-RegValue $k 'TCPNoDelay' 1 'DWord'; Set-RegValue $k 'TcpDelAckTicks' 0 'DWord' }
                } }))
    $L.Add((New-OptItem $g 'Сеть и планировщик мультимедиа: без ограничения сети, больше ЦП игре' 'NetworkThrottlingIndex = выкл, SystemResponsiveness = 10.' $true -Apply {
                Set-RegValue 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile' 'NetworkThrottlingIndex' 0xffffffff 'DWord'
                Set-RegValue 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile' 'SystemResponsiveness' 10 'DWord' }))
    $ms = Get-RegValue 'HKCU:\Control Panel\Mouse' 'MouseSpeed'
    $L.Add((New-OptItem $g 'Мышь: «Повышенная точность указателя» (ускорение) — выключить' "Сейчас: $(if ($ms -eq '0') {'выкл'} else {'вкл'}). Меняет ощущение мыши — включайте, только если хотите. Применится после повторного входа." $false -Apply {
                Set-RegList @(@('HKCU:\Control Panel\Mouse', 'MouseSpeed', '0', 'String'), @('HKCU:\Control Panel\Mouse', 'MouseThreshold1', '0', 'String'), @('HKCU:\Control Panel\Mouse', 'MouseThreshold2', '0', 'String')) }))

    # --- 6. Очистка диска
    $g = 'Очистка диска (удаляет только мусор; выполняется в фоне)'
    $L.Add((New-OptItem $g 'Временные файлы (старше 24 часов)' 'TEMP пользователей и Windows. Свежие файлы (идущие установки) не трогаются.' $true -Job 'TEMP' -Irreversible $true))
    $L.Add((New-OptItem $g 'Кэш загрузок Windows Update и оптимизации доставки' 'Уже установленные обновления не затрагиваются.' $true -Job 'WU' -Irreversible $true))
    $L.Add((New-OptItem $g 'Отчёты об ошибках, дампы памяти, старые логи CBS/DISM' '' $true -Job 'WER' -Irreversible $true))
    $L.Add((New-OptItem $g 'Остатки установщиков драйверов (C:\NVIDIA, C:\AMD)' '' $true -Job 'GPUINST' -Irreversible $true))
    $L.Add((New-OptItem $g 'Сжатие хранилища компонентов WinSxS (DISM /StartComponentCleanup)' '5–20 минут. Удаляет заменённые версии компонентов.' $true -Job 'COMPONENTS' -Irreversible $true))
    $L.Add((New-OptItem $g 'Контроль памяти: автоочистка временных файлов раз в месяц' 'Корзину и «Загрузки» не трогает.' $true -Apply {
                $sp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy'
                Set-RegList @(@($sp, '01', 1), @($sp, '2048', 30), @($sp, '04', 1), @($sp, '08', 0), @($sp, '32', 0)) }))
    $L.Add((New-OptItem $g 'Очистить корзину' 'Восстановить файлы из корзины после этого будет нельзя.' $false -Job 'RECYCLE' -Irreversible $true))
    $L.Add((New-OptItem $g 'Кэш браузеров (Chrome, Edge, Brave, Firefox, Яндекс, Opera)' 'Закройте браузеры. Пароли и история не удаляются; первые заходы на сайты будут чуть медленнее.' $false -Job 'BROWSER' -Irreversible $true))

    # --- 7. Встроенные приложения
    $g = 'Встроенные приложения Windows (удаление — вернуть только переустановкой из Microsoft Store)'
    $installed = @()
    try { $installed = @(Get-AppxPackage -AllUsers -ErrorAction Stop) } catch { $installed = @(Get-AppxPackage -ErrorAction SilentlyContinue) }
    $names = @($installed | ForEach-Object { $_.Name } | Select-Object -Unique)
    foreach ($n in ($script:AppxSafe | Where-Object { $names -contains $_ })) {
        $L.Add((New-OptItem $g "Удалить: $n" 'Реклама, пробные версии, промо-игры — Windows без них работает.' $true -Job "APPX:$n" -Irreversible $true))
    }
    foreach ($n in ($script:AppxOptional | Where-Object { $names -contains $_ })) {
        $L.Add((New-OptItem $g "Удалить: $n" 'Может пригодиться (почта, телефон, заметки, Teams) — удаляйте, только если не пользуетесь.' $false -Job "APPX:$n" -Irreversible $true))
    }
    if (-not ($L | Where-Object { $_.Job -like 'APPX:*' })) {
        $x = New-OptItem $g 'Рекламных и пробных встроенных приложений не найдено' '' $false; $x.Done = $true; $L.Add($x)
    }
    if (-not ($L | Where-Object { $_.Group -like 'Автозагрузка*' -and $_.Data })) {
        $x = New-OptItem 'Автозагрузка — фоновые программы (как в Диспетчере задач, можно включить обратно там же)' 'Лишних программ в автозагрузке не найдено' '' $false; $x.Done = $true; $L.Insert(0, $x)
    }

    # «Уже сделано»: прогоняем каждый пункт вхолостую — Set-RegValue и помощники только сравнивают значения
    foreach ($t in $L) {
        if (-not $t.Apply -or $t.Data) { continue }
        $script:DryRun = $true; $script:DryRunDiff = 0; $script:DryRunList.Clear()
        try { & $t.Apply $t } catch { Add-DryRunDiff "ошибка проверки: $($_.Exception.Message)" } finally { $script:DryRun = $false }
        if ($script:DryRunDiff -eq 0) { $t.Done = $true; $t.Default = $false }
        else { $t.Pending = @($script:DryRunList); $t.Status = "не сделано: осталось изменить $($script:DryRunDiff) (наведите — что именно)" }
    }
    # Подписи для пунктов, которые нельзя проверить заранее
    foreach ($t in $L) {
        if ($t.Done -or $t.Status) { continue }
        if ($t.Job) { $t.Status = 'разовое: только по кнопке «Выполнить отмеченное», можно повторять раз в 1–2 месяца' }
        elseif ($t.Data) { $t.Status = 'сейчас запускается с Windows' }
    }
    $L
}

# ---------------------------------------------------------------- фоновое задание (SFC, DISM, очистка, удаление приложений)
function New-OptJobScript($Items, [string]$LogPath) {
    $keys = @($Items | ForEach-Object { $_.Job } | Where-Object { $_ })
    $appx = @($keys | Where-Object { $_ -like 'APPX:*' } | ForEach-Object { $_.Substring(5) })
    $sb = New-Object Text.StringBuilder
    $add = { param($s) [void]$sb.AppendLine($s) }
    & $add @"
`$ErrorActionPreference = 'Continue'
`$log = $(ConvertTo-PsLiteral $LogPath)
function W([string]`$s) { Add-Content -LiteralPath `$log -Value ('{0:HH:mm:ss}  {1}' -f (Get-Date), `$s) -Encoding UTF8 }
`$oem = [Text.Encoding]::GetEncoding([Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage)
function Run-Sfc {
    [Console]::OutputEncoding = [Text.Encoding]::Unicode
    `$o = (sfc /scannow) -join "``n"
    `$code = `$LASTEXITCODE
    [Console]::OutputEncoding = `$oem
    foreach (`$l in ((`$o -replace "``0", '') -split "[``r``n]+")) { `$t = `$l.Trim(); if (`$t -and `$t -notmatch '\d+\s*%') { W `$t } }
    W "SFC завершена (код `$code)."
}
`$cutoff = (Get-Date).AddHours(-24)
function Clear-Old([string]`$path) {
    if (-not (Test-Path `$path)) { return 0 }
    `$items = @(Get-ChildItem `$path -Force -Recurse -ErrorAction SilentlyContinue | Where-Object { `$_.FullName -notmatch '\\Temp\\claude' -and `$_.LastWriteTime -lt `$cutoff })
    `$mb = [math]::Round(((`$items | Where-Object { -not `$_.PSIsContainer } | Measure-Object Length -Sum).Sum) / 1MB)
    `$items | Where-Object { -not `$_.PSIsContainer } | Remove-Item -Force -ErrorAction SilentlyContinue
    `$items | Where-Object { `$_.PSIsContainer } | Sort-Object { `$_.FullName.Length } -Descending | Remove-Item -Force -Recurse -ErrorAction SilentlyContinue
    `$mb
}
`$free0 = (Get-PSDrive C).Free
W 'Старт фонового задания TuneKit'
"@
    if ($keys -contains 'SFC') { & $add "W '--- Проверка системных файлов: SFC /scannow (5–15 мин) ---'; Run-Sfc" }
    if ($keys -contains 'DISM') {
        & $add @"
W '--- Проверка хранилища компонентов: DISM /ScanHealth (5–10 мин) ---'
`$o = @(DISM /Online /Cleanup-Image /ScanHealth)
`$o | Where-Object { `$_ -and `$_.Trim() -and `$_ -notmatch '\[[= ]*\d' } | Select-Object -Last 3 | ForEach-Object { W `$_.Trim() }
`$txt = `$o -join ' '
# «Повреждение … не обнаружено» / «No component store corruption detected» — это «в порядке», не путать с найденным повреждением
if (`$txt -notmatch 'No component store corruption|не обнаружено' -and `$txt -match 'is repairable|cannot be repaired|подлежит восстановлению|не может быть восстановлено') {
    W 'Найдены повреждения — DISM /RestoreHealth (10–30 мин, нужен интернет)...'
    @(DISM /Online /Cleanup-Image /RestoreHealth) | Where-Object { `$_ -and `$_.Trim() -and `$_ -notmatch '\[[= ]*\d' } | Select-Object -Last 3 | ForEach-Object { W `$_.Trim() }
    W 'Повторная проверка SFC после восстановления...'; Run-Sfc
} else { W 'Хранилище компонентов в порядке.' }
"@
    }
    if ($keys -contains 'TEMP') {
        & $add @"
W '--- Временные файлы ---'
`$t = 0; `$t += Clear-Old `$env:TEMP; `$t += Clear-Old "`$env:SystemRoot\Temp"
foreach (`$u in (Get-ChildItem 'C:\Users' -Directory -ErrorAction SilentlyContinue | Where-Object { `$_.Name -notin 'Public','Default','All Users','Default User' })) { `$t += Clear-Old (Join-Path `$u.FullName 'AppData\Local\Temp') }
W "Временные файлы: ~`$t МБ"
"@
    }
    if ($keys -contains 'WU') {
        & $add @"
W '--- Кэш Windows Update ---'
Stop-Service wuauserv -Force -ErrorAction SilentlyContinue; Start-Sleep 2
`$wu = "`$env:SystemRoot\SoftwareDistribution\Download"
`$mb = [math]::Round(((Get-ChildItem `$wu -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum) / 1MB)
Remove-Item "`$wu\*" -Recurse -Force -ErrorAction SilentlyContinue
Start-Service wuauserv -ErrorAction SilentlyContinue
W "Кэш Windows Update: ~`$mb МБ"
try { Delete-DeliveryOptimizationCache -Force -ErrorAction Stop; W 'Кэш оптимизации доставки очищен' } catch { W "Кэш оптимизации доставки: `$(`$_.Exception.Message.Split([char]10)[0])" }
"@
    }
    if ($keys -contains 'WER') {
        & $add @"
W '--- Отчёты об ошибках, дампы, логи ---'
foreach (`$d in @("`$env:ProgramData\Microsoft\Windows\WER\ReportQueue","`$env:ProgramData\Microsoft\Windows\WER\ReportArchive","`$env:LOCALAPPDATA\Microsoft\Windows\WER\ReportQueue","`$env:SystemRoot\Minidump","`$env:SystemRoot\LiveKernelReports")) { if (Test-Path `$d) { Get-ChildItem `$d -Recurse -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue } }
Get-ChildItem "`$env:SystemRoot\Logs\CBS","`$env:SystemRoot\Logs\DISM" -Filter '*.log' -ErrorAction SilentlyContinue | Where-Object { `$_.LastWriteTime -lt `$cutoff } | Remove-Item -Force -ErrorAction SilentlyContinue
if (Test-Path "`$env:SystemRoot\MEMORY.DMP") { Remove-Item "`$env:SystemRoot\MEMORY.DMP" -Force -ErrorAction SilentlyContinue }
W 'Готово'
"@
    }
    if ($keys -contains 'GPUINST') {
        & $add @"
W '--- Остатки установщиков драйверов ---'
foreach (`$d in @('C:\NVIDIA','C:\AMD',"`$env:ProgramData\NVIDIA Corporation\Downloader")) { if (Test-Path `$d) { Remove-Item `$d -Recurse -Force -ErrorAction SilentlyContinue; W "удалено: `$d" } }
"@
    }
    if ($keys -contains 'RECYCLE') { & $add "W '--- Корзина ---'; Clear-RecycleBin -Force -ErrorAction SilentlyContinue; W 'Корзина очищена'" }
    if ($keys -contains 'BROWSER') {
        & $add @"
W '--- Кэш браузеров ---'
foreach (`$c in @("`$env:LOCALAPPDATA\Google\Chrome\User Data\*\Cache","`$env:LOCALAPPDATA\Google\Chrome\User Data\*\Code Cache","`$env:LOCALAPPDATA\Microsoft\Edge\User Data\*\Cache","`$env:LOCALAPPDATA\Microsoft\Edge\User Data\*\Code Cache","`$env:LOCALAPPDATA\BraveSoftware\Brave-Browser\User Data\*\Cache","`$env:LOCALAPPDATA\Yandex\YandexBrowser\User Data\*\Cache","`$env:APPDATA\Opera Software\*\Cache","`$env:LOCALAPPDATA\Opera Software\*\Cache","`$env:LOCALAPPDATA\Mozilla\Firefox\Profiles\*\cache2")) { Get-ChildItem `$c -Recurse -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue }
W 'Кэш браузеров очищен (файлы открытых браузеров пропущены)'
"@
    }
    if ($appx.Count) {
        $list = ($appx | ForEach-Object { ConvertTo-PsLiteral $_ }) -join ','
        & $add @"
W '--- Удаление встроенных приложений ---'
`$prov = @(); try { `$prov = @(Get-AppxProvisionedPackage -Online -ErrorAction Stop) } catch { }
foreach (`$n in @($list)) {
    foreach (`$x in @(Get-AppxPackage -AllUsers -Name `$n -ErrorAction SilentlyContinue)) {
        try { `$x | Remove-AppxPackage -AllUsers -ErrorAction Stop; W "удалено: `$n" } catch { W "не удалось удалить `$n : `$(`$_.Exception.Message.Split([char]10)[0])" }
    }
    foreach (`$p in @(`$prov | Where-Object { `$_.DisplayName -eq `$n })) { try { `$p | Remove-AppxProvisionedPackage -Online -ErrorAction Stop | Out-Null } catch { } }
}
"@
    }
    if ($keys -contains 'COMPONENTS') {
        & $add @"
W '--- Сжатие хранилища компонентов: DISM /StartComponentCleanup (5–20 мин) ---'
@(DISM /Online /Cleanup-Image /StartComponentCleanup) | Where-Object { `$_ -and `$_.Trim() -and `$_ -notmatch '\[[= ]*\d' } | Select-Object -Last 2 | ForEach-Object { W `$_.Trim() }
"@
    }
    & $add @"
`$free1 = (Get-PSDrive C).Free
W ('Свободно на C: было {0:N1} ГБ, стало {1:N1} ГБ (освобождено {2:N1} ГБ)' -f (`$free0 / 1GB), (`$free1 / 1GB), ((`$free1 - `$free0) / 1GB))
W 'ЗАДАНИЕ ЗАВЕРШЕНО'
"@
    $f = Join-Path $DataDir ("job-{0}.ps1" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
    [IO.File]::WriteAllText($f, $sb.ToString(), (New-Object Text.UTF8Encoding $true))
    $f
}

function New-SafetyRestorePoint([string]$What) {
    try {
        Enable-ComputerRestore -Drive "$env:SystemDrive\" -ErrorAction SilentlyContinue
        # Windows молча пропускает точку, если прошлой меньше 24 ч — снимаем это ограничение (значение попадает в резервную копию)
        Set-RegValue 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore' 'SystemRestorePointCreationFrequency' 0 'DWord'
        Checkpoint-Computer -Description "TuneKit — перед: $What" -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningAction SilentlyContinue
        'Создана точка восстановления Windows.'
    }
    catch { "Точку восстановления создать не удалось ($($_.Exception.Message.Split([char]10)[0])). Резервная копия значений всё равно сохраняется." }
}

function Invoke-OptQuick($Items) {
    $msg = New-Object System.Collections.Generic.List[string]
    foreach ($t in $Items) {
        try { & $t.Apply $t; $msg.Add("✔ $($t.Title)") }
        catch { $msg.Add("✖ $($t.Title): $($_.Exception.Message)") }
    }
    $msg
}
