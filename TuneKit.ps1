<#
  TuneKit — анализ ПК, тесты стабильности, настройка Windows и инструкции по BIOS для игр.
  Запуск: «Запустить TuneKit.bat» (сам попросит права администратора).
  Ключи: -SelfTest (проверка без окна), -NoElevate (не запрашивать права администратора),
         -ApplyRecommended (без окна выполнить рекомендуемые пункты вкладки «Оптимизация»; лог — в «Документы\TuneKit»).
#>
param([switch]$SelfTest, [switch]$NoElevate, [int]$Tab = 0, [switch]$ApplyRecommended, [switch]$ToolsTest, [switch]$SensorTest)

$ErrorActionPreference = 'Continue'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Version = '1.2.2'
# TuneKit.exe распаковывает скрипты в %LOCALAPPDATA%\TuneKit\app и передаёт папку для программ (ZenTimings, TestMem5)
$ToolsDir = $(if ($env:TUNEKIT_TOOLS) { $env:TUNEKIT_TOOLS } else { Join-Path $Here 'tools' })

# ---------- права администратора ----------
$IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $IsAdmin -and -not $NoElevate -and -not $SelfTest) {
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-STA', '-File', "`"$PSCommandPath`"")
    if ($ApplyRecommended) { $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-STA', '-File', "`"$PSCommandPath`"", '-ApplyRecommended') }
    if ($ToolsTest) { $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-STA', '-File', "`"$PSCommandPath`"", '-ToolsTest') }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $a
    exit
}

$DataDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'TuneKit'
if (-not (Test-Path $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }

Add-Type -Path (Join-Path $Here 'TuneKit.Engine.cs')
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
Add-Type -Path (Join-Path $Here 'TuneKit.Tools.cs') -ReferencedAssemblies UIAutomationClient, UIAutomationTypes, WindowsBase
# Встроенные датчики (LibreHardwareMonitorLib, MPL-2.0): папку lib распаковывает TuneKit.exe (TUNEKIT_LIB),
# при запуске из исходников — lib рядом со скриптами. Нет библиотеки — датчики ЦП показываются как «—».
$LibDir = $(if ($env:TUNEKIT_LIB) { $env:TUNEKIT_LIB } else { Join-Path $Here 'lib' })
$script:LhmState = 'нет библиотеки датчиков'
if (Test-Path -LiteralPath (Join-Path $LibDir 'LibreHardwareMonitorLib.dll')) {
    try {
        [TuneKit.LibResolver]::Install($LibDir)
        Add-Type -Path (Join-Path $LibDir 'LibreHardwareMonitorLib.dll')
        Add-Type -Path (Join-Path $Here 'TuneKit.Sensors.cs') -ReferencedAssemblies (Join-Path $LibDir 'LibreHardwareMonitorLib.dll')
        $script:LhmState = 'ok'
    }
    catch { $script:LhmState = "библиотека датчиков не загрузилась: $($_.Exception.Message)" }
}

# =====================================================================
#  Вспомогательное
# =====================================================================
function Get-RegValue([string]$Path, [string]$Name) {
    try { (Get-ItemProperty -Path $Path -Name $Name -ErrorAction Stop).$Name } catch { $null }
}

function Convert-MaskToCpus($v) {
    $r = @()
    if ($null -eq $v) { return $r }
    if ($v -is [array]) { $b = [byte[]]$v } else { $b = [BitConverter]::GetBytes([uint64]$v) }
    for ($i = 0; $i -lt $b.Length; $i++) { for ($j = 0; $j -lt 8; $j++) { if ($b[$i] -band (1 -shl $j)) { $r += ($i * 8 + $j) } } }
    $r
}

function Convert-CpuToMask([int]$Cpu) {
    $b = New-Object byte[] 8
    $b[[math]::Floor($Cpu / 8)] = [byte](1 -shl ($Cpu % 8))
    , $b
}

function Count-Events($Filter) {
    try { @(Get-WinEvent -FilterHashtable $Filter -ErrorAction Stop).Count } catch { 0 }
}

function Get-CpuFamily([string]$Name) {
    $f = [ordered]@{ Gen = 'unknown'; X3D = $false; Tdp65 = $false; Model = ''; Mobile = $false }
    if ($Name -match 'Ryzen\s+\d+\s+(PRO\s+)?(\d{4})(\w*)') {
        $num = [int]$Matches[2]; $suf = $Matches[3]; $f.Model = "$num$suf"
        $f.X3D = $suf -match 'X3D'
        # настольные серии: 1000 Zen, 2000 Zen+, 3000/4000G Zen2, 5000 Zen3, 7000/8000G Zen4, 9000 Zen5
        switch ([int][math]::Floor($num / 1000)) { 1 { $f.Gen = 'Zen' } 2 { $f.Gen = 'Zen+' } 3 { $f.Gen = 'Zen2' } 4 { $f.Gen = 'Zen2' } 5 { $f.Gen = 'Zen3' } 7 { $f.Gen = 'Zen4' } 8 { $f.Gen = 'Zen4' } 9 { $f.Gen = 'Zen5' } default { $f.Gen = 'Ryzen' } }
        if ($suf -match '^(H|HS|HX|U|HX3D)$') { $f.Mobile = $true }
        $f.Tdp65 = (-not $f.X3D) -and ($suf -eq '' -or $suf -eq 'G' -or $f.Model -in @('3600X', '5600X', '5700X', '9600X', '9700X'))
    }
    elseif ($Name -match 'Core\(TM\)\s+i\d-(\d{4,5})(\w*)') { $f.Gen = 'Intel'; $f.Model = $Matches[1] + $Matches[2]; if ($Matches[2] -match '^(H|HK|HX|U|P|G\d)') { $f.Mobile = $true } }
    elseif ($Name -match 'Intel') { $f.Gen = 'Intel' }
    $f
}

function Get-RatedSpeed([string]$Part) {
    $p = $Part.Trim().ToUpper()
    if ($p -match '^F[45]-(\d{4})') { return [int]$Matches[1] }                 # G.Skill F4-3600C18
    if ($p -match '^KF[45](\d{2})C') { return [int]$Matches[1] * 100 }          # Kingston Fury KF436C17
    if ($p -match '^(BL|CP|CT)\w*?G(\d{2})C') { return [int]$Matches[2] * 100 } # Crucial BL16G36C16
    if ($p -match '^CM\w+?(\d{4})C\d') { return [int]$Matches[1] }              # Corsair ...3200C16
    if ($p -match '(\d{4})C\d{2}') { return [int]$Matches[1] }
    if ($p -match 'DDR[45]-?(\d{4})') { return [int]$Matches[1] }
    $null
}

# =====================================================================
#  1. Анализ системы
# =====================================================================
function Get-IrqDevices {
    $list = @()
    $devs = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -like 'PCI\*' -and $_.Status -eq 'OK' }
    foreach ($d in $devs) {
        $role = $null
        if ($d.Class -eq 'Display') { $role = 'GPU' }
        elseif ($d.Class -eq 'USB' -and $d.FriendlyName -match 'xHCI|eXtensible|USB 3|USB3|расширяем') { $role = 'USB' }
        elseif ($d.Class -eq 'Net') { $role = 'NET' }
        if (-not $role) { continue }
        $base = "HKLM:\SYSTEM\CurrentControlSet\Enum\$($d.InstanceId)\Device Parameters\Interrupt Management"
        $pol = Get-RegValue "$base\Affinity Policy" 'DevicePolicy'
        $mask = Get-RegValue "$base\Affinity Policy" 'AssignmentSetOverride'
        $msi = Get-RegValue "$base\MessageSignaledInterruptProperties" 'MSISupported'
        $cpus = @(); if ($pol -eq 4 -and $null -ne $mask) { $cpus = @(Convert-MaskToCpus $mask) }
        $list += [pscustomobject]@{ Role = $role; Name = $d.FriendlyName; Id = $d.InstanceId; Base = $base; Policy = $pol; Cpus = $cpus; MSI = $msi }
    }
    $list
}

function Get-SystemInfo {
    $i = [ordered]@{}
    $cpus = @(Get-CimInstance Win32_Processor)
    $cpu = $cpus | Select-Object -First 1
    $i.CpuName = "$($cpu.Name)".Trim()
    $i.Cores = [int](($cpus | Measure-Object NumberOfCores -Sum).Sum)
    $i.Threads = [int](($cpus | Measure-Object NumberOfLogicalProcessors -Sum).Sum)
    $i.Tpc = [math]::Max(1, [int]($i.Threads / [math]::Max(1, $i.Cores)))
    # точная карта «логический процессор → физическое ядро» из Windows (SMT выкл., гибридные P/E-ядра, >64 потоков)
    $i.CoreOf = @(); $i.Hybrid = $false
    try { $topo = New-Object TuneKit.SensorMonitor 0; $i.CoreOf = [int[]]$topo.CoreOf; $i.Hybrid = $topo.Hybrid; if ($topo.Threads -gt $i.Threads) { $i.Threads = $topo.Threads } } catch { }
    $ch = @(Get-CimInstance Win32_SystemEnclosure -ErrorAction SilentlyContinue | ForEach-Object { $_.ChassisTypes }) 
    $i.Laptop = [bool](($ch | Where-Object { $_ -in 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 }) -or (Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue))
    $i.CpuVendor = if ($cpu.Manufacturer -match 'AMD') { 'AMD' } elseif ($cpu.Manufacturer -match 'Intel') { 'Intel' } else { "$($cpu.Manufacturer)" }
    $i.BaseMHz = [int]$cpu.MaxClockSpeed
    $i.Family = Get-CpuFamily $i.CpuName

    $bb = Get-CimInstance Win32_BaseBoard; $bios = Get-CimInstance Win32_BIOS
    $i.BoardVendor = "$($bb.Manufacturer)".Trim(); $i.BoardModel = "$($bb.Product)".Trim()
    $i.BiosVersion = "$($bios.SMBIOSBIOSVersion)".Trim(); $i.BiosDate = $bios.ReleaseDate
    $i.BoardBrand = switch -Regex ($i.BoardVendor) { 'Micro-Star|MSI' { 'MSI'; break } 'ASUS' { 'ASUS'; break } 'Gigabyte' { 'Gigabyte'; break } 'ASRock' { 'ASRock'; break } default { 'Other' } }

    $mods = @(Get-CimInstance Win32_PhysicalMemory)
    $i.RamModules = @($mods | ForEach-Object {
            $part = "$($_.PartNumber)".Trim(); $ven = "$($_.Manufacturer)".Trim()
            if (-not $ven -or $ven -match 'Unknown|^0+$|Undefined') { $ven = switch -Regex ($part) { '^F[345]-' { 'G.Skill'; break } '^CM' { 'Corsair'; break } '^(KF|KHX|KVR)' { 'Kingston'; break } '^(BL|CT|CP)' { 'Crucial'; break } '^(TF|TL)' { 'TeamGroup'; break } '^M[34]' { 'Samsung'; break } '^HMA|^HMCG' { 'SK Hynix'; break } default { '?' } } }
            [pscustomobject]@{ Slot = ("$($_.BankLabel) $($_.DeviceLocator)").Trim(); Vendor = $ven; Part = $part; GB = [math]::Round($_.Capacity / 1GB); Speed = [int]$_.Speed; Configured = [int]$_.ConfiguredClockSpeed; Type = [int]$_.SMBIOSMemoryType }
        })
    $i.RamGB = [int](($mods | Measure-Object Capacity -Sum).Sum / 1GB)
    $t = ($i.RamModules | Select-Object -First 1).Type
    $i.RamType = switch ([int]$t) { 34 { 'DDR5' } 35 { 'LPDDR5' } 26 { 'DDR4' } 30 { 'LPDDR4' } 24 { 'DDR3' } 29 { 'LPDDR3' } default { 'DDR?' } }
    $i.RamRated = $null
    foreach ($m in $i.RamModules) { $r = Get-RatedSpeed $m.Part; if ($r) { $i.RamRated = $r; break } }
    $cfg = ($i.RamModules | Measure-Object Configured -Minimum).Minimum
    if ($i.RamRated -and [math]::Abs($cfg * 2 - $i.RamRated) -lt 150) { $cfg = $cfg * 2 }
    $i.RamNow = [int]$cfg
    $i.XmpOn = if ($i.RamRated) { $i.RamNow -ge ($i.RamRated - 100) } else { $null }

    # объём видеопамяти любой видеокарты — из реестра драйвера (WMI AdapterRAM ограничен 4 ГБ)
    $vramOf = @{}
    Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}' -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            $pr = Get-ItemProperty $_.PSPath -ErrorAction Stop
            $q = $pr.'HardwareInformation.qwMemorySize'; if (-not $q) { $q = $pr.'HardwareInformation.MemorySize'; if ($q -is [byte[]]) { $q = [BitConverter]::ToUInt32($q, 0) } }
            if ($pr.DriverDesc -and $q) { $vramOf["$($pr.DriverDesc)"] = [int]([double]$q / 1MB) }
        } catch { }
    }
    $i.Gpus = @(Get-CimInstance Win32_VideoController | Where-Object { $_.PNPDeviceID -like 'PCI\*' } | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Driver = $_.DriverVersion; VramMB = $vramOf["$($_.Name)"] } })
    # основная видеокарта — с наибольшей видеопамятью (у ноутбуков первой бывает встроенная)
    $main = $i.Gpus | Sort-Object { [int]$_.VramMB } -Descending | Select-Object -First 1
    $i.GpuVramMB = $main.VramMB; $i.GpuDriver = $main.Driver; $i.ReBar = $null; $i.GpuName = $main.Name
    $smi = @("$env:SystemRoot\System32\nvidia-smi.exe", "$env:ProgramFiles\NVIDIA Corporation\NVSMI\nvidia-smi.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($smi) {
        try {
            $q = (& $smi '--query-gpu=name,memory.total,driver_version' '--format=csv,noheader,nounits' 2>$null | Select-Object -First 1)
            if ($q) { $p = $q.Split(','); $i.GpuName = $p[0].Trim(); $i.GpuVramMB = [int]$p[1].Trim(); $i.GpuDriver = $p[2].Trim() }
            $mq = @(& $smi -q -d MEMORY 2>$null)
            for ($k = 0; $k -lt $mq.Count - 1; $k++) { if ($mq[$k] -match 'BAR1 Memory Usage' -and $mq[$k + 1] -match ':\s*(\d+)\s*MiB') { $bar = [int]$Matches[1]; $i.ReBar = $bar -gt 512; break } }
        } catch {}
    }

    $i.Disks = @(Get-PhysicalDisk -ErrorAction SilentlyContinue | ForEach-Object {
            $r = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue
            [pscustomobject]@{ Name = $_.FriendlyName; Bus = "$($_.BusType)"; Media = "$($_.MediaType)"; GB = [math]::Round($_.Size / 1GB); Health = "$($_.HealthStatus)"; Wear = $r.Wear; Temp = $r.Temperature; Hours = $r.PowerOnHours; ReadErr = $r.ReadErrorsUncorrected }
        })
    $i.Volumes = @(Get-Volume -ErrorAction SilentlyContinue | Where-Object { $_.DriveLetter -and $_.Size -gt 0 } | Sort-Object DriveLetter | ForEach-Object {
            [pscustomobject]@{ Letter = "$($_.DriveLetter)"; SizeGB = [math]::Round($_.Size / 1GB); FreeGB = [math]::Round($_.SizeRemaining / 1GB); FreePct = [math]::Round(100 * $_.SizeRemaining / $_.Size) }
        })

    $os = Get-CimInstance Win32_OperatingSystem
    $i.Os = "$($os.Caption) (сборка $($os.BuildNumber))"
    $i.FreeRamGB = [math]::Round($os.FreePhysicalMemory / 1MB, 1)
    $i.LastBoot = $os.LastBootUpTime

    $pp = (powercfg /getactivescheme) -join ' '
    $i.PowerGuid = if ($pp -match '([0-9a-fA-F-]{36})') { $Matches[1] } else { '' }
    $i.PowerName = if ($pp -match '\((.+)\)\s*$') { $Matches[1] } else { $pp }
    $i.PowerPlans = @(powercfg /list | ForEach-Object { if ($_ -match '([0-9a-fA-F-]{36})\s+\((.+)\)\s*\*?\s*$') { [pscustomobject]@{ Guid = $Matches[1].ToLower(); Name = $Matches[2] } } })
    $i.HAGS = Get-RegValue 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers' 'HwSchMode'
    $i.GameMode = Get-RegValue 'HKCU:\Software\Microsoft\GameBar' 'AutoGameModeEnabled'
    $i.GameDVR = Get-RegValue 'HKCU:\System\GameConfigStore' 'GameDVR_Enabled'
    $i.AppCapture = Get-RegValue 'HKCU:\Software\Microsoft\Windows\CurrentVersion\GameDVR' 'AppCaptureEnabled'
    $dg = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard -ErrorAction SilentlyContinue
    $i.VBS = ($dg.VirtualizationBasedSecurityStatus -eq 2)
    $i.HVCI = (@($dg.SecurityServicesRunning) -contains 2)

    $since = (Get-Date).AddDays(-7)
    $i.Whea = Count-Events @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WHEA-Logger'; StartTime = $since }
    $i.KP41 = Count-Events @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-Kernel-Power'; Id = 41; StartTime = $since }
    $i.Unexpected = Count-Events @{ LogName = 'System'; Id = 6008; StartTime = $since }
    $i.AppCrash = Count-Events @{ LogName = 'Application'; ProviderName = 'Application Error'; Id = 1000; StartTime = $since }

    $i.Irq = @(Get-IrqDevices)
    $i.ScannedAt = Get-Date
    $i
}

function Format-OnOff($v) { if ($v) { 'вкл' } else { 'выкл' } }

function Get-CoreOfCpu($i, [int]$c) {
    if ($i.CoreOf -and $c -lt $i.CoreOf.Count -and $i.CoreOf[$c] -ge 0) { return [int]$i.CoreOf[$c] }
    [int][math]::Floor($c / $i.Tpc)
}

# первый логический процессор каждого физического ядра (для тестов по ядрам и закрепления прерываний);
# только первые 64 — тест и закрепление работают в группе процессоров 0
function Get-CoreFirstCpus($i) {
    $seen = @{}; $r = @()
    $n = [math]::Min(64, $i.Threads)
    for ($c = 0; $c -lt $n; $c++) { $k = Get-CoreOfCpu $i $c; if (-not $seen.ContainsKey($k)) { $seen[$k] = 1; $r += $c } }
    $r   # вызывающий код оборачивает в @()
}

function Format-Cpu([int]$c, $i) { "CPU $c (ядро $(Get-CoreOfCpu $i $c))" }

function Format-Info($i) {
    $L = New-Object System.Collections.Generic.List[string]
    $L.Add("ПРОЦЕССОР   $($i.CpuName)")
    $L.Add("            $($i.Cores) ядер / $($i.Threads) потоков$(if ($i.Hybrid) {' (гибридный: P- и E-ядра)'}), база $($i.BaseMHz) МГц, семейство $($i.Family.Gen)$(if ($i.Family.X3D) {' X3D'})$(if ($i.Laptop) {', ноутбук'})")
    $age = if ($i.BiosDate) { " от $($i.BiosDate.ToString('dd.MM.yyyy'))" } else { '' }
    $L.Add("ПЛАТА       $($i.BoardVendor) $($i.BoardModel), BIOS $($i.BiosVersion)$age")
    $xmp = if ($null -eq $i.XmpOn) { 'номинал по маркировке не распознан' } elseif ($i.XmpOn) { "по маркировке $($i.RamRated) → XMP/EXPO включён" } else { "по маркировке $($i.RamRated) → XMP/EXPO ВЫКЛЮЧЕН" }
    $L.Add("ПАМЯТЬ      $($i.RamGB) ГБ $($i.RamType), модулей $($i.RamModules.Count), сейчас $($i.RamNow) МТ/с, $xmp")
    foreach ($m in $i.RamModules) { $L.Add("            $($m.Slot): $($m.Vendor) $($m.Part) $($m.GB) ГБ") }
    $vram = if ($i.GpuVramMB) { ", $([math]::Round($i.GpuVramMB / 1024)) ГБ" } else { '' }
    $drv = if ($i.GpuDriver) { ", драйвер $($i.GpuDriver)" } else { '' }
    $rb = if ($null -eq $i.ReBar) { '' } else { ", Resizable BAR: $(Format-OnOff $i.ReBar)" }
    $L.Add("ВИДЕОКАРТА  $($i.GpuName)$vram$drv$rb")
    foreach ($d in $i.Disks) {
        $w = if ($null -ne $d.Wear) { "износ $($d.Wear)%" } else { 'износ н/д' }
        $tt = if ($d.Temp) { ", $($d.Temp) °C" } else { '' }
        $L.Add("ДИСК        $($d.Name) ($($d.Bus), $($d.GB) ГБ): $($d.Health), $w$tt")
    }
    foreach ($v in $i.Volumes) { $L.Add("            $($v.Letter): свободно $($v.FreeGB) из $($v.SizeGB) ГБ ($($v.FreePct)%)") }
    $L.Add("WINDOWS     $($i.Os), свободно ОЗУ $($i.FreeRamGB) ГБ")
    $L.Add("            план питания: $($i.PowerName)")
    $L.Add("            HAGS: $(if ($i.HAGS -eq 2) {'вкл'} else {'выкл'}), игровой режим: $(if ($i.GameMode -eq 0) {'выкл'} else {'вкл'}), запись в фоне: $(if ($i.AppCapture -eq 1 -or $i.GameDVR -eq 1) {'вкл'} else {'выкл'})")
    $L.Add("            VBS: $(Format-OnOff $i.VBS), целостность памяти (HVCI): $(Format-OnOff $i.HVCI)")
    $L.Add("ПРЕРЫВАНИЯ")
    foreach ($d in $i.Irq) {
        $c = if ($d.Cpus.Count) { ($d.Cpus | ForEach-Object { "CPU $_" }) -join ', ' } else { 'не задано (решает Windows)' }
        $L.Add("            [$($d.Role)] $($d.Name): $c, MSI: $(if ($d.MSI -eq 1) {'да'} else {'нет/н/д'})")
    }
    $L.Add("СОБЫТИЯ за 7 дней: WHEA $($i.Whea), Kernel-Power 41: $($i.KP41), неожиданные выключения (6008): $($i.Unexpected), сбои программ (1000): $($i.AppCrash)")
    $L.Add("Последняя загрузка: $($i.LastBoot)")
    $L -join "`r`n"
}

function Get-Recommendations($i) {
    $R = New-Object System.Collections.Generic.List[object]
    function rec($lvl, $t, $d) { $R.Add([pscustomobject]@{ Level = $lvl; Title = $t; Detail = $d }) }
    if ($i.Whea -gt 0) { rec 'bad' "WHEA: $($i.Whea) ошибок железа за 7 дней" 'Признак нестабильности (CO, разгон памяти, FCLK). Ослабьте последнее изменение в BIOS и повторите тесты.' }
    if ($i.KP41 -gt 0 -or $i.Unexpected -gt 0) { rec 'warn' "Аварийные перезагрузки: Kernel-Power 41 — $($i.KP41), 6008 — $($i.Unexpected)" 'Если это не вы выключали питание — проверьте стабильность (тесты на вкладке 2) и блок питания.' }
    if ($i.XmpOn -eq $false) {
        if ($i.Laptop) { rec 'info' "Память работает на $($i.RamNow) МТ/с, по маркировке модуля — $($i.RamRated)" 'В BIOS большинства ноутбуков профиля XMP нет — память работает на скорости, которую разрешает ноутбук. Если в BIOS есть XMP/EXPO — включите.' }
        else { rec 'bad' "Память работает на $($i.RamNow) МТ/с вместо $($i.RamRated)" 'Включите профиль XMP/EXPO в BIOS (вкладка 6). Это самый большой бесплатный прирост.' }
    }
    # LPDDR распаяна на плате и уже многоканальная — совет «добавить модуль» к ней не относится
    if ($i.RamModules.Count -eq 1 -and $i.RamType -notmatch '^LP') { rec $(if ($i.Laptop) { 'warn' } else { 'bad' }) 'Один модуль памяти — одноканальный режим' $(if ($i.Laptop) { 'Если в ноутбуке есть второй слот — поставьте такой же модуль: в играх двухканал даёт +15–30% к минимальному FPS.' } else { 'Поставьте второй такой же модуль: в играх двухканал даёт +15–30% к минимальному FPS.' }) }
    if ($i.RamGB -lt 16) { rec 'warn' "Мало памяти: $($i.RamGB) ГБ" 'Для современных игр и RP-серверов нужно 16–32 ГБ.' }
    foreach ($d in $i.Disks) {
        if ($d.Health -ne 'Healthy') { rec 'bad' "Диск $($d.Name): состояние $($d.Health)" 'Сделайте резервную копию данных и проверьте диск в CrystalDiskInfo.' }
        if ($null -ne $d.Wear -and $d.Wear -ge 80) { rec 'warn' "Диск $($d.Name): износ $($d.Wear)%" 'Ресурс почти выработан — планируйте замену.' }
        if ($d.Temp -and $d.Temp -ge 70) { rec 'warn' "Диск $($d.Name): $($d.Temp) °C" 'Перегрев NVMe: радиатор или обдув.' }
    }
    foreach ($v in $i.Volumes) { if ($v.FreePct -lt 10 -and $v.SizeGB -gt 30) { rec 'warn' "На диске $($v.Letter): свободно только $($v.FreePct)%" 'SSD замедляется при заполнении: освободите хотя бы 15–20%.' } }
    if ($i.ReBar -eq $false) { rec 'warn' 'Resizable BAR выключен' 'Включите в BIOS (вкладка 6): +0–10% FPS в части игр.' }
    if ($i.HVCI) { rec 'info' 'Включена целостность памяти (HVCI)' 'Защита Windows, стоит 0–5% FPS. Отключать или нет — решайте сами: Безопасность Windows → Безопасность устройства → Изоляция ядра. Программа её не трогает.' }
    if ($i.HAGS -ne 2) { rec 'info' 'Аппаратное планирование GPU (HAGS) выключено' 'Можно включить на вкладке 4 (нужно для DLSS Frame Generation).' }
    if ($i.AppCapture -eq 1 -or $i.GameDVR -eq 1) { rec 'warn' 'Включена фоновая запись Xbox Game Bar' 'Отнимает ресурсы GPU и диска. Выключается на вкладке 4.' }
    if ($i.GameMode -eq 0) { rec 'info' 'Игровой режим выключен' 'Включается на вкладке 4.' }
    $gpu = $i.Irq | Where-Object Role -eq 'GPU' | Select-Object -First 1
    if ($gpu -and ($gpu.Cpus.Count -eq 0 -or $gpu.Cpus -contains 0)) { rec 'info' 'Прерывания видеокарты на CPU 0 / не закреплены' 'CPU 0 загружен системой. Закрепление на другом ядре — вкладка 4.' }
    if ($i.BiosDate -and $i.BiosDate -lt (Get-Date).AddMonths(-18)) { rec 'info' "BIOS от $($i.BiosDate.ToString('MM.yyyy'))" 'Есть смысл обновить BIOS с сайта производителя платы (новые AGESA/микрокод, стабильность памяти).' }
    if ($i.Family.Gen -in @('Zen2', 'Zen3', 'Zen4', 'Zen5') -and -not $i.Laptop -and -not $i.Family.Mobile) { rec 'info' 'Процессор Ryzen: есть запас в BIOS' 'PBO, Curve Optimizer и тайминги памяти — инструкция на вкладке 6, проверка — вкладки 2 и 3.' }
    if ($R.Count -eq 0) { rec 'ok' 'Явных проблем не найдено' '' }
    $R
}

function Format-Recs($R) {
    $m = @{ bad = '[!!]'; warn = '[!] '; info = '[i] '; ok = '[OK]' }
    ($R | ForEach-Object { "$($m[$_.Level]) $($_.Title)`r`n      $($_.Detail)`r`n" }) -join "`r`n"
}

# =====================================================================
#  2. Анализ лога игровой сессии
# =====================================================================
function Analyze-HwinfoCsv([string]$Path, $Info) {
    $sr = New-Object IO.StreamReader($Path, [Text.Encoding]::Default, $true)
    $lines = New-Object System.Collections.Generic.List[string]
    while (-not $sr.EndOfStream) { $lines.Add($sr.ReadLine()) }
    $sr.Close()
    $splitRx = ',(?=(?:[^"]*"[^"]*")*[^"]*$)'
    $hdr = [regex]::Split($lines[0], $splitRx) | ForEach-Object { $_.Trim().Trim('"').Trim() }
    function col($rx) { for ($k = 0; $k -lt $hdr.Count; $k++) { if ($hdr[$k] -match $rx) { return $k } }; -1 }
    # Названия колонок (английские и русские варианты)
    $C = [ordered]@{
        PPT  = col '^(CPU|ЦП) PPT \[W\]$'
        PPTp = col '^(CPU|ЦП) PPT Limit \[%\]$|^Предел PPT ЦП \[%\]$'
        TDC  = col '^(CPU|ЦП) TDC \[A\]$'
        TDCp = col '^CPU TDC Limit \[%\]$|^Предел TDC ЦП \[%\]$'
        EDC  = col '^(CPU|ЦП) EDC \[A\]$'
        EDCp = col '^CPU EDC Limit \[%\]$|^Предел EDC ЦП \[%\]$'
        Tctl = col '^(CPU|ЦП) \(Tctl(/Tdie)?\)'
        Pkg  = col '^(CPU|ЦП) Package \['
        PkgW = col '^CPU Package Power \[W\]$|^Мощность пакета ЦП \[W\]$'
        Clk  = col '^Average Effective Clock|^Средняя эффективная частота'
        Use  = col '^Total CPU Usage|^Общая загрузка ЦП'
        Thr  = col '^Max CPU/Thread Usage|^Макс\. загрузка ЦП/потоков'
        # загрузка ядра GPU; «D3D Usage» — только если другого нет (он есть и у встроенной графики ноутбука)
        Gpu  = $(if (($x = col '^GPU (Core )?(Load|Utilization) \[%\]|^Нагрузка на ядро ГП') -ge 0) { $x } else { col '^GPU D3D Usage \[%\]' })
        GpuT = col '^GPU Temperature \[|^Температура ГП \['
        Vram = col '^GPU (D3D Memory Dedicated|Memory Allocated) \[MB\]|^Выделенная память (D3D )?ГП'
        Fps  = col '^Framerate( Presented)? \(avg\)|^Framerate \[FPS\]|^Частота кадров представлена \(avg\)|^Framerate \(?Presented\)? ?\[FPS\]$'
        Fps1 = col '^Framerate( Presented)? \(1% low\)|^Частота кадров представлена \(1% low\)|^Framerate 1% Low.*\[FPS\]$'
        Ram  = col '^Physical Memory Available|^Доступная физическая память'
    }
    $S = @{}; foreach ($k in $C.Keys) { $S[$k] = New-Object System.Collections.Generic.List[double] }
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $implied = @{ PPT = (New-Object System.Collections.Generic.List[double]); TDC = (New-Object System.Collections.Generic.List[double]); EDC = (New-Object System.Collections.Generic.List[double]) }
    $rows = 0
    for ($n = 1; $n -lt $lines.Count; $n++) {
        $f = [regex]::Split($lines[$n], $splitRx)
        if ($f.Count -lt 3 -or $f[1] -notmatch ':') { continue }
        $rows++
        $val = @{}
        foreach ($k in $C.Keys) {
            $ix = $C[$k]; if ($ix -lt 0 -or $ix -ge $f.Count) { continue }
            $d = 0.0
            if ([double]::TryParse($f[$ix].Trim().Trim('"'), [Globalization.NumberStyles]::Float, $inv, [ref]$d)) { if ($k -like 'Fps*' -and $d -le 0) { continue }; $S[$k].Add($d); $val[$k] = $d }
        }
        foreach ($p in 'PPT', 'TDC', 'EDC') { if ($val.ContainsKey($p) -and $val.ContainsKey("${p}p") -and $val["${p}p"] -gt 15) { $implied[$p].Add($val[$p] / ($val["${p}p"] / 100)) } }
    }
    function st($k) {
        $a = $S[$k]; if ($a.Count -eq 0) { return $null }
        $s = $a.ToArray(); [Array]::Sort($s)
        [pscustomobject]@{ Avg = ($s | Measure-Object -Average).Average; Max = $s[-1]; Min = $s[0]; P95 = $s[[math]::Min($s.Count - 1, [int]($s.Count * 0.95))]; P1 = $s[[int]($s.Count * 0.01)] }
    }
    function med($list) { if ($list.Count -eq 0) { return $null }; $s = $list.ToArray(); [Array]::Sort($s); $s[[int]($s.Count / 2)] }
    $L = New-Object System.Collections.Generic.List[string]
    $V = New-Object System.Collections.Generic.List[string]
    $L.Add("Лог: $Path")
    $L.Add("Строк данных: $rows")
    $powerLimited = $false
    $fmt = { param($x, $d = 0) if ($null -eq $x) { 'н/д' } else { [math]::Round($x, $d) } }
    foreach ($p in 'PPT', 'TDC', 'EDC') {
        $a = st $p; $b = st "${p}p"; $lim = med $implied[$p]
        if ($a) {
            $u = if ($p -eq 'PPT') { 'Вт' } else { 'А' }
            $L.Add(("{0}: среднее {1} {2}, макс {3}; от лимита: среднее {4}%, 95-й перцентиль {5}%, макс {6}%; лимит ≈ {7} {2}" -f $p, (& $fmt $a.Avg 1), $u, (& $fmt $a.Max 1), (& $fmt $b.Avg), (& $fmt $b.P95), (& $fmt $b.Max), (& $fmt $lim)))
            if ($b -and $b.P95 -ge 95) { $powerLimited = $true; $V.Add("Процессор упирается в лимит $p ($([math]::Round($b.P95))% в 5% времени). Поднимите лимиты PBO в BIOS (вкладка 6).") }
        }
    }
    if (-not (st 'PPT')) { $pw = st 'PkgW'; if ($pw) { $L.Add("Мощность ЦП (пакет): среднее $([math]::Round($pw.Avg, 1)) Вт, макс $([math]::Round($pw.Max, 1)) Вт") } }
    $t = st 'Tctl'; if (-not $t) { $t = st 'Pkg' }
    if ($t) { $L.Add("Температура ЦП: среднее $([math]::Round($t.Avg)) °C, макс $([math]::Round($t.Max)) °C"); if ($t.Max -ge 90) { $V.Add("ЦП греется до $([math]::Round($t.Max)) °C. Для многих процессоров (Ryzen 7000/9000, Intel) 95–100 °C — штатный предел, но рядом с ним буст снижается; лучшее охлаждение даст стабильнее частоты.") } }
    $c = st 'Clk'; if ($c) { $L.Add("Эффективная частота ЦП: среднее $([math]::Round($c.Avg)) МГц, макс $([math]::Round($c.Max)) МГц") }
    $u = st 'Use'; $th = st 'Thr'
    if ($u) { $L.Add("Загрузка ЦП: среднее $([math]::Round($u.Avg))%$(if ($th) {", самый загруженный поток: среднее $([math]::Round($th.Avg))%"})") }
    $g = st 'Gpu'; $gt = st 'GpuT'; $vr = st 'Vram'
    if ($g) { $L.Add("Загрузка GPU: среднее $([math]::Round($g.Avg))%, 1-й перцентиль $([math]::Round($g.P1))%") }
    if ($gt) { $L.Add("Температура GPU: макс $([math]::Round($gt.Max)) °C"); if ($gt.Max -ge 83) { $V.Add("Видеокарта греется до $([math]::Round($gt.Max)) °C — проверьте обдув корпуса и кривую вентиляторов.") } }
    if ($vr) { $L.Add("Видеопамять: макс $([math]::Round($vr.Max)) МБ"); if ($Info -and $Info.GpuVramMB -and $vr.Max -ge 0.92 * $Info.GpuVramMB) { $V.Add('Видеопамять заполнена почти полностью — снизьте качество текстур, иначе будут фризы.') } }
    $fp = st 'Fps'; $f1 = st 'Fps1'
    if ($fp) { $L.Add("FPS (в игре): среднее $([math]::Round($fp.Avg))$(if ($f1) {", 1% low в среднем $([math]::Round($f1.Avg))"}), строк с FPS: $($S['Fps'].Count)") }
    $rm = st 'Ram'; if ($rm) { $L.Add("Свободная ОЗУ: минимум $([math]::Round($rm.Min)) МБ"); if ($rm.Min -lt 2048) { $V.Add('Свободной оперативной памяти оставалось меньше 2 ГБ — закройте лишние программы (браузер, Discord) или добавьте ОЗУ.') } }
    if ($g) {
        if ($g.Avg -ge 95) { $V.Add('Узкое место — видеокарта (загрузка ≥95%). Настройки процессора FPS почти не добавят; снижайте графику или включайте апскейлинг (DLSS / FSR / XeSS).') }
        elseif ($powerLimited -and $g.Avg -lt 90) { $V.Add("Узкое место — процессор: он упирается в лимит мощности, а видеокарта загружена в среднем на $([math]::Round($g.Avg))%. Поднимите лимиты PBO, затем Curve Optimizer и тайминги памяти.") }
        elseif ($th -and $th.Avg -ge 80) { $V.Add("Узкое место — процессор (один поток загружен почти полностью, GPU недогружен). $(if ($Info -and $Info.CpuVendor -eq 'AMD' -and -not $Info.Laptop) {'Помогут PBO/Curve Optimizer и тайминги памяти.'} else {'Помогут более быстрая память (XMP/EXPO, тайминги) и меньше фоновых программ.'})") }
        elseif ($g.Avg -lt 85) { $V.Add('GPU недогружен, а процессор не на пределе: вероятно, ограничение FPS (V-Sync, лимит в игре/драйвере) или задержки самой игры/сервера.') }
    }
    if ($V.Count -eq 0) { $V.Add('Явного узкого места не видно.') }
    # числа для привязки игровой сессии к замеру «до / после»
    $script:LastCsvStats = @{ FpsAvg = $(if ($fp) { [math]::Round($fp.Avg, 1) }); Fps1 = $(if ($f1) { [math]::Round($f1.Avg, 1) }); GpuAvg = $(if ($g) { [math]::Round($g.Avg, 1) }); Rows = $rows }
    ($L -join "`r`n") + "`r`n`r`nВЫВОДЫ:`r`n" + (($V | ForEach-Object { "• $_" }) -join "`r`n")
}

# =====================================================================
#  3. Настройка Windows (с резервной копией и откатом)
# =====================================================================
$script:Backup = New-Object System.Collections.Generic.List[object]

function Backup-Reg([string]$Path, [string]$Name) {
    $exists = $false; $kind = $null; $val = $null
    if (Test-Path $Path) {
        $key = Get-Item -Path $Path
        if ($key.GetValueNames() -contains $Name) {
            $exists = $true; $kind = $key.GetValueKind($Name).ToString(); $val = $key.GetValue($Name)
            if ($val -is [byte[]]) { $val = [Convert]::ToBase64String($val) }
        }
    }
    $script:Backup.Add([pscustomobject]@{ Type = 'reg'; Path = $Path; Name = $Name; Existed = $exists; Kind = $kind; Value = $val })
}

function Test-RegEqual($Cur, $Want) {
    if ($null -eq $Cur) { return $false }
    if ($Want -is [byte[]] -or $Cur -is [array]) { return ((@($Cur) -join ',') -eq (@($Want) -join ',')) }
    if ($Want -is [string]) { return ("$Cur" -eq $Want) }
    try { return (([int64]$Cur -band 0xffffffffL) -eq ([int64]$Want -band 0xffffffffL)) } catch { return ("$Cur" -eq "$Want") }
}

$script:DryRun = $false; $script:DryRunDiff = 0; $script:DryRunList = New-Object System.Collections.Generic.List[string]
function Add-DryRunDiff([string]$What) { $script:DryRunDiff++; $script:DryRunList.Add($What) }
function Set-RegValue([string]$Path, [string]$Name, $Value, [string]$Kind) {
    if ($script:DryRun) {
        $cur = Get-RegValue $Path $Name
        if (-not (Test-RegEqual $cur $Value)) { Add-DryRunDiff "$((Split-Path $Path -Leaf))\$Name = $(if ($null -eq $cur) {'нет'} else {@($cur) -join ','}) → $(@($Value) -join ',')" }
        return }
    Backup-Reg $Path $Name
    if (-not (Test-Path $Path)) { New-Item -Path $Path -Force | Out-Null }
    New-ItemProperty -Path $Path -Name $Name -Value $Value -PropertyType $Kind -Force | Out-Null
}

function Save-Backup {
    $f = Join-Path $DataDir ("backup-{0}.json" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
    $script:Backup | ConvertTo-Json -Depth 4 | Out-File -FilePath $f -Encoding utf8
    $f
}

function Undo-LastBackup {
    $f = Get-ChildItem $DataDir -Filter 'backup-*.json' | Sort-Object Name -Descending | Select-Object -First 1
    if (-not $f) { return 'Резервных копий нет — откатывать нечего.' }
    $parsed = Get-Content $f.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    $items = @($parsed | ForEach-Object { $_ })   # PS 5.1 отдаёт массив из JSON одним объектом
    [array]::Reverse($items)
    $n = 0
    foreach ($b in $items) {
        if ($b.Type -eq 'power') { powercfg /setactive $b.Guid | Out-Null; $n++; continue }
        if ($b.Type -eq 'task') { Enable-ScheduledTask -TaskPath $b.Path -TaskName $b.Name -ErrorAction SilentlyContinue | Out-Null; $n++; continue }
        if ($b.Type -eq 'hibernate') { if ($b.Was) { powercfg /hibernate on | Out-Null }; $n++; continue }
        if ($b.Type -eq 'lastaccess') { fsutil behavior set disablelastaccess $b.Value | Out-Null; $n++; continue }
        if ($b.Existed) {
            $v = $b.Value; if ($b.Kind -eq 'Binary') { $v = [Convert]::FromBase64String($v) }
            if (-not (Test-Path $b.Path)) { New-Item -Path $b.Path -Force | Out-Null }
            New-ItemProperty -Path $b.Path -Name $b.Name -Value $v -PropertyType $b.Kind -Force | Out-Null
        }
        else { Remove-ItemProperty -Path $b.Path -Name $b.Name -ErrorAction SilentlyContinue }
        $n++
    }
    Rename-Item $f.FullName ($f.Name -replace '^backup-', 'undone-')
    "Откат выполнен: возвращено значений — $n (копия $($f.Name)). Перезагрузите ПК."
}

function Get-DefaultIrqCpus($i) {
    $order = @()
    if ($script:CoreScores -and $script:CoreScores.Count) {
        $order = @($script:CoreScores.GetEnumerator() | Where-Object { $_.Key -ne 0 } | Sort-Object Value -Descending | ForEach-Object { $_.Key })
    }
    $first = @(Get-CoreFirstCpus $i)   # индекс = номер ядра по порядку, значение = его первый логический CPU
    if ($order.Count -lt 3) { $order = @(2..([math]::Max(2, $first.Count - 1))) + @(1) }
    $cpuOf = { param($core) if ($first.Count -eq 0) { 0 } else { $first[[math]::Min([int]$core, $first.Count - 1)] } }
    @{ GPU = (& $cpuOf $order[0]); USB = (& $cpuOf $order[1 % $order.Count]); NET = (& $cpuOf $order[2 % $order.Count]) }
}

function Get-Tweaks($i) {
    $T = New-Object System.Collections.Generic.List[object]
    $highPerf = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'; $balanced = '381b4222-f694-41f0-9685-ff5bb260df2e'
    $saver = 'a1841308-3541-4fab-bc81-f71556f20b4a'; $ultimate = 'e9a42b02-d5df-448d-aa00-03f14749eb61'
    $cur = "$($i.PowerGuid)".ToLower()
    $plans = @($i.PowerPlans)
    if ($i.CpuVendor -eq 'Intel') {
        $good = @($highPerf, $ultimate)
        $rec = 'Для Intel рекомендуется «Высокая производительность» или «Максимальная производительность».'
        if (-not ($plans | Where-Object Guid -eq $highPerf)) { $plans += [pscustomobject]@{ Guid = $highPerf; Name = 'Высокая производительность (будет создан)' } }
        $target = if ($cur -in $good) { $cur } else { $highPerf }
    }
    else {
        $good = @($balanced, $highPerf, $ultimate)
        $rec = 'Для Ryzen подходят «Сбалансированный» (с драйвером чипсета AMD буст работает полностью), «Высокая» и «Максимальная производительность». Менять нужно только «Экономию энергии».'
        $target = if ($cur -in $good -or $cur -ne $saver) { $cur } else { $balanced }
    }
    # пользовательские планы (копии «Максимальной», ExitLag и т.п.) узнаём по названию
    $perfName = "$($i.PowerName)" -match 'Максимальн|Высок|Ultimate|High perf|Performance|Bitsum|ExitLag'
    $ok = if ($cur -eq $saver -or "$($i.PowerName)" -match 'Эконом|Power saver') { $false } elseif ($i.CpuVendor -eq 'Intel') { ($cur -in $good) -or $perfName } else { $true }
    if ($ok) { $target = $cur }
    $state = if ($ok) { '✔ подходит для игр, менять не нужно' } else { '⚠ стоит сменить' }
    $T.Add([pscustomobject]@{ Kind = 'power'; Title = 'План питания'; Current = "$($i.PowerName)"; State = $state
            Detail = $rec; Default = (-not $ok); Plans = $plans; CurGuid = $cur; Guid = $target
            Apply = { param($t)
                $script:Backup.Add([pscustomobject]@{ Type = 'power'; Guid = $t.CurGuid })
                powercfg /setactive $t.Guid 2>$null
                if ($LASTEXITCODE -ne 0) { powercfg -duplicatescheme $t.Guid | Out-Null; powercfg /setactive $t.Guid }
            } })
    $T.Add([pscustomobject]@{ Kind = 'tweak'; Title = 'Аппаратное планирование GPU (HAGS) — включить'; Detail = "Сейчас: $(if ($i.HAGS -eq 2) {'вкл'} else {'выкл'}). Нужно для Frame Generation, снижает задержку. После перезагрузки."; Default = ($i.HAGS -ne 2)
            Apply = { Set-RegValue 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers' 'HwSchMode' 2 'DWord' } })
    $T.Add([pscustomobject]@{ Kind = 'tweak'; Title = 'Игровой режим Windows — включить'; Detail = "Сейчас: $(if ($i.GameMode -eq 0) {'выкл'} else {'вкл'}). Даёт игре приоритет и откладывает обновления."; Default = ($i.GameMode -eq 0)
            Apply = { Set-RegValue 'HKCU:\Software\Microsoft\GameBar' 'AutoGameModeEnabled' 1 'DWord'; Set-RegValue 'HKCU:\Software\Microsoft\GameBar' 'AllowAutoGameMode' 1 'DWord' } })
    $T.Add([pscustomobject]@{ Kind = 'tweak'; Title = 'Фоновая запись Xbox Game Bar — выключить'; Detail = "Сейчас: $(if ($i.AppCapture -eq 1 -or $i.GameDVR -eq 1) {'вкл'} else {'выкл'}). Постоянная запись отнимает ресурсы GPU и диска."; Default = ($i.AppCapture -eq 1 -or $i.GameDVR -eq 1)
            Apply = { Set-RegValue 'HKCU:\System\GameConfigStore' 'GameDVR_Enabled' 0 'DWord'; Set-RegValue 'HKCU:\Software\Microsoft\Windows\CurrentVersion\GameDVR' 'AppCaptureEnabled' 0 'DWord' } })
    foreach ($g in ($i.Irq | Where-Object Role -eq 'GPU')) {
        if ($g.MSI -ne 1) {
            $T.Add([pscustomobject]@{ Kind = 'tweak'; Title = "Режим MSI для видеокарты: $($g.Name)"; Detail = 'Сейчас: выкл. Прерывания по сообщениям — меньше задержка. После перезагрузки.'; Default = $true; Device = $g
                    Apply = { param($t) Set-RegValue "$($t.Device.Base)\MessageSignaledInterruptProperties" 'MSISupported' 1 'DWord' } })
        }
    }
    $def = Get-DefaultIrqCpus $i
    foreach ($d in $i.Irq) {
        $roleName = @{ GPU = 'Видеокарта'; USB = 'USB-контроллер'; NET = 'Сеть' }[$d.Role]
        $cur = if ($d.Cpus.Count) { ($d.Cpus | ForEach-Object { "CPU $_" }) -join ', ' } else { 'не задано' }
        $isWifi = $d.Name -match 'Wi-?Fi|Wireless|802\.11'
        $T.Add([pscustomobject]@{ Kind = 'irq'; Title = "$roleName — $($d.Name)"; Detail = "Сейчас: $cur"; Default = ($d.Role -ne 'NET' -or -not $isWifi) -and ($d.Cpus.Count -eq 0 -or $d.Cpus -contains 0); Device = $d; Cpu = $(if ($d.Cpus.Count -and $d.Cpus[0] -ne 0) { [int]$d.Cpus[0] } else { $def[$d.Role] })
                Apply = { param($t) $p = "$($t.Device.Base)\Affinity Policy"; Set-RegValue $p 'DevicePolicy' 4 'DWord'; Set-RegValue $p 'AssignmentSetOverride' (Convert-CpuToMask $t.Cpu) 'Binary' } })
    }
    $T
}

function Invoke-Tweaks($Selected) {
    $script:Backup = New-Object System.Collections.Generic.List[object]
    $msg = New-Object System.Collections.Generic.List[string]
    $msg.Add((New-SafetyRestorePoint 'настройка Windows'))
    foreach ($t in $Selected) {
        try { & $t.Apply $t; $msg.Add("✔ $($t.Title)$(if ($t.Kind -eq 'irq') {" → CPU $($t.Cpu)"} elseif ($t.Kind -eq 'power') {": $($t.Current) → $($t.Target)"})") }
        catch { $msg.Add("✖ $($t.Title): $($_.Exception.Message)") }
    }
    $f = Save-Backup
    $msg.Add("Резервная копия: $f")
    $msg.Add('Перезагрузите ПК, чтобы изменения вступили в силу. После перезагрузки нажмите «Сканировать» и проверьте раздел ПРЕРЫВАНИЯ.')
    $msg -join "`r`n"
}

. (Join-Path $Here 'TuneKit.Optimize.ps1')
. (Join-Path $Here 'TuneKit.Tools.ps1')
. (Join-Path $Here 'TuneKit.Measure.ps1')
. (Join-Path $Here 'TuneKit.Update.ps1')

# =====================================================================
#  4. Инструкция по BIOS
# =====================================================================
function New-BiosGuide($i) {
    $L = New-Object System.Collections.Generic.List[string]
    function add([string]$s = '') { $L.Add($s) }
    $b = $i.BoardBrand; $amd = $i.CpuVendor -eq 'AMD'; $f = $i.Family; $ddr5 = $i.RamType -eq 'DDR5'
    $xmpName = if ($amd -and $ddr5) { 'EXPO' } elseif ($amd -and $b -eq 'ASUS') { 'D.O.C.P.' } elseif ($amd -and $b -eq 'MSI') { 'A-XMP / XMP' } else { 'XMP' }
    $xmpPath = switch ($b) {
        'MSI' { 'Advanced Mode (F7) → OC → Extreme Memory Profile (XMP/EXPO) → Profile 1. В режиме EZ Mode то же самое — кнопка XMP/A-XMP вверху.' }
        'ASUS' { "Ai Tweaker → Ai Overclock Tuner → $xmpName I" }
        'Gigabyte' { 'Tweaker → Extreme Memory Profile (X.M.P.) / EXPO → Profile1' }
        'ASRock' { 'OC Tweaker → DRAM Configuration → Load XMP/EXPO Setting → Profile 1' }
        default { 'раздел разгона (OC/Tweaker) → профиль памяти XMP/EXPO → Profile 1' }
    }
    $pboPath = switch ($b) {
        'MSI' { 'OC → Advanced CPU Configuration → AMD Overclocking (принять предупреждение) → Precision Boost Overdrive' }
        'ASUS' { 'Ai Tweaker → Precision Boost Overdrive' }
        'Gigabyte' { 'Tweaker → Advanced CPU Settings → Precision Boost Overdrive' }
        'ASRock' { 'Advanced → AMD Overclocking → Precision Boost Overdrive' }
        default { 'Advanced → AMD Overclocking → Precision Boost Overdrive' }
    }
    $memPath = switch ($b) { 'MSI' { 'OC → Advanced DRAM Configuration' } 'ASUS' { 'Ai Tweaker → DRAM Timing Control' } 'Gigabyte' { 'Tweaker → Advanced Memory Settings → Memory Subtimings' } 'ASRock' { 'OC Tweaker → DRAM Configuration' } default { 'раздел таймингов памяти' } }
    $rebarPath = switch ($b) {
        'MSI' { 'Settings → Advanced → PCI Subsystem Settings → Above 4G memory = Enabled, Re-Size BAR Support = Enabled' }
        'ASUS' { 'Advanced → PCI Subsystem Settings → Above 4G Decoding = Enabled, Re-Size BAR Support = Auto' }
        'Gigabyte' { 'Settings → IO Ports → Above 4G Decoding = Enabled, Re-Size BAR Support = Auto/Enabled' }
        'ASRock' { 'Advanced → PCI Configuration → Above 4G Decoding = Enabled, C.A.M. (Re-Size BAR) = Enabled' }
        default { 'PCI Subsystem → Above 4G Decoding = Enabled, Re-Size BAR = Enabled' }
    }
    $cmos = if ($b -eq 'MSI') { 'перемычка JBAT1 на плате (замкнуть на 5–10 с при выключенном блоке питания) или вынуть батарейку на минуту' } else { 'перемычка/кнопка Clear CMOS на плате или батарейка на минуту при выключенном блоке питания' }

    add "ИНСТРУКЦИЯ ПО BIOS — $($i.BoardVendor) $($i.BoardModel), BIOS $($i.BiosVersion)"
    add "Процессор: $($i.CpuName). Память: $($i.RamGB) ГБ $($i.RamType), $($i.RamNow) МТ/с."
    add ''
    add 'ПРАВИЛА'
    add '• Меняйте по одному пункту за раз. После каждого — тест на вкладке 2 и запись, что поменяли.'
    add "• Вход в BIOS: $(if ($i.Laptop) {'F2 (у некоторых ноутбуков Del, Esc или F10)'} else {'Del'}) при включении. Сохранить и выйти: F10."
    if ($i.Laptop) { add '• Это ноутбук: в BIOS большинства ноутбуков нет XMP, PBO, Curve Optimizer и таймингов памяти. Если нужного пункта нет — просто пропустите шаг; обходить ограничения сторонними утилитами не стоит.' }
    add "• Если ПК не стартует после изменения: подождите — плата сама откатится после 2–3 неудачных попыток. Не помогло — сброс CMOS: $cmos."
    add "• Перед первым изменением сфотографируйте экраны BIOS$(if ($b -eq 'MSI') {' или сохраните профиль (OC Profile → Save)'} elseif ($b -ne 'Other') {' или сохраните профиль настроек BIOS'})." 
    if ($i.BiosDate -and $i.BiosDate -lt (Get-Date).AddMonths(-18)) { add "• BIOS старый ($($i.BiosDate.ToString('MM.yyyy'))). Сначала обновите его с сайта $($i.BoardVendor) для $($i.BoardModel) — обновление сбросит настройки." }
    add ''
    add "ШАГ 1. Профиль памяти $xmpName"
    if ($i.XmpOn -eq $true) { add "✔ Уже включён: память работает на $($i.RamNow) МТ/с." }
    else {
        add "Путь: $xmpPath"
        if ($i.RamRated) { add "После включения память должна работать на $($i.RamRated) МТ/с (сейчас $($i.RamNow))." }
    }
    add ''
    add 'ШАГ 2. Resizable BAR'
    if ($i.ReBar -eq $true) { add '✔ Уже включён.' }
    else {
        add "Путь: $rebarPath"
        add 'Условие: Windows установлена в режиме UEFI, CSM = Disabled (Boot → CSM). Если CSM был включён и Windows установлена в старом режиме Legacy — сначала MBR2GPT, иначе не загрузится.'
    }
    add ''
    if ($amd -and ($i.Laptop -or $f.Mobile)) {
        add 'ШАГ 3–4. PBO и Curve Optimizer'
        add 'На ноутбуках AMD эти настройки в BIOS обычно недоступны — пропустите. Режим производительности выбирается в фирменной утилите ноутбука (Armoury Crate, Lenovo Vantage и т.п.).'
    }
    elseif ($amd -and $f.Gen -in @('Zen2', 'Zen3', 'Zen4', 'Zen5')) {
        add 'ШАГ 3. Precision Boost Overdrive (PBO) — лимиты мощности'
        add "Путь: $pboPath → Precision Boost Overdrive = Advanced → PBO Limits = Manual"
        if ($f.X3D) {
            if ($f.Gen -eq 'Zen5') { add 'У Ryzen 9000X3D лимиты разблокированы, но выигрыш в играх маленький: оставьте Auto, переходите к шагу 4.' }
            else { add 'У X3D-процессоров этого поколения лимиты PBO заблокированы. Пропустите, переходите к шагу 4.' }
        }
        elseif ($f.Tdp65 -and $f.Gen -in @('Zen2', 'Zen3')) {
            add 'Процессор 65 Вт — по умолчанию PPT 76 Вт / TDC 60 А / EDC 90 А, в играх он упирается в эти лимиты.'
            add '  PPT Limit = 120 (Вт)    TDC Limit = 80 (А)    EDC Limit = 120 (А)'
            add '  Precision Boost Overdrive Scalar = Auto,  Max CPU Boost Clock Override = 0 (позже можно +50…+200, с тестом)'
            add 'Проверка: на вкладке «Датчики» во время теста лимит PPT больше не должен стоять на 100%.'
        }
        elseif ($f.Tdp65 -and $f.Model -match 'G$') {
            add 'Процессор со встроенной графикой (серия G): PBO = Enabled, лимиты оставьте Auto — режима 105 Вт у этих моделей нет, основной выигрыш от шага 4 и памяти.'
        }
        elseif ($f.Tdp65) {
            add 'Процессор 65 Вт. Включите режим 105 Вт — официальные лимиты AMD для этой платформы:'
            add '  PPT Limit = 142 (Вт)    TDC Limit = 110 (А)    EDC Limit = 170 (А)'
            add '  (у многих плат то же самое называется «Eco Mode / cTDP = 105W»)'
        }
        else { add 'Процессор 105+ Вт: запас по лимитам небольшой. PBO = Enabled (или Motherboard), лимиты не трогайте — основной выигрыш от шага 4.' }
        add ''
        add 'ШАГ 4. Curve Optimizer (CO) — понижение напряжения ядер'
        add "Путь: $pboPath → Curve Optimizer → All Cores"
        add '  All Core Curve Optimizer Sign = Negative'
        add '  All Core Curve Optimizer Magnitude = 10'
        add '  (Sign = Negative + Magnitude = 10 — это и есть «−10». Просто «10» без Negative поднимет напряжение.)'
        $max = if ($f.Gen -in @('Zen4', 'Zen5')) { '−20…−30' } elseif ($f.X3D) { '−20…−30' } else { '−15…−25' }
        add "Дальше шагами по 5 (−15, −20 …). Типичный предел для этого поколения: $max."
        add 'После каждого шага: вкладка 2 → «Тест по ядрам» (60–180 с на ядро) → без ошибок → CoreCycler на ночь.'
        add 'Если ошибка на одном ядре — переключите Curve Optimizer на Per Core и для этого ядра уменьшите значение на 3–5 (например −20 → −15). Номер ядра = номер CPU ÷ 2 (при включённом SMT).'
        add 'Признак нестабильного CO: ошибки WHEA в журнале, вылеты на рабочем столе/в простое, перезагрузки при лёгкой нагрузке.'
    }
    elseif (-not $amd) {
        add 'ШАГ 3. Лимиты питания Intel'
        if ($f.Model -match '^1[34]\d{3}' -and -not $f.Mobile -and -not $i.Laptop) { add '• Ваш процессор — Core 13/14 поколения: обязательно обновите BIOS (микрокод 0x12B и новее) и выберите профиль «Intel Default Settings» — это защищает процессор от деградации.' }
        if ($i.Laptop) { add '• На ноутбуке лимиты задаёт производитель — режим выбирается в фирменной утилите (вентиляторы/производительность). В BIOS обычно менять нечего.' }
        else {
            add '• Лимиты мощности (PL1/PL2) оставьте как задаёт профиль Intel или плата; поднимать их имеет смысл только при хорошем охлаждении.'
            add "• Андервольт$(switch ($b) { 'MSI' {' (CPU Lite Load)'} 'ASUS' {' (AC/DC Load Line)'} default {''} }) — по желанию, маленькими шагами, с тестом на вкладке 2. На многих платах для новых Intel он заблокирован — тогда пропустите."
        }
    }
    add ''
    add 'ШАГ 5. Тайминги памяти (необязательно, самый долгий шаг)'
    add "Путь: $memPath"
    add 'Перед началом сделайте снимок текущих таймингов (ZenTimings для Ryzen) — это ваша точка отката.'
    add 'После КАЖДОГО изменения: TestMem5 с конфигом «Extreme @ anta777» (3 цикла, ~1,5 ч) — 0 ошибок.'
    $mclk = [math]::Max(1, [int]($i.RamNow / 2))
    if (-not $ddr5) {
        if ($amd) { add "• Infinity Fabric: FCLK = $mclk МГц (половина от $($i.RamNow)), UCLK = MCLK (режим 1:1). Выше 1800–1900 обычно нестабильно." }
        add '• tRFC — самый большой выигрыш. Снижайте шагами ~50 тактов. Ориентиры по времени:'
        $ns = @(350, 320, 300, 280, 260) | ForEach-Object { "$_ нс = $([math]::Round($_ * $mclk / 1000)) тактов" }
        add "    $($ns -join ';  ')"
        add '    Ориентиры (зависят от ревизии чипов, проверяются только тестом): Hynix и Micron 16 Гбит — примерно 260–320 нс, Samsung B-die — 160–200 нс.'
        add '• Вторичные (держат почти все комплекты при 1.35–1.40 В): tRRDS 4, tRRDL 6, tFAW 16, tWTRS 4, tWTRL 12, tRTP 8, tWR 16.'
        add '• Первичные: tRCD/tRP −1…−2 от XMP; tRAS ≥ tCL + tRCD; tRC = tRP + tRAS. С Gear Down Mode = Enabled tCL должен быть чётным.'
        add '• Напряжение памяти (DRAM Voltage) — не выше 1.40 В. tRFC2/tRFC4 на Ryzen не используются — не трогайте.'
    }
    else {
        if ($amd) { add '• Infinity Fabric: FCLK = 2000 МГц, UCLK = MCLK (1:1) при EXPO 6000.' }
        add '• tRFC: снижайте шагами ~50 тактов (Hynix держат ~160–200 нс).'
        add '• tREFI: можно поднять до 50000–65535 — заметный прирост, но только если модули не греются выше 50 °C.'
        add '• VDD/VDDQ — не выше 1.40 В, VSOC — не выше 1.25 В.'
        if ($amd) { add '• Memory Context Restore = Enabled — быстрая загрузка без долгой тренировки памяти.' }
    }
    add ''
    add 'ШАГ 6. Прочее'
    if ($amd -and $f.Gen -in @('Zen2', 'Zen3')) { add '• Power Supply Idle Control = Typical Current Idle — от редких перезагрузок в простое после разгона.' }
    if ($amd) { add '• Global C-State Control — оставьте Auto/Enabled (без него процессор хуже бустит).' } else { add '• C-States оставьте включёнными (Auto) — без них процессор хуже бустит и сильнее греется в простое.' }
    add '• Вентиляторы: тихая кривая до 60 °C, полные обороты к 80–85 °C.'
    add ''
    add 'ПОРЯДОК И ПРОВЕРКА'
    add "1) XMP/EXPO → вкладка 3 «Память»: $(if ($amd) {'«Считать тайминги» и '})TestMem5 Extreme @ anta777." 
    add '2) ReBAR → игра.'
    if ($amd -and -not $i.Laptop -and -not $f.Mobile -and $f.Gen -in @('Zen2', 'Zen3', 'Zen4', 'Zen5')) {
        add '3) PBO-лимиты → тест всех ядер 10 мин, без ошибок и WHEA.'
        add '4) CO −10 → тест по ядрам → CoreCycler на ночь → −15 … пока стабильно.'
    }
    else { add '3) Настройки процессора (если меняли) → тест всех ядер 10 мин и тест по ядрам, без ошибок и WHEA.' }
    add '5) Тайминги памяти по одному → TestMem5 после каждого.'
    add '6) В конце — 30–60 минут игры: «Датчики» → «Записать игровую сессию», анализ покажется сам.'
    $L -join "`r`n"
}

# =====================================================================
#  5. Отчёт HTML
# =====================================================================
function New-HtmlReport {
    $e = { param($s) [System.Net.WebUtility]::HtmlEncode("$s") }
    $i = $script:Info
    $css = 'body{font-family:Segoe UI,Arial,sans-serif;max-width:1000px;margin:24px auto;padding:0 16px;color:#222;line-height:1.45}h1{font-size:24px}h2{font-size:19px;margin-top:28px;border-bottom:1px solid #ddd;padding-bottom:4px}pre{background:#f6f6f4;padding:12px;border-radius:6px;white-space:pre-wrap;font-family:Consolas,monospace;font-size:13px}.bad{color:#b00020}.warn{color:#a15c00}.ok{color:#1b7a2f}.info{color:#245a9b}li{margin:6px 0}'
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append("<!DOCTYPE html><html lang='ru'><head><meta charset='utf-8'><title>TuneKit — отчёт</title><style>$css</style></head><body>")
    [void]$sb.Append("<h1>TuneKit — отчёт по ПК</h1><p>Сформирован $(Get-Date -Format 'dd.MM.yyyy HH:mm'). Версия TuneKit $Version.</p>")
    if ($i) {
        [void]$sb.Append('<h2>Рекомендации</h2><ul>')
        foreach ($r in (Get-Recommendations $i)) { [void]$sb.Append("<li class='$($r.Level)'><b>$(& $e $r.Title)</b><br>$(& $e $r.Detail)</li>") }
        [void]$sb.Append('</ul><h2>Система</h2><pre>' + (& $e (Format-Info $i)) + '</pre>')
    }
    if ($script:TestLog.Length -gt 0) { [void]$sb.Append('<h2>Тесты</h2><pre>' + (& $e $script:TestLog.ToString()) + '</pre>') }
    if ($script:LastCsv) { [void]$sb.Append('<h2>Анализ игровой сессии</h2><pre>' + (& $e $script:LastCsv) + '</pre>') }
    if ($script:LastApply) { [void]$sb.Append('<h2>Изменения Windows</h2><pre>' + (& $e $script:LastApply) + '</pre>') }
    if ($script:LastOptJob) { [void]$sb.Append('<h2>Проверка и очистка Windows</h2><pre>' + (& $e $script:LastOptJob) + '</pre>') }
    $mt = Format-MeasuresText; if ($mt) { [void]$sb.Append('<h2>Замеры до / после</h2><pre>' + (& $e $mt) + '</pre>') }
    if ($i) { [void]$sb.Append('<h2>Инструкция по BIOS</h2><pre>' + (& $e (New-BiosGuide $i)) + '</pre>') }
    [void]$sb.Append('</body></html>')
    $f = Join-Path $DataDir ("TuneKit-отчёт-{0}.html" -f (Get-Date -Format 'yyyyMMdd-HHmm'))
    [IO.File]::WriteAllText($f, $sb.ToString(), (New-Object Text.UTF8Encoding $true))
    $f
}

# =====================================================================
#  Состояние и тесты
# =====================================================================
$script:Info = $null
$script:TestLog = New-Object Text.StringBuilder
$script:CoreScores = @{}
$script:LastCsv = $null
$script:LastApply = $null
$script:Cpu = New-Object TuneKit.CpuTest
$script:Mem = New-Object TuneKit.MemTest
$script:ActiveTest = $null
$script:TestStart = $null

function Get-CpuMHz([string]$Instance) {
    try {
        $pc = New-Object Diagnostics.PerformanceCounter('Processor Information', '% Processor Performance', $Instance)
        [void]$pc.NextValue(); Start-Sleep -Milliseconds 200
        [int]($pc.NextValue() * $script:Info.BaseMHz / 100)
    } catch { $null }
}

function Get-CpuTestSummary {
    $c = $script:Cpu; $i = $script:Info
    $L = New-Object System.Collections.Generic.List[string]
    $wh = Count-Events @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WHEA-Logger'; StartTime = $script:TestStart }
    $dur = [math]::Round(($c.Ended - $c.Started).TotalMinutes, 1)
    $L.Add("ИТОГ: $(if ($c.Mode -eq 'all') {'все ядра'} else {'по одному ядру'}), $dur мин, ошибок вычислений: $($c.Errors), новых WHEA: $wh")
    if ($c.Mode -eq 'core') {
        $script:CoreScores = @{}
        for ($k = 0; $k -lt $c.CpuList.Length; $k++) {
            $cpu = $c.CpuList[$k]; $core = Get-CoreOfCpu $i $cpu
            $script:CoreScores[[int]$core] = $c.Score[$k]
            $L.Add(("  ядро {0} (CPU {1}): {2:F2} расч./с, ошибок {3}" -f $core, $cpu, $c.Score[$k], $c.ErrorsPerCpu[$cpu]))
        }
    }
    if ($c.Errors -gt 0 -or $wh -gt 0) {
        $bad = @(); for ($k = 0; $k -lt 64; $k++) { if ($c.ErrorsPerCpu[$k] -gt 0) { $bad += "ядро $(Get-CoreOfCpu $i $k) (CPU $k)" } }
        $adv = if ($i.CpuVendor -eq 'AMD') { 'Если включён Curve Optimizer — ослабьте его (для этих ядер на 3–5 ближе к нулю) и повторите. Если CO не трогали — проверьте охлаждение и сбросьте разгон.' } else { 'Если процессор разогнан или с андервольтом — ослабьте настройку и повторите. Если ничего не меняли — проверьте охлаждение и сбросьте настройки BIOS по умолчанию.' }
        $L.Add("НЕСТАБИЛЬНО$(if ($bad) {': ' + ($bad -join ', ')}). $adv")
    }
    elseif ($c.StopRequested) { $L.Add('Тест остановлен досрочно — результат неполный.') }
    else { $L.Add('Стабильно на этом тесте. Для окончательной проверки Curve Optimizer запустите CoreCycler на ночь (6–8 ч).') }
    $L -join "`r`n"
}

# =====================================================================
#  Самотест без окна
# =====================================================================
# ---------- выбор пользователя (галочки) сохраняется между запусками ----------
$script:ChoicesFile = Join-Path $DataDir 'choices.json'
function Get-ChoiceKey([string]$Prefix, [string]$Title) { "$Prefix|" + ($Title -replace '\s*\(\d+ шт\.\)', '').Trim() }
function Read-Choices {
    $h = @{}
    if (Test-Path $script:ChoicesFile) {
        try { $o = Get-Content $script:ChoicesFile -Raw -Encoding UTF8 | ConvertFrom-Json; foreach ($p in $o.PSObject.Properties) { $h[$p.Name] = [bool]$p.Value } } catch { }
    }
    $h
}
$script:Choices = Read-Choices
function Save-Choice([string]$Key, [bool]$Value) {
    $script:Choices[$Key] = $Value
    try { [pscustomobject]$script:Choices | ConvertTo-Json | Out-File -FilePath $script:ChoicesFile -Encoding utf8 } catch { }
}
function Get-InitialCheck([string]$Key, [bool]$Default) { if ($script:Choices.ContainsKey($Key)) { $script:Choices[$Key] } else { $Default } }

if ($ToolsTest) {
    # Проверка интеграции внешних программ (нужны права администратора): ZenTimings, TestMem5 (1 минута)
    $tlog = Join-Path $DataDir 'toolstest.log'
    function T([string]$s) { Add-Content -Path $tlog -Value ("{0:HH:mm:ss}  {1}" -f (Get-Date), $s) -Encoding UTF8 }
    Set-Content -Path $tlog -Value '' -Encoding UTF8
    T "Администратор: $IsAdmin"
    try {
        $z = New-Object TuneKit.ZenReader; $z.Start((Get-ToolPath 'ZenTimings'))
        while ($z.Running) { Start-Sleep 1 }
        if ($z.Error) { T "ZenTimings: ОШИБКА $($z.Error)" } else {
            $snap = ConvertFrom-ZenTexts ([string[]]$z.Texts)
            T "ZenTimings: $($snap.Cpu) | $($snap.Type) $($snap.Speed) | полей $($snap.T.Count) | tCL $($snap.T.tCL) tRCDRD $($snap.T.tRCDRD) tRP $($snap.T.tRP) tRAS $($snap.T.tRAS) tRFC $($snap.T.tRFC) GDM $($snap.T.GDM) MCLK $($snap.T.MCLK) FCLK $($snap.T.FCLK) VDIMM $($snap.T.VDIMM)"
            T ("ZenTimings процесс после чтения: " + @(Get-Process ZenTimings -ErrorAction SilentlyContinue).Count)
        }
    } catch { T "ZenTimings: СБОЙ $($_.Exception.Message)" }
    try {
        $c5 = @(Get-Tm5Configs); $r = Start-Tm5 $(if ($c5 -contains $script:Tm5ExtremeName) { $script:Tm5ExtremeName } else { $c5[0] })
        $w = New-Object TuneKit.Tm5Watch; $w.Start($r.Process.Id)
        for ($k = 0; $k -lt 12; $k++) { Start-Sleep 5; T "TM5: окно=$($w.WindowSeen) конфиг='$($w.Config)' прошло=$($w.Elapsed) осталось=$($w.Remain) цикл='$($w.Cycle)' тест='$($w.Test)' ошибок=$($w.Errors) МБ=$($w.TestedMB)" }
        T ("TM5 лог: " + ((Read-Tm5Log $r) -join ' | '))
        [void]$r.Process.CloseMainWindow(); if (-not $r.Process.WaitForExit(5000)) { $r.Process.Kill() }
        $w.Stop(); T "TM5 закрыт: $($r.Process.HasExited)"
    } catch { T "TM5: СБОЙ $($_.Exception.Message)" }
    T 'ГОТОВО'
    exit
}

if ($SensorTest) {
    # Проверка встроенных датчиков (нужны права администратора): что видит библиотека и что получает TuneKit
    $slog = Join-Path $DataDir 'sensortest.log'
    $out = New-Object Text.StringBuilder
    function S([string]$t) { [void]$out.AppendLine(("{0:HH:mm:ss}  {1}" -f (Get-Date), $t)) }
    S "TuneKit $Version, администратор: $IsAdmin, библиотека: $script:LhmState, папка: $LibDir"
    if ($script:LhmState -eq 'ok') {
        S "Драйвер PawnIO установлен: $([TuneKit.LhmSensors]::PawnIoInstalled())"
        [TuneKit.LhmSensors]::Start()
        for ($k = 0; $k -lt 20 -and -not [TuneKit.LhmSensors]::Ready; $k++) { Start-Sleep -Milliseconds 500 }
        S "Состояние: $([TuneKit.LhmSensors]::Status)"
        $m = New-Object TuneKit.SensorMonitor 3400
        [TuneKit.SensorMonitor]::External = [TuneKit.LhmSensors]::Provider()
        $m.Start(); Start-Sleep 4
        S ("Монитор: источник ЦП '{0}', темп {1} °C, мощность {2} Вт, V {3}, PPT {4}%, TDC {5}% ({6} А), EDC {7}% ({8} А); ГП: темп {9}, мощн {10}, NVML {11}, из TuneKit {12}" -f $m.CpuSensorSource, $m.CpuTemp, $m.CpuPower, $m.CpuVolt, $m.PptPct, $m.TdcPct, $m.CpuTdcA, $m.EdcPct, $m.CpuEdcA, $m.GpuTemp, $m.GpuPower, $m.HasNvml, $m.GpuFromLhm)
        $rec = New-Object TuneKit.BuiltinRecorder $m, $true
        $rec.Start(); Start-Sleep 4
        $f = $rec.Stop((Join-Path $DataDir 'sensortest-session.csv'))
        S "Запись: строк $($rec.Rows), файл $f"
        if ($f) { try { S ("Анализ записи:`r`n" + (Analyze-HwinfoCsv $f $null)) } catch { S "Анализ: СБОЙ $($_.Exception.Message)" } }
        $m.Stop()
        S ("Все датчики библиотеки:`r`n" + [TuneKit.LhmSensors]::Report())
        [TuneKit.LhmSensors]::Stop()
    }
    [IO.File]::WriteAllText($slog, $out.ToString(), (New-Object Text.UTF8Encoding $true))
    exit
}

if ($ApplyRecommended) {
    $alog = Join-Path $DataDir ("apply-{0}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
    function Write-ApplyLog([string]$s) { Add-Content -Path $alog -Value ("{0:HH:mm:ss}  {1}" -f (Get-Date), $s) -Encoding UTF8 }
    try {
        Write-ApplyLog "Старт. Администратор: $IsAdmin"
        if (-not $IsAdmin) { Write-ApplyLog 'Нет прав администратора — отмена.'; exit 1 }
        $script:Info = Get-SystemInfo
        $all = @(Get-OptItems $script:Info)
        $sel = @($all | Where-Object { -not $_.Done -and ($_.Apply -or $_.Job) -and (Get-InitialCheck (Get-ChoiceKey 'opt' $_.Title) ([bool]$_.Default)) })
        Write-ApplyLog "Выбрано рекомендуемых пунктов: $($sel.Count)"
        foreach ($t in $sel) { Write-ApplyLog "  • $($t.Title)" }
        $script:Backup = New-Object System.Collections.Generic.List[object]
        Write-ApplyLog (New-SafetyRestorePoint 'оптимизация Windows')
        $quick = @($sel | Where-Object { $_.Apply }); $job = @($sel | Where-Object { $_.Job })
        if ($quick) { foreach ($m in (Invoke-OptQuick $quick)) { Write-ApplyLog $m }; Write-ApplyLog "Резервная копия: $(Save-Backup)" }
        if ($job) {
            $olog = Join-Path $DataDir ("optimize-{0}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
            $js = New-OptJobScript $job $olog
            Write-ApplyLog "Фоновое задание запущено, лог: $olog"
            Start-Process powershell.exe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-File', "`"$js`"") -WindowStyle Hidden
        }
        Write-ApplyLog 'Быстрые пункты применены.'
    }
    catch { Write-ApplyLog "СБОЙ: $($_.Exception.Message)" }
    exit
}

if ($SelfTest) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $script:Info = Get-SystemInfo
    "== Анализ ($([math]::Round($sw.Elapsed.TotalSeconds,1)) с) ==`n$(Format-Info $script:Info)`n"
    "== Рекомендации ==`n$(Format-Recs (Get-Recommendations $script:Info))"
    "== Настройки (что предложено) =="
    foreach ($t in (Get-Tweaks $script:Info)) { "  [$(if ($t.Default) {'x'} else {' '})] $($t.Title) | $(if ($t.Kind -eq 'power') {"сейчас: $($t.Current) $($t.State) | планы: $(($t.Plans | % Name) -join ', ') | "})$($t.Detail)$(if ($t.Kind -eq 'irq') {" → CPU $($t.Cpu)"})" }
    "`n== Оптимизация (что предложено) =="
    $sw2 = [Diagnostics.Stopwatch]::StartNew(); $oi = @(Get-OptItems $script:Info)
    "  пунктов: $($oi.Count), построено за $([math]::Round($sw2.Elapsed.TotalSeconds,1)) с"
    foreach ($t in $oi) {
        "  [$(if ($t.Done) {'✔'} elseif ($t.Default) {'x'} else {' '})] $($t.Title)$(if ($t.Job) {"  (фон: $($t.Job))"})$(if ($t.Status) {"  — $($t.Status)"})"
        foreach ($p in @($t.Pending)) { if ($p) { "        · $p" } } }
    $jt = New-OptJobScript $oi (Join-Path $DataDir 'selftest-job.log')
    $perr = $null; [void][Management.Automation.Language.Parser]::ParseFile($jt, [ref]$null, [ref]$perr)
    "  скрипт фонового задания: $(if ($perr.Count) {"ОШИБКИ РАЗБОРА: $($perr | % Message)"} else {'синтаксис OK'})"
    Remove-Item $jt -ErrorAction SilentlyContinue
    "`n== BIOS ==`n$(New-BiosGuide $script:Info)`n"
    "== Тест ЦП по ядрам (2 ядра × 3 с) =="
    $script:TestStart = Get-Date
    $fc = @(Get-CoreFirstCpus $script:Info); $sel = @($fc | Select-Object -Skip 2 -First 2); if (-not $sel.Count) { $sel = @($fc | Select-Object -First 1) }; $script:Cpu.StartPerCore([int[]]$sel, 3, 1)
    while ($script:Cpu.Running) { Start-Sleep -Milliseconds 300 }
    $script:Cpu.TakeLog(); Get-CpuTestSummary
    "MHz (perf counter, _Total): $(Get-CpuMHz '_Total')"
    "`n== Тест всех ядер (0.1 мин) =="
    $script:TestStart = Get-Date
    $script:Cpu.StartAll(0.1)
    while ($script:Cpu.Running) { Start-Sleep -Milliseconds 300 }
    $script:Cpu.TakeLog(); Get-CpuTestSummary
    "`n== Тест памяти (512 МБ × 1) =="
    $script:Mem.Start(512, 1)
    while ($script:Mem.Running) { Start-Sleep -Milliseconds 300 }
    $script:Mem.TakeLog(); "ошибок: $($script:Mem.Errors)"
    $csv = Get-ChildItem ([Environment]::GetFolderPath('Desktop')) -Filter *.csv -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($csv) { "`n== Игровая сессия: $($csv.Name) ==`n$(Analyze-HwinfoCsv $csv.FullName $script:Info)" }
    "`n== Отчёт: $(New-HtmlReport)"
    "Всего: $([math]::Round($sw.Elapsed.TotalSeconds,1)) с"
    return
}

# =====================================================================
#  Окно
# =====================================================================
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms

[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="TuneKit — анализ, тесты и настройка ПК для игр" Width="1180" Height="820"
        WindowStartupLocation="CenterScreen" FontFamily="Segoe UI" FontSize="13" Background="#101217" Foreground="#E6E8EC" MinWidth="980" MinHeight="640">
  <Window.Resources>
    <SolidColorBrush x:Key="Bg" Color="#14161B"/>
    <SolidColorBrush x:Key="Card" Color="#1D2027"/>
    <SolidColorBrush x:Key="Line" Color="#2E333D"/>
    <SolidColorBrush x:Key="Txt" Color="#E6E8EC"/>
    <SolidColorBrush x:Key="Muted" Color="#9AA3AF"/>
    <SolidColorBrush x:Key="Accent" Color="#3B82F6"/>
    <Style TargetType="CheckBox"><Setter Property="Foreground" Value="#E6E8EC"/><Setter Property="Margin" Value="0,1"/></Style>
    <Style TargetType="ToolTip"><Setter Property="Background" Value="#252A33"/><Setter Property="Foreground" Value="#E6E8EC"/><Setter Property="BorderBrush" Value="#3A4050"/></Style>
    <Style TargetType="Button">
      <Setter Property="Foreground" Value="#E6E8EC"/><Setter Property="Padding" Value="14,6"/><Setter Property="Margin" Value="0,0,8,0"/><Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
        <Border x:Name="Bd" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="6" Padding="{TemplateBinding Padding}">
          <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsPressed" Value="True"><Setter TargetName="Bd" Property="Opacity" Value="0.8"/></Trigger>
          <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Bd" Property="Opacity" Value="0.45"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
      <Setter Property="Background" Value="#22262F"/><Setter Property="BorderBrush" Value="#343A46"/>
      <Style.Triggers>
        <Trigger Property="IsMouseOver" Value="True"><Setter Property="Background" Value="#2C313C"/><Setter Property="BorderBrush" Value="#3B82F6"/></Trigger>
      </Style.Triggers>
    </Style>
    <!-- главное действие вкладки -->
    <Style x:Key="Primary" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
      <Setter Property="Background" Value="#2563EB"/><Setter Property="BorderBrush" Value="#3B82F6"/><Setter Property="Foreground" Value="White"/>
      <Style.Triggers>
        <Trigger Property="IsMouseOver" Value="True"><Setter Property="Background" Value="#1D4ED8"/><Setter Property="BorderBrush" Value="#60A5FA"/></Trigger>
      </Style.Triggers>
    </Style>
    <!-- кнопки в шапке вкладки переносятся на новую строку, а не обрезаются -->
    <Style x:Key="Bar" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}"><Setter Property="Margin" Value="0,0,8,6"/></Style>
    <Style x:Key="BarPrimary" TargetType="Button" BasedOn="{StaticResource Primary}"><Setter Property="Margin" Value="0,0,8,6"/></Style>
    <Style TargetType="TextBox">
      <Setter Property="Background" Value="#181B21"/><Setter Property="Foreground" Value="#DDE1E7"/><Setter Property="BorderBrush" Value="#2E333D"/>
      <Setter Property="CaretBrush" Value="#E6E8EC"/><Setter Property="Padding" Value="6"/><Setter Property="SelectionBrush" Value="#3B82F6"/>
    </Style>
    <Style TargetType="GroupBox">
      <Setter Property="Margin" Value="0,0,0,8"/>
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="GroupBox">
        <Border Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="8" Padding="12,8">
          <StackPanel>
            <ContentPresenter ContentSource="Header" TextElement.FontWeight="SemiBold" TextElement.Foreground="#9AA3AF" Margin="0,0,0,6"/>
            <ContentPresenter/>
          </StackPanel>
        </Border>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType="ProgressBar"><Setter Property="Background" Value="#2A2F3A"/><Setter Property="Foreground" Value="#3B82F6"/><Setter Property="BorderThickness" Value="0"/></Style>
    <Style TargetType="StatusBar"><Setter Property="Background" Value="#1D2027"/><Setter Property="Foreground" Value="#9AA3AF"/></Style>
    <Style TargetType="TabControl">
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TabControl">
        <DockPanel>
          <Border DockPanel.Dock="Left" Width="218" Background="#14161C" BorderBrush="#232833" BorderThickness="0,0,1,0">
            <StackPanel IsItemsHost="True" Margin="8,10,8,8"/>
          </Border>
          <ContentPresenter ContentSource="SelectedContent" Margin="10,8,8,4"/>
        </DockPanel>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType="TabItem">
      <Setter Property="Foreground" Value="#9AA3AF"/><Setter Property="FontSize" Value="13.5"/>
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TabItem">
        <Border x:Name="Bd" Background="Transparent" CornerRadius="6" Padding="10,8" Margin="0,1" Cursor="Hand">
          <StackPanel Orientation="Horizontal">
            <TextBlock x:Name="Ic" Text="{TemplateBinding Tag}" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="15" Width="24" VerticalAlignment="Center" Foreground="#6B7380"/>
            <ContentPresenter ContentSource="Header" VerticalAlignment="Center" Margin="4,0,0,0"/>
          </StackPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="Background" Value="#1A1E26"/><Setter Property="Foreground" Value="#E6E8EC"/></Trigger>
          <Trigger Property="IsSelected" Value="True"><Setter TargetName="Bd" Property="Background" Value="#1E2A44"/><Setter TargetName="Ic" Property="Foreground" Value="#60A5FA"/><Setter Property="Foreground" Value="#FFFFFF"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType="ComboBox">
      <Setter Property="Margin" Value="6,0,12,0"/><Setter Property="Width" Value="64"/><Setter Property="Foreground" Value="#E6E8EC"/>
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBox">
        <Grid>
          <ToggleButton Focusable="False" ClickMode="Press" IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
            <ToggleButton.Template><ControlTemplate TargetType="ToggleButton">
              <Border x:Name="Bd" Background="#2A2F3A" BorderBrush="#3A4050" BorderThickness="1" CornerRadius="5">
                <Path HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,9,0" Data="M0,0 L4,4 L8,0" Stroke="#9AA3AF" StrokeThickness="1.6"/>
              </Border>
              <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="BorderBrush" Value="#3B82F6"/></Trigger></ControlTemplate.Triggers>
            </ControlTemplate></ToggleButton.Template>
          </ToggleButton>
          <ContentPresenter IsHitTestVisible="False" Margin="9,5,26,5" VerticalAlignment="Center" Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"/>
          <Popup IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True" Focusable="False" PopupAnimation="Fade">
            <Border Background="#232832" BorderBrush="#3A4050" BorderThickness="1" CornerRadius="5" Margin="0,2,0,0" MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}" MaxHeight="340">
              <ScrollViewer><ItemsPresenter/></ScrollViewer>
            </Border>
          </Popup>
        </Grid>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType="ComboBoxItem">
      <Setter Property="Foreground" Value="#E6E8EC"/>
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBoxItem">
        <Border x:Name="Bd" Background="Transparent" Padding="9,5"><ContentPresenter/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Bd" Property="Background" Value="#2563EB"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType="ScrollBar">
      <Setter Property="Width" Value="10"/><Setter Property="MinWidth" Value="10"/><Setter Property="Background" Value="Transparent"/>
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar">
        <Track x:Name="PART_Track" IsDirectionReversed="True">
          <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#3A4050" CornerRadius="4" Margin="2"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        </Track>
      </ControlTemplate></Setter.Value></Setter>
      <Style.Triggers>
        <Trigger Property="Orientation" Value="Horizontal">
          <Setter Property="Width" Value="Auto"/><Setter Property="MinWidth" Value="0"/><Setter Property="Height" Value="10"/><Setter Property="MinHeight" Value="10"/>
          <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar">
            <Track x:Name="PART_Track" IsDirectionReversed="False">
              <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#3A4050" CornerRadius="4" Margin="2"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
            </Track>
          </ControlTemplate></Setter.Value></Setter>
        </Trigger>
      </Style.Triggers>
    </Style>
  </Window.Resources>
  <DockPanel>
    <Border DockPanel.Dock="Top" Background="#14161C" BorderBrush="#232833" BorderThickness="0,0,0,1" Padding="14,8">
      <DockPanel>
        <Border DockPanel.Dock="Left" Width="24" Height="24" CornerRadius="6" Background="#3B82F6" VerticalAlignment="Center">
          <TextBlock Text="TK" FontWeight="SemiBold" FontSize="11" Foreground="White" HorizontalAlignment="Center" VerticalAlignment="Center"/>
        </Border>
        <TextBlock DockPanel.Dock="Left" Text="TuneKit" FontWeight="SemiBold" FontSize="14" Margin="10,0,6,0" VerticalAlignment="Center"/>
        <TextBlock x:Name="TxtVer" DockPanel.Dock="Left" Foreground="#6B7380" VerticalAlignment="Center"/>
        <TextBlock x:Name="TxtHead" DockPanel.Dock="Right" Foreground="#6B7380" VerticalAlignment="Center" Margin="12,0,0,0"/>
        <Border x:Name="UpdBar" DockPanel.Dock="Right" Visibility="Collapsed" Background="#13301F" BorderBrush="#24553A" BorderThickness="1" CornerRadius="6" Padding="10,3">
          <StackPanel Orientation="Horizontal">
            <TextBlock Text="&#xE896;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" Foreground="#7BD69B" VerticalAlignment="Center" Margin="0,0,8,0"/>
            <TextBlock x:Name="TxtUpd" Foreground="#7BD69B" VerticalAlignment="Center"/>
            <Button x:Name="BtnUpd" Content="Перезапустить и обновить" Padding="10,3" Margin="12,0,0,0"/>
          </StackPanel>
        </Border>
        <Grid/>
      </DockPanel>
    </Border>
    <StatusBar DockPanel.Dock="Bottom"><TextBlock x:Name="Status" Text="Нажмите «Сканировать систему»."/></StatusBar>
    <TabControl x:Name="Tabs">
      <TabItem Header="Датчики" Tag="&#xE9D9;">
        <ScrollViewer VerticalScrollBarVisibility="Auto">
          <StackPanel Margin="4,4,4,8">
            <StackPanel Margin="6,0,0,8">
              <TextBlock Text="Датчики" FontSize="20" FontWeight="SemiBold"/>
              <TextBlock Text="Процессор, видеокарта, память, сеть и диски в реальном времени. Чего нельзя измерить — «—»." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
            </StackPanel>
            <UniformGrid x:Name="GaugeGrid" Columns="6" Rows="1"/>
            <Grid Margin="0,6,0,0">
              <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
              <Border Grid.Column="0" Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="12,10" Margin="5">
                <DockPanel>
                  <DockPanel DockPanel.Dock="Top" Margin="0,0,0,6">
                    <TextBlock Text="Загрузка, % — 2 минуты" Foreground="#9AA3AF" FontWeight="SemiBold"/>
                    <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                      <Ellipse Width="9" Height="9" Fill="#4F9DFF" Margin="0,0,5,0"/><TextBlock Text="ЦП" Foreground="#9AA3AF" Margin="0,0,12,0"/>
                      <Ellipse Width="9" Height="9" Fill="#34D399" Margin="0,0,5,0"/><TextBlock Text="ГП" Foreground="#9AA3AF"/>
                    </StackPanel>
                  </DockPanel>
                  <Canvas x:Name="ChartLoad" Height="130" ClipToBounds="True"/>
                </DockPanel>
              </Border>
              <Border Grid.Column="1" Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="12,10" Margin="5">
                <DockPanel>
                  <DockPanel DockPanel.Dock="Top" Margin="0,0,0,6">
                    <TextBlock x:Name="ChartTempTitle" Text="Температура, °C — 2 минуты" Foreground="#9AA3AF" FontWeight="SemiBold"/>
                    <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                      <Ellipse Width="9" Height="9" Fill="#F59E0B" Margin="0,0,5,0"/><TextBlock Text="ЦП" Foreground="#9AA3AF" Margin="0,0,12,0"/>
                      <Ellipse Width="9" Height="9" Fill="#F472B6" Margin="0,0,5,0"/><TextBlock Text="ГП" Foreground="#9AA3AF"/>
                    </StackPanel>
                  </DockPanel>
                  <Canvas x:Name="ChartTemp" Height="130" ClipToBounds="True"/>
                </DockPanel>
              </Border>
            </Grid>
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width="3*"/><ColumnDefinition Width="2*"/></Grid.ColumnDefinitions>
              <Border Grid.Column="0" Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="12,10" Margin="5">
                <DockPanel>
                  <TextBlock DockPanel.Dock="Top" Text="Потоки процессора — загрузка и закреплённые прерывания" Foreground="#9AA3AF" FontWeight="SemiBold" Margin="0,0,0,8"/>
                  <UniformGrid x:Name="CoreGrid" Rows="1"/>
                </DockPanel>
              </Border>
              <Border Grid.Column="1" Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="12,10" Margin="5">
                <DockPanel>
                  <TextBlock DockPanel.Dock="Top" Text="Подробно" Foreground="#9AA3AF" FontWeight="SemiBold" Margin="0,0,0,6"/>
                  <Grid x:Name="DetailGrid"><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition/></Grid.ColumnDefinitions></Grid>
                </DockPanel>
              </Border>
            </Grid>
            <Border Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="12,8" Margin="5,4,5,4">
              <DockPanel>
                <Button x:Name="BtnRec" DockPanel.Dock="Left" Content="● Записать игровую сессию" Margin="0,0,12,0"/>
                <TextBlock x:Name="TxtRec2" VerticalAlignment="Center" TextWrapping="Wrap" Foreground="#9AA3AF" Text="Запустите запись, поиграйте 20–60 минут, нажмите «Остановить» — TuneKit сохранит лог датчиков и сам найдёт узкое место (лимиты мощности, температуры, загрузка ГП)."/>
              </DockPanel>
            </Border>
            <Border x:Name="HwHint" Background="#262B1F" BorderBrush="#4D5A2E" BorderThickness="1" CornerRadius="8" Padding="12,8" Margin="5,4,5,0">
              <DockPanel>
                <Button x:Name="BtnHwinfo" DockPanel.Dock="Right" Content="Показать все датчики" Margin="10,0,0,0"/>
                <TextBlock x:Name="TxtHwHint" TextWrapping="Wrap" VerticalAlignment="Center" Foreground="#D9E3B8" Text=""/>
              </DockPanel>
            </Border>
          </StackPanel>
        </ScrollViewer>
      </TabItem>
      <TabItem Header="1. Анализ" Tag="&#xE721;">
        <DockPanel Margin="8">
          <StackPanel DockPanel.Dock="Top" Margin="2,0,0,12">
            <TextBlock Text="Анализ системы" FontSize="20" FontWeight="SemiBold"/>
            <TextBlock Text="Процессор, плата и BIOS, память, видеокарта, диски и настройки Windows. Справа — что исправить." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
            <WrapPanel Margin="0,10,0,0">
              <Button x:Name="BtnScan" Content="Сканировать систему" Style="{StaticResource BarPrimary}"/>
              <Button x:Name="BtnReport" Content="Сохранить отчёт (HTML)" Style="{StaticResource Bar}"/>
            </WrapPanel>
          </StackPanel>
          <Grid>
            <Grid.ColumnDefinitions><ColumnDefinition Width="3*"/><ColumnDefinition Width="2*"/></Grid.ColumnDefinitions>
            <TextBox x:Name="TxtInfo" Grid.Column="0" IsReadOnly="True" FontFamily="Consolas" FontSize="12" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Auto" Margin="0,0,4,0"/>
            <TextBox x:Name="TxtRec" Grid.Column="1" IsReadOnly="True" TextWrapping="Wrap" VerticalScrollBarVisibility="Auto" Margin="4,0,0,0"/>
          </Grid>
        </DockPanel>
      </TabItem>
      <TabItem Header="2. Тесты" Tag="&#xE945;">
        <DockPanel Margin="8">
          <StackPanel DockPanel.Dock="Top" Margin="2,0,0,12">
            <TextBlock Text="Тесты стабильности" FontSize="20" FontWeight="SemiBold"/>
            <TextBlock Text="Процессор (проверка PBO и Curve Optimizer), быстрая проверка памяти и разбор лога игры." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
          </StackPanel>
          <StackPanel DockPanel.Dock="Top">
            <GroupBox Header="Процессор (проверка PBO и Curve Optimizer)">
              <StackPanel>
                <WrapPanel Margin="0,2">
                  <TextBlock Text="Все ядра, минут:" VerticalAlignment="Center"/>
                  <ComboBox x:Name="CmbCpuMin" SelectedIndex="1"><ComboBoxItem>5</ComboBoxItem><ComboBoxItem>10</ComboBoxItem><ComboBoxItem>30</ComboBoxItem><ComboBoxItem>60</ComboBoxItem></ComboBox>
                  <Button x:Name="BtnCpuAll" Content="Тест всех ядер" Style="{StaticResource Primary}"/>
                </WrapPanel>
                <WrapPanel Margin="0,6,0,2">
                  <TextBlock Text="По одному ядру, секунд на ядро:" VerticalAlignment="Center"/>
                  <ComboBox x:Name="CmbCoreSec" SelectedIndex="1"><ComboBoxItem>30</ComboBoxItem><ComboBoxItem>60</ComboBoxItem><ComboBoxItem>180</ComboBoxItem><ComboBoxItem>600</ComboBoxItem></ComboBox>
                  <TextBlock Text="циклов:" VerticalAlignment="Center"/>
                  <ComboBox x:Name="CmbCoreLoops" SelectedIndex="0"><ComboBoxItem>1</ComboBoxItem><ComboBoxItem>3</ComboBoxItem><ComboBoxItem>10</ComboBoxItem></ComboBox>
                  <Button x:Name="BtnCpuCore" Content="Тест по ядрам (Curve Optimizer)" Style="{StaticResource Primary}"/>
                </WrapPanel>
              </StackPanel>
            </GroupBox>
            <GroupBox Header="Оперативная память (быстрая проверка; полная — TestMem5)">
              <WrapPanel>
                <TextBlock Text="Объём, % от свободной:" VerticalAlignment="Center"/>
                <ComboBox x:Name="CmbMemPct" SelectedIndex="1"><ComboBoxItem>50</ComboBoxItem><ComboBoxItem>75</ComboBoxItem><ComboBoxItem>85</ComboBoxItem></ComboBox>
                <TextBlock Text="проходов:" VerticalAlignment="Center"/>
                <ComboBox x:Name="CmbMemPass" SelectedIndex="1"><ComboBoxItem>1</ComboBoxItem><ComboBoxItem>5</ComboBoxItem><ComboBoxItem>20</ComboBoxItem><ComboBoxItem>100</ComboBoxItem></ComboBox>
                <Button x:Name="BtnMem" Content="Тест памяти" Style="{StaticResource Primary}"/>
              </WrapPanel>
            </GroupBox>
            <GroupBox Header="Лог игровой сессии (CSV) — поиск узкого места">
              <WrapPanel><Button x:Name="BtnCsv" Content="Открыть сохранённую сессию…"/></WrapPanel>
            </GroupBox>
            <WrapPanel Margin="0,4,0,8">
              <Button x:Name="BtnStop" Content="Остановить тест" IsEnabled="False" Style="{StaticResource Bar}"/>
              <ProgressBar x:Name="Prog" Width="300" Height="18" Maximum="1" Margin="0,0,0,6"/>
              <TextBlock x:Name="TxtLive" VerticalAlignment="Center" TextWrapping="Wrap" Margin="10,0,0,6"/>
            </WrapPanel>
          </StackPanel>
          <TextBox x:Name="TxtTest" IsReadOnly="True" FontFamily="Consolas" FontSize="12" TextWrapping="Wrap" VerticalScrollBarVisibility="Auto"/>
        </DockPanel>
      </TabItem>
      <TabItem Header="3. Память" Tag="&#xE950;">
        <DockPanel Margin="4,4,4,0">
          <StackPanel DockPanel.Dock="Top" Margin="6,4,0,8">
            <TextBlock Text="Память" FontSize="20" FontWeight="SemiBold"/>
            <TextBlock Text="Тайминги (ZenTimings, только Ryzen), тест стабильности TestMem5 и подсказки, что улучшить." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
            <WrapPanel Margin="0,10,0,0">
              <Button x:Name="BtnZenRead" Content="Считать тайминги" Style="{StaticResource BarPrimary}"/>
              <Button x:Name="BtnZenOpen" Content="Открыть ZenTimings" Style="{StaticResource Bar}"/>
            </WrapPanel>
          </StackPanel>
        <ScrollViewer VerticalScrollBarVisibility="Auto">
          <Grid Margin="0,0,0,8">
            <Grid.ColumnDefinitions><ColumnDefinition Width="3*"/><ColumnDefinition Width="2*"/></Grid.ColumnDefinitions>
            <StackPanel Grid.Column="0">
              <Border Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="14,12" Margin="5">
                <StackPanel>
                  <TextBlock Text="Тайминги памяти — ZenTimings" FontSize="15" FontWeight="SemiBold" TextWrapping="Wrap" Margin="0,0,0,8"/>
                  <TextBlock x:Name="TxtZenHead" Foreground="#9AA3AF" TextWrapping="Wrap" Text="Нажмите «Считать тайминги»: TuneKit сам откроет ZenTimings, прочитает значения и закроет его (10–40 секунд)."/>
                  <WrapPanel x:Name="PanelZen" Margin="0,8,0,0"/>
                </StackPanel>
              </Border>
              <Border Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="14,12" Margin="5">
                <StackPanel>
                  <TextBlock Text="Что можно улучшить" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,6"/>
                  <TextBlock x:Name="TxtZenNotes" TextWrapping="Wrap" LineHeight="21" Text="Появится после чтения таймингов."/>
                </StackPanel>
              </Border>
            </StackPanel>
            <StackPanel Grid.Column="1">
              <Border Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="14,12" Margin="5">
                <StackPanel>
                  <TextBlock Text="Тест стабильности — TestMem5" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,8"/>
                  <DockPanel Margin="0,0,0,8">
                    <TextBlock Text="Конфиг:" VerticalAlignment="Center" Foreground="#9AA3AF"/>
                    <ComboBox x:Name="CmbTm5" Width="Auto" Margin="8,0,0,0"/>
                  </DockPanel>
                  <WrapPanel Margin="0,0,0,4">
                    <Button x:Name="BtnTm5Start" Content="▶ Запустить тест" Style="{StaticResource BarPrimary}"/>
                    <Button x:Name="BtnTm5Stop" Content="■ Остановить" IsEnabled="False" Style="{StaticResource Bar}"/>
                  </WrapPanel>
                  <UniformGrid Columns="3" Margin="0,0,0,4">
                    <StackPanel Margin="0,0,0,8"><TextBlock Text="Прошло" Foreground="#9AA3AF" FontSize="12"/><TextBlock x:Name="TmElapsed" Text="—" FontSize="22" FontWeight="SemiBold"/></StackPanel>
                    <StackPanel><TextBlock Text="Осталось" Foreground="#9AA3AF" FontSize="12"/><TextBlock x:Name="TmRemain" Text="—" FontSize="22" FontWeight="SemiBold"/></StackPanel>
                    <StackPanel><TextBlock Text="Ошибок" Foreground="#9AA3AF" FontSize="12"/><TextBlock x:Name="TmErrors" Text="—" FontSize="22" FontWeight="SemiBold"/></StackPanel>
                    <StackPanel><TextBlock Text="Цикл" Foreground="#9AA3AF" FontSize="12"/><TextBlock x:Name="TmCycle" Text="—" FontSize="16"/></StackPanel>
                    <StackPanel><TextBlock Text="Тест" Foreground="#9AA3AF" FontSize="12"/><TextBlock x:Name="TmTest" Text="—" FontSize="16"/></StackPanel>
                    <StackPanel><TextBlock Text="Объём" Foreground="#9AA3AF" FontSize="12"/><TextBlock x:Name="TmMB" Text="—" FontSize="16"/></StackPanel>
                  </UniformGrid>
                  <ProgressBar x:Name="TmProg" Height="8" Maximum="1" Margin="0,2,0,8"/>
                  <TextBlock x:Name="TxtTm5State" TextWrapping="Wrap" Foreground="#9AA3AF" Text="Перед тестом закройте игры и браузер. Extreme @ anta777 — 3 цикла, около 1,5 часа для 32 ГБ."/>
                  <TextBox x:Name="TxtTm5Log" Height="110" Margin="0,8,0,0" IsReadOnly="True" FontFamily="Consolas" FontSize="11.5" TextWrapping="Wrap" VerticalScrollBarVisibility="Auto"/>
                </StackPanel>
              </Border>
              <Border Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="14,12" Margin="5">
                <StackPanel>
                  <TextBlock Text="История тестов памяти" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,6"/>
                  <TextBlock x:Name="TxtMemHist" TextWrapping="Wrap" LineHeight="20" Foreground="#C9CED6" Text="Пока пусто."/>
                </StackPanel>
              </Border>
            </StackPanel>
          </Grid>
        </ScrollViewer>
        </DockPanel>
      </TabItem>
      <TabItem Header="4. Настройка Windows" Tag="&#xE770;">
        <DockPanel Margin="8">
          <StackPanel DockPanel.Dock="Top" Margin="2,0,0,12">
            <TextBlock Text="Настройка Windows" FontSize="20" FontWeight="SemiBold"/>
            <TextBlock Text="Отметьте, что изменить. Перед применением создаётся точка восстановления Windows и резервная копия всех значений — кнопка «Откатить» вернёт как было. Большинство изменений вступает в силу после перезагрузки. Прерывания: CPU 0 не выбирайте — он занят системой; видеокарта и USB — на разных физических ядрах." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
            <WrapPanel Margin="0,10,0,0">
              <Button x:Name="BtnApply" Content="Применить отмеченное" Style="{StaticResource BarPrimary}"/>
              <Button x:Name="BtnUndo" Content="Откатить последнее применение" Style="{StaticResource Bar}"/>
            </WrapPanel>
          </StackPanel>
          <TextBox x:Name="TxtApply" DockPanel.Dock="Bottom" Height="120" IsReadOnly="True" TextWrapping="Wrap" VerticalScrollBarVisibility="Auto" Margin="0,8,0,0"/>
          <ScrollViewer VerticalScrollBarVisibility="Auto"><StackPanel x:Name="PanelTweaks"/></ScrollViewer>
        </DockPanel>
      </TabItem>
      <TabItem Header="5. Оптимизация" Tag="&#xEC4A;">
        <DockPanel Margin="8">
          <StackPanel DockPanel.Dock="Top" Margin="2,0,0,12">
            <TextBlock Text="Оптимизация" FontSize="20" FontWeight="SemiBold"/>
            <TextBlock Text="Телеметрия, службы, фоновые задачи, автозагрузка, проверка Windows (SFC/DISM), очистка диска, удаление встроенного мусора. Отмечено рекомендуемое. Перед выполнением — точка восстановления и резервная копия: всё, кроме очистки и удаления приложений, откатывается кнопкой «Откатить». Проверка и очистка идут в фоне — окно можно не закрывать." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
            <WrapPanel Margin="0,10,0,0">
              <Button x:Name="BtnOptApply" Content="Выполнить отмеченное" Style="{StaticResource BarPrimary}"/>
              <Button x:Name="BtnOptUndo" Content="Откатить последнее применение" Style="{StaticResource Bar}"/>
              <Button x:Name="BtnOptRec" Content="Отметить рекомендуемое" Style="{StaticResource Bar}"/>
              <Button x:Name="BtnOptNone" Content="Снять все" Style="{StaticResource Bar}"/>
              <TextBlock x:Name="TxtOptCount" VerticalAlignment="Center" Foreground="#8B93A1" Margin="4,0,12,6"/>
              <TextBlock x:Name="TxtOptJob" VerticalAlignment="Center" Foreground="#8B93A1" Margin="0,0,0,6"/>
            </WrapPanel>
          </StackPanel>
          <TextBox x:Name="TxtOpt" DockPanel.Dock="Bottom" Height="170" IsReadOnly="True" FontFamily="Consolas" FontSize="12" TextWrapping="Wrap" VerticalScrollBarVisibility="Auto" Margin="0,8,0,0"/>
          <ScrollViewer VerticalScrollBarVisibility="Auto"><StackPanel x:Name="PanelOpt"/></ScrollViewer>
        </DockPanel>
      </TabItem>
      <TabItem Header="6. BIOS" Tag="&#xE90F;">
        <DockPanel Margin="8">
          <StackPanel DockPanel.Dock="Top" Margin="2,0,0,12">
            <TextBlock Text="BIOS" FontSize="20" FontWeight="SemiBold"/>
            <TextBlock Text="Пошаговая инструкция под вашу плату и процессор: XMP/EXPO, PBO, Curve Optimizer, Resizable BAR." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
            <WrapPanel Margin="0,10,0,0">
              <Button x:Name="BtnBiosSave" Content="Сохранить инструкцию в файл" Style="{StaticResource Bar}"/>
            </WrapPanel>
          </StackPanel>
          <TextBox x:Name="TxtBios" IsReadOnly="True" TextWrapping="Wrap" FontFamily="Consolas" FontSize="12.5" VerticalScrollBarVisibility="Auto"/>
        </DockPanel>
      </TabItem>
      <TabItem Header="7. Замеры" Tag="&#xE9D2;">
        <DockPanel Margin="8">
          <StackPanel DockPanel.Dock="Top" Margin="2,0,0,12">
            <TextBlock Text="Замеры до и после" FontSize="20" FontWeight="SemiBold"/>
            <TextBlock Text="Одинаковый тест до и после каждого шага: что изменилось и какой прирост." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
          </StackPanel>
          <Border DockPanel.Dock="Top" Background="#1D2027" BorderBrush="#2E333D" BorderThickness="1" CornerRadius="10" Padding="12,10" Margin="0,0,0,8">
            <StackPanel>
              <TextBlock TextWrapping="Wrap" Foreground="#AEB5C0" Text="Сделайте замер до любых изменений, затем после каждого шага (оптимизация Windows, ядра для прерываний, XMP, PBO/Curve Optimizer, тайминги памяти) — порядок любой. TuneKit прогонит одинаковый тест (~1,5 мин, каждый тест 3 раза), запомнит настройки системы и покажет прирост по каждому показателю и что именно поменялось. Разница меньше погрешности помечается «≈». Нагрузку в игре добавляет «Датчики» → «Записать игровую сессию»."/>
              <Grid Margin="0,10,0,0">
                <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
                <TextBlock Grid.Row="0" Grid.Column="0" Text="Этап:" VerticalAlignment="Center" Margin="0,0,8,0" Foreground="#8B93A1"/>
                <TextBox Grid.Row="0" Grid.Column="1" x:Name="TxtMeasName" VerticalContentAlignment="Center"/>
                <ComboBox Grid.Row="0" Grid.Column="2" x:Name="CmbMeasPreset" Width="200" Margin="8,0,0,0" ToolTip="Готовые названия этапов"/>
                <TextBlock Grid.Row="1" Grid.Column="0" Text="Заметка:" VerticalAlignment="Center" Margin="0,8,8,0" Foreground="#8B93A1"/>
                <TextBox Grid.Row="1" Grid.Column="1" x:Name="TxtMeasNote" VerticalContentAlignment="Center" Margin="0,8,0,0" ToolTip="Например: CO −15, PPT 120, tRFC 580 — то, что Windows не видит"/>
                <Button Grid.Row="1" Grid.Column="2" x:Name="BtnMeasure" Content="▶ Сделать замер (~1,5 мин)" Margin="8,8,0,0" Style="{StaticResource Primary}"/>
              </Grid>
              <ProgressBar x:Name="MeasProg" Height="6" Maximum="1" Margin="0,10,0,4"/>
              <TextBlock x:Name="TxtMeasState" TextWrapping="Wrap" Foreground="#9AA3AF" Text="Перед замером закройте игры, браузер и всё, что грузит процессор. Во время замера не пользуйтесь компьютером."/>
            </StackPanel>
          </Border>
          <ScrollViewer VerticalScrollBarVisibility="Auto">
            <StackPanel>
              <WrapPanel x:Name="PanelMeasLegend" Margin="2,0,0,8"/>
              <WrapPanel x:Name="PanelMeasCharts"/>
              <TextBlock x:Name="TxtMeasStagesHead" Visibility="Collapsed" Text="Этапы — что менялось и итог" FontWeight="SemiBold" FontSize="14" Margin="2,8,0,8"/>
              <StackPanel x:Name="PanelMeasStages"/>
            </StackPanel>
          </ScrollViewer>
        </DockPanel>
      </TabItem>
      <TabItem Header="Настройки" Tag="&#xE713;">
        <ScrollViewer VerticalScrollBarVisibility="Auto">
          <StackPanel Margin="4" MaxWidth="900" HorizontalAlignment="Left">
            <StackPanel Margin="2,0,0,12">
              <TextBlock Text="Настройки" FontSize="20" FontWeight="SemiBold"/>
              <TextBlock Text="Версия, обновления и встроенные датчики." TextWrapping="Wrap" Foreground="#8B93A1" Margin="0,3,0,0"/>
            </StackPanel>
            <GroupBox Header="Обновления">
              <StackPanel>
                <TextBlock x:Name="TxtAbout" TextWrapping="Wrap" Margin="0,0,0,8"/>
                <CheckBox x:Name="ChkAutoUpd" Content="Проверять и скачивать обновления автоматически (устанавливаются при закрытии TuneKit)" Margin="0,0,0,8"/>
                <WrapPanel>
                  <Button x:Name="BtnCheckUpd" Content="Проверить обновления" Style="{StaticResource BarPrimary}"/>
                  <Button x:Name="BtnReleases" Content="Страница выпусков на GitHub" Style="{StaticResource Bar}"/>
                </WrapPanel>
                <TextBlock x:Name="TxtUpdState" TextWrapping="Wrap" Foreground="#9AA3AF" Margin="0,8,0,0"/>
              </StackPanel>
            </GroupBox>
            <GroupBox Header="Встроенные датчики">
              <StackPanel>
                <TextBlock x:Name="TxtSensState" TextWrapping="Wrap" Margin="0,0,0,8"/>
                <WrapPanel>
                  <Button x:Name="BtnDriver" Content="Установить драйвер датчиков" Style="{StaticResource Bar}"/>
                  <Button x:Name="BtnSensReport" Content="Показать все датчики" Style="{StaticResource Bar}"/>
                </WrapPanel>
                <TextBox x:Name="TxtSensReport" Visibility="Collapsed" IsReadOnly="True" FontFamily="Consolas" FontSize="12" Height="260" Margin="0,8,0,0" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Auto"/>
              </StackPanel>
            </GroupBox>
          </StackPanel>
        </ScrollViewer>
      </TabItem>
    </TabControl>
  </DockPanel>
</Window>
'@

$win = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader $xaml))
# запуск из TuneKit.exe: значок окна из exe и своя кнопка на панели задач (не «Windows PowerShell»)
if ($env:TUNEKIT_EXE -and (Test-Path -LiteralPath $env:TUNEKIT_EXE)) {
    try {
        Add-Type -Namespace TuneKitUi -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string id);'
        [void][TuneKitUi.Shell]::SetCurrentProcessExplicitAppUserModelID('TuneKit.App')
        Add-Type -AssemblyName System.Drawing
        $ico = [Drawing.Icon]::ExtractAssociatedIcon($env:TUNEKIT_EXE)
        $win.Icon = [Windows.Interop.Imaging]::CreateBitmapSourceFromHIcon($ico.Handle, [Windows.Int32Rect]::Empty, [Windows.Media.Imaging.BitmapSizeOptions]::FromEmptyOptions())
    }
    catch { }
}
# Чёрная системная рамка окна (Windows 11; на Windows 10 — тёмная): DwmSetWindowAttribute
try {
    Add-Type -Namespace TuneKitUi -Name Dwm -MemberDefinition '[DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);'
    $win.Add_SourceInitialized({
            $h = (New-Object Windows.Interop.WindowInteropHelper $win).Handle
            foreach ($a in @(@(20, 1), @(19, 1), @(35, 0x000000), @(34, 0x000000), @(36, 0x00ECE8E6))) { $v = [int]$a[1]; [void][TuneKitUi.Dwm]::DwmSetWindowAttribute($h, $a[0], [ref]$v, 4) }
        })
}
catch { }
$ui = @{}
foreach ($n in 'Tabs', 'Status', 'BtnScan', 'BtnReport', 'TxtInfo', 'TxtRec', 'CmbCpuMin', 'BtnCpuAll', 'CmbCoreSec', 'CmbCoreLoops', 'BtnCpuCore', 'CmbMemPct', 'CmbMemPass', 'BtnMem', 'BtnCsv', 'BtnStop', 'Prog', 'TxtLive', 'TxtTest', 'PanelTweaks', 'BtnApply', 'BtnUndo', 'TxtApply', 'BtnBiosSave', 'TxtBios', 'BtnOptRec', 'BtnOptNone', 'TxtOptCount', 'BtnOptApply', 'BtnOptUndo', 'TxtOptJob', 'TxtOpt', 'PanelOpt', 'GaugeGrid', 'ChartLoad', 'ChartTemp', 'CoreGrid', 'DetailGrid', 'HwHint', 'TxtHwHint', 'BtnHwinfo', 'BtnRec', 'TxtRec2', 'BtnZenRead', 'BtnZenOpen', 'TxtZenHead', 'PanelZen', 'TxtZenNotes', 'CmbTm5', 'BtnTm5Start', 'BtnTm5Stop', 'TmElapsed', 'TmRemain', 'TmErrors', 'TmCycle', 'TmTest', 'TmMB', 'TmProg', 'TxtTm5State', 'TxtTm5Log', 'TxtMemHist', 'TxtMeasName', 'CmbMeasPreset', 'TxtMeasNote', 'BtnMeasure', 'MeasProg', 'TxtMeasState', 'PanelMeasLegend', 'PanelMeasCharts', 'PanelMeasStages', 'TxtMeasStagesHead', 'TxtVer', 'TxtHead', 'UpdBar', 'TxtUpd', 'BtnUpd', 'TxtAbout', 'ChkAutoUpd', 'BtnCheckUpd', 'BtnReleases', 'TxtUpdState', 'TxtSensState', 'BtnDriver', 'BtnSensReport', 'TxtSensReport') { $ui[$n] = $win.FindName($n) }
$script:TweakRows = @()

function Set-Status([string]$s) { $ui.Status.Text = $s; $win.Dispatcher.Invoke([Action] {}, [Windows.Threading.DispatcherPriority]::Background) }
function Add-TestLog([string]$s) { if (-not $s) { return }; [void]$script:TestLog.Append($s); $ui.TxtTest.AppendText($s); $ui.TxtTest.ScrollToEnd() }
function Get-ComboValue($c) { [double]$c.SelectedItem.Content }

function Build-TweaksPanel {
    $ui.PanelTweaks.Children.Clear()
    $script:TweakRows = @()
    $i = $script:Info
    $hdr1 = New-Object Windows.Controls.TextBlock; $hdr1.Text = 'Система'; $hdr1.FontWeight = 'Bold'; $hdr1.Margin = '0,0,0,4'; [void]$ui.PanelTweaks.Children.Add($hdr1)
    $irqHeaderAdded = $false
    foreach ($t in (Get-Tweaks $i)) {
        if ($t.Kind -eq 'irq' -and -not $irqHeaderAdded) {
            $h = New-Object Windows.Controls.TextBlock; $h.Text = 'Прерывания (на какой поток ЦП)'; $h.FontWeight = 'Bold'; $h.Margin = '0,12,0,4'; [void]$ui.PanelTweaks.Children.Add($h)
            $irqHeaderAdded = $true
        }
        $row = New-Object Windows.Controls.StackPanel; $row.Margin = '0,3,0,3'
        $line = New-Object Windows.Controls.StackPanel; $line.Orientation = 'Horizontal'
        $key = Get-ChoiceKey 'tweak' $(if ($t.Kind -eq 'power') { 'План питания' } else { $t.Title })
        $cb = New-Object Windows.Controls.CheckBox; $cb.Content = $t.Title; $cb.IsChecked = (Get-InitialCheck $key ([bool]$t.Default)); $cb.VerticalAlignment = 'Center'
        $cb.Tag = $key; $cb.Add_Click({ param($sender) Save-Choice $sender.Tag ([bool]$sender.IsChecked) })
        [void]$line.Children.Add($cb)
        $combo = $null
        if ($t.Kind -eq 'power') {
            $cb.Content = 'Сменить план питания на:'
            $combo = New-Object Windows.Controls.ComboBox; $combo.MinWidth = 420; $combo.Margin = '12,0,0,0'
            foreach ($pl in $t.Plans) {
                $nm = $pl.Name; if (@($t.Plans | Where-Object Name -eq $pl.Name).Count -gt 1) { $nm += " [$($pl.Guid.Substring(0, 8))]" }
                [void]$combo.Items.Add($(if ($pl.Guid -eq $t.CurGuid) { "$nm  (сейчас)" } else { $nm }))
            }
            $ix = 0; for ($k = 0; $k -lt $t.Plans.Count; $k++) { if ($t.Plans[$k].Guid -eq $t.Guid) { $ix = $k } }
            $combo.SelectedIndex = $ix
            $cbRef = $cb
            $combo.Add_SelectionChanged({ $cbRef.IsChecked = $true }.GetNewClosure())
            $cur = New-Object Windows.Controls.TextBlock; $cur.Margin = '0,0,0,4'; $cur.TextWrapping = 'Wrap'
            $r1 = New-Object Windows.Documents.Run 'Сейчас активен: '; $r2 = New-Object Windows.Documents.Run $t.Current; $r2.FontWeight = 'Bold'
            $r3 = New-Object Windows.Documents.Run ("   " + $t.State); $r3.Foreground = $(if ($t.State -like '✔*') { '#4ADE80' } else { '#FBBF24' })
            $cur.Inlines.Add($r1); $cur.Inlines.Add($r2); $cur.Inlines.Add($r3)
            [void]$row.Children.Add($cur)
            [void]$line.Children.Add($combo)
        }
        if ($t.Kind -eq 'irq') {
            $combo = New-Object Windows.Controls.ComboBox; $combo.Width = 150; $combo.Margin = '12,0,0,0'
            $nc = [math]::Min(64, $i.Threads)   # закрепление прерываний — только в группе процессоров 0
            for ($c = 0; $c -lt $nc; $c++) { [void]$combo.Items.Add((Format-Cpu $c $i)) }
            $combo.SelectedIndex = [math]::Min($t.Cpu, $nc - 1)
            [void]$line.Children.Add($combo)
        }
        $det = New-Object Windows.Controls.TextBlock; $det.Text = $t.Detail; $det.Foreground = '#8B93A1'; $det.Margin = '22,0,0,0'; $det.TextWrapping = 'Wrap'
        [void]$row.Children.Add($line); [void]$row.Children.Add($det)
        [void]$ui.PanelTweaks.Children.Add($row)
        $script:TweakRows += [pscustomobject]@{ Tweak = $t; Check = $cb; Combo = $combo }
    }
}

function Update-OptCount {
    $n = @($script:OptItems | Where-Object { $_.Check.IsChecked }).Count
    $done = @($script:OptItems | Where-Object { $_.Done }).Count
    $ui.TxtOptCount.Text = "  отмечено: $n,  уже сделано: $done,  всего пунктов: $(@($script:OptItems).Count)"
}

function Build-OptPanel {
    $ui.PanelOpt.Children.Clear()
    $script:OptItems = @(Get-OptItems $script:Info)
    $last = $null
    foreach ($t in $script:OptItems) {
        if ($t.Group -ne $last) {
            $h = New-Object Windows.Controls.TextBlock; $h.Text = $t.Group; $h.FontWeight = 'Bold'; $h.Margin = '0,12,0,4'; $h.TextWrapping = 'Wrap'
            [void]$ui.PanelOpt.Children.Add($h); $last = $t.Group
        }
        $row = New-Object Windows.Controls.StackPanel; $row.Margin = '0,2,0,2'
        $key = Get-ChoiceKey 'opt' $t.Title
        $cb = New-Object Windows.Controls.CheckBox; $cb.Content = $t.Title; $cb.IsChecked = (Get-InitialCheck $key ([bool]$t.Default)); $cb.Tag = $key
        if ($t.Done) { $cb.Content = "$($t.Title)     ✔ уже сделано"; $cb.IsChecked = $false; $cb.IsEnabled = $false; $cb.Foreground = '#4ADE80' }
        elseif ($t.Status) {
            $sp = New-Object Windows.Controls.StackPanel; $sp.Orientation = 'Horizontal'
            $tt = New-Object Windows.Controls.TextBlock; $tt.Text = $t.Title; [void]$sp.Children.Add($tt)
            $st = New-Object Windows.Controls.TextBlock; $st.Text = "     ● $($t.Status)"; $st.Foreground = '#FBBF24'; [void]$sp.Children.Add($st)
            $cb.Content = $sp
            if ($t.Pending -and $t.Pending.Count) { $cb.ToolTip = "Ещё не совпадает с нужным:`n" + (($t.Pending | Select-Object -First 25) -join "`n") }
        }
        $cb.Add_Click({ param($sender) Save-Choice $sender.Tag ([bool]$sender.IsChecked); Update-OptCount })
        [void]$row.Children.Add($cb)
        if ($t.Detail) {
            $d = New-Object Windows.Controls.TextBlock; $d.Text = $t.Detail; $d.Foreground = '#8B93A1'; $d.Margin = '22,0,0,0'; $d.TextWrapping = 'Wrap'
            [void]$row.Children.Add($d)
        }
        [void]$ui.PanelOpt.Children.Add($row)
        $t.Check = $cb
    }
    Update-OptCount
}

function Invoke-Scan {
    $win.Cursor = 'Wait'
    Set-Status 'Сканирование… (10–30 секунд)'
    try {
        $script:Info = Get-SystemInfo
        $ui.TxtInfo.Text = Format-Info $script:Info
        $ui.TxtRec.Text = Format-Recs (Get-Recommendations $script:Info)
        $ui.TxtBios.Text = New-BiosGuide $script:Info
        Build-TweaksPanel
        if ($script:Closing) { return }   # окно уже закрывают — не держим программу (и обновление) лишние секунды
        Set-Status 'Сканирование: службы, автозагрузка, приложения…'
        if ($script:Closing) { return }
        Build-OptPanel
        Update-IrqTags
        Set-Status "Готово: $(Get-Date -Format 'HH:mm:ss'). Рекомендации — справа, память — вкладка 3, настройки — 4, оптимизация — 5, BIOS — 6, замеры — 7."
    }
    catch { Set-Status "Ошибка сканирования: $($_.Exception.Message)" }
    finally { $win.Cursor = $null }
}

function Set-TestButtons([bool]$running) {
    foreach ($b in 'BtnCpuAll', 'BtnCpuCore', 'BtnMem', 'BtnScan', 'BtnApply', 'BtnUndo') { $ui[$b].IsEnabled = -not $running }
    $ui.BtnStop.IsEnabled = $running
}

$timer = New-Object Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(800)
$script:LastMhz = Get-Date
$timer.Add_Tick({
        $a = $script:ActiveTest
        if (-not $a) { return }
        if ($a -eq 'cpu') {
            $c = $script:Cpu
            Add-TestLog $c.TakeLog()
            $ui.Prog.Value = $c.Progress
            $left = [math]::Max(0, [int]($c.DurationSec * (1 - $c.Progress)))
            $cur = if ($c.Mode -eq 'core' -and $c.CurrentCpu -ge 0) { "сейчас $(Format-Cpu $c.CurrentCpu $script:Info), " } else { '' }
            if (((Get-Date) - $script:LastMhz).TotalSeconds -ge 4) {
                $inst = if ($c.Mode -eq 'core' -and $c.CurrentCpu -ge 0) { "0,$($c.CurrentCpu)" } else { '_Total' }
                $script:Mhz = Get-CpuMHz $inst; $script:LastMhz = Get-Date
            }
            $mz = if ($script:Mhz) { ", ≈$($script:Mhz) МГц" } else { '' }
            $ui.TxtLive.Text = "${cur}ошибок: $($c.Errors), осталось ~$([math]::Floor($left / 60)):$('{0:D2}' -f ($left % 60))$mz"
            if (-not $c.Running) {
                Add-TestLog $c.TakeLog()
                Add-TestLog ((Get-CpuTestSummary) + "`r`n`r`n")
                $script:ActiveTest = $null; Set-TestButtons $false
                if ($c.Mode -eq 'core' -and $script:Info) { Build-TweaksPanel }
                Set-Status 'Тест ЦП завершён.'
            }
        }
        elseif ($a -eq 'mem') {
            $m = $script:Mem
            Add-TestLog $m.TakeLog()
            $ui.Prog.Value = $m.Progress
            $ui.TxtLive.Text = "$($m.Phase), $($m.AllocatedMB) МБ, ошибок: $($m.Errors)"
            if (-not $m.Running) {
                Add-TestLog $m.TakeLog()
                $wh = Count-Events @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WHEA-Logger'; StartTime = $script:TestStart }
                $verdict = if ($m.Errors -gt 0 -or $wh -gt 0) { "НЕСТАБИЛЬНО: ошибок $($m.Errors), WHEA $wh. Ослабьте последнее изменение таймингов/частоты памяти или FCLK." } elseif ($m.StopRequested) { 'Тест остановлен досрочно.' } else { 'Ошибок нет. Это быстрая проверка — перед окончательным выводом прогоните TestMem5 (Extreme @ anta777, 3 цикла).' }
                Add-TestLog ("ИТОГ памяти: $($m.AllocatedMB) МБ, проходов $($m.Passes). $verdict`r`n`r`n")
                $script:ActiveTest = $null; Set-TestButtons $false
                Set-Status 'Тест памяти завершён.'
            }
        }
    })
$timer.Start()

$ui.BtnScan.Add_Click({ Invoke-Scan })
$ui.BtnReport.Add_Click({
        if (-not $script:Info) { Invoke-Scan }
        $f = New-HtmlReport; Set-Status "Отчёт сохранён: $f"; Start-Process $f
    })
$ui.BtnCpuAll.Add_Click({
        if (-not $script:Info) { Invoke-Scan }
        $min = Get-ComboValue $ui.CmbCpuMin
        $script:TestStart = Get-Date; $script:Mhz = $null
        Add-TestLog "=== Тест всех ядер, $min мин — $(Get-Date -Format 'dd.MM HH:mm') ===`r`n"
        $script:Cpu.StartAll($min); $script:ActiveTest = 'cpu'; Set-TestButtons $true
        Set-Status 'Идёт тест всех ядер. Следите за температурой на вкладке «Датчики». Не запускайте игры.'
    })
$ui.BtnCpuCore.Add_Click({
        if (-not $script:Info) { Invoke-Scan }
        $sec = Get-ComboValue $ui.CmbCoreSec; $loops = [int](Get-ComboValue $ui.CmbCoreLoops)
        $cpus = [int[]]@(Get-CoreFirstCpus $script:Info)
        $script:TestStart = Get-Date; $script:Mhz = $null
        Add-TestLog "=== Тест по ядрам: $($cpus.Count) ядер × $sec с × $loops — $(Get-Date -Format 'dd.MM HH:mm') ===`r`n"
        $script:Cpu.StartPerCore($cpus, $sec, $loops); $script:ActiveTest = 'cpu'; Set-TestButtons $true
        Set-Status 'Идёт тест по ядрам: одно ядро под нагрузкой, оно бустит на максимум — так ловится нестабильный Curve Optimizer.'
    })
$ui.BtnMem.Add_Click({
        if (-not $script:Info) { Invoke-Scan }
        if (-not [Environment]::Is64BitProcess) { Set-Status 'Нужен 64-битный PowerShell.'; return }
        $free = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1KB
        $mb = [long]($free * (Get-ComboValue $ui.CmbMemPct) / 100)
        $passes = [int](Get-ComboValue $ui.CmbMemPass)
        $script:TestStart = Get-Date
        Add-TestLog "=== Тест памяти: $mb МБ, проходов $passes — $(Get-Date -Format 'dd.MM HH:mm') ===`r`n"
        $script:Mem.Start($mb, $passes); $script:ActiveTest = 'mem'; Set-TestButtons $true
        Set-Status 'Идёт тест памяти. Закройте браузер и игры.'
    })
$ui.BtnStop.Add_Click({ $script:Cpu.StopRequested = $true; $script:Mem.StopRequested = $true; Set-Status 'Останавливаю…' })
$ui.BtnCsv.Add_Click({
        $dlg = New-Object System.Windows.Forms.OpenFileDialog
        $dlg.Filter = 'Лог игровой сессии (*.csv)|*.csv'; $dlg.Title = 'Выберите CSV-лог, записанный во время игры'; $dlg.InitialDirectory = $DataDir
        $dlg.InitialDirectory = [Environment]::GetFolderPath('Desktop')
        if ($dlg.ShowDialog() -eq 'OK') {
            Set-Status 'Анализ лога…'
            try { $script:LastCsv = Analyze-HwinfoCsv $dlg.FileName $script:Info; Add-TestLog "=== Игровая сессия ===`r`n$($script:LastCsv)`r`n`r`n"; try { Add-GameToLastMeasure $script:LastCsvStats } catch { }; Set-Status 'Лог проанализирован.' }
            catch { Set-Status "Не удалось прочитать лог: $($_.Exception.Message)" }
        }
    })
$ui.BtnApply.Add_Click({
        if (-not $script:Info) { Invoke-Scan; return }
        $sel = @()
        foreach ($r in $script:TweakRows) {
            if (-not $r.Check.IsChecked) { continue }
            if ($r.Tweak.Kind -eq 'power') {
                $pl = $r.Tweak.Plans[$r.Combo.SelectedIndex]
                if ($pl.Guid -eq $r.Tweak.CurGuid) { continue }
                $r.Tweak.Guid = $pl.Guid; $r.Tweak | Add-Member -NotePropertyName Target -NotePropertyValue $pl.Name -Force
            }
            elseif ($r.Combo) { $r.Tweak.Cpu = [int]$r.Combo.SelectedIndex }
            $sel += $r.Tweak
        }
        if ($sel.Count -eq 0) { Set-Status 'Ничего не отмечено.'; return }
        $irq = $sel | Where-Object Kind -eq 'irq'
        $warn = @()
        if ($irq | Where-Object { $_.Cpu -eq 0 }) { $warn += 'Выбран CPU 0 — он загружен системой.' }
        $g = $irq | Where-Object { $_.Device.Role -eq 'GPU' } | Select-Object -First 1; $u = $irq | Where-Object { $_.Device.Role -eq 'USB' } | Select-Object -First 1
        if ($g -and $u -and (Get-CoreOfCpu $script:Info $g.Cpu) -eq (Get-CoreOfCpu $script:Info $u.Cpu)) { $warn += 'Видеокарта и USB на одном физическом ядре.' }
        $list = ($sel | ForEach-Object { "• $($_.Title)$(if ($_.Kind -eq 'irq') {" → CPU $($_.Cpu)"} elseif ($_.Kind -eq 'power') {": $($_.Current) → $($_.Target)"})" }) -join "`n"
        $q = "Будет изменено:`n$list`n`n$(if ($warn) {'Внимание: ' + ($warn -join ' ') + "`n`n"})Перед этим создаётся точка восстановления и резервная копия. Продолжить?"
        if ([Windows.MessageBox]::Show($q, 'TuneKit', 'YesNo', 'Question') -ne 'Yes') { return }
        $win.Cursor = 'Wait'; Set-Status 'Применяю…'
        $script:LastApply = Invoke-Tweaks $sel
        $ui.TxtApply.Text = $script:LastApply
        $win.Cursor = $null
        Set-Status 'Применено. Перезагрузите ПК.'
    })
$ui.BtnUndo.Add_Click({
        if ([Windows.MessageBox]::Show('Вернуть значения из последней резервной копии?', 'TuneKit', 'YesNo', 'Question') -ne 'Yes') { return }
        $r = Undo-LastBackup; $ui.TxtApply.Text = $r; Set-Status $r
    })
$ui.BtnBiosSave.Add_Click({
        if (-not $script:Info) { Invoke-Scan }
        $f = Join-Path $DataDir ("BIOS-инструкция-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmm'))
        [IO.File]::WriteAllText($f, $ui.TxtBios.Text, (New-Object Text.UTF8Encoding $true))
        Set-Status "Сохранено: $f"; Start-Process notepad.exe $f
    })
$script:OptJob = $null; $script:OptLog = $null; $script:OptLogPos = 0
function Read-OptLog {
    if (-not $script:OptLog -or -not (Test-Path $script:OptLog)) { return }
    $all = [IO.File]::ReadAllText($script:OptLog, [Text.Encoding]::UTF8)
    if ($all.Length -gt $script:OptLogPos) {
        $ui.TxtOpt.AppendText($all.Substring($script:OptLogPos).Replace([string][char]0xFEFF, '')); $ui.TxtOpt.ScrollToEnd()
        $script:OptLogPos = $all.Length
    }
}
$optTimer = New-Object Windows.Threading.DispatcherTimer
$optTimer.Interval = [TimeSpan]::FromSeconds(2)
$optTimer.Add_Tick({
        if (-not $script:OptJob) { return }
        Read-OptLog
        $el = (Get-Date) - $script:OptJobStart
        if ($script:OptJob.HasExited) {
            Read-OptLog
            $ui.TxtOptJob.Text = "Фоновое задание завершено за $([int]$el.TotalMinutes) мин."
            $script:LastOptJob = [IO.File]::ReadAllText($script:OptLog, [Text.Encoding]::UTF8)
            $script:OptJob = $null; $ui.BtnOptApply.IsEnabled = $true
            Set-Status 'Оптимизация: фоновое задание завершено. Перезагрузите ПК, затем «Сканировать».'
        }
        else { $ui.TxtOptJob.Text = ("Идёт фоновое задание: {0:mm\:ss}" -f $el) }
    })
$optTimer.Start()

$ui.BtnOptRec.Add_Click({ foreach ($t in $script:OptItems) { if ($t.Check.IsEnabled) { $t.Check.IsChecked = [bool]$t.Default; Save-Choice $t.Check.Tag ([bool]$t.Default) } }; Update-OptCount })
$ui.BtnOptNone.Add_Click({ foreach ($t in $script:OptItems) { if ($t.Check.IsEnabled) { $t.Check.IsChecked = $false; Save-Choice $t.Check.Tag $false } }; Update-OptCount })
$ui.BtnOptUndo.Add_Click({
        if ([Windows.MessageBox]::Show("Вернуть значения из последней резервной копии?`n(Очистку и удалённые приложения вернуть нельзя.)", 'TuneKit', 'YesNo', 'Question') -ne 'Yes') { return }
        $r = Undo-LastBackup; $ui.TxtOpt.AppendText("`r`n$r`r`n"); Set-Status $r
    })
$ui.BtnOptApply.Add_Click({
        if (-not $script:Info) { Invoke-Scan; return }
        if ($script:OptJob) { Set-Status 'Фоновое задание ещё идёт.'; return }
        $sel = @($script:OptItems | Where-Object { $_.Check.IsChecked })
        if ($sel.Count -eq 0) { Set-Status 'Ничего не отмечено.'; return }
        $quick = @($sel | Where-Object { $_.Apply }); $job = @($sel | Where-Object { $_.Job })
        $irr = @($sel | Where-Object { $_.Irreversible -and $_.Job -notin @('SFC', 'DISM') })
        $groups = ($sel | Group-Object Group | ForEach-Object { "• $($_.Name): $($_.Count)" }) -join "`n"
        $q = "Будет выполнено пунктов: $($sel.Count)`n$groups`n`n" + $(if ($irr) { "Без возможности отката (очистка/удаление): $($irr.Count).`n" } else { '' }) + $(if ($job) { "В фоне: $($job.Count) (SFC/DISM/очистка могут идти 20–60 минут).`n" } else { '' }) + "`nПеред этим создаётся точка восстановления и резервная копия. Продолжить?"
        if ([Windows.MessageBox]::Show($q, 'TuneKit — оптимизация', 'YesNo', 'Question') -ne 'Yes') { return }
        $win.Cursor = 'Wait'; Set-Status 'Оптимизация: точка восстановления…'
        $script:Backup = New-Object System.Collections.Generic.List[object]
        $ui.TxtOpt.Clear()
        $ui.TxtOpt.AppendText((New-SafetyRestorePoint 'оптимизация Windows') + "`r`n")
        if ($quick) {
            Set-Status "Оптимизация: применяю $($quick.Count) пунктов…"
            $m = Invoke-OptQuick $quick
            $ui.TxtOpt.AppendText(($m -join "`r`n") + "`r`n")
            $ui.TxtOpt.AppendText("Резервная копия: $(Save-Backup)`r`n")
        }
        $script:LastApply = $ui.TxtOpt.Text
        $win.Cursor = $null
        if ($job) {
            $script:OptLog = Join-Path $DataDir ("optimize-{0}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss')); $script:OptLogPos = 0
            $js = New-OptJobScript $job $script:OptLog
            $ui.TxtOpt.AppendText("--- Фоновое задание (лог: $($script:OptLog)) ---`r`n")
            $script:OptJobStart = Get-Date
            $script:OptJob = Start-Process powershell.exe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-File', "`"$js`"") -WindowStyle Hidden -PassThru
            $ui.BtnOptApply.IsEnabled = $false
            Set-Status 'Оптимизация применена; идёт фоновое задание (проверка/очистка). Окно можно не закрывать.'
        }
        else { Set-Status 'Оптимизация применена. Перезагрузите ПК.' }
    })

# =====================================================================
#  Датчики: стрелочные индикаторы, графики, потоки ЦП
# =====================================================================
$script:BrushCache = @{}
function Get-Brush([string]$c) { if (-not $script:BrushCache[$c]) { $b = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($c)); $b.Freeze(); $script:BrushCache[$c] = $b }; $script:BrushCache[$c] }
function Format-Num($v, [string]$fmt = '0') { if ($null -eq $v -or [double]::IsNaN([double]$v)) { '—' } else { ([double]$v).ToString($fmt) } }

function Get-ArcData([double]$f) {
    # дуга 270°, от левого нижнего угла по часовой стрелке; центр 70,66, радиус 54
    $f = [math]::Max(0.0, [math]::Min(1.0, [double]$f))   # 0.0/1.0: с целыми PowerShell выбирает Min(int,int) и округляет
    if ($f -lt 0.002) { return $null }
    $cx = 70; $cy = 66; $r = 54
    $a0 = 135 * [math]::PI / 180; $a1 = (135 + 270 * $f) * [math]::PI / 180
    $x0 = $cx + $r * [math]::Cos($a0); $y0 = $cy + $r * [math]::Sin($a0)
    $x1 = $cx + $r * [math]::Cos($a1); $y1 = $cy + $r * [math]::Sin($a1)
    $large = if (270 * $f -gt 180) { 1 } else { 0 }
    $ci = [Globalization.CultureInfo]::InvariantCulture
    [Windows.Media.Geometry]::Parse(("M {0},{1} A {2},{2} 0 {3} 1 {4},{5}" -f $x0.ToString($ci), $y0.ToString($ci), $r, $large, $x1.ToString($ci), $y1.ToString($ci)))
}

function New-Gauge([string]$Title, [string]$Unit, [double]$Max, [string]$Color) {
    $card = New-Object Windows.Controls.Border
    $card.Background = Get-Brush '#1D2027'; $card.BorderBrush = Get-Brush '#2E333D'; $card.BorderThickness = 1; $card.CornerRadius = 10; $card.Margin = 5; $card.Padding = '6,8,6,8'
    $sp = New-Object Windows.Controls.StackPanel
    $g = New-Object Windows.Controls.Grid; $g.Width = 140; $g.Height = 118; $g.HorizontalAlignment = 'Center'
    $bg = New-Object Windows.Shapes.Path; $bg.Data = Get-ArcData 1; $bg.Stroke = Get-Brush '#2A2F3A'; $bg.StrokeThickness = 11; $bg.StrokeStartLineCap = 'Round'; $bg.StrokeEndLineCap = 'Round'
    $fg = New-Object Windows.Shapes.Path; $fg.Stroke = Get-Brush $Color; $fg.StrokeThickness = 11; $fg.StrokeStartLineCap = 'Round'; $fg.StrokeEndLineCap = 'Round'
    $fg.Effect = New-Object Windows.Media.Effects.DropShadowEffect -Property @{ Color = [Windows.Media.ColorConverter]::ConvertFromString($Color); BlurRadius = 14; ShadowDepth = 0; Opacity = 0.55 }
    [void]$g.Children.Add($bg); [void]$g.Children.Add($fg)
    $vs = New-Object Windows.Controls.StackPanel; $vs.VerticalAlignment = 'Center'; $vs.HorizontalAlignment = 'Center'; $vs.Margin = '0,4,0,0'
    $val = New-Object Windows.Controls.TextBlock; $val.Text = '—'; $val.FontSize = 26; $val.FontWeight = 'SemiBold'; $val.HorizontalAlignment = 'Center'
    $un = New-Object Windows.Controls.TextBlock; $un.Text = $Unit; $un.FontSize = 12; $un.Foreground = Get-Brush '#9AA3AF'; $un.HorizontalAlignment = 'Center'
    [void]$vs.Children.Add($val); [void]$vs.Children.Add($un); [void]$g.Children.Add($vs)
    $tt = New-Object Windows.Controls.TextBlock; $tt.Text = $Title; $tt.FontWeight = 'SemiBold'; $tt.HorizontalAlignment = 'Center'; $tt.TextAlignment = 'Center'; $tt.TextWrapping = 'Wrap'; $tt.Margin = '0,-6,0,0'
    $sub = New-Object Windows.Controls.TextBlock; $sub.Text = ' '; $sub.Foreground = Get-Brush '#9AA3AF'; $sub.FontSize = 12; $sub.HorizontalAlignment = 'Center'; $sub.TextAlignment = 'Center'; $sub.TextWrapping = 'Wrap'; $sub.Margin = '0,2,0,0'
    $vb = New-Object Windows.Controls.Viewbox; $vb.Stretch = 'Uniform'; $vb.StretchDirection = 'DownOnly'; $vb.Child = $g
    [void]$sp.Children.Add($vb); [void]$sp.Children.Add($tt); [void]$sp.Children.Add($sub)
    $card.Child = $sp
    [void]$ui.GaugeGrid.Children.Add($card)
    [pscustomobject]@{ Arc = $fg; Value = $val; Sub = $sub; Max = $Max; Color = $Color; Warn = $null; Hot = $null; Last = -1 }
}

function Set-Gauge($G, $v, [string]$Text, [string]$Sub) {
    $G.Sub.Text = $(if ($Sub) { $Sub } else { ' ' })
    if ($null -eq $v -or [double]::IsNaN([double]$v)) { $G.Value.Text = '—'; $G.Arc.Data = $null; return }
    $G.Value.Text = $Text
    $f = [double]$v / $G.Max
    if ([math]::Abs($f - $G.Last) -gt 0.003) { $G.Arc.Data = Get-ArcData $f; $G.Last = $f }
    $c = $G.Color
    if ($G.Hot -and $v -ge $G.Hot) { $c = '#EF4444' } elseif ($G.Warn -and $v -ge $G.Warn) { $c = '#F59E0B' }
    $G.Arc.Stroke = Get-Brush $c
}

function Initialize-Chart($Canvas, [double]$Min, [double]$Max, [string[]]$Colors) {
    $Canvas.Children.Clear()
    $grid = @()
    foreach ($k in 0..4) {
        $l = New-Object Windows.Shapes.Line; $l.Stroke = Get-Brush '#2A2F3A'; $l.StrokeThickness = 1; $l.StrokeDashArray = New-Object Windows.Media.DoubleCollection (,[double[]]@(3, 4))
        $t = New-Object Windows.Controls.TextBlock; $t.FontSize = 10.5; $t.Foreground = Get-Brush '#6B7280'; $t.Text = [string][int]($Max - ($Max - $Min) * $k / 4)
        [void]$Canvas.Children.Add($l); [void]$Canvas.Children.Add($t); $grid += , @($l, $t)
    }
    $lines = @()
    foreach ($c in $Colors) {
        $area = New-Object Windows.Shapes.Polygon
        $col = [Windows.Media.ColorConverter]::ConvertFromString($c)
        $lg = New-Object Windows.Media.LinearGradientBrush; $lg.StartPoint = '0,0'; $lg.EndPoint = '0,1'
        $lg.GradientStops.Add((New-Object Windows.Media.GradientStop ([Windows.Media.Color]::FromArgb(70, $col.R, $col.G, $col.B)), 0))
        $lg.GradientStops.Add((New-Object Windows.Media.GradientStop ([Windows.Media.Color]::FromArgb(0, $col.R, $col.G, $col.B)), 1))
        $area.Fill = $lg
        $pl = New-Object Windows.Shapes.Polyline; $pl.Stroke = Get-Brush $c; $pl.StrokeThickness = 2; $pl.StrokeLineJoin = 'Round'
        [void]$Canvas.Children.Add($area); [void]$Canvas.Children.Add($pl); $lines += , @($pl, $area)
    }
    [pscustomobject]@{ Canvas = $Canvas; Min = $Min; Max = $Max; Grid = $grid; Lines = $lines }
}

function Update-Chart($C, [object[]]$Series) {
    $w = $C.Canvas.ActualWidth; $h = $C.Canvas.ActualHeight
    if ($w -lt 20 -or $h -lt 20) { return }
    $left = 28; $pw = $w - $left - 4; $ph = $h - 16
    for ($k = 0; $k -lt 5; $k++) {
        $y = 9 + $ph * $k / 4; $l = $C.Grid[$k][0]; $l.X1 = $left; $l.X2 = $w; $l.Y1 = $y; $l.Y2 = $y
        [Windows.Controls.Canvas]::SetLeft($C.Grid[$k][1], 0); [Windows.Controls.Canvas]::SetTop($C.Grid[$k][1], $y - 8)
    }
    for ($s = 0; $s -lt $Series.Count; $s++) {
        $d = [double[]]$Series[$s]; $n = $d.Length
        $pts = New-Object Windows.Media.PointCollection; $area = New-Object Windows.Media.PointCollection
        $firstX = $null; $lastX = $null
        for ($i = 0; $i -lt $n; $i++) {
            if ([double]::IsNaN($d[$i])) { continue }
            $x = $left + $pw * $i / ($n - 1)
            $v = [math]::Max($C.Min, [math]::Min($C.Max, $d[$i]))
            $y = 9 + $ph * (1 - ($v - $C.Min) / ($C.Max - $C.Min))
            $pts.Add((New-Object Windows.Point $x, $y)); if ($null -eq $firstX) { $firstX = $x }; $lastX = $x
        }
        $C.Lines[$s][0].Points = $pts
        if ($pts.Count -gt 1) {
            $area.Add((New-Object Windows.Point $firstX, ($ph + 9))); foreach ($p in $pts) { $area.Add($p) }; $area.Add((New-Object Windows.Point $lastX, ($ph + 9)))
        }
        $C.Lines[$s][1].Points = $area
    }
}

function Initialize-Dashboard {
    $baseMhz = 0.0   # нет данных → частота ЦП покажется как «—», а не выдуманная
    try { $baseMhz = [double](Get-CimInstance Win32_Processor | Select-Object -First 1).MaxClockSpeed } catch { }
    $script:Mon = New-Object TuneKit.SensorMonitor $baseMhz
    # встроенные датчики: нужны права администратора (драйвер PawnIO)
    if ($script:LhmState -eq 'ok' -and $IsAdmin) {
        try { [TuneKit.LhmSensors]::Start(); [TuneKit.SensorMonitor]::External = [TuneKit.LhmSensors]::Provider() } catch { $script:LhmState = "датчики не запустились: $($_.Exception.Message)" }
    }
    $script:Mon.Start()
    $script:IsAmdCpu = $false
    try { $script:IsAmdCpu = [bool]((Get-CimInstance Win32_Processor | Select-Object -First 1).Manufacturer -match 'AMD') } catch { }
    $script:G = @{
        CpuLoad = New-Gauge 'Процессор' '%' 100 '#4F9DFF'
        CpuTemp = New-Gauge 'Темп. процессора' '°C' 100 '#F59E0B'
        CpuPow  = New-Gauge $(if ($script:IsAmdCpu) { 'Мощность ЦП (PPT)' } else { 'Мощность ЦП' }) 'Вт' 100 '#A78BFA'
        GpuLoad = New-Gauge 'Видеокарта' '%' 100 '#34D399'
        GpuTemp = New-Gauge 'Темп. видеокарты' '°C' 100 '#F472B6'
        Ram     = New-Gauge 'Память' '%' 100 '#22D3EE'
    }
    $script:G.CpuTemp.Warn = 80; $script:G.CpuTemp.Hot = 90; $script:G.GpuTemp.Warn = 75; $script:G.GpuTemp.Hot = 85; $script:G.Ram.Warn = 85; $script:G.Ram.Hot = 95
    $script:ChLoad = Initialize-Chart $ui.ChartLoad 0 100 @('#4F9DFF', '#34D399')
    $script:ChTemp = Initialize-Chart $ui.ChartTemp 20 100 @('#F59E0B', '#F472B6')
    # потоки ЦП
    $script:CoreBars = @()
    $n = $script:Mon.Threads   # все логические процессоры, в том числе больше 64 (группы процессоров)
    $rowsN = [int][math]::Ceiling($n / 32)
    $script:BarH = $(if ($rowsN -le 1) { 76 } else { [math]::Max(24, [int](76 / $rowsN) + 10) })
    $ui.CoreGrid.Rows = $rowsN; $ui.CoreGrid.Columns = [int][math]::Ceiling($n / $rowsN)
    $maxEff = ($script:Mon.EffClass | Measure-Object -Maximum).Maximum
    for ($c = 0; $c -lt $n; $c++) {
        $sp = New-Object Windows.Controls.StackPanel; $sp.Margin = '2,0'
        $pct = New-Object Windows.Controls.TextBlock; $pct.FontSize = 10.5; $pct.Foreground = Get-Brush '#9AA3AF'; $pct.HorizontalAlignment = 'Center'; $pct.Text = '0'
        $track = New-Object Windows.Controls.Border; $track.Height = $script:BarH; $track.Background = Get-Brush '#262A33'; $track.CornerRadius = 4; $track.Margin = '0,2'
        $fill = New-Object Windows.Controls.Border; $fill.VerticalAlignment = 'Bottom'; $fill.CornerRadius = 4; $fill.Height = 0
        $lg = New-Object Windows.Media.LinearGradientBrush; $lg.StartPoint = '0,1'; $lg.EndPoint = '0,0'
        $lg.GradientStops.Add((New-Object Windows.Media.GradientStop ([Windows.Media.ColorConverter]::ConvertFromString('#2563EB')), 0))
        $lg.GradientStops.Add((New-Object Windows.Media.GradientStop ([Windows.Media.ColorConverter]::ConvertFromString('#60A5FA')), 1))
        $fill.Background = $lg; $track.Child = $fill
        $lbl = New-Object Windows.Controls.TextBlock; $lbl.Text = [string]$c; $lbl.HorizontalAlignment = 'Center'; $lbl.FontSize = 11.5
        $tag = New-Object Windows.Controls.TextBlock; $tag.HorizontalAlignment = 'Center'; $tag.FontSize = 10; $tag.Foreground = Get-Brush '#FBBF24'; $tag.Text = ' '
        $core = New-Object Windows.Controls.TextBlock; $core.HorizontalAlignment = 'Center'; $core.FontSize = 9.5; $core.Foreground = Get-Brush '#6B7280'
        # номер физического ядра — из Windows (учитывает SMT выкл., гибридные P/E-ядра Intel)
        $co = if ($c -lt $script:Mon.CoreOf.Length) { $script:Mon.CoreOf[$c] } else { -1 }
        $core.Text = $(if ($co -ge 0) { "$(if ($script:Mon.Hybrid) { if ($script:Mon.EffClass[$c] -eq $maxEff) { 'P' } else { 'E' } } else { 'яд.' })$co" } else { '' })
        foreach ($e in $pct, $track, $lbl, $core, $tag) { [void]$sp.Children.Add($e) }
        [void]$ui.CoreGrid.Children.Add($sp)
        $script:CoreBars += [pscustomobject]@{ Fill = $fill; Pct = $pct; Tag = $tag }
    }
    # подробности
    $script:Det = @{}
    $rows = @('ЦП частота', 'ЦП лимиты PBO', 'ЦП напряжение', 'ГП частота', 'ГП мощность', 'Видеопамять', 'Вентилятор ГП', 'ОЗУ', 'Сеть', 'Диски')
    for ($r = 0; $r -lt $rows.Count; $r++) {
        $ui.DetailGrid.RowDefinitions.Add((New-Object Windows.Controls.RowDefinition))
        $k = New-Object Windows.Controls.TextBlock; $k.Text = $rows[$r]; $k.Foreground = Get-Brush '#9AA3AF'; $k.Margin = '0,2,14,2'
        $v = New-Object Windows.Controls.TextBlock; $v.Text = '—'; $v.Margin = '0,2'; $v.FontFamily = 'Segoe UI Semibold'; $v.TextWrapping = 'Wrap'
        [Windows.Controls.Grid]::SetRow($k, $r); [Windows.Controls.Grid]::SetRow($v, $r); [Windows.Controls.Grid]::SetColumn($v, 1)
        [void]$ui.DetailGrid.Children.Add($k); [void]$ui.DetailGrid.Children.Add($v); $script:Det[$rows[$r]] = $v
    }
    Update-HwHint
}

# Текст вместо значения, когда датчиков ЦП нет
function Get-NoSensorText {
    if ($script:LhmState -ne 'ok') { return 'нет датчиков' }
    if (-not $IsAdmin) { return 'нужны права админа' }
    if ([TuneKit.LhmSensors]::DriverMissing) { return 'нет драйвера датчиков' }
    if (-not [TuneKit.LhmSensors]::Ready) { return 'запускаются…' }
    'нет данных'
}

# Подсказка под датчиками: показывается, только если встроенные датчики не работают
function Update-HwHint {
    $m = $script:Mon
    $key = if ($m -and $m.HasCpuSensors) { 'ok' }
           elseif ($script:LhmState -ne 'ok') { 'nolib' }
           elseif (-not $IsAdmin) { 'noadmin' }
           elseif ([TuneKit.LhmSensors]::DriverMissing) { 'nodriver' }
           elseif (-not [TuneKit.LhmSensors]::Ready) { 'wait' }
           else { 'nodata' }
    if ($key -eq $script:HintKey) { return }
    $script:HintKey = $key
    $ui.HwHint.Visibility = $(if ($key -in 'ok', 'wait') { 'Collapsed' } else { 'Visible' })
    switch ($key) {
        'nodriver' { $ui.BtnHwinfo.Content = 'Установить драйвер датчиков'; $ui.TxtHwHint.Text = 'Для температуры, мощности и напряжения процессора нужен драйвер PawnIO (подписанный, с открытым кодом). Обычно его ставит установщик TuneKit. Нажмите кнопку — TuneKit поставит официальный пакет сам, около минуты.' }
        'noadmin' { $ui.BtnHwinfo.Content = 'Перезапустить от администратора'; $ui.TxtHwHint.Text = 'Датчики процессора читаются только с правами администратора. Запустите TuneKit обычным способом (ярлык или TuneKit.exe) — он сам запросит права.' }
        'nolib' { $ui.BtnHwinfo.Content = 'Скачать TuneKit'; $ui.TxtHwHint.Text = "Встроенные датчики недоступны ($script:LhmState). Установите TuneKit заново с GitHub (TuneKit-Setup.exe)." }
        default { $ui.BtnHwinfo.Content = 'Показать все датчики'; $ui.TxtHwHint.Text = "Процессор не отдал температуру и мощность встроенным датчикам (состояние: $([TuneKit.LhmSensors]::Status)). Список того, что удалось прочитать, — по кнопке справа." }
    }
}

function Update-IrqTags {
    if (-not $script:CoreBars -or -not $script:Info) { return }
    foreach ($b in $script:CoreBars) { $b.Tag.Text = ' ' }
    foreach ($d in @($script:Info.Irq)) {
        foreach ($c in @($d.Cpus)) {
            if ($null -ne $c -and $c -lt $script:CoreBars.Count) {
                $t = $script:CoreBars[$c].Tag; $have = @($t.Text.Trim() -split '\+' | Where-Object { $_ })
                if ($have -notcontains $d.Role) { $t.Text = (@($have) + $d.Role) -join '+' }
            }
        }
    }
}

function Update-Dashboard {
    $m = $script:Mon
    if (-not $m -or $m.Samples -lt 1) { return }
    $ci = [Globalization.CultureInfo]::CurrentCulture
    Set-Gauge $script:G.CpuLoad $m.CpuLoad (Format-Num $m.CpuLoad) "$(Format-Num $m.CpuMHz) МГц"
    $noSens = Get-NoSensorText
    Set-Gauge $script:G.CpuTemp $m.CpuTemp (Format-Num $m.CpuTemp) $(if ($m.HasCpuSensors) { if (-not [double]::IsNaN($m.CpuVolt)) { "$(Format-Num $m.CpuVolt '0.000') В" } else { $m.CpuSensorSource } } else { $noSens })
    # шкала мощности ЦП: лимит, вычисленный из датчиков (мощность / % от лимита PPT), иначе — по максимуму, который видели
    $pw = $m.CpuPower
    if (-not [double]::IsNaN($pw)) {
        $lim = if (-not [double]::IsNaN($m.PptPct) -and $m.PptPct -gt 15) { $pw / ($m.PptPct / 100) } else { 0 }
        $want = [math]::Max(65.0, [math]::Ceiling([math]::Max([double]$lim, $pw * 1.15) / 25.0) * 25.0)
        if ($want -gt $script:G.CpuPow.Max) { $script:G.CpuPow.Max = $want; $script:G.CpuPow.Last = -1 }
    }
    Set-Gauge $script:G.CpuPow $pw (Format-Num $pw) $(if (-not [double]::IsNaN($m.PptPct)) { "лимит PPT: $(Format-Num $m.PptPct)%" } elseif (-not $m.HasCpuSensors) { $noSens } else { "шкала до $($script:G.CpuPow.Max) Вт" })
    $gpuAny = $m.HasNvml -or $m.HasPdhGpu -or $m.GpuFromHwinfo -or $m.GpuFromLhm
    Set-Gauge $script:G.GpuLoad $m.GpuLoad (Format-Num $m.GpuLoad) $(if (-not [double]::IsNaN($m.GpuMHz)) { "$(Format-Num $m.GpuMHz) МГц" } elseif ($gpuAny) { ' ' } else { 'нет данных' })
    Set-Gauge $script:G.GpuTemp $m.GpuTemp (Format-Num $m.GpuTemp) $(if (-not [double]::IsNaN($m.GpuPower)) { "$(Format-Num $m.GpuPower) Вт" } elseif (-not $m.HasNvml -and -not $m.GpuFromHwinfo -and -not $m.GpuFromLhm) { $noSens } else { ' ' })
    Set-Gauge $script:G.Ram $m.RamLoad (Format-Num $m.RamLoad) "$(Format-Num $m.RamUsedGB '0.0') / $(Format-Num $m.RamTotalGB '0.0') ГБ"
    $cl = $m.CoreLoad
    for ($c = 0; $c -lt [math]::Min($cl.Length, $script:CoreBars.Count); $c++) {
        $b = $script:CoreBars[$c]; $b.Fill.Height = [math]::Round($script:BarH * $cl[$c] / 100); $b.Pct.Text = [string][int]$cl[$c]
    }
    $hwTxt = if ($m.HasCpuSensors) { $null } else { $noSens }
    $script:Det['ЦП частота'].Text = "$(Format-Num $m.CpuMHz) МГц (средняя по ядрам)"
    $script:Det['ЦП лимиты PBO'].Text = $(if (-not $script:IsAmdCpu) { 'есть только у AMD Ryzen' } elseif ($hwTxt) { $hwTxt } elseif ([double]::IsNaN($m.PptPct)) { if (-not [double]::IsNaN($m.CpuTdcA)) { "TDC $(Format-Num $m.CpuTdcA) А$(if (-not [double]::IsNaN($m.CpuEdcA)) { "  ·  EDC $(Format-Num $m.CpuEdcA) А" })  (лимиты этот процессор не отдаёт)" } else { 'процессор не отдаёт' } } else { "PPT $(Format-Num $m.PptPct)%  ·  TDC $(Format-Num $m.TdcPct)%$(if (-not [double]::IsNaN($m.EdcPct)) { "  ·  EDC $(Format-Num $m.EdcPct)%" })  от лимита" })
    $script:Det['ЦП напряжение'].Text = $(if ($hwTxt) { $hwTxt } else { "$(Format-Num $m.CpuVolt '0.000') В" })
    $script:Det['ГП частота'].Text = $(if ($m.HasNvml) { "ядро $(Format-Num $m.GpuMHz) МГц  ·  память $(Format-Num $m.GpuMemMHz) МГц" } elseif (-not [double]::IsNaN($m.GpuMHz)) { "ядро $(Format-Num $m.GpuMHz) МГц" } else { '—' })
    $script:Det['ГП мощность'].Text = $(if ([double]::IsNaN($m.GpuPower)) { '—' } elseif ($m.HasNvml) { "$(Format-Num $m.GpuPower '0.0') Вт" } else { "$(Format-Num $m.GpuPower '0.0') Вт" })
    $vt = $m.VramTotalMB; if ([double]::IsNaN($vt) -and $script:Info -and $script:Info.GpuVramMB) { $vt = [double]$script:Info.GpuVramMB }
    $script:Det['Видеопамять'].Text = $(if ([double]::IsNaN($m.VramUsedMB)) { '—' } elseif ([double]::IsNaN($vt)) { "занято $(Format-Num ($m.VramUsedMB / 1024) '0.0') ГБ" } else { "$(Format-Num ($m.VramUsedMB / 1024) '0.0') из $(Format-Num ($vt / 1024) '0.0') ГБ" })
    $script:Det['Вентилятор ГП'].Text = $(if ($m.HasNvml -and -not [double]::IsNaN($m.GpuFan)) { if ($m.GpuFan -eq 0) { '0% — стоит, в простое это норма' } else { "$(Format-Num $m.GpuFan)%" } } else { '—' })
    $script:Det['ОЗУ'].Text = "$(Format-Num $m.RamUsedGB '0.0') из $(Format-Num $m.RamTotalGB '0.0') ГБ"
    $script:Det['Сеть'].Text = "↓ $(Format-Num ($m.NetDownKBs / 1024) '0.00') МБ/с   ↑ $(Format-Num ($m.NetUpKBs / 1024) '0.00') МБ/с"
    $script:Det['Диски'].Text = "чтение $(Format-Num $m.DiskReadMBs '0.0') МБ/с   запись $(Format-Num $m.DiskWriteMBs '0.0') МБ/с"
    if (($m.Samples % 2) -eq 0) { Update-HwHint }
    Update-Chart $script:ChLoad @($m.Snapshot('cpu'), $m.Snapshot('gpu'))
    Update-Chart $script:ChTemp @($m.Snapshot('cputemp'), $m.Snapshot('gputemp'))
}

# =====================================================================
#  Память: ZenTimings + TestMem5;  запись игровой сессии
# =====================================================================
function ConvertTo-PlainSnap($S) { $S | ConvertTo-Json -Depth 4 | ConvertFrom-Json }

function Show-ZenSnapshot($S, $Prev, [string]$When) {
    $ui.PanelZen.Children.Clear()
    $diff = @{}
    if ($Prev) { foreach ($p in $S.T.PSObject.Properties) { $o = $Prev.T.($p.Name); if ($null -ne $o -and "$o" -ne "$($p.Value)") { $diff[$p.Name] = "$o" } } }
    $head = @("$($S.Cpu)", "$($S.Type) $($S.Speed)", $When) | Where-Object { $_ -and $_.Trim() }
    $chg = @(Compare-ZenSnapshots $Prev $S)
    $ui.TxtZenHead.Text = ($head -join '  ·  ') + $(if ($Prev) { if ($chg.Count) { "`nИзменилось с прошлого чтения ($($Prev.Time)): " + ($chg -join ', ') } else { "`nС прошлого чтения ($($Prev.Time)) тайминги не менялись." } } else { '' })
    foreach ($g in $script:ZenGroups.Keys) {
        $card = New-Object Windows.Controls.Border; $card.Background = Get-Brush '#181B21'; $card.BorderBrush = Get-Brush '#2A2F3A'; $card.BorderThickness = 1
        $card.CornerRadius = 8; $card.Padding = '10,8'; $card.Margin = '0,0,8,8'; $card.Width = 196
        $sp = New-Object Windows.Controls.StackPanel
        $h = New-Object Windows.Controls.TextBlock; $h.Text = $g; $h.Foreground = Get-Brush '#9AA3AF'; $h.FontWeight = 'SemiBold'; $h.Margin = '0,0,0,4'; [void]$sp.Children.Add($h)
        foreach ($k in $script:ZenGroups[$g]) {
            $v = $S.T.$k; if ($null -eq $v) { continue }
            $row = New-Object Windows.Controls.DockPanel
            $kt = New-Object Windows.Controls.TextBlock; $kt.Text = $k; $kt.Foreground = Get-Brush '#AEB5C0'
            $vt = New-Object Windows.Controls.TextBlock; $vt.Text = "$v"; $vt.HorizontalAlignment = 'Right'; $vt.FontWeight = 'SemiBold'
            if ($diff.ContainsKey($k)) { $vt.Foreground = Get-Brush '#FBBF24'; $vt.ToolTip = "было: $($diff[$k])"; $vt.Text = "$v ●" }
            [void]$row.Children.Add($kt); [void]$row.Children.Add($vt); [void]$sp.Children.Add($row)
        }
        $card.Child = $sp; [void]$ui.PanelZen.Children.Add($card)
    }
    $ui.TxtZenNotes.Text = (Get-TimingNotes $S) -join "`n"
}

function Format-SnapShort($S) {
    if (-not $S) { return 'тайминги не считаны' }
    "$(($S.Speed -replace ' MT/s', '')) CL$($S.T.tCL)-$($S.T.tRCDRD)-$($S.T.tRP)-$($S.T.tRAS), tRFC $($S.T.tRFC)"
}

function Update-MemHistory {
    $h = @(Get-MemTestHistory | Select-Object -Last 8)
    if (-not $h.Count) { $ui.TxtMemHist.Text = 'Пока пусто. Результат каждого теста сохранится здесь вместе с таймингами, на которых он прошёл.'; return }
    [array]::Reverse($h)
    $ui.TxtMemHist.Text = ($h | ForEach-Object {
            $mark = switch -Wildcard ($_.Verdict) { 'пройден*' { '✔' } 'ОШИБК*' { '✖' } default { '⏸' } }
            "$mark $($_.Date)  ·  $($_.Config -replace '\.cfg$', '')  ·  $($_.Elapsed)  ·  ошибок $($_.Errors)  ·  $($_.Verdict)`n      $($_.Timings)"
        }) -join "`n"
}

# Проверяет наличие ZenTimings / TestMem5 / конфига; вызывается при старте и при каждом открытии вкладки «Память»,
# поэтому программу можно докачать, не перезапуская TuneKit
function Update-MemTools {
    if ($script:Zen -or ($script:Tm5 -and -not $script:Tm5.Done)) { return }   # идёт чтение или тест — не трогаем
    $script:ZenMissing = $false; $script:Tm5Missing = $false
    $ui.BtnZenOpen.Content = 'Открыть ZenTimings'; $ui.BtnTm5Start.Content = '▶ Запустить тест'
    if (-not $script:ZenSupported) {
        $ui.BtnZenRead.IsEnabled = $false; $ui.BtnZenOpen.IsEnabled = $false
        $ui.TxtZenHead.Text = "ZenTimings работает только с процессорами AMD Ryzen, а у вас: $($script:CpuNameMem). Тайминги памяти можно посмотреть в CPU-Z (вкладка Memory). Тест памяти TestMem5 справа работает на любом процессоре."
    }
    elseif (-not (Get-ToolPath 'ZenTimings')) {
        $script:ZenMissing = $true
        $ui.BtnZenRead.IsEnabled = $false; $ui.BtnZenOpen.IsEnabled = -not (Test-ToolJob 'ZenTimings'); $ui.BtnZenOpen.Content = 'Скачать ZenTimings'
        $ui.TxtZenHead.Text = "ZenTimings не найден. Нажмите «Скачать ZenTimings», и TuneKit сам скачает его с официальной страницы на GitHub (irusanov/ZenTimings) в папку`n$ToolsDir\ZenTimings."
        if (Test-ToolJob 'ZenTimings') { $ui.TxtZenHead.Text = 'ZenTimings скачивается автоматически с официальной страницы (github.com/irusanov/ZenTimings)… Через несколько секунд он появится здесь сам.' }
    }
    elseif (-not $script:IsAdmin) {
        $ui.BtnZenRead.IsEnabled = $false; $ui.BtnZenOpen.IsEnabled = $true
        $ui.TxtZenHead.Text = 'Чтобы прочитать тайминги, ZenTimings нужны права администратора: перезапустите TuneKit (TuneKit.exe или «Запустить TuneKit.bat») и ответьте «Да» в запросе Windows.'
    }
    else {
        $ui.BtnZenRead.IsEnabled = $true; $ui.BtnZenOpen.IsEnabled = $true
        if (-not $script:LastZen) { $ui.TxtZenHead.Text = 'Нажмите «Считать тайминги» — TuneKit сам откроет ZenTimings, прочитает все значения и закроет его.' }
    }
    $prevSel = [string]$ui.CmbTm5.SelectedItem
    $cfgs = @(Get-Tm5Configs)
    $ui.CmbTm5.Items.Clear()
    foreach ($c in $cfgs) { [void]$ui.CmbTm5.Items.Add($c) }
    if (-not $cfgs.Count) {
        $script:Tm5Missing = $true
        $ui.CmbTm5.IsEnabled = $false; $ui.BtnTm5Start.IsEnabled = -not (Test-ToolJob 'TM5'); $ui.BtnTm5Start.Content = 'Скачать TestMem5'
        if (Test-ToolJob 'TM5') { $ui.TxtTm5State.Text = 'TestMem5 скачивается автоматически с официальной страницы (github.com/CoolCmd/TestMem5)… Через несколько секунд он появится здесь сам.'; return }
        $ui.TxtTm5State.Text = "TestMem5 не найден. Нажмите «Скачать TestMem5» — TuneKit сам скачает его с официальной страницы на GitHub (CoolCmd/TestMem5) в папку`n$ToolsDir\TestMem5 и добавит конфиг Extreme @ anta777.`nПока можно сделать быструю проверку памяти на вкладке «2. Тесты»."
        return
    }
    $ui.CmbTm5.IsEnabled = $true; $ui.BtnTm5Start.IsEnabled = $true
    $ix = [array]::IndexOf([string[]]$cfgs, $prevSel)
    if ($ix -lt 0) { $ix = [array]::IndexOf([string[]]$cfgs, $script:Tm5ExtremeName) }
    if ($ix -lt 0) {
        $ix = 0
        $ui.TxtTm5State.Text = "⚠ Конфига Extreme @ anta777 нет, и TuneKit не смог его создать (нет прав на папку $(Split-Path (Get-ToolPath 'TM5'))\bin). Выбран «$($cfgs[0] -replace '\.cfg$', '')» — он тоже рабочий, но проверка мягче."
    }
    elseif ($ui.TxtTm5State.Text -match '^(⚠ Конфига|TestMem5 не найден)') { $ui.TxtTm5State.Text = 'Перед тестом закройте игры и браузер. Extreme @ anta777 — 3 цикла, около 1,5 часа для 32 ГБ.' }
    $ui.CmbTm5.SelectedIndex = $ix
}

function Initialize-MemoryTab {
    $snaps = @(Get-ZenSnapshots)
    $script:LastZen = $null
    if ($snaps.Count) {
        $script:LastZen = $snaps[-1]
        Show-ZenSnapshot $script:LastZen $(if ($snaps.Count -gt 1) { $snaps[-2] } else { $null }) "считано $($script:LastZen.Time)"
    }
    $cpuName = ''; try { $cpuName = "$((Get-CimInstance Win32_Processor | Select-Object -First 1).Name)".Trim() } catch { }
    $script:CpuNameMem = $cpuName
    $script:ZenSupported = $cpuName -match 'Ryzen|Threadripper|EPYC|Athlon (Gold|Silver|\d{4})'
    $script:IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Update-MemTools
    Update-MemHistory
}

$ui.BtnZenOpen.Add_Click({
        if ($script:ZenMissing) { Install-ToolUi 'ZenTimings' $ui.TxtZenHead; return }
        $e = Get-ToolPath 'ZenTimings'; if ($e) { Start-Process -FilePath $e -WorkingDirectory (Split-Path $e) }
    })
$ui.BtnZenRead.Add_Click({
        $e = Get-ToolPath 'ZenTimings'; if (-not $e) { return }
        $script:Zen = New-Object TuneKit.ZenReader
        $script:Zen.Start($e)
        $ui.BtnZenRead.IsEnabled = $false
        $ui.TxtZenHead.Text = 'Запуск ZenTimings…'
    })

$ui.BtnTm5Start.Add_Click({
        if ($script:Tm5Missing) { Install-ToolUi 'TM5' $ui.TxtTm5State; return }
        $cfg = [string]$ui.CmbTm5.SelectedItem; if (-not $cfg) { return }
        $q = "Запустить TestMem5 с конфигом «$($cfg -replace '\.cfg$', '')»?`n`nПеред стартом закройте игры, браузер и всё тяжёлое — тест занимает почти всю свободную память. $(if ($cfg -match 'Extreme') { 'Extreme @ anta777: 3 цикла, около 1,5 часа для 32 ГБ (больше памяти — дольше).' } else { 'Длительность зависит от конфига и объёма памяти.' })`nTuneKit будет показывать ход теста и сохранит результат вместе с текущими таймингами."
        if ([Windows.MessageBox]::Show($q, 'TuneKit — TestMem5', 'YesNo', 'Question') -ne 'Yes') { return }
        try {
            $script:Tm5 = Start-Tm5 $cfg
            $script:Tm5Watch = New-Object TuneKit.Tm5Watch
            $script:Tm5Watch.Start($script:Tm5.Process.Id)
            $ui.BtnTm5Start.IsEnabled = $false; $ui.BtnTm5Stop.IsEnabled = $true
            $ui.TxtTm5State.Text = 'TestMem5 запущен. Не пользуйтесь компьютером во время теста.'
            $ui.TxtTm5Log.Clear(); $ui.TmErrors.Foreground = Get-Brush '#E6E8EC'
            Set-Status "TestMem5: $cfg"
        }
        catch { [Windows.MessageBox]::Show($_.Exception.Message, 'TuneKit — TestMem5') | Out-Null }
    })

function Complete-Tm5([string]$Verdict) {
    $r = $script:Tm5; if (-not $r -or $r.Done) { return }
    $r.Done = $true; $r.Verdict = $Verdict
    $w = $script:Tm5Watch
    $res = [pscustomobject]@{
        Date = $r.Started.ToString('dd.MM.yyyy HH:mm'); Config = $r.Config
        Elapsed = $(if ($w -and $w.Elapsed) { $w.Elapsed } else { ((Get-Date) - $r.Started).ToString('h\:mm\:ss') })
        Errors = $(if ($w -and $w.Errors) { $w.Errors } else { '?' }); Verdict = $Verdict
        Timings = Format-SnapShort $script:LastZen; Snapshot = $script:LastZen
    }
    Save-MemTestResult $res
    Update-MemHistory
    $ui.BtnTm5Start.IsEnabled = $true; $ui.BtnTm5Stop.IsEnabled = $false
    $msg = switch -Wildcard ($Verdict) {
        'пройден*' { "✔ Тест пройден без ошибок ($($res.Elapsed)). Эти тайминги стабильны — можно делать следующий шаг в BIOS и снова «Считать тайминги»." }
        'ОШИБК*' { "✖ Найдены ошибки ($($res.Errors)). Последнее изменение памяти нестабильно: верните прошлое значение (или добавьте VDIMM +0,01–0,02 В) и повторите тест." }
        default { "⏸ Тест не завершён ($($res.Elapsed)). Для вывода о стабильности нужен полный прогон." }
    }
    $ui.TxtTm5State.Text = $msg
    Set-Status "TestMem5: $Verdict"
}

$ui.BtnTm5Stop.Add_Click({
        if (-not $script:Tm5 -or $script:Tm5.Done) { return }
        if ([Windows.MessageBox]::Show('Остановить тест? Результат сохранится как «прерван».', 'TuneKit — TestMem5', 'YesNo', 'Question') -ne 'Yes') { return }
        $script:Tm5.UserStopped = $true
        try { $p = $script:Tm5.Process; if (-not $p.HasExited) { [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(5000)) { $p.Kill() } } } catch { }
    })

function Update-Tm5 {
    $r = $script:Tm5; $w = $script:Tm5Watch
    if (-not $r -or $r.Done) { return }
    if ($w.WindowSeen) {
        $ui.TmElapsed.Text = $w.Elapsed; $ui.TmRemain.Text = $w.Remain; $ui.TmErrors.Text = $w.Errors
        $ui.TmCycle.Text = $(if ($w.Cycle) { $w.Cycle } else { '—' }); $ui.TmTest.Text = $(if ($w.Test) { $w.Test } else { '—' }); $ui.TmMB.Text = $(if ($w.TestedMB) { "$($w.TestedMB) МБ" } else { '—' })
        $e = Get-Tm5Elapsed $w.Elapsed; $rm = Get-Tm5Elapsed $w.Remain
        if (($e + $rm).TotalSeconds -gt 0) { $ui.TmProg.Value = $e.TotalSeconds / ($e + $rm).TotalSeconds }
        $errs = 0; [void][int]::TryParse(($w.Errors -replace '\D', ''), [ref]$errs)
        $ui.TmErrors.Foreground = Get-Brush $(if ($errs -gt 0) { '#EF4444' } else { '#4ADE80' })
    }
    $lines = @(Read-Tm5Log $r)
    $txt = ($lines | Select-Object -Skip 1) -join "`r`n"
    if ($txt -ne $ui.TxtTm5Log.Text) { $ui.TxtTm5Log.Text = $txt; $ui.TxtTm5Log.ScrollToEnd() }
    # строки журнала TestMem5 — русские и английские (как в TM5.exe/TM5.dll 0.13.1)
    $started = [bool]($lines -match 'Тестируется|^\S+\s+Testing \d')
    $logErr = @($lines -match 'Ошибка в тесте|Error in test').Count
    if (-not $started -and -not $r.StallWarned -and ((Get-Date) - $r.Started).TotalMinutes -gt 3) {
        $r.StallWarned = $true
        $ui.TxtTm5State.Text = '⚠ TestMem5 уже 3 минуты не может начать тест — ему не хватает свободной памяти. Закройте браузер, Discord, игры и лаунчеры; если не помогло — остановите тест и перезагрузите ПК.'
    }
    $exited = $true; try { $exited = $r.Process.HasExited } catch { }
    $errs = 0; [void][int]::TryParse((("$($w.Errors)") -replace '\D', ''), [ref]$errs)
    if ($logErr -gt $errs) { $errs = $logErr }   # окно не прочиталось — ошибки берём из журнала
    if ($errs -gt 0 -and $w.Errors -ne "$errs") { $w.Errors = "$errs" }
    $finished = ($w.WindowSeen -and $w.Remain -eq '0:00:00' -and (Get-Tm5Elapsed $w.Elapsed).TotalMinutes -ge 1) -or ($lines -match 'Тестирование закончено|заверш|Testing completed')
    if ($finished -and -not ($lines -match 'прерван|stopped|abort')) { Complete-Tm5 $(if ($errs -gt 0) { 'ОШИБКИ' } else { 'пройден' }); return }
    if ($exited) {
        $v = if ($errs -gt 0) { 'ОШИБКИ' } elseif ($r.UserStopped -or ($lines -match 'прерван|stopped|abort')) { 'прерван' } else { 'прерван (окно закрыто)' }
        Complete-Tm5 $v
    }
}

function Complete-ZenRead {
    $z = $script:Zen; $script:Zen = $null
    $ui.BtnZenRead.IsEnabled = $true
    if ($z.Error) { $ui.TxtZenHead.Text = "Не получилось: $($z.Error) Откройте ZenTimings вручную и проверьте, что он показывает тайминги."; return }
    $snap = ConvertTo-PlainSnap (ConvertFrom-ZenTexts ([string[]]$z.Texts))
    $prev = $script:LastZen
    [void](Save-ZenSnapshot $snap)
    $script:LastZen = $snap
    Show-ZenSnapshot $snap $prev "считано $($snap.Time)"
    Set-Status 'Тайминги считаны и сохранены.'
}

# узкое окно: шкалы датчиков в два ряда по 3, чтобы подписи не обрезались
$ui.GaugeGrid.Add_SizeChanged({
        $c = $(if ($ui.GaugeGrid.ActualWidth -lt 900) { 3 } else { 6 })
        if ($ui.GaugeGrid.Columns -ne $c) { $ui.GaugeGrid.Columns = $c; $ui.GaugeGrid.Rows = 6 / $c }
    })

$ui.BtnHwinfo.Add_Click({
        switch ($script:HintKey) {
            'nodriver' { Start-DriverInstall; $ui.BtnHwinfo.Content = 'Устанавливаю…'; return }
            'noadmin' { if ($env:TUNEKIT_EXE) { Start-Process -FilePath $env:TUNEKIT_EXE }; $win.Close(); return }
        }
        if ($ui.BtnHwinfo.Content -eq 'Скачать TuneKit') { Start-Process 'https://github.com/InFlocka/TuneKit/releases/latest'; return }
        $ui.Tabs.SelectedIndex = 8; Show-SensorReport
    })

$ui.BtnRec.Add_Click({
        if ($script:Rec -and $script:Rec.Running) {
            $f = Join-Path $DataDir ("session-{0}.csv" -f (Get-Date -Format 'yyyyMMdd-HHmm'))
            $saved = $script:Rec.Stop($f)
            $ui.BtnRec.Content = '● Записать игровую сессию'
            if (-not $saved) { $ui.TxtRec2.Text = 'Запись пустая — датчики не отдавали данные.'; return }
            $ui.TxtRec2.Text = "Сохранено: $f"
            try {
                $a = Analyze-HwinfoCsv $f $script:Info
                Add-TestLog "=== Игровая сессия ($((Get-Date).ToString('dd.MM HH:mm')), $($script:Rec.Rows) с) ===`r`n$a`r`n`r`n"
                $script:LastCsv = $a
                try { Add-GameToLastMeasure $script:LastCsvStats } catch { }
                $ui.Tabs.SelectedIndex = 2
                Set-Status 'Сессия записана и проанализирована — результат на вкладке «2. Тесты».'
            }
            catch { $ui.TxtRec2.Text = "Сохранено: $f. Анализ не удался: $($_.Exception.Message)" }
            return
        }
        if ($script:Mon -and ($script:Mon.HasCpuSensors -or $script:Mon.HasNvml -or $script:Mon.GpuFromLhm)) { $script:Rec = New-Object TuneKit.BuiltinRecorder $script:Mon, $script:IsAmdCpu }
        else {
            [Windows.MessageBox]::Show("Датчики процессора и видеокарты сейчас не отдают данные ($(Get-NoSensorText)), записывать нечего.`n`nПодсказка — внизу вкладки «Датчики».", 'TuneKit — запись сессии') | Out-Null
            return
        }
        $script:Rec.Start()
        $ui.BtnRec.Content = '■ Остановить и проанализировать'
    })

function Update-ToolsTick {
    if ($script:Zen) { if ($script:Zen.Running) { $ui.TxtZenHead.Text = $script:Zen.Status } else { Complete-ZenRead } }
    if ($script:Tm5 -and -not $script:Tm5.Done) { Update-Tm5 }
    if ($script:ToolJobs.Count) { try { Update-ToolJobs } catch { } }
    try { Update-UpdTick } catch { }
    try { Update-SettingsTab } catch { }
    try { Update-MeasureTick } catch { $script:MeasPending = $null; $script:Bench = $null; $ui.BtnMeasure.Content = '▶ Сделать замер (~1,5 мин)'; $ui.TxtMeasState.Text = "Замер прерван ошибкой: $($_.Exception.Message)" }
    if ($script:Rec -and $script:Rec.Running) {
        $el = (Get-Date) - $script:Rec.Started
        $ui.TxtRec2.Text = ("Идёт запись: {0:hh\:mm\:ss}, точек: {1}. Играйте как обычно; в конце нажмите «Остановить и проанализировать».{2}" -f $el, $script:Rec.Rows, $(if ($script:Rec.LastError) { "  ⚠ $($script:Rec.LastError)" } else { '' }))
    }
}

# ---- верхняя панель и страница «Настройки» ----
$ui.TxtVer.Text = $Version
try { $ci0 = Get-CimInstance Win32_Processor | Select-Object -First 1; $g0 = @(Get-CimInstance Win32_VideoController | Where-Object { $_.Name -notmatch 'Basic|Remote|Virtual' } | Select-Object -ExpandProperty Name)
    $ui.TxtHead.Text = (@(($ci0.Name -replace '\s+', ' ' -replace '(?i)\s*\d+-Core Processor', '' -replace '\(R\)|\(TM\)', '').Trim()) + $g0 | Where-Object { $_ }) -join '  ·  ' } catch { }
$script:InstallDir = Get-TkInstallDir
$ui.TxtAbout.Text = "TuneKit $Version. " + $(if ($script:InstallDir) { "Установлен в $script:InstallDir — обновления ставятся поверх, настройки и замеры сохраняются." } else { 'Запущен отдельным файлом, без установки. Первое обновление установит TuneKit в Program Files (ярлык в «Пуске»).' })
$ui.ChkAutoUpd.IsChecked = (Get-TkSettings).AutoUpdate
$ui.ChkAutoUpd.Add_Click({ $st = Get-TkSettings; $st.AutoUpdate = [bool]$ui.ChkAutoUpd.IsChecked; Save-TkSettings $st; if ($st.AutoUpdate) { Start-UpdateCheck } })
$ui.BtnCheckUpd.Add_Click({ Start-UpdateCheck -Manual })
$ui.BtnReleases.Add_Click({ Start-Process 'https://github.com/InFlocka/TuneKit/releases' })
$ui.BtnUpd.Add_Click({ if (Invoke-UpdateInstall -Relaunch) { $win.Close() } })
$ui.BtnDriver.Add_Click({ Start-DriverInstall; $ui.BtnDriver.Content = 'Устанавливаю…' })
function Show-SensorReport {
    $ui.TxtSensReport.Visibility = 'Visible'
    $ui.TxtSensReport.Text = $(if ($script:LhmState -eq 'ok') { [TuneKit.LhmSensors]::Report() } else { $script:LhmState })
}
$ui.BtnSensReport.Add_Click({ Show-SensorReport })
Set-UpdText $(if ((Get-TkSettings).AutoUpdate) { 'Проверка при запуске…' } else { 'Автообновление выключено.' })
function Update-SettingsTab {
    if ($ui.Tabs.SelectedIndex -ne 8 -and $script:SensKey) { return }
    $drv = $false; $st = $script:LhmState
    if ($script:LhmState -eq 'ok') { $drv = [TuneKit.LhmSensors]::PawnIoInstalled(); $st = [TuneKit.LhmSensors]::Status }
    $k = "$st|$drv|$([bool]$script:DrvJob)"
    if ($k -eq $script:SensKey) { return }
    $script:SensKey = $k
    $ui.TxtSensState.Text = "Состояние: $st. Драйвер PawnIO: $(if ($drv) { 'установлен' } else { 'не установлен' }). Права администратора: $(if ($IsAdmin) { 'есть' } else { 'нет' }).`nТемпература, мощность и напряжение процессора, лимиты PBO на Ryzen и датчики видеокарт AMD/Intel читаются самим TuneKit (библиотека LibreHardwareMonitor). Сторонние программы для этого не нужны."
    $ui.BtnDriver.Visibility = $(if ($drv -or $script:LhmState -ne 'ok') { 'Collapsed' } else { 'Visible' })
    if (-not $script:DrvJob) { $ui.BtnDriver.Content = 'Установить драйвер датчиков' }
}

Initialize-MemoryTab
foreach ($p in $script:MeasPresets) { [void]$ui.CmbMeasPreset.Items.Add($p) }
$ui.CmbMeasPreset.Add_SelectionChanged({ if ($ui.CmbMeasPreset.SelectedItem) { $ui.TxtMeasName.Text = [string]$ui.CmbMeasPreset.SelectedItem } })
$ui.BtnMeasure.Add_Click({ try { Start-Measure } catch { $ui.TxtMeasState.Text = "Ошибка: $($_.Exception.Message)"; $ui.BtnMeasure.Content = '▶ Сделать замер (~1,5 мин)' } })
try { Show-Measures } catch { $ui.TxtMeasState.Text = "Не удалось показать замеры: $($_.Exception.Message)" }
# при открытии вкладки «Память» заново ищем ZenTimings/TestMem5 — их можно докачать без перезапуска
$ui.Tabs.Add_SelectionChanged({ param($s, $e) if ($e.OriginalSource -eq $ui.Tabs -and $ui.Tabs.SelectedIndex -eq 3) { try { Update-MemTools } catch { } } })
$toolTimer = New-Object Windows.Threading.DispatcherTimer
$toolTimer.Interval = [TimeSpan]::FromMilliseconds(1000)
$toolTimer.Add_Tick({ try { Update-ToolsTick } catch { } })
$toolTimer.Start()

Initialize-Dashboard
$dashTimer = New-Object Windows.Threading.DispatcherTimer
$dashTimer.Interval = [TimeSpan]::FromMilliseconds(1000)
$dashTimer.Add_Tick({ if ($ui.Tabs.SelectedIndex -eq 0) { try { Update-Dashboard } catch { } } })
$dashTimer.Start()

$win.Add_Closing({
        $script:Closing = $true
        if ($script:ActiveTest) { $script:Cpu.StopRequested = $true; $script:Mem.StopRequested = $true }
        if ($script:Mon) { $script:Mon.Stop() }
        if ($script:LhmState -eq 'ok') { try { [TuneKit.LhmSensors]::Stop() } catch { } }
        # скачанное обновление ставится тихо после закрытия окна
        if (-not $SelfTest) { try { [void](Invoke-UpdateInstall) } catch { } }
        if ($script:Tm5Watch) { $script:Tm5Watch.Stop() }
        if ($script:Rec -and $script:Rec.Running) { [void]$script:Rec.Stop((Join-Path $DataDir ("session-{0}.csv" -f (Get-Date -Format 'yyyyMMdd-HHmm')))) }
    })
$win.Add_ContentRendered({
        $ui.Tabs.SelectedIndex = [math]::Max(0, [math]::Min(8, $Tab))
        # фоновые загрузки — до сканирования: оно долгое, а обновление должно успеть скачаться
        if (-not $SelfTest) {
            if ((Get-TkSettings).AutoUpdate) { try { Start-UpdateCheck } catch { } }
            try { Start-ToolAutoInstall } catch { }
        }
        Invoke-Scan
    })
[void]$win.ShowDialog()
