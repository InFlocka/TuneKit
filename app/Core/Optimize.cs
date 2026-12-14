using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace TuneKit
{
    public class StartupEntry { public string Name, Command, Approved, Hive, Tier; public bool Disabled; }

    public class OptItem
    {
        public string Group, Title, Detail, Job, Status;
        /// <summary>Предупреждение: пункт может помешать проверке ПК на читы на GTA 5 RP-серверах (Majestic и др.).</summary>
        public string CheckWarn;
        public bool Default, Irreversible, Done;
        public Action<ChangeSet, OptItem> Apply;
        /// <summary>Вернуть стандартное значение Windows (для пунктов, мешающих проверке на читы).</summary>
        public Action<ChangeSet> Revert;
        public StartupEntry Data;
        public List<string> Pending;
    }

    /// <summary>Вкладка «Оптимизация»: телеметрия, службы, задачи, автозагрузка, сеть, очистка, SFC/DISM, встроенные приложения.</summary>
    public static class Optimize
    {
        static readonly string[] SvcDisable = { "DiagTrack", "dmwappushservice", "diagnosticshub.standardcollector.service", "RetailDemo", "RemoteRegistry",
            "MapsBroker", "WMPNetworkSvc", "Fax", "wisvc", "AJRouter", "NetTcpPortSharing", "PNRPsvc", "p2psvc", "p2pimsvc", "PNRPAutoReg" };
        static readonly string[] SvcManual = { "WerSvc", "DiagSvc", "WdiServiceHost", "WdiSystemHost", "PhoneSvc", "lfsvc", "WalletService", "SCardSvr", "ScDeviceEnum",
            "CscService", "WpcMonSvc", "TroubleshootingSvc", "wercplsupport", "SEMgrSvc", "PerfHost", "SSDPSRV", "upnphost", "fhsvc", "icssvc",
            "RemoteAccess", "SmsRouter", "TapiSrv", "edgeupdate", "edgeupdatem", "GoogleUpdaterService", "gupdate", "gupdatem",
            "MozillaMaintenance", "AdobeARMservice" };
        // Задачи «Совместимость приложений» и очередь отчётов об ошибках не трогаем: по ним видно, какие программы
        // запускались, — их смотрят при проверке ПК на читы (GTA 5 RP). См. TraceCheck.
        static readonly string[] TelemetryTasks = {
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask",
            @"\Microsoft\Windows\Autochk\Proxy",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            @"\Microsoft\Windows\CloudExperienceHost\CreateObjectTask",
            @"\Microsoft\Windows\Maps\MapsToastTask",
            @"\Microsoft\Windows\Maps\MapsUpdateTask",
            @"\Microsoft\Windows\Shell\FamilySafetyMonitor",
            @"\Microsoft\Windows\Shell\FamilySafetyRefreshTask",
            @"\Microsoft\Windows\Retail Demo\CleanupOfflineContent",
            @"\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem" };
        const string VendorTaskRx = "NvTmRep|NvTmMon|NvProfileUpdater|NvDriverUpdateCheck|GFExperienceSelfUpdate|NvNodeLauncher|Adobe Acrobat Update Task|AdobeGCInvoker|CCleaner|OneDrive Standalone Update|Booking|MicrosoftEdgeUpdateBrowserReplacement";
        const string StartupDefaultRx = @"MicrosoftEdgeAutoLaunch|GoogleChromeAutoLaunch|BraveSoftware.*AutoLaunch|com\.squirrel\.Teams\.Teams|^Teams$|^Spotify|CCleaner|iTunesHelper|Booking|WildTangent|Adobe Creative Cloud|AdobeAAMUpdater|Acrobat Assistant|AdobeGCInvoker|CyberLink|McAfee|Norton|SupportAssist|TechHub|HP Support|HPSA|Lenovo Now|Lenovo Welcome|Acer Collection|MSI Companion|GlideX|Skype|Cortana|SunJavaUpdateSched|Logitech Download Assistant|Opera.*Assistant|Update\.exe --processStart|QuickDrop";
        const string StartupAskRx = @"Steam|EpicGamesLauncher|Discord|Battle\.net|EADesktop|EA app|Ubisoft|UplayWebCore|RiotClient|GalaxyClient|OneDrive|Dropbox|GoogleDrive|Google Drive|iCloud|Zoom|Slack|Telegram|WhatsApp|Signal|Wallpaper Engine|wallpaper32|MSIAfterburner|RTSS|OBS|Overwolf|Rainmeter|NZXT CAM|Corsair iCUE|SteelSeries|Razer Synapse|Armoury Crate|MyASUS|Lenovo Vantage|OMEN|Parsec|Plex|Everything|ShareX|f\.lux|Lively|ExitLag|Yandex|Opera";
        const string StartupNeverRx = @"SecurityHealth|Windows Defender|Realtek|RtkAud|RAVCpl|RAVBg|NVIDIA|NvBackend|RadeonSoftware|AMD|igfx|Intel|Synaptics|SynTP|ETD|ELAN|Alps|ApointTray|ATK|ASUS System|HP Hotkey|Lenovo Hotkey|Bluetooth|BTTray|Citrix|VMware|ctfmon|Dolby|Nahimic|Waves|Logitech G HUB|LGHUB|lghub|Elgato|Stream Deck|Fanatec|Thrustmaster|MOZA|TuneKit";
        static readonly string[] AppxSafe = { "Microsoft.Copilot", "Microsoft.Windows.Ai.Copilot.Provider", "Microsoft.549981C3F5F10", "Microsoft.BingNews", "Microsoft.BingWeather",
            "Microsoft.BingFinance", "Microsoft.BingSports", "Microsoft.BingSearch", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.WindowsFeedbackHub",
            "Microsoft.MicrosoftSolitaireCollection", "Microsoft.MixedReality.Portal", "Microsoft.Microsoft3DViewer", "Microsoft.MSPaint", "Microsoft.People",
            "Microsoft.SkypeApp", "Microsoft.PowerAutomateDesktop", "Microsoft.MicrosoftOfficeHub", "Microsoft.Windows.DevHome", "Microsoft.LinkedIn",
            "MicrosoftCorporationII.MicrosoftFamily", "MicrosoftCorporationII.QuickAssist", "MicrosoftWindows.Client.WebExperience", "Clipchamp.Clipchamp",
            "Amazon.com.Amazon", "AmazonVideo.PrimeVideo", "Disney.37853D22215B2", "Netflix.Netflix", "4DF9E0F8.Netflix", "9E2F88E3.Twitter", "TikTok.TikTok",
            "BytedancePte.Ltd.TikTok", "Facebook.Facebook", "Facebook.InstagramBeta", "king.com.CandyCrushSaga", "king.com.CandyCrushSodaSaga",
            "king.com.BubbleWitch3Saga", "king.com.FarmHeroesSaga", "A278AB0D.MarchofEmpires", "GAMELOFTSA.Asphalt8Airborne", "McAfee.McAfeeConsumerAppsSupport",
            "AdobeSystemsIncorporated.AdobePhotoshopExpress", "Microsoft.BingTranslator", "Microsoft.News", "Microsoft.Office.Sway", "Microsoft.Messaging",
            "Microsoft.OneConnect", "Microsoft.Print3D", "Microsoft.Wallet", "Microsoft.NetworkSpeedTest", "Spotify.Spotify", "DolbyLaboratories.DolbyAccess.Trial",
            "WinZipComputing.WinZipUniversal", "ExpressVPN.ExpressVPN", "Booking.comBV.Booking.comforWindows" };
        static readonly string[] AppxOptional = { "microsoft.windowscommunicationsapps", "Microsoft.OutlookForWindows", "Microsoft.YourPhone", "Microsoft.Todos",
            "Microsoft.Office.OneNote", "Microsoft.WindowsMaps", "Microsoft.ZuneVideo", "SpotifyAB.SpotifyMusic", "MSTeams", "MicrosoftTeams",
            "Microsoft.MicrosoftJournal", "Microsoft.Whiteboard" };

        public const string AutostartGroup = "Автозагрузка — фоновые программы (как в Диспетчере задач, можно включить обратно там же)";

        static bool HasPrinter()
        {
            return Util.Wmi("SELECT Name FROM Win32_Printer").Any(p => !Regex.IsMatch(Util.S(p, "Name"), "PDF|XPS|OneNote|Fax|Факс", RegexOptions.IgnoreCase));
        }

        static void RegList(ChangeSet c, params object[][] list)
        {
            foreach (var r in list) c.SetReg((string)r[0], (string)r[1], r[2], r.Length > 3 ? (RegistryValueKind)r[3] : RegistryValueKind.DWord);
        }

        static object[] R(string p, string n, object v) { return new[] { p, n, v }; }
        static object[] RS(string p, string n, string v) { return new object[] { p, n, v, RegistryValueKind.String }; }

        public static List<StartupEntry> StartupEntries()
        {
            var o = new List<StartupEntry>();
            var src = new[] {
                new[] { @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run" },
                new[] { @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run" },
                new[] { @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32" } };
            foreach (var s in src)
            {
                try
                {
                    var root = s[0].StartsWith("HKCU") ? Registry.CurrentUser : RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                    using (var k = root.OpenSubKey(s[0].Substring(5)))
                        if (k != null) foreach (string n in k.GetValueNames()) if (n.Length > 0) o.Add(new StartupEntry { Name = n, Command = Convert.ToString(k.GetValue(n)), Approved = s[1], Hive = s[0].Substring(0, 4) });
                }
                catch { }
            }
            var folders = new[] {
                new[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder" },
                new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder" } };
            foreach (var f in folders)
            {
                try { foreach (var fi in new DirectoryInfo(f[0]).GetFiles()) if (!fi.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) o.Add(new StartupEntry { Name = fi.Name, Command = fi.FullName, Approved = f[1], Hive = Loc.T("Папка") }); }
                catch { }
            }
            foreach (var e in o)
            {
                var cur = Util.RegGet(e.Approved, e.Name) as byte[];
                e.Disabled = cur != null && cur.Length > 0 && cur[0] != 2 && cur[0] != 6;
                string txt = e.Name + " " + e.Command;
                e.Tier = Regex.IsMatch(txt, StartupNeverRx) ? "never" : Regex.IsMatch(txt, StartupDefaultRx) ? "default" : Regex.IsMatch(txt, StartupAskRx) ? "ask" : "unknown";
            }
            return o;
        }

        public static List<string> InstalledAppx()
        {
            string o = Util.Run(Util.Sys32(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; try { Get-AppxPackage -AllUsers -ErrorAction Stop | % Name } catch { Get-AppxPackage | % Name }\"", 60000);
            return o.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Distinct().ToList();
        }

        static int LastAccessValue()
        {
            Match m = Regex.Match(Util.Run(Util.Sys32("fsutil.exe"), "behavior query disablelastaccess", 10000), @"=\s*(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }

        public static List<OptItem> Items(SystemInfo i)
        {
            var L = new List<OptItem>();
            Func<string, string, string, bool, Action<ChangeSet, OptItem>, OptItem> add = (g, t, d, def, ap) => { var x = new OptItem { Group = g, Title = t, Detail = d, Default = def, Apply = ap }; L.Add(x); return x; };
            Func<string, string, string, bool, string, bool, OptItem> job = (g, t, d, def, j, irr) => { var x = new OptItem { Group = g, Title = t, Detail = d, Default = def, Job = j, Irreversible = irr }; L.Add(x); return x; };
            bool laptop = i.Laptop, printer = HasPrinter();

            string g0 = Loc.T("Проверка Windows на повреждения (ничего не удаляет, идёт в фоне)");
            job(g0, Loc.T("Проверка системных файлов — SFC /scannow"), Loc.T("5–15 мин. Чинит повреждённые файлы Windows."), true, "SFC", false);
            job(g0, Loc.T("Проверка хранилища компонентов — DISM, при повреждении восстановление"), Loc.T("5–10 мин. При повреждениях — восстановление (нужен интернет) и повторный SFC."), true, "DISM", false);

            string g1 = Loc.T("Телеметрия, реклама, Copilot");
            add(g1, Loc.T("Телеметрия Windows — минимум, без запросов отзывов"), Loc.T("Минимум данных в Microsoft. Обновления работают."), true, (c, t) => RegList(c,
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0),
                R(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 0),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "LimitDiagnosticLogCollection", 1),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DisableOneSettingsDownloads", 1),
                R(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0),
                R(@"HKCU\SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)));
            add(g1, Loc.T("Реклама: рекламный ID, советы в Пуске и на экране блокировки, автоустановка промо-приложений"), Loc.T("Windows не ставит сама Candy Crush и подобное."), true, (c, t) =>
            {
                RegList(c,
                    R(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
                    R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy", 1),
                    R(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0),
                    R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1),
                    R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableSoftLanding", 1),
                    R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableThirdPartySuggestions", 1),
                    R(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0));
                foreach (string v in new[] { "SystemPaneSuggestionsEnabled", "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled",
                    "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled", "SubscribedContent-310093Enabled", "SubscribedContent-314559Enabled",
                    "RotatingLockScreenOverlayEnabled", "SoftLandingEnabled", "SilentInstalledAppsEnabled", "PreInstalledAppsEnabled", "OemPreInstalledAppsEnabled", "ContentDeliveryAllowed" })
                    c.SetReg(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", v, 0);
            });
            add(g1, Loc.T("Bing в поиске Пуска, Cortana, Copilot, Recall — выключить"), Loc.T("Поиск в Пуске — только по компьютеру."), true, (c, t) => RegList(c,
                R(@"HKCU\SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
                R(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                R(@"HKCU\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                R(@"HKCU\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement", 0),
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "HubsSidebarEnabled", 0)));
            var tl = add(g1, Loc.T("Журнал действий (Timeline) — выключить"), Loc.T("Windows не ведёт историю действий."), false, (c, t) =>
            { foreach (string v in new[] { "EnableActivityFeed", "PublishUserActivities", "UploadUserActivities" }) c.SetReg(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", v, 0); });
            // вернуть: история действий снова ведётся на ПК (отправка в облако Microsoft остаётся выключенной)
            tl.Revert = c => { foreach (string v in new[] { "EnableActivityFeed", "PublishUserActivities" }) c.SetReg(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", v, 1); };
            tl.CheckWarn = Loc.T("проверяющий смотрит, какие программы запускались. Выключенная история действий выглядит как сокрытие следов.");
            add(g1, Loc.T("Оптимизация доставки — только локальная сеть"), Loc.T("Обновления не раздаются чужим ПК через ваш интернет."), true,
                (c, t) => c.SetReg(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 1));
            add(g1, Loc.T("Скрыть кнопки «Виджеты» и Copilot на панели задач, рекламу OneDrive в Проводнике"), Loc.T("Только внешний вид."), true, (c, t) => RegList(c,
                R(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0),
                R(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotButton", 0),
                R(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0)));

            string g2 = Loc.T("Службы и фоновые задачи");
            var dis = SvcDisable.Where(s => { int? st = Util.RegInt(@"HKLM\SYSTEM\CurrentControlSet\Services\" + s, "Start"); return st.HasValue && st != 4; }).ToList();
            add(g2, Loc.T("Отключить службы телеметрии и ненужные (") + dis.Count + Loc.T(" шт.)"), (dis.Count > 0 ? string.Join(", ", dis) : Loc.T("уже отключены")) + Loc.T(". Игры, сеть, звук, Xbox, Bluetooth, Защитник и обновления не трогаются."), dis.Count > 0,
                (c, t) => { foreach (string s in SvcDisable) c.SetServiceStart(s, 4); });
            var man = SvcManual.ToList();
            if (!printer) { man.Add("Spooler"); man.Add("PrintNotify"); }
            if (laptop) man.Remove("lfsvc");
            var manNow = man.Where(s => Util.RegInt(@"HKLM\SYSTEM\CurrentControlSet\Services\" + s, "Start") == 2).ToList();
            add(g2, Loc.T("Редко нужные службы — «вручную» вместо автозапуска (") + manNow.Count + Loc.T(" шт.)"), (manNow.Count > 0 ? string.Join(", ", manNow) : Loc.T("менять нечего")) + Loc.T(". Запустятся сами, когда понадобятся.") + (printer ? Loc.T(" Принтер найден — диспетчер печати не трогаем.") : ""), manNow.Count > 0,
                (c, t) => { foreach (string s in man) c.SetServiceStart(s, 3); });
            var allTasks = Tasks.All();
            int tasksOn = TelemetryTasks.Count(p => allTasks.Any(t => t.Item1 + t.Item2 == p && t.Item3));
            int vendorOn = allTasks.Count(t => Regex.IsMatch(t.Item2, VendorTaskRx) && t.Item3);
            add(g2, Loc.T("Фоновые задачи телеметрии Windows и NVIDIA/Adobe (") + (tasksOn + vendorOn) + Loc.T(" шт.)"), Loc.T("Сбор отзывов и телеметрия Windows и NVIDIA. Обновления и Защитник не трогаются."), tasksOn + vendorOn > 0, (c, t) =>
            {
                foreach (string p in TelemetryTasks) { int k = p.LastIndexOf('\\'); try { c.DisableTask(p.Substring(0, k + 1), p.Substring(k + 1)); } catch { } }
                foreach (var x in allTasks.Where(x => Regex.IsMatch(x.Item2, VendorTaskRx))) { try { c.DisableTask(x.Item1, x.Item2); } catch { } }
            });

            foreach (var e in StartupEntries().Where(e => !e.Disabled && e.Tier != "never"))
            {
                string why = e.Tier == "default" ? Loc.T("Апдейтер, реклама или браузер — лучше отключить.") : e.Tier == "ask" ? Loc.T("Решите сами: программа запустится, когда вы её откроете.") : Loc.T("Неизвестная программа — отключайте, только если знаете, что это.");
                var x = add(AutostartGroup, Loc.T("Не запускать при старте: ") + e.Name, why + "  [" + e.Hive + "] " + e.Command, e.Tier == "default",
                    (c, t) => c.SetReg(t.Data.Approved, t.Data.Name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary));
                x.Data = e;
            }
            add(AutostartGroup, Loc.T("Microsoft Edge: не держать в фоне и не предзагружать при входе"), Loc.T("Edge не висит в фоне и не стартует с Windows."), true, (c, t) => RegList(c,
                R(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0), R(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0)));

            string g3 = Loc.T("Игры, сеть и система");
            int? hb = Util.RegInt(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled");
            add(g3, Loc.T("Быстрый запуск выкл") + (!laptop ? Loc.T(" + гибернация выкл") : ""), Loc.T("Сейчас быстрый запуск: ") + (hb == 0 ? Loc.T("выкл") : Loc.T("вкл")) + Loc.T(". С ним «выключение» — полу-гибернация: драйверы не перезапускаются, копятся сбои.") + (!laptop ? Loc.T(" Без гибернации освободится несколько ГБ на C:.") : ""), hb != 0, (c, t) =>
            {
                c.SetReg(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0);
                if (laptop) return;
                int? was = Util.RegInt(@"HKLM\SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled");
                if (c.DryRun) { if (was == 1) c.Diff.Add(Loc.T("гибернация включена")); return; }
                c.Add(new BackupItem { Type = "hibernate", Was = was == 1 });
                Util.Run(Util.Sys32("powercfg.exe"), "/hibernate off", 20000);
            });
            int la = LastAccessValue();
            add(g3, Loc.T("Отметки последнего доступа к файлам (NTFS) — выключить"), Loc.T("Меньше лишних записей на диск. Сейчас: ") + la + Loc.T(" (1 или 3 — уже выкл)."), la == 0 || la == 2, (c, t) =>
            {
                int v = LastAccessValue();
                if (c.DryRun) { if (v == 0 || v == 2) c.Diff.Add("disablelastaccess = " + v); return; }
                c.Add(new BackupItem { Type = "lastaccess", Value = v < 0 ? 2 : v });
                Util.Run(Util.Sys32("fsutil.exe"), "behavior set disablelastaccess 1", 10000);
            });
            add(g3, Loc.T("Сеть: алгоритм Нейгла выкл на активных адаптерах"), Loc.T("Почти не влияет: GTA 5 RP, CS2 и большинство онлайн-игр работают по UDP. Может помочь старым TCP-играм."), false, (c, t) =>
            {
                const string ifs = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\";
                foreach (var a in NetworkInterface.GetAllNetworkInterfaces().Where(a => a.OperationalStatus == OperationalStatus.Up && a.NetworkInterfaceType != NetworkInterfaceType.Loopback && a.NetworkInterfaceType != NetworkInterfaceType.Tunnel))
                {
                    string k = ifs + a.Id;
                    if (!Util.RegExists(k)) continue;
                    c.SetReg(k, "TcpAckFrequency", 1); c.SetReg(k, "TCPNoDelay", 1); c.SetReg(k, "TcpDelAckTicks", 0);
                }
            });
            add(g3, Loc.T("Сеть и планировщик мультимедиа: без ограничения сети, больше ЦП игре"), Loc.T("Замеры пользы для FPS не показывают. Оставлено для тех, кто хочет попробовать."), false, (c, t) =>
            {
                c.SetReg(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", 0xffffffffu);
                c.SetReg(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 10);
            });
            add(g3, Loc.T("Мерцание или рывки в окне: выключить MPO"), Loc.T("Только если есть мерцание, чёрные вспышки или рывки в оконном режиме. Способ NVIDIA. На части сборок Windows 11 может не действовать."), false,
                (c, t) => c.SetReg(@"HKLM\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5));
            string ms = Convert.ToString(Util.RegGet(@"HKCU\Control Panel\Mouse", "MouseSpeed"));
            add(g3, Loc.T("Мышь: «Повышенная точность указателя» (ускорение) — выключить"), Loc.T("Сейчас: ") + (ms == "0" ? Loc.T("выкл") : Loc.T("вкл")) + Loc.T(". Меняет ощущение мыши — включайте, только если хотите. Применится после повторного входа."), false, (c, t) => RegList(c,
                RS(@"HKCU\Control Panel\Mouse", "MouseSpeed", "0"), RS(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "0"), RS(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "0")));

            string g4 = Loc.T("Очистка диска (удаляет только мусор; выполняется в фоне)");
            job(g4, Loc.T("Временные файлы (старше 24 часов)"), Loc.T("Свежие файлы (идущие установки) не трогаются."), false, "TEMP", true)
                .CheckWarn = Loc.T("в папке %TEMP% остаются следы запущенных программ. Очищенная перед проверкой папка выглядит как сокрытие следов.");
            job(g4, Loc.T("Кэш загрузок Windows Update и оптимизации доставки"), Loc.T("Уже установленные обновления не затрагиваются."), true, "WU", true);
            job(g4, Loc.T("Отчёты об ошибках, дампы памяти, старые логи CBS/DISM"), "", false, "WER", true)
                .CheckWarn = Loc.T("проверяющий открывает архив отчётов об ошибках (ReportArchive): там видны падения программ, в том числе читов. Пустой архив вызывает подозрение.");
            job(g4, Loc.T(@"Остатки установщиков драйверов (C:\NVIDIA, C:\AMD)"), "", true, "GPUINST", true);
            job(g4, Loc.T("Сжатие хранилища компонентов WinSxS (DISM /StartComponentCleanup)"), Loc.T("5–20 мин. Удаляет старые версии компонентов."), true, "COMPONENTS", true);
            var sense = add(g4, Loc.T("Контроль памяти: автоочистка временных файлов раз в месяц"), Loc.T("Корзину и «Загрузки» не трогает."), false, (c, t) =>
            {
                const string sp = @"HKCU\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";
                RegList(c, R(sp, "01", 1), R(sp, "2048", 30), R(sp, "04", 1), R(sp, "08", 0), R(sp, "32", 0));
            });
            sense.Revert = c => c.SetReg(@"HKCU\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 0);
            sense.CheckWarn = Loc.T("Windows будет сама чистить временные файлы, а перед проверкой их чистить нельзя.");
            job(g4, Loc.T("Очистить корзину"), Loc.T("Восстановить файлы из корзины после этого будет нельзя."), false, "RECYCLE", true)
                .CheckWarn = Loc.T("не очищайте корзину перед проверкой — это выглядит как сокрытие следов.");
            job(g4, Loc.T("Кэш браузеров (Chrome, Edge, Brave, Firefox, Яндекс, Opera)"), Loc.T("Закройте браузеры. Пароли и история не удаляются; первые заходы на сайты будут чуть медленнее."), false, "BROWSER", true)
                .CheckWarn = Loc.T("очистка браузеров перед проверкой может выглядеть как сокрытие следов.");

            string g5 = Loc.T("Встроенные приложения Windows (удаление — вернуть только переустановкой из Microsoft Store)");
            var names = new HashSet<string>(InstalledAppx(), StringComparer.OrdinalIgnoreCase);
            foreach (string n in AppxSafe.Where(names.Contains)) job(g5, Loc.T("Удалить: ") + n, Loc.T("Реклама, пробные версии, промо-игры — Windows без них работает."), true, "APPX:" + n, true);
            foreach (string n in AppxOptional.Where(names.Contains)) job(g5, Loc.T("Удалить: ") + n, Loc.T("Может пригодиться (почта, телефон, заметки, Teams) — удаляйте, только если не пользуетесь."), false, "APPX:" + n, true);
            if (!L.Any(x => x.Job != null && x.Job.StartsWith("APPX:"))) L.Add(new OptItem { Group = g5, Title = Loc.T("Рекламных и пробных встроенных приложений не найдено"), Detail = "", Done = true });
            if (!L.Any(x => x.Group == AutostartGroup && x.Data != null)) L.Insert(0, new OptItem { Group = AutostartGroup, Title = Loc.T("Лишних программ в автозагрузке не найдено"), Detail = "", Done = true });

            // «Уже сделано»: каждый пункт прогоняется вхолостую — только сравнение значений
            foreach (var t in L)
            {
                if (t.Apply == null || t.Data != null) continue;
                var dry = new ChangeSet { DryRun = true };
                try { t.Apply(dry, t); } catch (Exception ex) { dry.Diff.Add(Loc.T("ошибка проверки: ") + ex.Message); }
                if (dry.Diff.Count == 0) { t.Done = true; t.Default = false; }
                else { t.Pending = dry.Diff; t.Status = Loc.T("не сделано: осталось изменить ") + dry.Diff.Count + Loc.T(" (наведите — что именно)"); }
            }
            foreach (var t in L)
            {
                if (t.Done || t.Status != null) continue;
                if (t.Job != null) t.Status = Loc.T("разовое: только по кнопке «Выполнить отмеченное», можно повторять раз в 1–2 месяца");
                else if (t.Data != null) t.Status = Loc.T("сейчас запускается с Windows");
            }
            return L;
        }

        // ------------------------------------------------------------ быстрые пункты (реестр)
        public static List<string> ApplyQuick(IEnumerable<OptItem> items, ChangeSet c)
        {
            var msg = new List<string>();
            foreach (var t in items)
            {
                c.CurrentItem = ChangeSet.ItemKey(t.Title);
                try { t.Apply(c, t); msg.Add("✔ " + t.Title); }
                catch (Exception ex) { msg.Add("✖ " + t.Title + ": " + ex.Message); }
            }
            return msg;
        }

        // ------------------------------------------------------------ фоновое задание
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        /// <summary>SFC, DISM, очистка, удаление приложений — в отдельном потоке, построчный лог.</summary>
        public static Thread RunJob(List<string> keys, Action<string> log, Action done)
        {
            var th = new Thread(() =>
            {
                Action<string> W = s => log(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
                try { JobBody(keys, W); }
                catch (Exception ex) { W(Loc.T("Ошибка: ") + ex.Message); }
                W(Loc.T("ЗАДАНИЕ ЗАВЕРШЕНО"));
                done();
            });
            th.IsBackground = true;
            th.Start();
            return th;
        }

        static void JobBody(List<string> keys, Action<string> W)
        {
            string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
            long free0 = new DriveInfo(sysDrive).AvailableFreeSpace;
            DateTime cutoff = DateTime.Now.AddHours(-24);
            W(Loc.T("Старт фонового задания TuneKit"));
            Action runSfc = () =>
            {
                int code; string o = RunUnicode(Util.Sys32("sfc.exe"), "/scannow", out code);
                foreach (string l in Regex.Split(o.Replace("\0", ""), "[\r\n]+")) { string t = l.Trim(); if (t.Length > 0 && !Regex.IsMatch(t, @"\d+\s*%")) W(t); }
                W(Loc.T("SFC завершена (код ") + code + ").");
            };
            Func<string, string[]> dism = a => Util.Run(Util.Sys32("dism.exe"), a, 3600000).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(s => s.Trim().Length > 0 && !Regex.IsMatch(s, @"\[[= ]*\d")).ToArray();
            if (keys.Contains("SFC")) { W(Loc.T("--- Проверка системных файлов: SFC /scannow (5–15 мин) ---")); runSfc(); }
            if (keys.Contains("DISM"))
            {
                W(Loc.T("--- Проверка хранилища компонентов: DISM /ScanHealth (5–10 мин) ---"));
                var o = dism("/Online /Cleanup-Image /ScanHealth");
                foreach (var s in o.Skip(Math.Max(0, o.Length - 3))) W(s.Trim());
                string txt = string.Join(" ", o);
                if (!Regex.IsMatch(txt, "No component store corruption|не обнаружено") && Regex.IsMatch(txt, "is repairable|cannot be repaired|подлежит восстановлению|не может быть восстановлено"))
                {
                    W(Loc.T("Найдены повреждения — DISM /RestoreHealth (10–30 мин, нужен интернет)..."));
                    var r = dism("/Online /Cleanup-Image /RestoreHealth");
                    foreach (var s in r.Skip(Math.Max(0, r.Length - 3))) W(s.Trim());
                    W(Loc.T("Повторная проверка SFC после восстановления...")); runSfc();
                }
                else W(Loc.T("Хранилище компонентов в порядке."));
            }
            if (keys.Contains("TEMP"))
            {
                W(Loc.T("--- Временные файлы ---"));
                long mb = ClearOld(Path.GetTempPath(), cutoff) + ClearOld(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"), cutoff);
                string users = Path.Combine(sysDrive, "Users");
                try
                {
                    foreach (var u in new DirectoryInfo(users).GetDirectories())
                        if (!new[] { "Public", "Default", "All Users", "Default User" }.Contains(u.Name)) mb += ClearOld(Path.Combine(u.FullName, @"AppData\Local\Temp"), cutoff);
                }
                catch { }
                W(Loc.T("Временные файлы: ~") + mb + Loc.T(" МБ"));
            }
            if (keys.Contains("WU"))
            {
                W(Loc.T("--- Кэш Windows Update ---"));
                Util.Run(Util.Sys32("net.exe"), "stop wuauserv /y", 60000);
                string wu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SoftwareDistribution\Download");
                long mb = ClearOld(wu, DateTime.MaxValue);
                Util.Run(Util.Sys32("net.exe"), "start wuauserv", 60000);
                W(Loc.T("Кэш Windows Update: ~") + mb + Loc.T(" МБ"));
                string r = Util.Run(Util.Sys32(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -Command \"try { Delete-DeliveryOptimizationCache -Force -ErrorAction Stop; 'ok' } catch { $_.Exception.Message.Split([char]10)[0] }\"", 120000).Trim();
                W(r == "ok" ? Loc.T("Кэш оптимизации доставки очищен") : Loc.T("Кэш оптимизации доставки: ") + r);
            }
            if (keys.Contains("WER"))
            {
                W(Loc.T("--- Отчёты об ошибках, дампы, логи ---"));
                string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (string d in new[] { pd + @"\Microsoft\Windows\WER\ReportQueue", pd + @"\Microsoft\Windows\WER\ReportArchive", la + @"\Microsoft\Windows\WER\ReportQueue", win + @"\Minidump", win + @"\LiveKernelReports" })
                    ClearOld(d, DateTime.MaxValue);
                foreach (string d in new[] { win + @"\Logs\CBS", win + @"\Logs\DISM" })
                    try { foreach (var f in new DirectoryInfo(d).GetFiles("*.log")) if (f.LastWriteTime < cutoff) try { f.Delete(); } catch { } } catch { }
                try { File.Delete(win + @"\MEMORY.DMP"); } catch { }
                W(Loc.T("Готово"));
            }
            if (keys.Contains("GPUINST"))
            {
                W(Loc.T("--- Остатки установщиков драйверов ---"));
                foreach (string d in new[] { sysDrive + "NVIDIA", sysDrive + "AMD", Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) + @"\NVIDIA Corporation\Downloader" })
                    if (Directory.Exists(d)) { try { Directory.Delete(d, true); } catch { ClearOld(d, DateTime.MaxValue); } W(Loc.T("удалено: ") + d); }
            }
            if (keys.Contains("RECYCLE")) { W(Loc.T("--- Корзина ---")); SHEmptyRecycleBin(IntPtr.Zero, null, 0x7); W(Loc.T("Корзина очищена")); }
            if (keys.Contains("BROWSER"))
            {
                W(Loc.T("--- Кэш браузеров ---"));
                string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ad = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var roots = new[] { la + @"\Google\Chrome\User Data", la + @"\Microsoft\Edge\User Data", la + @"\BraveSoftware\Brave-Browser\User Data", la + @"\Yandex\YandexBrowser\User Data" };
                foreach (string r in roots)
                    try { foreach (var p in new DirectoryInfo(r).GetDirectories()) { ClearOld(Path.Combine(p.FullName, "Cache"), DateTime.MaxValue); ClearOld(Path.Combine(p.FullName, "Code Cache"), DateTime.MaxValue); } } catch { }
                foreach (string r in new[] { ad + @"\Opera Software", la + @"\Opera Software" })
                    try { foreach (var p in new DirectoryInfo(r).GetDirectories()) ClearOld(Path.Combine(p.FullName, "Cache"), DateTime.MaxValue); } catch { }
                try { foreach (var p in new DirectoryInfo(la + @"\Mozilla\Firefox\Profiles").GetDirectories()) ClearOld(Path.Combine(p.FullName, "cache2"), DateTime.MaxValue); } catch { }
                W(Loc.T("Кэш браузеров очищен (файлы открытых браузеров пропущены)"));
            }
            var appx = keys.Where(k => k.StartsWith("APPX:")).Select(k => k.Substring(5)).ToList();
            if (appx.Count > 0)
            {
                W(Loc.T("--- Удаление встроенных приложений ---"));
                string list = string.Join(",", appx.Select(a => "'" + a.Replace("'", "''") + "'"));
                string ps = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $prov=@(); try { $prov=@(Get-AppxProvisionedPackage -Online -ErrorAction Stop) } catch {}; foreach ($n in @(" + list + ")) { foreach ($x in @(Get-AppxPackage -AllUsers -Name $n -ErrorAction SilentlyContinue)) { try { $x | Remove-AppxPackage -AllUsers -ErrorAction Stop; \"" + PsText(Loc.T("удалено: ")) + "$n\" } catch { \"" + PsText(Loc.T("не удалось удалить ")) + "$n : $($_.Exception.Message.Split([char]10)[0])\" } }; foreach ($p in @($prov | ? { $_.DisplayName -eq $n })) { try { $p | Remove-AppxProvisionedPackage -Online -ErrorAction Stop | Out-Null } catch {} } }";
                string o = RunUtf8(Util.Sys32(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(ps)), 1800000);
                foreach (string l in o.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) W(l.Trim());
            }
            if (keys.Contains("COMPONENTS"))
            {
                W(Loc.T("--- Сжатие хранилища компонентов: DISM /StartComponentCleanup (5–20 мин) ---"));
                var o = dism("/Online /Cleanup-Image /StartComponentCleanup");
                foreach (var s in o.Skip(Math.Max(0, o.Length - 2))) W(s.Trim());
            }
            long free1 = new DriveInfo(sysDrive).AvailableFreeSpace;
            W(string.Format(Loc.T("Свободно на C: было {0:N1} ГБ, стало {1:N1} ГБ (освобождено {2:N1} ГБ)"), free0 / 1073741824.0, free1 / 1073741824.0, (free1 - free0) / 1073741824.0));
        }

        /// <summary>Удаляет файлы старше cutoff (рекурсивно), затем пустые папки. Возвращает МБ.</summary>
        static long ClearOld(string path, DateTime cutoff)
        {
            long bytes = 0;
            if (!Directory.Exists(path)) return 0;
            try
            {
                foreach (string f in SafeFiles(path))
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        if (fi.LastWriteTime >= cutoff || f.IndexOf(@"\Temp\claude", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        long len = fi.Length; fi.Attributes = FileAttributes.Normal; fi.Delete(); bytes += len;
                    }
                    catch { }
                }
                foreach (string d in SafeDirs(path).OrderByDescending(d => d.Length))
                    try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            }
            catch { }
            return bytes / 1048576;
        }

        static IEnumerable<string> SafeFiles(string root)
        {
            var st = new Stack<string>(); st.Push(root);
            while (st.Count > 0)
            {
                string d = st.Pop(); string[] fs = new string[0], ds = new string[0];
                try { fs = Directory.GetFiles(d); ds = Directory.GetDirectories(d); } catch { }
                foreach (string f in fs) yield return f;
                foreach (string x in ds) if ((new DirectoryInfo(x).Attributes & FileAttributes.ReparsePoint) == 0) st.Push(x);
            }
        }

        static IEnumerable<string> SafeDirs(string root)
        {
            var st = new Stack<string>(); st.Push(root);
            while (st.Count > 0)
            {
                string d = st.Pop(); string[] ds = new string[0];
                try { ds = Directory.GetDirectories(d); } catch { }
                foreach (string x in ds) if ((new DirectoryInfo(x).Attributes & FileAttributes.ReparsePoint) == 0) { yield return x; st.Push(x); }
            }
        }

        // Текст для вставки в строку PowerShell в двойных кавычках: убираем символы, которые PowerShell понимает по-особому.
        static string PsText(string t) { return t.Replace("`", "").Replace("$", "").Replace("\"", "'"); }
        static string RunUnicode(string exe, string args, out int code)
        {
            code = -1;
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.Unicode };
            using (var p = Process.Start(psi)) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); code = p.ExitCode; return o; }
        }

        static string RunUtf8(string exe, string args, int timeout)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
            using (var p = Process.Start(psi)) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(timeout); return o; }
        }
    }
}
