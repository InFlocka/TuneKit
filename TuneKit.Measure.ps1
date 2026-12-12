# TuneKit — замеры «до / после»: повторяемый тест (TuneKit.Bench), снимок настроек системы, сравнение этапов и графики.
# Подключается из TuneKit.ps1 (dot-source). Нужны $DataDir, Get-SystemInfo, Format-SnapShort, $script:Mon, $ui.

$script:MeasFile = Join-Path $DataDir 'measures.json'
$script:MeasPresets = @(
    'Исходное состояние (ничего не применено)',
    'После оптимизации Windows (вкладки 4–5)',
    'После оптимизации + ядра для прерываний GPU/USB',
    'После XMP/EXPO',
    'После лимитов PBO / Curve Optimizer',
    'После таймингов и напряжения памяти'
)
# порядок групп на графиках
$script:MeasGroups = @('Игра', 'Процессор', 'Под нагрузкой', 'Память', 'Отклик системы', 'Фон Windows')
$script:MeasColors = @('#64748B', '#4F9DFF', '#34D399', '#A78BFA', '#F59E0B', '#F472B6', '#22D3EE', '#EF4444')

function Get-Measures {
    if (-not (Test-Path $script:MeasFile)) { return @() }
    try { @(Get-Content $script:MeasFile -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ }) } catch { @() }
}

function Save-Measures($List) {
    ConvertTo-Json -InputObject @($List) -Depth 8 | Out-File -FilePath $script:MeasFile -Encoding utf8
}

# Программы, которые сейчас грузят процессор (замер при них будет занижен и «прыгать»)
function Get-BackgroundHogs([int]$Ms = 2000) {
    $n = [Environment]::ProcessorCount; $me = $PID
    $a = @{}; foreach ($p in Get-Process -ErrorAction SilentlyContinue) { try { $a[$p.Id] = $p.TotalProcessorTime.TotalMilliseconds } catch { } }
    Start-Sleep -Milliseconds $Ms
    $r = @{}
    foreach ($p in Get-Process -ErrorAction SilentlyContinue) {
        if ($p.Id -eq $me -or $p.Id -eq 0 -or -not $a.ContainsKey($p.Id)) { continue }
        try { $d = $p.TotalProcessorTime.TotalMilliseconds - $a[$p.Id] } catch { continue }
        $pct = 100 * $d / $Ms / $n
        if ($pct -gt 0.3) { $r[$p.ProcessName] = [double]$r[$p.ProcessName] + $pct }
    }
    @($r.GetEnumerator() | Where-Object { $_.Value -ge 3 } | Sort-Object Value -Descending | ForEach-Object { [pscustomobject]@{ Name = $_.Key; Pct = [math]::Round($_.Value) } })
}

# Снимок того, что влияет на результат: по нему TuneKit показывает «что изменилось» между замерами
function Get-MeasureState {
    $i = Get-SystemInfo
    $script:Info = $i
    $s = [ordered]@{}
    $s['План питания'] = "$($i.PowerName)"
    $s['HAGS'] = $(if ($i.HAGS -eq 2) { 'вкл' } else { 'выкл' })
    $s['Игровой режим'] = $(if ($i.GameMode -eq 0) { 'выкл' } else { 'вкл' })
    $s['Фоновая запись Xbox'] = $(if ($i.AppCapture -eq 1 -or $i.GameDVR -eq 1) { 'вкл' } else { 'выкл' })
    $s['Целостность памяти (HVCI)'] = $(if ($i.HVCI) { 'вкл' } else { 'выкл' })
    foreach ($d in @($i.Irq)) {
        $c = if ($d.Cpus.Count) { ($d.Cpus | ForEach-Object { "CPU $_" }) -join ', ' } else { 'не задано' }
        $k = "Прерывания $($d.Role): $($d.Name)"; $n = 2; while ($s.Contains($k)) { $k = "Прерывания $($d.Role): $($d.Name) ($n)"; $n++ }
        $s[$k] = "$c, MSI $(if ($d.MSI -eq 1) {'да'} else {'нет'})"
    }
    $s['Память, скорость'] = "$($i.RamNow) МТ/с"
    if ($script:LastZen) {
        $s['Тайминги памяти'] = Format-SnapShort $script:LastZen
        $v = $script:LastZen.T.VDIMM; if ($v) { $s['Напряжение памяти (VDIMM)'] = "$v" }
        $s['Тайминги считаны'] = "$($script:LastZen.Time)"
    }
    $s['BIOS'] = "$($i.BiosVersion)"
    if ($i.GpuDriver) { $s['Драйвер видеокарты'] = "$($i.GpuDriver)" }
    if ($script:OptItems) {
        $all = @($script:OptItems); $done = @($all | Where-Object { $_.Done -and -not $_.Job })
        $s['Оптимизация Windows'] = "сделано $($done.Count) из $(@($all | Where-Object { -not $_.Job }).Count) пунктов"
    }
    $m = $script:Mon
    if ($m -and -not [double]::IsNaN($m.PptPct) -and $m.PptPct -gt 15 -and -not [double]::IsNaN($m.CpuPower)) {
        $s['Лимит мощности PPT (по датчикам)'] = "≈ $([math]::Round($m.CpuPower / ($m.PptPct / 100) / 5) * 5) Вт"
    }
    [pscustomobject]$s
}

function Compare-MeasureState($Old, $New) {
    $out = @()
    if (-not $Old -or -not $New) { return $out }
    $keys = @($New.PSObject.Properties.Name) + @($Old.PSObject.Properties.Name) | Select-Object -Unique
    foreach ($k in $keys) {
        if ($k -eq 'Тайминги считаны') { continue }
        $a = "$($Old.$k)"; $b = "$($New.$k)"
        if ($a -ne $b) { $out += "$($k): $(if ($a) {$a} else {'—'}) → $(if ($b) {$b} else {'—'})" }
    }
    $out
}

# Шум метрики: разброс трёх прогонов (макс − мин) / медиана
function Get-MetricNoise($M) {
    $r = @($M.Runs | ForEach-Object { [double]$_ })
    if ($r.Count -lt 2 -or -not $M.Value) { return 0.0 }
    (($r | Measure-Object -Maximum).Maximum - ($r | Measure-Object -Minimum).Minimum) / [math]::Abs([double]$M.Value)
}

# Сравнение двух значений одной метрики: процент и «лучше / хуже / в пределах погрешности»
function Compare-Metric($A, $B) {
    if (-not $A -or -not $B -or -not $A.Value) { return $null }
    $pct = 100 * ([double]$B.Value - [double]$A.Value) / [math]::Abs([double]$A.Value)
    $noise = 100 * [math]::Max(0.02, [math]::Max((Get-MetricNoise $A), (Get-MetricNoise $B)))
    $verdict = if ($A.Neutral) { 'neutral' } elseif ([math]::Abs($pct) -le $noise) { 'same' } elseif (($pct -gt 0) -eq [bool]$A.HigherBetter) { 'better' } else { 'worse' }
    [pscustomobject]@{ Pct = $pct; Noise = $noise; Verdict = $verdict }
}

function Format-Pct([double]$p) { $(if ($p -gt 0) { '+' } else { '' }) + $p.ToString('0.0') + ' %' }

function Format-MeasValue($M) {
    $v = [double]$M.Value
    $f = if ([math]::Abs($v) -ge 100) { '0' } elseif ([math]::Abs($v) -ge 10) { '0.0' } else { '0.00' }
    "$($v.ToString($f)) $($M.Unit)"
}

function New-MeasMetric([string]$Key, [string]$Group, [string]$Title, [string]$Unit, $Higher, [double[]]$Runs, [bool]$Neutral = $false) {
    $s = @($Runs | Sort-Object)
    [pscustomobject]@{ Key = $Key; Group = $Group; Title = $Title; Unit = $Unit; HigherBetter = [bool]$Higher; Neutral = $Neutral; Runs = $Runs; Value = $s[[int][math]::Floor($s.Count / 2)] }
}

# Все метрики этапа: тест + игровая сессия (если привязана)
function Get-StageMetrics($S) {
    $list = @($S.Metrics)
    if ($S.Game) {
        $g = $S.Game
        if ($g.FpsAvg) { $list += [pscustomobject]@{ Key = 'fps'; Group = 'Игра'; Title = 'FPS в игре, средний'; Unit = 'к/с'; HigherBetter = $true; Neutral = $false; Runs = @($g.FpsAvg); Value = $g.FpsAvg } }
        if ($g.Fps1) { $list += [pscustomobject]@{ Key = 'fps1'; Group = 'Игра'; Title = 'FPS в игре, 1% low'; Unit = 'к/с'; HigherBetter = $true; Neutral = $false; Runs = @($g.Fps1); Value = $g.Fps1 } }
        if ($g.GpuAvg) { $list += [pscustomobject]@{ Key = 'gpu'; Group = 'Игра'; Title = 'Загрузка видеокарты в игре'; Unit = '%'; HigherBetter = $true; Neutral = $false; Runs = @($g.GpuAvg); Value = $g.GpuAvg } }
    }
    $list
}

# ---------- графики ----------
function New-TB([string]$Text, [string]$Color = '#E6E8EC', [double]$Size = 13, [string]$Weight = 'Normal') {
    $t = New-Object Windows.Controls.TextBlock; $t.Text = $Text; $t.Foreground = Get-Brush $Color; $t.FontSize = $Size; $t.FontWeight = $Weight; $t
}

function Show-Measures {
    $ui.PanelMeasCharts.Children.Clear(); $ui.PanelMeasStages.Children.Clear(); $ui.PanelMeasLegend.Children.Clear()
    $st = @(Get-Measures)
    $ui.TxtMeasName.Text = $(if ($st.Count -eq 0) { $script:MeasPresets[0] } else { "Этап $($st.Count + 1)" })
    $ui.TxtMeasStagesHead.Visibility = $(if ($st.Count) { 'Visible' } else { 'Collapsed' })
    if (-not $st.Count) {
        $ui.PanelMeasCharts.Children.Add((New-TB 'Замеров пока нет. Сделайте первый — «Исходное состояние» — до любых изменений.' '#9AA3AF')) | Out-Null
        return
    }
    # легенда: цвет каждого этапа
    for ($k = 0; $k -lt $st.Count; $k++) {
        $sp = New-Object Windows.Controls.StackPanel; $sp.Orientation = 'Horizontal'; $sp.Margin = '0,0,16,4'
        $dot = New-Object Windows.Shapes.Rectangle; $dot.Width = 12; $dot.Height = 12; $dot.RadiusX = 3; $dot.RadiusY = 3; $dot.Fill = Get-Brush $script:MeasColors[$k % $script:MeasColors.Count]; $dot.Margin = '0,0,6,0'
        [void]$sp.Children.Add($dot); [void]$sp.Children.Add((New-TB "$($k + 1). $($st[$k].Name)" '#C9CED6' 12.5))
        [void]$ui.PanelMeasLegend.Children.Add($sp)
    }
    # все метрики по ключу, в порядке групп
    $byKey = [ordered]@{}
    foreach ($g in $script:MeasGroups) {
        foreach ($s in $st) { foreach ($m in (Get-StageMetrics $s)) { if ($m.Group -eq $g -and -not $byKey.Contains($m.Key)) { $byKey[$m.Key] = $m } } }
    }
    foreach ($key in $byKey.Keys) {
        $proto = $byKey[$key]
        $vals = @(); foreach ($s in $st) { $m1 = (Get-StageMetrics $s) | Where-Object Key -eq $key | Select-Object -First 1; $vals += , $m1 }
        $max = 0.0; foreach ($v in $vals) { if ($v -and [double]$v.Value -gt $max) { $max = [double]$v.Value } }
        if ($max -le 0) { continue }
        $card = New-Object Windows.Controls.Border; $card.Background = Get-Brush '#1D2027'; $card.BorderBrush = Get-Brush '#2E333D'; $card.BorderThickness = 1; $card.CornerRadius = 10
        $card.Padding = '12,10'; $card.Margin = '0,0,10,10'; $card.Width = 548
        $sp = New-Object Windows.Controls.StackPanel
        $hd = New-Object Windows.Controls.DockPanel; $hd.Margin = '0,0,0,6'
        $hint = if ($proto.Neutral) { 'для сведения' } elseif ($proto.HigherBetter) { '↑ больше — лучше' } else { '↓ меньше — лучше' }
        $h2 = New-TB $hint '#6B7280' 11.5; [Windows.Controls.DockPanel]::SetDock($h2, 'Right'); [void]$hd.Children.Add($h2)
        [void]$hd.Children.Add((New-TB "$($proto.Group) · $($proto.Title)" '#E6E8EC' 13.5 'SemiBold'))
        [void]$sp.Children.Add($hd)
        $first = $null; $prev = $null
        for ($k = 0; $k -lt $st.Count; $k++) {
            $v = $vals[$k]
            $row = New-Object Windows.Controls.Grid; $row.Margin = '0,2'
            foreach ($w in 26, 230, 112) { $cd = New-Object Windows.Controls.ColumnDefinition; $cd.Width = $w; $row.ColumnDefinitions.Add($cd) }
            $cd = New-Object Windows.Controls.ColumnDefinition; $cd.Width = '*'; $row.ColumnDefinitions.Add($cd)
            $num = New-TB "$($k + 1)." '#9AA3AF' 12; [void]$row.Children.Add($num)
            $track = New-Object Windows.Controls.Border; $track.Height = 14; $track.CornerRadius = 4; $track.Background = Get-Brush '#262A33'; $track.VerticalAlignment = 'Center'
            [Windows.Controls.Grid]::SetColumn($track, 1)
            $txt = New-TB '' '#E6E8EC' 12.5 'SemiBold'; $txt.Margin = '8,0,0,0'; [Windows.Controls.Grid]::SetColumn($txt, 2)
            $dl = New-TB '' '#9AA3AF' 12; $dl.Margin = '4,0,0,0'; [Windows.Controls.Grid]::SetColumn($dl, 3)
            if ($v) {
                $bar = New-Object Windows.Controls.Border; $bar.Height = 14; $bar.CornerRadius = 4; $bar.HorizontalAlignment = 'Left'
                $bar.Background = Get-Brush $script:MeasColors[$k % $script:MeasColors.Count]
                $bar.Width = [math]::Max(3, 230 * [double]$v.Value / $max)
                $track.Child = $bar
                $txt.Text = Format-MeasValue $v
                $tip = "$($st[$k].Name)`nПрогоны: $((@($v.Runs) | ForEach-Object { ([double]$_).ToString('0.##') }) -join ' / ')"
                if (-not $first) { $dl.Text = 'база'; $first = $v }
                else {
                    $c = Compare-Metric $first $v
                    $dl.Text = $(switch ($c.Verdict) { 'same' { "≈ $(Format-Pct $c.Pct)" } default { Format-Pct $c.Pct } })
                    $dl.Foreground = Get-Brush $(switch ($c.Verdict) { 'better' { '#4ADE80' } 'worse' { '#F87171' } default { '#9AA3AF' } })
                    $tip += "`nК замеру 1: $(Format-Pct $c.Pct) (погрешность ±$($c.Noise.ToString('0.0')) %)"
                    if ($prev) { $c2 = Compare-Metric $prev $v; $tip += "`nК прошлому замеру: $(Format-Pct $c2.Pct)$(if ($c2.Verdict -eq 'same') {' — в пределах погрешности'})" }
                    if ($c.Verdict -eq 'same') { $tip += "`n≈ разница меньше погрешности — изменения нет" }
                }
                $row.ToolTip = $tip; $prev = $v
            }
            else { $txt.Text = 'нет данных'; $txt.Foreground = Get-Brush '#6B7280' }
            foreach ($e in $track, $txt, $dl) { [void]$row.Children.Add($e) }
            [void]$sp.Children.Add($row)
        }
        $card.Child = $sp
        [void]$ui.PanelMeasCharts.Children.Add($card)
    }
    # список этапов: что изменилось и итог
    for ($k = $st.Count - 1; $k -ge 0; $k--) {
        $s = $st[$k]; $p = if ($k -gt 0) { $st[$k - 1] } else { $null }
        $card = New-Object Windows.Controls.Border; $card.Background = Get-Brush '#181B21'; $card.BorderBrush = Get-Brush $script:MeasColors[$k % $script:MeasColors.Count]
        $card.BorderThickness = '3,1,1,1'; $card.CornerRadius = 8; $card.Padding = '12,8'; $card.Margin = '0,0,0,8'
        $sp = New-Object Windows.Controls.StackPanel
        $hd = New-Object Windows.Controls.DockPanel
        $del = New-Object Windows.Controls.Button; $del.Content = 'Удалить'; $del.Tag = $s.Id; $del.Padding = '10,3'; $del.Margin = '8,0,0,0'
        $del.Add_Click({ param($b) Remove-Measure $b.Tag })
        [Windows.Controls.DockPanel]::SetDock($del, 'Right'); [void]$hd.Children.Add($del)
        [void]$hd.Children.Add((New-TB "$($k + 1). $($s.Name)   ·   $($s.Time)" '#E6E8EC' 14 'SemiBold'))
        [void]$sp.Children.Add($hd)
        if ($s.Note) { [void]$sp.Children.Add((New-TB "Заметка: $($s.Note)" '#C9CED6' 12.5)) }
        if ($s.Hogs) { $t = New-TB "⚠ При замере в фоне работали: $($s.Hogs) — результаты этого этапа менее точные." '#FBBF24' 12.5; $t.TextWrapping = 'Wrap'; [void]$sp.Children.Add($t) }
        if ($p) {
            $chg = @(Compare-MeasureState $p.State $s.State)
            $t = New-TB $(if ($chg.Count) { "Что изменилось с замера $($k):`n" + (($chg | ForEach-Object { "  • $_" }) -join "`n") } else { "Настройки, которые видит TuneKit, с замера $k не менялись (изменения в BIOS — PBO, Curve Optimizer — Windows не видит; запишите их в заметку)." }) '#AEB5C0' 12.5
            $t.TextWrapping = 'Wrap'; $t.Margin = '0,4,0,0'; [void]$sp.Children.Add($t)
            $good = @(); $bad = @()
            foreach ($m in (Get-StageMetrics $s)) {
                $o = (Get-StageMetrics $p) | Where-Object Key -eq $m.Key | Select-Object -First 1
                $c = Compare-Metric $o $m; if (-not $c) { continue }
                if ($c.Verdict -eq 'better') { $good += "$($m.Title) $(Format-Pct $c.Pct)" } elseif ($c.Verdict -eq 'worse') { $bad += "$($m.Title) $(Format-Pct $c.Pct)" }
            }
            $sum = if ($good.Count -or $bad.Count) { (@(if ($good.Count) { "лучше: " + ($good -join ', ') }) + @(if ($bad.Count) { "хуже: " + ($bad -join ', ') })) -join '   ·   ' } else { 'остальное — в пределах погрешности, заметной разницы нет' }
            $t = New-TB "Итог к замеру $($k): $sum" $(if ($bad.Count -and -not $good.Count) { '#F87171' } elseif ($good.Count) { '#4ADE80' } else { '#9AA3AF' }) 12.5
            $t.TextWrapping = 'Wrap'; $t.Margin = '0,4,0,0'; [void]$sp.Children.Add($t)
        }
        else { $t = New-TB 'Базовый замер — с ним сравниваются все следующие.' '#9AA3AF' 12.5; $t.Margin = '0,4,0,0'; [void]$sp.Children.Add($t) }
        if (-not $s.Game) { $t = New-TB 'Игра не записана: «Датчики» → «Записать игровую сессию» (одна и та же сцена каждый раз) — FPS добавится к последнему замеру.' '#6B7280' 12; $t.TextWrapping = 'Wrap'; $t.Margin = '0,4,0,0'; [void]$sp.Children.Add($t) }
        $card.Child = $sp
        [void]$ui.PanelMeasStages.Children.Add($card)
    }
}

function Remove-Measure([string]$Id) {
    $st = @(Get-Measures); $s = $st | Where-Object Id -eq $Id | Select-Object -First 1
    if (-not $s) { return }
    if ([Windows.MessageBox]::Show("Удалить замер «$($s.Name)» ($($s.Time))? Это нельзя отменить.", 'TuneKit — замеры', 'YesNo', 'Question') -ne 'Yes') { return }
    Save-Measures @($st | Where-Object Id -ne $Id)
    Show-Measures
}

# ---------- запуск замера ----------
function Start-Measure {
    if ($script:Bench -and $script:Bench.Running) { $script:Bench.Cancel = $true; $ui.TxtMeasState.Text = 'Останавливаю…'; return }
    if ($script:ActiveTest) { [Windows.MessageBox]::Show('Сейчас идёт тест на вкладке «2. Тесты» — дождитесь его окончания.', 'TuneKit — замеры') | Out-Null; return }
    if ($script:Tm5 -and -not $script:Tm5.Done) { [Windows.MessageBox]::Show('Сейчас идёт TestMem5 — дождитесь его окончания.', 'TuneKit — замеры') | Out-Null; return }
    $name = "$($ui.TxtMeasName.Text)".Trim(); if (-not $name) { $name = "Этап $(@(Get-Measures).Count + 1)" }
    $ui.TxtMeasState.Text = 'Проверяю, что работает в фоне…'; Set-Status 'Замер: проверка фона'
    $hogs = @(Get-BackgroundHogs 2000)
    $warn = @()
    if ($hogs.Count) { $warn += "В фоне грузят процессор: " + (($hogs | Select-Object -First 5 | ForEach-Object { "$($_.Name) — $($_.Pct) %" }) -join ', ') + '.' }
    try { if (@(Get-CimInstance Win32_Battery -ErrorAction Stop | Where-Object { $_.BatteryStatus -eq 1 }).Count) { $warn += 'Ноутбук работает от батареи — подключите зарядку, иначе процессор будет медленнее.' } } catch { }
    if ($warn.Count) {
        $q = ($warn -join "`n") + "`n`nРезультат будет занижен и неточен. Закройте их и нажмите «Нет», затем снова «Сделать замер».`nНажмите «Да», чтобы замерить всё равно."
        if ([Windows.MessageBox]::Show($q, 'TuneKit — замеры', 'YesNo', 'Warning') -ne 'Yes') { $ui.TxtMeasState.Text = 'Замер отменён — закройте лишние программы и запустите снова.'; Set-Status 'Замер отменён'; return }
    }
    $script:MeasPending = [pscustomobject]@{ Name = $name; Note = "$($ui.TxtMeasNote.Text)".Trim(); Hogs = (($hogs | ForEach-Object { "$($_.Name) $($_.Pct) %" }) -join ', '); State = $null; Load = (New-Object System.Collections.Generic.List[object]) }
    $ui.BtnMeasure.Content = '■ Остановить'
    # тайминги могли поменяться в BIOS — сначала считываем их (если ZenTimings доступен), потом тест
    if ($script:ZenSupported -and $script:IsAdmin -and (Get-ToolPath 'ZenTimings') -and -not $script:Zen) {
        $ui.TxtMeasState.Text = 'Шаг 0: считываю тайминги памяти (ZenTimings откроется и закроется сам)…'
        $script:Zen = New-Object TuneKit.ZenReader; $script:Zen.Start((Get-ToolPath 'ZenTimings')); $ui.BtnZenRead.IsEnabled = $false
    }
}

function Start-MeasureBench {
    $p = $script:MeasPending
    $ui.TxtMeasState.Text = 'Собираю настройки системы…'; Set-Status 'Замер: настройки системы'
    try { $p.State = Get-MeasureState } catch { $p.State = [pscustomobject]@{ 'Ошибка' = $_.Exception.Message } }
    $script:Bench = New-Object TuneKit.Bench
    $script:Bench.Start()
}

# вызывается раз в секунду из таймера инструментов
function Update-MeasureTick {
    $p = $script:MeasPending
    if (-not $p) { return }
    if (-not $script:Bench) {
        if ($script:Zen) { return }   # ждём ZenTimings
        Start-MeasureBench; return
    }
    $b = $script:Bench
    $ui.MeasProg.Value = [math]::Min(1.0, ($b.Step - 0.5) / $b.Steps)
    if ($b.Running) {
        $ui.TxtMeasState.Text = "Шаг $($b.Step) из $($b.Steps): $($b.Status). Не пользуйтесь компьютером ~1 минуту."
        Set-Status "Замер: $($b.Status)"
        if ($b.Phase -eq 'cpuN' -and $script:Mon) { $m = $script:Mon; $p.Load.Add([pscustomobject]@{ MHz = $m.CpuMHz; T = $m.CpuTemp; W = $m.CpuPower }) }
        return
    }
    # тест закончен
    $script:MeasPending = $null; $script:Bench = $null
    $ui.BtnMeasure.Content = '▶ Сделать замер (~1,5 мин)'; $ui.MeasProg.Value = 0
    if ($b.Phase -eq 'cancelled') { $ui.TxtMeasState.Text = 'Замер остановлен — ничего не сохранено.'; Set-Status 'Замер остановлен'; return }
    $metrics = @($b.Results | ForEach-Object { [pscustomobject]@{ Key = $_.Key; Group = $_.Group; Title = $_.Title; Unit = $_.Unit; HigherBetter = $_.HigherBetter; Neutral = $false; Runs = @($_.Runs); Value = $_.Value } })
    # частота, температура и мощность ЦП во время теста всех потоков (медиана, разброс — 25-й и 75-й перцентили)
    $q = { param($arr) $s = @($arr | Where-Object { -not [double]::IsNaN($_) } | Sort-Object); if ($s.Count -lt 3) { return $null }; [double[]]@($s[[int]($s.Count * 0.25)], $s[[int]($s.Count / 2)], $s[[int]($s.Count * 0.75)]) }
    $mhz = & $q ($p.Load | ForEach-Object { $_.MHz }); if ($mhz) { $metrics += New-MeasMetric 'load_mhz' 'Под нагрузкой' 'Частота ЦП на всех ядрах' 'МГц' $true $mhz }
    $tt = & $q ($p.Load | ForEach-Object { $_.T }); if ($tt) { $metrics += New-MeasMetric 'load_temp' 'Под нагрузкой' 'Температура ЦП на всех ядрах' '°C' $false $tt }
    $ww = & $q ($p.Load | ForEach-Object { $_.W }); if ($ww) { $metrics += New-MeasMetric 'load_power' 'Под нагрузкой' 'Мощность ЦП на всех ядрах' 'Вт' $true $ww $true }
    $stage = [pscustomobject]@{
        Id = (Get-Date -Format 'yyyyMMddHHmmss'); Name = $p.Name; Note = $p.Note; Time = (Get-Date -Format 'dd.MM.yyyy HH:mm')
        Hogs = $p.Hogs; Errors = $b.Error; Metrics = $metrics; Game = $null; State = $p.State
        Threads = $b.Threads; MemLatMB = $b.MemLatMB
    }
    $all = @(Get-Measures) + $stage
    Save-Measures $all
    $ui.TxtMeasNote.Text = ''
    Show-Measures
    $ui.TxtMeasState.Text = "✔ Замер «$($p.Name)» сохранён.$(if ($b.Error) { " Часть тестов не прошла: $($b.Error.Trim())" }) Наведите на строку графика — прогоны и разница к прошлому замеру."
    Set-Status "Замер «$($p.Name)» сохранён"
}

# Привязка результата игровой сессии к последнему замеру
function Add-GameToLastMeasure($Stats) {
    $st = @(Get-Measures); if (-not $st.Count -or -not $Stats -or -not $Stats.FpsAvg) { return }
    $last = $st[-1]
    $q = "Добавить результат игры к замеру «$($last.Name)» ($($last.Time))?`n`nFPS средний $([math]::Round($Stats.FpsAvg))$(if ($Stats.Fps1) {", 1% low $([math]::Round($Stats.Fps1))"}), точек в логе: $($Stats.Rows).`n`nСравнивать FPS честно, только если каждый раз одна и та же сцена/место и те же настройки графики."
    if ([Windows.MessageBox]::Show($q, 'TuneKit — замеры', 'YesNo', 'Question') -ne 'Yes') { return }
    $last | Add-Member -NotePropertyName Game -NotePropertyValue ([pscustomobject]$Stats) -Force
    Save-Measures $st
    Show-Measures
}

# Текст для HTML-отчёта
function Format-MeasuresText {
    $st = @(Get-Measures); if (-not $st.Count) { return $null }
    $L = New-Object System.Collections.Generic.List[string]
    for ($k = 0; $k -lt $st.Count; $k++) { $L.Add("$($k + 1). $($st[$k].Name) — $($st[$k].Time)$(if ($st[$k].Note) {" ($($st[$k].Note))"})") }
    $L.Add('')
    $keys = [ordered]@{}; foreach ($s in $st) { foreach ($m in (Get-StageMetrics $s)) { if (-not $keys.Contains($m.Key)) { $keys[$m.Key] = $m } } }
    foreach ($key in $keys.Keys) {
        $row = "$($keys[$key].Title):"; $first = $null
        for ($k = 0; $k -lt $st.Count; $k++) {
            $m = (Get-StageMetrics $st[$k]) | Where-Object Key -eq $key | Select-Object -First 1
            if (-not $m) { $row += "  [$($k + 1)] —"; continue }
            $row += "  [$($k + 1)] $(Format-MeasValue $m)"
            if ($first) { $c = Compare-Metric $first $m; $row += " ($(if ($c.Verdict -eq 'same') {'≈ '})$(Format-Pct $c.Pct))" } else { $first = $m }
        }
        $L.Add($row)
    }
    for ($k = 1; $k -lt $st.Count; $k++) {
        $chg = @(Compare-MeasureState $st[$k - 1].State $st[$k].State)
        if ($chg.Count) { $L.Add(''); $L.Add("Изменения перед замером $($k + 1):"); foreach ($c in $chg) { $L.Add("  • $c") } }
    }
    $L -join "`r`n"
}
