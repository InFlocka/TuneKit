// Проверка «следов» Windows: то, что смотрят при проверке ПК на читы на GTA 5 RP-серверах (Majestic и др.).
// Если запуск программ, недавние файлы или отчёты об ошибках выключены (другим оптимизатором, «твикером» или самим
// TuneKit), проверяющий видит пустоту — это выглядит как сокрытие следов. Здесь только чтение и возврат стандартных
// значений Windows через ChangeSet (с резервной копией и откатом). Официального списка правил серверов нет — это
// общеизвестные места Windows, где остаётся история запуска программ.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace TuneKit
{
    public class TraceItem
    {
        public string Title, Detail, Problem;   // Problem == null — всё в порядке
        public bool Manual;                      // исправить можно только вручную
        public Action<ChangeSet> Fix;
        public bool Ok { get { return Problem == null; } }
    }

    public static class TraceCheck
    {
        const string Svc = @"HKLM\SYSTEM\CurrentControlSet\Services\";
        const string Adv = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string PolExpU = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        const string PolExpM = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        const string PolSysU = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System";
        const string PolSysM = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
        const string PolWinSys = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\System";
        const string Wer = @"HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting";
        const string WerPol = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting";
        const string AppCompat = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\AppCompat";
        const string Prefetch = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";
        static readonly string[] AppTasks = {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Application Experience\PcaPatchDbTask" };
        // программы, меняющие оболочку Windows (меню «Пуск», Проводник, панель задач)
        const string ShellModsRx = "ExplorerPatcher|StartAllBack|StartIsBack|Open-Shell|Classic Shell|Start11|Windhawk|WindowBlinds|Stardock Fences|TranslucentTB";

        static bool ServiceOff(string name) { return Util.RegInt(Svc + name, "Start") == 4; }
        static bool Is(string path, string name, int v) { return Util.RegInt(path, name) == v; }

        public static List<TraceItem> Run()
        {
            var L = new List<TraceItem>();
            Func<string, string, TraceItem> add = (t, d) => { var x = new TraceItem { Title = t, Detail = d }; L.Add(x); return x; };
            var bad = new List<string>();

            // 1. Prefetch + SysMain: по папке Prefetch видно, какие программы запускались
            bad.Clear();
            if (Is(Prefetch, "EnablePrefetcher", 0)) bad.Add("EnablePrefetcher = 0");
            if (ServiceOff("SysMain")) bad.Add(Loc.T("служба SysMain отключена"));
            string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch");
            if (!Directory.Exists(pf)) bad.Add(Loc.T("папки Prefetch нет"));
            var i1 = add(Loc.T("Prefetch и служба SysMain"), Loc.T("Папка C:\\Windows\\Prefetch показывает, какие программы запускались."));
            if (bad.Count > 0) i1.Problem = string.Join("; ", bad);
            i1.Fix = c =>
            {
                if (Is(Prefetch, "EnablePrefetcher", 0)) c.SetReg(Prefetch, "EnablePrefetcher", 3);
                c.RestoreService("SysMain", 2);
                try { Directory.CreateDirectory(pf); } catch { }
            };

            // 2. Недавние файлы (Recent) и учёт запуска программ (UserAssist)
            bad.Clear();
            if (Is(Adv, "Start_TrackDocs", 0)) bad.Add(Loc.T("учёт недавних файлов выключен"));
            if (Is(Adv, "Start_TrackProgs", 0)) bad.Add(Loc.T("учёт запуска программ выключен"));
            foreach (var p in new[] { PolExpU, PolExpM })
                foreach (var n in new[] { "NoRecentDocsHistory", "ClearRecentDocsOnExit", "NoInstrumentation" })
                    if (Is(p, n, 1)) bad.Add(Loc.T("политика ") + n);
            if (!Directory.Exists(Environment.GetFolderPath(Environment.SpecialFolder.Recent))) bad.Add(Loc.T("папки Recent нет"));
            var i2 = add(Loc.T("Недавние файлы и учёт запуска программ"), Loc.T("Папка Recent и записи UserAssist показывают, что открывали и запускали."));
            if (bad.Count > 0) i2.Problem = string.Join("; ", bad);
            i2.Fix = c =>
            {
                if (Is(Adv, "Start_TrackDocs", 0)) c.SetReg(Adv, "Start_TrackDocs", 1);
                if (Is(Adv, "Start_TrackProgs", 0)) c.SetReg(Adv, "Start_TrackProgs", 1);
                foreach (var p in new[] { PolExpU, PolExpM })
                    foreach (var n in new[] { "NoRecentDocsHistory", "ClearRecentDocsOnExit", "NoInstrumentation" })
                        if (Is(p, n, 1)) c.SetReg(p, n, 0);
                try { Directory.CreateDirectory(Environment.GetFolderPath(Environment.SpecialFolder.Recent)); } catch { }
            };

            // 3. Журнал действий (Timeline)
            bad.Clear();
            foreach (var n in new[] { "EnableActivityFeed", "PublishUserActivities" }) if (Is(PolWinSys, n, 0)) bad.Add(n + " = 0");
            var i3 = add(Loc.T("Журнал действий Windows"), Loc.T("История действий и запущенных программ."));
            if (bad.Count > 0) i3.Problem = string.Join("; ", bad);
            i3.Fix = c => { foreach (var n in new[] { "EnableActivityFeed", "PublishUserActivities" }) if (Is(PolWinSys, n, 0)) c.SetReg(PolWinSys, n, 1); };

            // 4. BAM и помощник совместимости: тоже записывают запуски программ
            bad.Clear();
            if (ServiceOff("bam")) bad.Add(Loc.T("служба BAM отключена"));
            if (ServiceOff("PcaSvc")) bad.Add(Loc.T("служба PcaSvc отключена"));
            if (Is(AppCompat, "DisablePCA", 1)) bad.Add(Loc.T("политика DisablePCA"));
            int tasksOff = AppTasks.Count(t => { int k = t.LastIndexOf('\\'); return Tasks.IsEnabled(t.Substring(0, k + 1), t.Substring(k + 1)) == false; });
            if (tasksOff > 0) bad.Add(Loc.T("выключено задач «Совместимость приложений»: ") + tasksOff);
            var i4 = add(Loc.T("Учёт запуска программ (BAM, совместимость)"), Loc.T("BAM, помощник совместимости и задачи «Совместимость приложений» записывают, какие программы запускались."));
            if (bad.Count > 0) i4.Problem = string.Join("; ", bad);
            i4.Fix = c =>
            {
                c.RestoreService("bam", 1);
                c.RestoreService("PcaSvc", 2);
                if (Is(AppCompat, "DisablePCA", 1)) c.SetReg(AppCompat, "DisablePCA", 0);
                foreach (var t in AppTasks) { int k = t.LastIndexOf('\\'); try { c.EnableTask(t.Substring(0, k + 1), t.Substring(k + 1)); } catch { } }
            };

            // 5. Отчёты об ошибках (архив ReportArchive)
            bad.Clear();
            if (ServiceOff("WerSvc")) bad.Add(Loc.T("служба WerSvc отключена"));
            if (Is(Wer, "Disabled", 1) || Is(WerPol, "Disabled", 1)) bad.Add(Loc.T("отчёты об ошибках выключены"));
            var i5 = add(Loc.T("Отчёты об ошибках Windows"), Loc.T("В архиве отчётов видны падения программ, в том числе читов."));
            if (bad.Count > 0) i5.Problem = string.Join("; ", bad);
            i5.Fix = c =>
            {
                c.RestoreService("WerSvc", 3);
                if (Is(Wer, "Disabled", 1)) c.SetReg(Wer, "Disabled", 0);
                if (Is(WerPol, "Disabled", 1)) c.SetReg(WerPol, "Disabled", 0);
            };

            // 6. Журналы событий и статистика сети
            bad.Clear();
            if (ServiceOff("EventLog")) bad.Add(Loc.T("служба журнала событий отключена"));
            if (ServiceOff("DusmSvc")) bad.Add(Loc.T("служба «Использование данных» (DusmSvc) отключена"));
            var i6 = add(Loc.T("Журналы событий и статистика сети"), Loc.T("Журналы Windows и «Использование данных» показывают, что работало и выходило в интернет."));
            if (bad.Count > 0) i6.Problem = string.Join("; ", bad);
            i6.Fix = c => { c.RestoreService("EventLog", 2); c.RestoreService("DusmSvc", 2); };

            // 7. Редактор реестра не заблокирован
            bad.Clear();
            if (Is(PolSysU, "DisableRegistryTools", 1) || Is(PolSysU, "DisableRegistryTools", 2) || Is(PolSysM, "DisableRegistryTools", 1) || Is(PolSysM, "DisableRegistryTools", 2))
                bad.Add(Loc.T("политика DisableRegistryTools"));
            var i7 = add(Loc.T("Редактор реестра"), Loc.T("Проверяющий смотрит реестр. Заблокированный regedit — повод для бана."));
            if (bad.Count > 0) i7.Problem = string.Join("; ", bad);
            i7.Fix = c => { foreach (var p in new[] { PolSysU, PolSysM }) if (Util.RegInt(p, "DisableRegistryTools") > 0) c.SetReg(p, "DisableRegistryTools", 0); };

            // 8. Программы, меняющие оболочку Windows — только вручную
            var mods = InstalledNames().Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, ShellModsRx, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Distinct().ToList();
            var i8 = add(Loc.T("Программы, меняющие оболочку Windows"), Loc.T("Меняют «Пуск», Проводник и панель задач и могут прятать окна — на проверках их обычно не допускают."));
            i8.Manual = true;
            if (mods.Count > 0) i8.Problem = Loc.T("установлено: ") + string.Join(", ", mods) + Loc.T(". Удалите через «Параметры → Приложения».");
            return L;
        }

        static IEnumerable<string> InstalledNames()
        {
            var r = new List<string>();
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    try
                    {
                        using (var root = RegistryKey.OpenBaseKey(hive, view))
                        using (var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                            if (k != null)
                                foreach (string s in k.GetSubKeyNames())
                                    try { using (var sk = k.OpenSubKey(s)) { string n = sk == null ? null : sk.GetValue("DisplayName") as string; if (!string.IsNullOrEmpty(n)) r.Add(n); } } catch { }
                    }
                    catch { }
            return r;
        }
    }
}
