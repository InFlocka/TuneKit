using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Path = System.Windows.Shapes.Path;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace TuneKit
{
    public static class WinApi
    {
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        /// <summary>TuneKit уже открыт — показываем его окно вместо второй копии.</summary>
        public static void ActivateExisting()
        {
            var me = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName(me.ProcessName))
            {
                if (p.Id == me.Id || p.MainWindowHandle == IntPtr.Zero) continue;
                if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);
                SetForegroundWindow(p.MainWindowHandle);
                return;
            }
        }
    }

    class Gauge : Anim.ITween
    {
        public Path Arc; public TextBlock Value, Sub; public double Max; public string Color; public double Warn, Hot; public double Last = -1;
        // плавная «стрелка»: показанное значение догоняет новое за ~0,3 с
        public double ShownF, TargetF, ShownV, TargetV; public string Final = "—", Fmt = "0"; public bool Off = true;
        public Func<double, Geometry> ArcOf;
        public bool Step(double k)
        {
            if (Off) return false;
            ShownF += (TargetF - ShownF) * k; ShownV += (TargetV - ShownV) * k;
            bool done = Math.Abs(TargetF - ShownF) < 0.0015 && Math.Abs(TargetV - ShownV) < Math.Max(0.05, Math.Abs(TargetV) * 0.003);
            if (done) { ShownF = TargetF; ShownV = TargetV; }
            Arc.Data = ArcOf(ShownF);
            Value.Text = done ? Final : ShownV.ToString(Fmt, Loc.Culture);
            return !done;
        }
    }

    class Chart
    {
        public Canvas Canvas; public double Min, Max; public List<Tuple<Line, TextBlock>> Grid = new List<Tuple<Line, TextBlock>>(); public List<Tuple<Polyline, Polygon>> Lines = new List<Tuple<Polyline, Polygon>>();
    }

    class CoreBar { public Border Fill; public TextBlock Pct, Tag; }
    class TweakRow { public TweakItem Tweak; public CheckBox Check; public ComboBox Combo; public TextBlock Hint; public WrapPanel Chips; public TextBlock Allowed; }
    class OptRow { public OptItem Item; public CheckBox Check; }
    class MeasPending { public string Name, Note, Hogs; public List<KeyValuePair<string, string>> State; public List<double[]> Load = new List<double[]>(); }

    public partial class MainWindow : Window
    {
        static CultureInfo Ru { get { return Loc.Culture; } }
        readonly Dictionary<string, SolidColorBrush> brushes = new Dictionary<string, SolidColorBrush>();

        SystemInfo info;
        readonly StringBuilder testLog = new StringBuilder();
        string lastCsv, lastApply, lastOptJob;
        readonly CpuTest cpu = new CpuTest();
        readonly MemTest mem = new MemTest();
        string activeTest;
        DateTime testStart, lastMhzAt;
        int? mhz;
        bool closing, scanning;
        readonly bool isAdmin = Util.IsAdmin;
        string lhmState = "ok";
        readonly Settings settings = Settings.Load();

        // датчики
        SensorMonitor mon;
        bool isAmdCpu;
        Dictionary<string, Gauge> g = new Dictionary<string, Gauge>();
        Chart chLoad, chTemp;
        readonly List<CoreBar> coreBars = new List<CoreBar>();
        double barH = 76;
        readonly Dictionary<string, TextBlock> det = new Dictionary<string, TextBlock>();
        string hintKey;
        BuiltinRecorder rec;

        // память
        ZenReader zen; Tm5Run tm5; Tm5Watch tm5Watch; ZenSnap lastZen;
        bool zenSupported, zenMissing, tm5Missing;
        string cpuNameMem = "";
        readonly HashSet<string> toolJobs = new HashSet<string>();

        // настройка / оптимизация
        List<TweakRow> tweakRows = new List<TweakRow>();
        List<OptRow> optRows = new List<OptRow>();
        System.Threading.Thread optJob; DateTime optJobStart; string optLog;
        readonly ConcurrentQueue<string> optQueue = new ConcurrentQueue<string>();

        // замеры
        Bench bench; MeasPending measPending;
        List<TraceItem> traces;

        // обновления и драйвер
        Task<UpdateInfo> updTask; bool updManual;
        Task<string> drvTask;
        string sensKey;

        readonly DispatcherTimer testTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        readonly DispatcherTimer toolTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer dashTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer optTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        public MainWindow()
        {
            Anim.Enabled = settings.Initial("ui|anim", true);
            InitializeComponent();
            Loc.TranslateTree(this);
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Resources/TuneKit.ico")); } catch { }
            SourceInitialized += (s, e) =>
            {
                // чёрная системная рамка (Windows 11; на Windows 10 — тёмная)
                IntPtr h = new WindowInteropHelper(this).Handle;
                foreach (var a in new[] { new[] { 20, 1 }, new[] { 19, 1 }, new[] { 35, 0 }, new[] { 34, 0 }, new[] { 36, 0x00ECE8E6 } })
                { int v = a[1]; try { WinApi.DwmSetWindowAttribute(h, a[0], ref v, 4); } catch { } }
            };
            WireEvents();
            InitHeader();
            InitMemoryTab();
            foreach (var p in Measures.Presets) CmbMeasPreset.Items.Add(p);
            try { ShowMeasures(); } catch (Exception ex) { TxtMeasState.Text = Loc.T("Не удалось показать замеры: ") + ex.Message; }
            InitDashboard();
            testTimer.Tick += (s, e) => TestTick();
            toolTimer.Tick += (s, e) => { try { ToolsTick(); } catch { } };
            dashTimer.Tick += (s, e) => { if (Tabs.SelectedIndex == 0) try { UpdateDashboard(); } catch { } };
            optTimer.Tick += (s, e) => OptTick();
            testTimer.Start(); toolTimer.Start(); dashTimer.Start(); optTimer.Start();
            Loaded += (s, e) => { Anim.Rise(Root, 0, 8, 420); Anim.Finish(new[] { Root }, 900); };
            ContentRendered += OnRendered;
            Closing += OnClosing;
        }

        // ================================================================ общие помощники
        SolidColorBrush B(string c)
        {
            SolidColorBrush b;
            if (!brushes.TryGetValue(c, out b)) { b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); brushes[c] = b; }
            return b;
        }
        static string N(double v, string fmt = "0") { return double.IsNaN(v) ? "—" : v.ToString(fmt, Ru); }

        void SetStatus(string s)
        {
            Status.Text = s;
            try { Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background); } catch { }
        }

        void AddTestLog(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            testLog.Append(s); TxtTest.Visibility = Visibility.Visible; TxtTest.AppendText(s); TxtTest.ScrollToEnd();
        }

        static double ComboValue(ComboBox c) { return double.Parse(((ComboBoxItem)c.SelectedItem).Content.ToString(), CultureInfo.InvariantCulture); }
        bool Ask(string q, string title = "TuneKit", MessageBoxImage img = MessageBoxImage.Question) { return Dialog.Ask(this, q, title, img == MessageBoxImage.Warning || img == MessageBoxImage.Exclamation); }
        void Say(string q, string title = "TuneKit") { Dialog.Info(this, q, title); }
        static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { } }

        TextBlock TB(string text, string color = "#E7EDF3", double size = 13, FontWeight? weight = null)
        {
            return new TextBlock { Text = text, Foreground = B(color), FontSize = size, FontWeight = weight ?? FontWeights.Normal };
        }

        int WheaSince(DateTime t)
        {
            long ms = Math.Max(1000, (long)(DateTime.Now - t).TotalMilliseconds);
            return Util.CountEvents("System", "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]");
        }

        // ================================================================ события кнопок
        void WireEvents()
        {
            BtnScan.Click += (s, e) => Scan();
            BtnReport.Click += (s, e) => { if (info == null) Scan(); string f = Report(); SetStatus(Loc.T("Отчёт сохранён: ") + f); Open(f); };
            BtnCpuAll.Click += (s, e) => StartCpuAll();
            BtnCpuCore.Click += (s, e) => StartCpuCore();
            BtnMem.Click += (s, e) => StartMem();
            BtnStop.Click += (s, e) => { cpu.StopRequested = true; mem.StopRequested = true; SetStatus(Loc.T("Останавливаю…")); };
            BtnCsv.Click += (s, e) => OpenSession();
            BtnApply.Click += (s, e) => ApplyTweaks();
            BtnUndo.Click += (s, e) => { if (!Ask(Loc.T("Вернуть значения из последней резервной копии?"))) return; string r = ChangeSet.UndoLast(); TxtApply.Visibility = Visibility.Visible; TxtApply.Text = r; SetStatus(r); };
            BtnBiosSave.Click += (s, e) =>
            {
                if (info == null) Scan();
                string f = System.IO.Path.Combine(Util.DataDir, Loc.T("BIOS-инструкция-") + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt");
                File.WriteAllText(f, TxtBios.Text, new UTF8Encoding(true));
                SetStatus(Loc.T("Сохранено: ") + f); Open(f);
            };
            BtnOptRec.Click += (s, e) => { foreach (var r in optRows) if (r.Check.IsEnabled) { r.Check.IsChecked = r.Item.Default; settings.Choices[(string)r.Check.Tag] = r.Item.Default; } settings.Save(); UpdateOptCount(); };
            BtnOptNone.Click += (s, e) => { foreach (var r in optRows) if (r.Check.IsEnabled) { r.Check.IsChecked = false; settings.Choices[(string)r.Check.Tag] = false; } settings.Save(); UpdateOptCount(); };
            BtnOptUndo.Click += (s, e) =>
            {
                if (!Ask(Loc.T("Вернуть значения из последней резервной копии?\n(Очистку и удалённые приложения вернуть нельзя.)"))) return;
                string r = ChangeSet.UndoLast(); TxtOpt.Visibility = Visibility.Visible; TxtOpt.AppendText("\r\n" + r + "\r\n"); SetStatus(r);
            };
            BtnOptApply.Click += (s, e) => ApplyOpt();
            BtnUndoAll.Click += (s, e) => UndoAllUi(TxtApply);
            BtnPing.Click += (s, e) => RunNetTest();
            BtnDpc.Click += (s, e) => RunDpc();
            BtnHelp.Click += (s, e) => ShowHelp();
            BtnFixDns.Click += (s, e) => RunRepair(Loc.T("Очистка кэша DNS"), null, false, () => Repair.FlushDns());
            BtnFixNet.Click += (s, e) => RunRepair(Loc.T("Сброс сети"), Loc.T("Сбросить сетевые настройки Windows (Winsock, TCP/IP, DNS)?\nПосле этого нужна перезагрузка. Вручную заданные IP-адреса и DNS сбросятся на автоматические; VPN-программы, возможно, придётся переустановить."), true, () => Repair.ResetNetwork());
            BtnFixAudio.Click += (s, e) => RunRepair(Loc.T("Перезапуск звука"), null, true, () => Repair.RestartAudio());
            BtnFixGpu.Click += (s, e) => RunRepair(Loc.T("Перезапуск видеодрайвера"), Loc.T("Перезапустить видеодрайвер?\nЭкран погаснет на несколько секунд. Сначала закройте игры."), true, () => Repair.RestartGpuDriver());
            BtnFixWifi.Click += (s, e) => RunRepair(Loc.T("Ремонт Wi-Fi"), Loc.T("Перезапустить Wi-Fi? Интернет пропадёт на несколько секунд."), true, () => Repair.RepairWifi());
            BtnFixBt.Click += (s, e) => RunRepair(Loc.T("Ремонт Bluetooth"), Loc.T("Перезапустить Bluetooth? Беспроводные наушники и геймпады отключатся на несколько секунд."), true, () => Repair.RepairBluetooth());
            BtnFixPrint.Click += (s, e) => RunRepair(Loc.T("Ремонт печати"), Loc.T("Очистить очередь печати и перезапустить диспетчер печати?\nНепечатанные задания удалятся."), true, () => Repair.RepairPrint());
            BtnFixPerf.Click += (s, e) => RunRepair(Loc.T("Восстановление счётчиков"), Loc.T("Пересобрать счётчики производительности Windows? Это занимает до минуты."), true, () => Repair.RebuildPerfCounters());
            BtnFixShaders.Click += (s, e) =>
            {
                double mb = Repair.ShaderCacheMB();
                RunRepair(Loc.T("Очистка кэша шейдеров"), Loc.F("Очистить кэш шейдеров ({0} МБ)? Закройте игры.\nПервые запуски игр после этого будут дольше: кэш соберётся заново.", mb.ToString("0", Ru)), false, () => Repair.ClearShaderCache());
            };
            BtnOptUndoAll.Click += (s, e) => UndoAllUi(TxtOpt);
            GaugeGrid.SizeChanged += (s, e) =>
            {
                int c = GaugeGrid.ActualWidth < 900 ? 3 : 6;
                if (GaugeGrid.Columns != c) { GaugeGrid.Columns = c; GaugeGrid.Rows = 6 / c; }
            };
            BtnSensFix.Click += (s, e) => SensFix();
            BtnRec.Click += (s, e) => RecordSession();
            BtnZenOpen.Click += (s, e) =>
            {
                if (zenMissing) { InstallToolUi("ZenTimings", TxtZenHead); return; }
                string x = Tools.ToolPath("ZenTimings"); if (x != null) Process.Start(new ProcessStartInfo(x) { WorkingDirectory = System.IO.Path.GetDirectoryName(x), UseShellExecute = true });
            };
            BtnZenRead.Click += (s, e) =>
            {
                string x = Tools.ToolPath("ZenTimings"); if (x == null) return;
                zen = new ZenReader(); zen.Start(x);
                BtnZenRead.IsEnabled = false; TxtZenHead.Text = Loc.T("Запуск ZenTimings…");
            };
            BtnTm5Start.Click += (s, e) => StartTm5();
            BtnTm5Stop.Click += (s, e) =>
            {
                if (tm5 == null || tm5.Done) return;
                if (!Ask(Loc.T("Остановить тест? Результат сохранится как «прерван»."), "TuneKit — TestMem5")) return;
                tm5.UserStopped = true;
                try { var p = tm5.Process; if (!p.HasExited) { p.CloseMainWindow(); if (!p.WaitForExit(5000)) p.Kill(); } } catch { }
            };
            BtnRpRefresh.Click += (s, e) => ShowRestorePoints();
            BtnRpOpen.Click += (s, e) => Open(Util.Sys32("rstrui.exe"));
            Tabs.SelectionChanged += (s, e) => { if (e.OriginalSource == Tabs && Tabs.SelectedIndex == 8) ShowRestorePoints(); };
            ChkAnim.Click += (s, e) => { settings.Choices["ui|anim"] = ChkAnim.IsChecked == true; settings.Save(); Anim.Enabled = ChkAnim.IsChecked == true; };
            ChkAutoUpd.Click += (s, e) => { settings.AutoUpdate = ChkAutoUpd.IsChecked == true; settings.Save(); if (settings.AutoUpdate) StartUpdateCheck(false); };
            BtnCheckUpd.Click += (s, e) => StartUpdateCheck(true);
            BtnReleases.Click += (s, e) => Open("https://github.com/" + Updater.Repo + "/releases");
            BtnUpd.Click += (s, e) => { if (Updater.Install(true)) Close(); };
            BtnDriver.Click += (s, e) => StartDriverInstall();
            BtnSensReport.Click += (s, e) => ShowSensorReport();
            CmbMeasPreset.SelectionChanged += (s, e) => { if (CmbMeasPreset.SelectedItem != null) TxtMeasName.Text = CmbMeasPreset.SelectedItem.ToString(); };
            BtnMeasure.Click += (s, e) => { try { StartMeasure(); } catch (Exception ex) { TxtMeasState.Text = Loc.T("Ошибка: ") + ex.Message; BtnMeasure.Content = Loc.T("▶ Сделать замер (~1,5 мин)"); } };
            Tabs.SelectionChanged += (s, e) => { if (e.OriginalSource == Tabs && Tabs.SelectedIndex == 3) try { UpdateMemTools(); } catch { } };
            Tabs.SelectionChanged += (s, e) => { if (e.OriginalSource == Tabs) AnimatePage(true); };
        }

        // смена вкладки: страница поднимается и проявляется, карточки появляются по очереди
        void AnimatePage(bool whole)
        {
            if (!Anim.On) return;
            var page = Tabs.Template.FindName("PART_SelectedContentHost", Tabs) as UIElement;
            if (page == null) return;
            if (whole) { Anim.Rise(page, 0, 10, 240); Anim.Finish(new[] { (FrameworkElement)page }, 600); }
            Dispatcher.BeginInvoke(new Action(() => Anim.Stagger(page)), DispatcherPriority.Loaded);
        }

        bool netBusy;
        async void RunNetTest()
        {
            if (netBusy) return;
            netBusy = true; BtnPing.IsEnabled = false;
            int sec = int.Parse(((ComboBoxItem)CmbPingSec.SelectedItem).Content.ToString());
            string host = TxtPingHost.Text;
            try
            {
                var progress = new Action<string>(m => Dispatcher.BeginInvoke(new Action(() => Status.Text = Loc.T("Сеть: ") + m)));
                var res = await Task.Run(() => NetTest.Run(host, sec, 250, progress));
                if (closing) return;
                AddTestLog("\r\n" + NetTest.Format(res));
                SetStatus(NetTest.Verdict(res).FirstOrDefault() ?? Loc.T("Готово."));
            }
            catch (Exception ex) { SetStatus(Loc.T("Ошибка: ") + ex.Message); }
            finally { netBusy = false; BtnPing.IsEnabled = true; }
        }

        bool dpcBusy;
        async void RunDpc()
        {
            if (dpcBusy || NeedAdmin()) return;
            dpcBusy = true; BtnDpc.IsEnabled = false;
            int sec = int.Parse(((ComboBoxItem)CmbDpcSec.SelectedItem).Content.ToString());
            try
            {
                var progress = new Action<string>(m => Dispatcher.BeginInvoke(new Action(() => Status.Text = Loc.T("Драйверы: ") + m)));
                string err = null;
                var res = await Task.Run(() => DpcTrace.Run(sec, progress, out err));
                if (closing) return;
                if (res == null) { SetStatus(Loc.T("Замер драйверов не удался: ") + err); return; }
                AddTestLog("\r\n" + DpcTrace.Format(res, sec) + "\r\n");
                var w = res.First();
                SetStatus(w.MaxUs < 500 ? Loc.T("Драйверы в норме.") : Loc.F("Самый медленный драйвер: {0}, до {1} мкс.", w.Name, w.MaxUs.ToString("0", Loc.Culture)));
            }
            catch (Exception ex) { SetStatus(Loc.T("Ошибка: ") + ex.Message); }
            finally { dpcBusy = false; BtnDpc.IsEnabled = true; }
        }

        // «Частые проблемы»: что делать и куда нажать
        void ShowHelp()
        {
            var items = new[]
            {
                new object[] { Loc.T("Фризы и рывки"), Loc.T("Найдите драйвер, который тормозит, и запишите игровую сессию."), 2 },
                new object[] { Loc.T("Мало FPS"), Loc.T("Анализ покажет, что мешает: XMP, одноканальная память, план питания. Сравнивайте замером «до / после»."), 1 },
                new object[] { Loc.T("Лаги в онлайне"), Loc.T("Тест сети покажет, где потери: дома, у провайдера или дальше."), 2 },
                new object[] { Loc.T("Пропал звук, Wi-Fi или Bluetooth"), Loc.T("Кнопки «Ремонт Windows»."), 2 },
                new object[] { Loc.T("Чёрный экран, артефакты"), Loc.T("Перезапуск видеодрайвера и очистка кэша шейдеров."), 2 },
                new object[] { Loc.T("Проверка на читы в GTA 5 RP"), Loc.T("«Что исправить» → кнопки «Включить» у следов Windows."), 1 },
                new object[] { Loc.T("Не запускается Valorant или FACEIT"), Loc.T("Нужны TPM 2.0, Secure Boot и целостность памяти — смотрите «Анализ» и «BIOS»."), 1 },
                new object[] { Loc.T("Синий экран, перезагрузки"), Loc.T("Обычно нестабильный разгон или Curve Optimizer. Проверьте тестами ядер и памяти."), 2 },
                new object[] { Loc.T("После настройки стало хуже"), Loc.T("↺ у пункта, «Откатить всё» или точка восстановления в «Настройках»."), 5 },
                new object[] { Loc.T("Датчики показывают нули"), Loc.T("«Ремонт Windows» → «Восстановить счётчики»."), 2 },
            };
            int go = -1;
            var sp = new StackPanel();
            bool first = true;
            foreach (var it in items)
            {
                int tab = (int)it[2];
                var bt = new Button { Content = Loc.T("Открыть"), Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center };
                bt.Click += (s, e) => { go = tab; Window.GetWindow(bt).Close(); };
                var g = new DockPanel { Margin = new Thickness(0, first ? 0 : 10, 0, 0) };
                DockPanel.SetDock(bt, Dock.Right); g.Children.Add(bt);
                var tx = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                tx.Children.Add(new TextBlock { Text = (string)it[0], FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                tx.Children.Add(new TextBlock { Text = (string)it[1], Foreground = B("#8FA0AE"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                g.Children.Add(tx);
                sp.Children.Add(g);
                first = false;
            }
            Dialog.Show(this, Loc.T("Частые проблемы"), sp, Loc.T("Закрыть"), null, "info", 600);
            if (go >= 0) Tabs.SelectedIndex = go;
        }

        async void RunRepair(string name, string confirm, bool needAdmin, Func<string> act)
        {
            if (needAdmin && NeedAdmin()) return;
            if (confirm != null && !Ask(confirm)) return;
            Cursor = Cursors.Wait; SetStatus(name + "…");
            try
            {
                string r = await Task.Run(act);
                AddTestLog("\r\n" + name + "\r\n" + r + "\r\n");
                SetStatus(name + Loc.T(": готово."));
            }
            catch (Exception ex) { SetStatus(name + ": " + ex.Message); }
            finally { Cursor = null; }
        }

        void UndoAllUi(TextBox log)
        {
            int n = ChangeSet.BackupCount();
            if (n == 0) { SetStatus(Loc.T("Резервных копий нет — откатывать нечего.")); return; }
            if (!Ask(Loc.F("Вернуть ВСЕ настройки, которые менял TuneKit (резервных копий: {0}), к исходным значениям?\nОчистку диска и удалённые приложения вернуть нельзя.", n))) return;
            Cursor = Cursors.Wait;
            try { string r = ChangeSet.UndoAll(); log.Visibility = Visibility.Visible; log.AppendText("\r\n" + r + "\r\n"); SetStatus(r); }
            finally { Cursor = null; }
        }

        void InitHeader()
        {
            TxtVer.Text = App.Version + " · " + Loc.T("в разработке");
            TxtVer.ToolTip = Loc.T("TuneKit ещё разрабатывается и регулярно обновляется: новые функции и исправления приходят через автообновление.");
            foreach (var cb in new[] { CmbLang, CmbLang2 })
            {
                foreach (var l in Loc.All) cb.Items.Add(l);
                cb.SelectedItem = Loc.All.First(l => l.Code == Loc.Code);
                cb.SelectionChanged += (s, e) => ChangeLanguage(((ComboBox)s).SelectedItem as Loc.Language);
            }
            try
            {
                string c = Util.Wmi("SELECT Name FROM Win32_Processor").Select(o => Util.S(o, "Name")).FirstOrDefault() ?? "";
                c = Regex.Replace(Regex.Replace(Regex.Replace(c, @"\s+", " "), @"(?i)\s*\d+-Core Processor", ""), @"\(R\)|\(TM\)", "").Trim();
                var gp = Util.Wmi("SELECT Name FROM Win32_VideoController").Select(o => Util.S(o, "Name")).Where(n => !string.IsNullOrEmpty(n) && !Regex.IsMatch(n, "Basic|Remote|Virtual"));
                TxtHead.Text = string.Join("  ·  ", new[] { c }.Concat(gp).Where(x => !string.IsNullOrEmpty(x)));
            }
            catch { }
            string dir = Updater.InstallDir();
            TxtAbout.Text = "TuneKit " + App.Version + ". " + (dir != null
                ? Loc.T("Установлен в ") + dir + Loc.T(" — обновления ставятся поверх, настройки и замеры сохраняются.")
                : Loc.T("Запущен отдельным файлом, без установки. Первое обновление установит TuneKit в Program Files (ярлык на рабочем столе и в меню «Пуск»)."))
                + Loc.T("\nДанные (отчёты, замеры, резервные копии): ") + Util.DataDir + Loc.T("\nTuneKit ещё разрабатывается и будет обновляться: новые функции и исправления приходят через автообновление.");
            ChkAutoUpd.IsChecked = settings.AutoUpdate;
            ChkAnim.IsChecked = Anim.Enabled;
            TxtUpdState.Text = settings.AutoUpdate ? Loc.T("Проверка при запуске…") : Loc.T("Автообновление выключено.");
        }

        void OnRendered(object sender, EventArgs e)
        {
            int tab = 0;
            string[] a = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(a, "--tab"); if (ix >= 0 && ix + 1 < a.Length) int.TryParse(a[ix + 1], out tab);
            Tabs.SelectedIndex = Math.Max(0, Math.Min(8, tab));
            if (settings.AutoUpdate) StartUpdateCheck(false);
            ToolAutoInstall();
            Scan();
        }

        // Смена языка: сохранить и перезапустить TuneKit (все тексты строятся заново)
        void ChangeLanguage(Loc.Language l)
        {
            if (l == null || l.Code == Loc.Code || closing) return;
            settings.Language = l.Code; settings.Save();
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--relaunch") { UseShellExecute = false });
                Close();
            }
            catch (Exception ex) { SetStatus(Loc.T("Не удалось перезапустить TuneKit: ") + ex.Message + Loc.T(". Язык сменится при следующем запуске.")); }
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            closing = true;
            if (activeTest != null) { cpu.StopRequested = true; mem.StopRequested = true; }
            if (mon != null) mon.Stop();
            if (lhmState == "ok") try { LhmSensors.Stop(); } catch { }
            try { Updater.Install(false); } catch { }   // скачанное обновление ставится тихо после закрытия
            if (tm5Watch != null) tm5Watch.Stop();
            if (rec != null && rec.Running) try { rec.Stop(System.IO.Path.Combine(Util.DataDir, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv")); } catch { }
        }

        // ================================================================ сканирование
        async void Scan()
        {
            if (scanning) return;
            scanning = true;
            Cursor = Cursors.Wait; BtnScan.IsEnabled = false;
            SetStatus(Loc.T("Сканирование… (10–30 секунд)"));
            try
            {
                var progress = new Action<string>(m => Dispatcher.BeginInvoke(new Action(() => Status.Text = Loc.T("Сканирование: ") + m)));
                info = await Task.Run(() => SystemInfo.Scan(progress));
                if (closing) return;
                try { traces = await Task.Run(() => TraceCheck.Run()); } catch { traces = null; }
                TxtInfo.Text = info.Format();
                var recs = Recommendations.For(info);
                TxtRec.Text = Recommendations.Format(recs);
                TxtBios.Text = BiosGuide.Build(info);
                BuildInfoPanel(TxtInfo.Text, recs);
                BuildBiosPanel(TxtBios.Text);
                BuildTweaksPanel();
                FillCoreSets();
                SetStatus(Loc.T("Сканирование: службы, автозагрузка, приложения…"));
                var items = await Task.Run(() => Optimize.Items(info));
                if (closing) return;
                BuildOptPanel(items);
                UpdateIrqTags();
                if (new[] { 1, 4, 5, 6 }.Contains(Tabs.SelectedIndex)) AnimatePage(false);   // новые карточки — плавно
                if (optReset == 0) SetStatus(Loc.T("Готово: ") + DateTime.Now.ToString("HH:mm:ss") + Loc.T(". Рекомендации — во вкладке «Анализ», BIOS — «6. BIOS», замеры до/после — «7. Замеры»."));
            }
            catch (Exception ex) { SetStatus(Loc.T("Ошибка сканирования: ") + ex.Message); }
            finally { Cursor = null; BtnScan.IsEnabled = activeTest == null; scanning = false; }
        }

        // ================================================================ 4. Настройка Windows
        // ---------- общий минималистичный стиль: карточки, строки, метки ----------
        Border Card(string title, string sub, UIElement headerRight = null)
        {
            var card = new Border { Background = B("#10161D"), BorderBrush = B("#1C2633"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 6), Margin = new Thickness(0, 0, 0, 12) };
            var sp = new StackPanel();
            var hd = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (headerRight != null) { DockPanel.SetDock(headerRight, Dock.Right); hd.Children.Add(headerRight); }
            var tt = new StackPanel();
            tt.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") });
            if (!string.IsNullOrEmpty(sub)) tt.Children.Add(new TextBlock { Text = sub, Foreground = B("#8FA0AE"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            hd.Children.Add(tt);
            sp.Children.Add(hd);
            card.Child = sp;
            return card;
        }
        static StackPanel CardBody(Border card) { return (StackPanel)card.Child; }

        HashSet<string> backed = new HashSet<string>();
        int optReset;

        /// <summary>Справа от состояния — маленькая кнопка «↺ Откатить», если TuneKit менял этот пункт.</summary>
        UIElement WithUndo(UIElement right, string key, string title)
        {
            if (!backed.Contains(key)) return right;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
            var bt = new Button { Content = "\u21BA " + Loc.T("Откатить"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.T("Вернуть этот пункт как было до TuneKit") };
            bt.Click += (s, e) => UndoItemUi(key, title);
            sp.Children.Add(bt);
            if (right != null) { var fe = right as FrameworkElement; if (fe != null) fe.VerticalAlignment = VerticalAlignment.Center; sp.Children.Add(right); }
            return sp;
        }

        async void UndoItemUi(string key, string title)
        {
            if (NeedAdmin()) return;
            if (!Ask(Loc.T("Вернуть пункт «") + title + Loc.T("» как было до TuneKit?"))) return;
            Cursor = Cursors.Wait;
            try
            {
                int n = await Task.Run(() => ChangeSet.UndoItem(key));
                SetStatus(Loc.F("Откачено: {0} (значений: {1}). Некоторые изменения заработают после перезагрузки.", title, n));
            }
            catch (Exception ex) { SetStatus(Loc.T("Ошибка: ") + ex.Message); }
            finally { Cursor = null; }
            Scan();
        }

        Border Pill(string text, bool ok)
        {
            return new Border
            {
                Background = B(ok ? "#12301F" : "#33270F"), CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 2, 9, 3), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = text, FontSize = 12, Foreground = B(ok ? "#4ADE80" : "#FBBF24") }
            };
        }

        /// <summary>Строка карточки: [галочка] заголовок + пояснение слева, элемент справа; тонкая линия сверху.</summary>
        Grid Row(CheckBox cb, string title, string detail, UIElement right, bool first, string checkWarn = null, bool applied = false)
        {
            var g = new Grid { Margin = new Thickness(0, first ? 2 : 0, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var line = new Border { BorderBrush = B("#18212B"), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
            Grid.SetColumnSpan(line, 3); g.Children.Add(line);
            if (cb != null) { cb.VerticalAlignment = VerticalAlignment.Top; cb.Margin = new Thickness(0, 12, 0, 0); g.Children.Add(cb); }
            var tx = new StackPanel { Margin = new Thickness(0, 9, 12, 9) };
            tx.Children.Add(new TextBlock { Text = title, FontSize = 13.5, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(detail)) tx.Children.Add(new TextBlock { Text = detail, Foreground = B("#8FA0AE"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (!string.IsNullOrEmpty(checkWarn)) tx.Children.Add(CheckWarnLine(checkWarn, applied));
            Grid.SetColumn(tx, 1); g.Children.Add(tx);
            if (right != null) { Grid.SetColumn(right, 2); g.Children.Add(right); if (right is FrameworkElement) ((FrameworkElement)right).Margin = new Thickness(0, 9, 0, 9); }
            return g;
        }

        // Жёлтая строка «⚠ Проверка на читы…»: пункт может помешать проверке ПК на GTA 5 RP-серверах
        UIElement CheckWarnLine(string reason, bool applied)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            var ic = new TextBlock { Text = "\uE7BA", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = B("#FBBF24"), FontSize = 12.5, Margin = new Thickness(0, 2, 6, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(ic, Dock.Left); dp.Children.Add(ic);
            var t = new TextBlock { Foreground = B("#FBBF24"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            t.Inlines.Add(new System.Windows.Documents.Run(Loc.T("Проверка на читы (GTA 5 RP, Majestic): ")) { FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new System.Windows.Documents.Run(reason + " " + (applied ? Loc.T("Уже применено на этом ПК: если играете на таких серверах, это стоит вернуть.") : Loc.T("Если играете на таких серверах — лучше не отмечать."))));
            dp.Children.Add(t);
            return dp;
        }

        CheckBox ChoiceBox(string key, bool def)
        {
            var cb = new CheckBox { IsChecked = settings.Initial(key, def), Tag = key, ToolTip = Loc.T("Отметить для применения") };
            cb.Click += (s, e) => { settings.Choices[(string)cb.Tag] = cb.IsChecked == true; settings.Save(); };
            return cb;
        }

        // ================================================================ 4. Настройка Windows
        void BuildTweaksPanel()
        {
            PanelTweaks.Children.Clear();
            tweakRows = new List<TweakRow>();
            backed = ChangeSet.BackedItems();
            var items = Tweaks.For(info);
            int maxEff = info.EffClass.Length > 0 ? info.EffClass.Max() : 0;

            // --- карточка «Windows для игр»
            var sys = Card(Loc.T("Windows для игр"), Loc.T("Зелёное уже настроено правильно. Жёлтое — стоит изменить: отметьте и нажмите «Применить отмеченное»."));
            bool first = true;
            foreach (var t in items.Where(x => x.Kind != "irq"))
            {
                string key = Settings.ChoiceKey("tweak", t.Kind == "power" ? Loc.T("План питания") : t.Title);
                if (t.Kind == "power")
                {
                    var cb = ChoiceBox(key, t.Default);
                    var combo = new ComboBox { Width = 330, Margin = new Thickness(0) };
                    int sel = 0;
                    for (int k = 0; k < t.Plans.Count; k++)
                    {
                        var pl = t.Plans[k];
                        string nm = pl.Name; if (t.Plans.Count(x => x.Name == pl.Name) > 1) nm += " [" + pl.Guid.Substring(0, 8) + "]";
                        combo.Items.Add(pl.Guid == t.CurGuid ? nm + Loc.T("  (сейчас)") : nm);
                        if (pl.Guid == t.Guid) sel = k;
                    }
                    combo.SelectedIndex = sel;
                    combo.SelectionChanged += (s, e) => cb.IsChecked = t.Plans[combo.SelectedIndex].Guid != t.CurGuid;
                    var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
                    var pill = Pill(t.Ok ? Loc.T("✔ подходит для игр") : Loc.T("⚠ стоит сменить"), t.Ok); pill.Margin = new Thickness(0, 0, 0, 6);
                    right.Children.Add(pill); right.Children.Add(combo);
                    CardBody(sys).Children.Add(Row(cb, Loc.T("План питания: ") + t.Current, t.Detail, WithUndo(right, ChangeSet.ItemKey(t.Title), t.Title), first));
                    tweakRows.Add(new TweakRow { Tweak = t, Check = cb, Combo = combo });
                }
                else
                {
                    CheckBox cb = null;
                    if (!t.Ok) cb = ChoiceBox(key, t.Default);
                    var pill = Pill(t.Ok ? "✔ " + t.Now : Loc.T("сейчас ") + t.Now + " → " + t.State, t.Ok);
                    CardBody(sys).Children.Add(Row(cb, t.Title, t.Detail, WithUndo(pill, ChangeSet.ItemKey(t.Title), t.Title), first));
                    if (cb != null) tweakRows.Add(new TweakRow { Tweak = t, Check = cb });
                }
                first = false;
            }
            PanelTweaks.Children.Add(sys);

            // --- карточка «Прерывания»
            var irq = items.Where(x => x.Kind == "irq").ToList();
            if (irq.Count == 0) return;
            var btnRec = new Button { Content = Loc.T("Выбрать рекомендуемое"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            var card = Card(Loc.T("Прерывания: какое ядро процессора обслуживает устройство"),
                Loc.T("Видеокарта, мышь и сеть — каждое на своём ядре, не на ядре 0. Эффект обычно небольшой — проверяйте замером «до / после».") +
                (Tweaks.ScoresKnown ? Loc.T(" Рекомендации учитывают «Тест по ядрам»: важным устройствам — самые быстрые ядра.") : Loc.T(" Сделайте «Тест по ядрам» (вкладка «2. Тесты») — тогда TuneKit подберёт для видеокарты и мыши самые быстрые ядра.")), btnRec);
            int nc = Math.Min(64, info.Threads);   // закрепление прерываний — только в группе процессоров 0
            var legend = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            legend.Children.Add(new TextBlock { Text = Loc.T("Под каждым устройством — все потоки процессора:"), Foreground = B("#8FA0AE"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4) });
            foreach (var lg in new[] { new[] { "best", Loc.T("★ рекомендуем") }, new[] { "good", Loc.T("можно") }, new[] { "worse", Loc.T("можно, но хуже") }, new[] { "bad", Loc.T("нельзя") } })
            {
                var ch = Chip(lg[1], lg[0], false); ch.Cursor = null; ch.Margin = new Thickness(0, 0, 8, 4); legend.Children.Add(ch);
            }
            legend.Children.Add(new TextBlock { Text = Loc.T("Нажмите на номер, чтобы выбрать."), Foreground = B("#8FA0AE"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
            CardBody(card).Children.Add(legend);
            first = true;
            var irqRows = new List<TweakRow>();
            foreach (var t in irq)
            {
                string key = Settings.ChoiceKey("tweak", t.Title + " — " + t.Current);
                var cb = ChoiceBox(key, t.Default);
                var combo = new ComboBox { Width = 270, Margin = new Thickness(0) };
                for (int c = 0; c < nc; c++)
                {
                    string label = "CPU " + c + Loc.T(" · ядро ") + info.CoreOfCpu(c);
                    if (c == t.RecCpu) label += Loc.T("   ★ рекомендуем");
                    else if (info.CoreOfCpu(c) == 0) label += Loc.T("   — занято Windows");
                    else if (Tweaks.IsECore(info, c, maxEff)) label += Loc.T("   — E-ядро (медленнее)");
                    combo.Items.Add(label);
                }
                combo.SelectedIndex = Math.Max(0, Math.Min(t.Cpu, nc - 1));
                var hint = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
                var right = new StackPanel { Width = 270 };
                right.Children.Add(combo); right.Children.Add(hint);
                string title = t.Title;
                string detail = t.Current + (t.Device.Role == "USB" && !string.IsNullOrEmpty(t.Attached) ? Loc.T("\nПодключено: ") + t.Attached : "") + Loc.T("\nСейчас: ") + t.Now + ". " + t.Why;
                var rowGrid = Row(cb, title, detail, WithUndo(right, ChangeSet.ItemKey("irq|" + t.Title), t.Title), first);
                var tx = rowGrid.Children.OfType<StackPanel>().First(x => Grid.GetColumn(x) == 1);
                var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                var allowed = new TextBlock { FontSize = 12, Foreground = B("#8FA0AE"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
                tx.Children.Add(chips); tx.Children.Add(allowed);
                CardBody(card).Children.Add(rowGrid);
                var row = new TweakRow { Tweak = t, Check = cb, Combo = combo, Hint = hint, Chips = chips, Allowed = allowed };
                combo.SelectionChanged += (s, e) => { if (combo.SelectedIndex != (t.Device.Cpus.Length > 0 ? t.Device.Cpus[0] : -1)) cb.IsChecked = true; UpdateIrqHints(irqRows); };
                irqRows.Add(row); tweakRows.Add(row);
                first = false;
            }
            btnRec.Click += (s, e) =>
            {
                foreach (var r in irqRows)
                {
                    r.Combo.SelectedIndex = Math.Min(r.Tweak.RecCpu, nc - 1);
                    bool same = r.Tweak.Device.Cpus.Length > 0 && r.Tweak.Device.Cpus[0] == r.Tweak.RecCpu;
                    r.Check.IsChecked = !same;
                }
                UpdateIrqHints(irqRows);
                SetStatus(Loc.T("Выбраны рекомендуемые ядра. Нажмите «Применить отмеченное», затем перезагрузите ПК."));
            };
            UpdateIrqHints(irqRows);
            PanelTweaks.Children.Add(card);
        }

        /// <summary>Живая подсказка под каждым устройством: хорош ли выбранный процессор.</summary>
        void UpdateIrqHints(List<TweakRow> rows)
        {
            int maxEff = info.EffClass.Length > 0 ? info.EffClass.Max() : 0;
            foreach (var r in rows)
            {
                int c = r.Combo.SelectedIndex, core = info.CoreOfCpu(c);
                var clash = rows.Where(o => o != r && o.Tweak.Key && (r.Tweak.Key || Tweaks.IrqRank(o.Tweak.Device) <= 1) && info.CoreOfCpu(o.Combo.SelectedIndex) == core).Select(o => o.Tweak.Device.Role == "GPU" ? Loc.T("видеокарта") : o.Tweak.Device.Role == "NET" ? Loc.T("сеть") : o.Tweak.Title).ToList();
                string text; bool ok;
                if (core == 0) { text = Loc.T("⚠ Ядро 0 занято самой Windows — выберите другое."); ok = false; }
                else if (clash.Count > 0) { text = Loc.T("⚠ То же физическое ядро, что у: ") + string.Join(", ", clash) + "."; ok = false; }
                else if (Tweaks.IsECore(info, c, maxEff)) { text = Loc.T("⚠ E-ядро медленнее — лучше P-ядро."); ok = false; }
                else if (c == r.Tweak.RecCpu) { text = Loc.T("✔ Рекомендуемое ядро."); ok = true; }
                else { text = Loc.T("✔ Подходит (рекомендуем CPU ") + r.Tweak.RecCpu + ")."; ok = true; }
                r.Hint.Text = text; r.Hint.Foreground = B(ok ? "#4ADE80" : "#FBBF24");

                // все потоки: можно / хуже / нельзя — с причиной
                r.Chips.Children.Clear();
                var first = new HashSet<int>(info.CoreFirstCpus());
                var good = new List<int>(); var worse = new List<int>(); var bad = new List<KeyValuePair<string, int>>();
                for (int x = 0; x < r.Combo.Items.Count; x++)
                {
                    int xc = info.CoreOfCpu(x);
                    var owners = rows.Where(o => o != r && o.Tweak.Key && (r.Tweak.Key || Tweaks.IrqRank(o.Tweak.Device) <= 1) && info.CoreOfCpu(o.Combo.SelectedIndex) == xc).Select(o => o.Tweak.Device.Role == "GPU" ? Loc.T("видеокарта") : o.Tweak.Device.Role == "NET" ? Loc.T("сеть") : o.Tweak.Device.Attached.Count > 0 ? "USB: " + o.Tweak.Device.Attached[0].Name : "USB").Distinct().ToList();
                    string kind, why;
                    if (xc == 0) { kind = "bad"; why = Loc.T("Нельзя: ядро 0 — на нём работает сама Windows."); bad.Add(new KeyValuePair<string, int>("Windows", x)); }
                    else if (owners.Count > 0) { kind = "bad"; why = Loc.T("Нельзя: это физическое ядро уже у: ") + string.Join(", ", owners) + "."; bad.Add(new KeyValuePair<string, int>(string.Join(", ", owners), x)); }
                    else if (Tweaks.IsECore(info, x, maxEff)) { kind = "worse"; why = Loc.T("Можно, но хуже: E-ядро медленнее P-ядер."); worse.Add(x); }
                    else if (r.Tweak.Key && rows.Any(o => o != r && !o.Tweak.Key && info.CoreOfCpu(o.Combo.SelectedIndex) == xc)) { kind = "worse"; why = Loc.T("Можно, но хуже: на этом ядре неважное устройство (") + string.Join(", ", rows.Where(o => o != r && !o.Tweak.Key && info.CoreOfCpu(o.Combo.SelectedIndex) == xc).Select(o => o.Tweak.Title)) + ")."; worse.Add(x); }
                    else if (x == r.Tweak.RecCpu) { kind = "best"; why = Loc.T("Рекомендуем: свободное быстрое ядро ") + xc + "."; good.Add(x); }
                    else if (first.Contains(x)) { kind = "good"; why = Loc.T("Можно: свободное ядро ") + xc + Loc.T(", первый поток."); good.Add(x); }
                    else { int f = first.FirstOrDefault(y => info.CoreOfCpu(y) == xc); kind = "worse"; why = Loc.T("Можно, но хуже: второй поток ядра ") + xc + Loc.T(" (делит ядро с CPU ") + f + Loc.T("). Лучше CPU ") + f + "."; worse.Add(x); }
                    var chip = Chip((kind == "best" ? "★" : "") + x, kind, x == c);
                    chip.ToolTip = "CPU " + x + Loc.T(" · ядро ") + xc + "\n" + why;
                    int pick = x;
                    chip.MouseLeftButtonUp += (s, e) => r.Combo.SelectedIndex = pick;
                    r.Chips.Children.Add(chip);
                }
                r.Allowed.Text = Loc.T("Можно: CPU ") + (good.Count > 0 ? string.Join(", ", good) : "—") +
                    (worse.Count > 0 ? Loc.T("   ·   хуже: ") + string.Join(", ", worse) : "") +
                    (bad.Count > 0 ? Loc.T("   ·   нельзя: ") + string.Join("; ", bad.GroupBy(b => b.Key).Select(g => string.Join(", ", g.Select(b => b.Value)) + " (" + g.Key + ")")) : "");
            }
        }

        Border Chip(string text, string kind, bool selected)
        {
            string bg = kind == "best" ? "#14532D" : kind == "good" ? "#12301F" : kind == "worse" ? "#33270F" : "#3A1618";
            string fg = kind == "best" || kind == "good" ? "#4ADE80" : kind == "worse" ? "#FBBF24" : "#F87171";
            return new Border
            {
                Background = B(bg), CornerRadius = new CornerRadius(6), MinWidth = 28, Padding = new Thickness(6, 3, 6, 4), Margin = new Thickness(0, 0, 4, 4),
                BorderBrush = B(selected ? "#E7EDF3" : kind == "best" ? "#4ADE80" : bg), BorderThickness = new Thickness(selected ? 2 : 1), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, FontSize = 12, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal, Foreground = B(fg), HorizontalAlignment = HorizontalAlignment.Center }
            };
        }

        void ApplyTweaks()
        {
            if (info == null) { Scan(); return; }
            var sel = new List<TweakItem>(); var lines = new List<string>();
            foreach (var r in tweakRows)
            {
                if (r.Check.IsChecked != true) continue;
                var t = r.Tweak;
                if (t.Kind == "power")
                {
                    var pl = t.Plans[Math.Max(0, r.Combo.SelectedIndex)];
                    if (pl.Guid == t.CurGuid) continue;
                    t.Guid = pl.Guid;
                    lines.Add("• " + t.Title + ": " + t.Current + " → " + pl.Name);
                }
                else if (r.Combo != null) { t.Cpu = r.Combo.SelectedIndex; lines.Add("• " + t.Title + " (" + t.Current + ") → " + info.FormatCpu(t.Cpu)); }
                else lines.Add("• " + t.Title);
                sel.Add(t);
            }
            if (sel.Count == 0) { SetStatus(Loc.T("Ничего не отмечено.")); return; }
            var irq = sel.Where(x => x.Kind == "irq").ToList();
            var warn = new List<string>();
            if (irq.Any(x => x.Cpu == 0)) warn.Add(Loc.T("Выбран CPU 0 — он загружен системой."));
            var gg = irq.FirstOrDefault(x => x.Device != null && x.Device.Role == "GPU"); var uu = irq.FirstOrDefault(x => x.Device != null && x.Device.Role == "USB");
            if (gg != null && uu != null && info.CoreOfCpu(gg.Cpu) == info.CoreOfCpu(uu.Cpu)) warn.Add(Loc.T("Видеокарта и USB на одном физическом ядре."));
            string q = Loc.T("Будет изменено:\n") + string.Join("\n", lines) + "\n\n" + (warn.Count > 0 ? Loc.T("Внимание: ") + string.Join(" ", warn) + "\n\n" : "") + Loc.T("Перед этим создаётся точка восстановления и резервная копия. Продолжить?");
            if (!Ask(q)) return;
            Cursor = Cursors.Wait; SetStatus(Loc.T("Применяю…"));
            TxtApply.Visibility = Visibility.Visible;
            try { lastApply = Tweaks.Apply(sel); TxtApply.Text = lastApply; SetStatus(Loc.T("Применено. Перезагрузите ПК.")); }
            catch (Exception ex) { TxtApply.Text = Loc.T("Ошибка: ") + ex.Message; SetStatus(Loc.T("Ошибка: ") + ex.Message); }
            finally { Cursor = null; }
        }

        // ================================================================ 5. Оптимизация
        void UpdateOptCount()
        {
            TxtOptCount.Text = Loc.T("  отмечено: ") + optRows.Count(r => r.Check.IsChecked == true) + Loc.T(",  уже сделано: ") + optRows.Count(r => r.Item.Done) + Loc.T(",  всего пунктов: ") + optRows.Count;
        }

        void BuildOptPanel(List<OptItem> items)
        {
            PanelOpt.Children.Clear();
            optRows = new List<OptRow>();
            backed = ChangeSet.BackedItems();
            optReset = 0;
            foreach (var grp in items.GroupBy(t => t.Group))
            {
                int done = grp.Count(t => t.Done), all = grp.Count();
                var card = Card(Loc.T(grp.Key), null, Pill(done == all ? Loc.T("✔ всё сделано") : Loc.T("сделано ") + done + Loc.T(" из ") + all, done == all));
                bool first = true;
                foreach (var t in grp)
                {
                    string key = Settings.ChoiceKey("opt", t.Title);
                    var cb = new CheckBox { IsChecked = settings.Initial(key, t.Default), Tag = key };
                    UIElement right;
                    if (t.Done)
                    {
                        cb.IsChecked = false; cb.IsEnabled = false; cb.Visibility = Visibility.Hidden; right = Pill(Loc.T("✔ сделано"), true);
                        if (t.Revert != null)
                        {
                            var tt = t;
                            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                            var bt = new Button { Content = Loc.T("Включить обратно"), Style = (Style)FindResource("Primary"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0),
                                ToolTip = Loc.T("Вернуть стандартные значения Windows. Резервная копия сохраняется, откат — кнопкой «Откатить последнее применение».") };
                            bt.Click += (s2, e2) => RevertOpt(tt);
                            sp.Children.Add(bt); ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center; sp.Children.Add(right);
                            right = sp;
                        }
                    }
                    else if (t.Apply != null && t.Data == null && backed.Contains(ChangeSet.ItemKey(t.Title)))
                    {
                        // TuneKit это уже применял, а сейчас снова не так: вернуло обновление Windows или другая программа
                        optReset++; cb.IsChecked = true;
                        right = Pill(Loc.T("↺ сброшено"), false);
                        ((Border)right).ToolTip = Loc.T("TuneKit это уже применял, но сейчас настройка снова другая — обычно её возвращает обновление Windows. Отмечено: нажмите «Выполнить отмеченное».");
                    }
                    else if (!string.IsNullOrEmpty(t.Status))
                    {
                        right = Pill(t.Status.Length <= 28 ? t.Status : Loc.T("● не сделано"), false);
                        if (t.Status.Length > 28) ((Border)right).ToolTip = t.Status;
                        if (t.Pending != null && t.Pending.Count > 0) ((Border)right).ToolTip = Loc.T("Ещё не совпадает с нужным:\n") + string.Join("\n", t.Pending.Take(25));
                    }
                    else right = null;
                    cb.Click += (s, e) => { settings.Choices[(string)cb.Tag] = cb.IsChecked == true; settings.Save(); UpdateOptCount(); };
                    if (t.Done && t.Revert == null) right = WithUndo(right, ChangeSet.ItemKey(t.Title), t.Title);
                    CardBody(card).Children.Add(Row(cb, t.Title, t.Detail, right, first, t.CheckWarn, t.Done));
                    optRows.Add(new OptRow { Item = t, Check = cb });
                    first = false;
                }
                PanelOpt.Children.Add(card);
            }
            UpdateOptCount();
            if (optReset > 0) SetStatus(Loc.F("Windows вернула настройки, которые применял TuneKit: {0}. Они отмечены во вкладке «5. Оптимизация».", optReset));
        }
        // ================================================================ 1. Анализ — карточки
        void BuildInfoPanel(string text, List<Rec> recs)
        {
            PanelInfo.Children.Clear(); PanelRec.Children.Clear();
            var card = Card(Loc.T("Ваш компьютер"), null);
            bool first = true, skipSection = false; Grid cur = null; StackPanel vals = null;
            foreach (string raw in text.Replace("\r", "").Split('\n'))
            {
                if (raw.Trim().Length == 0) continue;
                bool cont = raw.StartsWith(" ");
                // заголовок и значение разделены двумя и более пробелами (длина заголовка зависит от языка)
                var lm = cont ? null : Regex.Match(raw, @"^(\S.*?)\s{2,}(\S.*)$");
                string label = cont ? "" : lm.Success ? lm.Groups[1].Value.Trim() : raw.Trim();
                string val = cont ? raw.Trim() : lm.Success ? lm.Groups[2].Value.Trim() : "";
                if (!cont && Regex.IsMatch(label, @"\p{Ll}") && raw.Contains(":"))
                {   // строки вида «СОБЫТИЯ за 7 дней: …», «Последняя загрузка: …»
                    int k = raw.IndexOf(':'); label = raw.Substring(0, k).Trim(); val = raw.Substring(k + 1).Trim();
                }
                if (!cont) skipSection = label == Loc.T("ПРЕРЫВАНИЯ");
                if (skipSection)
                {   // прерывания подробно — на вкладке «4. Настройка Windows», здесь только ссылка
                    if (cont) continue;
                    val = Loc.T("Какое ядро обслуживает видеокарту, USB и сеть — на вкладке «4. Настройка Windows».");
                }
                if (!cont || cur == null)
                {
                    cur = new Grid { Margin = new Thickness(0, first ? 0 : 0, 0, 0) };
                    cur.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
                    cur.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var line = new Border { BorderBrush = B("#18212B"), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
                    Grid.SetColumnSpan(line, 2); cur.Children.Add(line);
                    string nice = label.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(label, "^[A-Z]{2,4}$") ? label.Substring(0, 1).ToUpperInvariant() + label.Substring(1).ToLowerInvariant() : label;   // GPU/CPU оставляем заглавными
                    cur.Children.Add(new TextBlock { Text = nice, Foreground = B("#8FA0AE"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 10, 9) });
                    vals = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
                    Grid.SetColumn(vals, 1); cur.Children.Add(vals);
                    CardBody(card).Children.Add(cur);
                    first = false;
                }
                if (val.Length == 0) continue;
                bool sub = vals.Children.Count > 0;
                vals.Children.Add(new TextBlock { Text = val, TextWrapping = TextWrapping.Wrap, FontSize = sub ? 12.5 : 13.5, Foreground = B(sub ? "#A6B3BE" : "#E7EDF3"), Margin = new Thickness(0, sub ? 2 : 0, 0, 0) });
            }
            PanelInfo.Children.Add(card);
            var tr = traces ?? new List<TraceItem>();
            int bad = recs.Count(r => r.Level == "bad" || r.Level == "warn") + tr.Count(t => !t.Ok);
            var rc = Card(Loc.T("Что исправить"), bad == 0 ? Loc.T("Серьёзных проблем не найдено.") : Loc.T("Найдено пунктов, которые стоит исправить: ") + bad + ".");
            first = true;
            foreach (var r in recs)
            {
                string color = r.Level == "bad" ? "#F87171" : r.Level == "warn" ? "#FBBF24" : r.Level == "ok" ? "#4ADE80" : "#5EEAD4";
                var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = B(color), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 6, 0, 0) };
                var g = Row(null, r.Title, r.Detail, null, first);
                Grid.SetColumn(dot, 0); g.Children.Add(dot);
                dot.Margin = new Thickness(2, 15, 0, 0);
                CardBody(rc).Children.Add(g);
                first = false;
            }
            // следы Windows для проверки на читы: каждая проблема — с кнопкой «Исправить»
            foreach (var t in tr.Where(x => !x.Ok))
            {
                var tt = t;
                UIElement right = null;
                if (!t.Manual && t.Fix != null)
                {
                    var bt = new Button { Content = Loc.T("Включить"), Style = (Style)FindResource("Primary"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                    bt.ToolTip = isAdmin ? Loc.T("Вернуть стандартные значения Windows. Резервная копия сохраняется, откат — кнопкой «Откатить последнее применение».") : Loc.T("Нужны права администратора: TuneKit предложит перезапуститься от имени администратора.");
                    bt.Click += (s2, e2) => FixTrace(tt);
                    right = bt;
                }
                var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = B("#FBBF24"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 15, 0, 0) };
                var g = Row(null, t.Title + " — " + Loc.T("может помешать проверке на читы"), t.Detail + "\n" + Loc.T("Найдено: ") + t.Problem, right, first);
                Grid.SetColumn(dot, 0); g.Children.Add(dot);
                CardBody(rc).Children.Add(g);
                first = false;
            }
            if (tr.Count > 0 && tr.All(x => x.Ok))
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = B("#4ADE80"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 15, 0, 0) };
                var g = Row(null, Loc.T("Следы Windows для проверки на читы — в порядке"), Loc.T("Prefetch, недавние файлы, учёт запуска программ, отчёты об ошибках и журналы работают как обычно (это смотрят на проверках в GTA 5 RP)."), null, first);
                Grid.SetColumn(dot, 0); g.Children.Add(dot);
                CardBody(rc).Children.Add(g);
            }
            PanelRec.Children.Add(rc);
        }
        // без прав администратора: предложить перезапуск с ними и вернуться на ту же вкладку
        bool NeedAdmin()
        {
            if (isAdmin) return false;
            if (Ask(Loc.T("Для этого нужны права администратора. Перезапустить TuneKit от имени администратора?")))
                try { Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--relaunch --tab " + Tabs.SelectedIndex) { UseShellExecute = true, Verb = "runas" }); Close(); } catch { }
            return true;
        }

        async void FixTrace(TraceItem t)
        {
            if (NeedAdmin()) return;
            if (!Ask(Loc.T("Вернуть стандартные настройки Windows для пункта «") + t.Title + Loc.T("»?\nНайдено: ") + t.Problem + Loc.T("\n\nРезервная копия сохранится — откатить можно кнопкой «Откатить последнее применение».")))
                return;
            Cursor = Cursors.Wait;
            try
            {
                var c = new ChangeSet();
                await Task.Run(() => t.Fix(c));
                if (c.Backup.Count > 0) c.Save();
                traces = await Task.Run(() => TraceCheck.Run());
                var now = traces.FirstOrDefault(x => x.Title == t.Title);
                SetStatus(now == null || now.Ok ? Loc.T("Исправлено: ") + t.Title + Loc.T(". Некоторые изменения заработают после перезагрузки.") : Loc.T("Исправлено не всё: ") + now.Problem);
                if (info != null) BuildInfoPanel(TxtInfo.Text, Recommendations.For(info));
            }
            catch (Exception ex) { SetStatus(Loc.T("Ошибка: ") + ex.Message); }
            finally { Cursor = null; }
        }

        // ---------------- точки восстановления Windows: список и откат прямо из TuneKit
        async void ShowRestorePoints()
        {
            PanelRp.Children.Clear();
            PanelRp.Children.Add(new TextBlock { Text = Loc.T("Читаю список…"), Foreground = B("#8FA0AE") });
            var list = await Task.Run(() => RestorePoints.List());
            PanelRp.Children.Clear();
            if (list == null) { PanelRp.Children.Add(new TextBlock { Text = Loc.T("Список доступен только с правами администратора."), Foreground = B("#8FA0AE") }); return; }
            if (list.Count == 0) { PanelRp.Children.Add(new TextBlock { Text = Loc.T("Точек восстановления нет. TuneKit создаёт их сам перед изменениями."), Foreground = B("#8FA0AE") }); return; }
            bool first = true;
            foreach (var p in list.Take(12))
            {
                var pp = p;
                var bt = new Button { Content = Loc.T("Откатить к этой точке"), Padding = new Thickness(10, 3, 10, 3) };
                bt.Click += (s, e) => RestoreTo(pp);
                PanelRp.Children.Add(Row(null, p.Description, p.Created.ToString("dd.MM.yyyy HH:mm") + (p.ByTuneKit ? "  ·  TuneKit" : ""), bt, first));
                first = false;
            }
        }

        void RestoreTo(RestorePoint p)
        {
            if (NeedAdmin()) return;
            if (!Ask(Loc.F("Откатить Windows к точке «{0}» от {1}?\nПК перезагрузится, откат займёт 5–15 минут. Программы и драйверы, установленные после этой даты, пропадут; личные файлы не затрагиваются.", p.Description, p.Created.ToString("dd.MM.yyyy HH:mm")))) return;
            string err = RestorePoints.Restore(p.Seq);
            if (err != null) { Say(Loc.T("Не удалось запустить откат: ") + err + Loc.T("\nОткройте «Восстановление системы» кнопкой ниже.")); return; }
            if (Ask(Loc.T("Откат подготовлен и выполнится при перезагрузке. Перезагрузить сейчас?")))
                Util.Run(Util.Sys32("shutdown.exe"), "/r /t 5", 10000);
        }

        async void RevertOpt(OptItem t)
        {
            if (NeedAdmin()) return;
            if (!Ask(Loc.T("Вернуть стандартные настройки Windows для пункта «") + t.Title + Loc.T("»?\n\nРезервная копия сохранится — откатить можно кнопкой «Откатить последнее применение».")))
                return;
            Cursor = Cursors.Wait;
            try
            {
                var c = new ChangeSet();
                await Task.Run(() => t.Revert(c));
                if (c.Backup.Count > 0) c.Save();
                var items = await Task.Run(() => Optimize.Items(info));
                BuildOptPanel(items);
                try { traces = await Task.Run(() => TraceCheck.Run()); if (info != null) BuildInfoPanel(TxtInfo.Text, Recommendations.For(info)); } catch { }
                SetStatus(Loc.T("Включено обратно: ") + t.Title + Loc.T(". Некоторые изменения заработают после перезагрузки."));
            }
            catch (Exception ex) { SetStatus(Loc.T("Ошибка: ") + ex.Message); }
            finally { Cursor = null; }
        }

        // ================================================================ 6. BIOS — карточки по шагам
        void BuildBiosPanel(string text)
        {
            PanelBios.Children.Clear();
            var blocks = Regex.Split(text.Replace("\r", ""), @"\n\s*\n").Select(b => b.Trim('\n')).Where(b => b.Trim().Length > 0).ToList();
            foreach (var b in blocks)
            {
                var lines = b.Split('\n').ToList();
                string head = lines[0].Trim(), sub = null;
                if (head.StartsWith(Loc.T("ИНСТРУКЦИЯ ПО BIOS")))
                {
                    head = head.Replace(Loc.T("ИНСТРУКЦИЯ ПО BIOS") + " — ", Loc.T("Ваша плата: "));
                    sub = string.Join(" ", lines.Skip(1).Select(x => x.Trim()));
                    lines = new List<string>();
                }
                else
                {
                    if (head == head.ToUpperInvariant() && !head.StartsWith(Loc.T("ШАГ"))) head = head.Substring(0, 1) + head.Substring(1).ToLowerInvariant();
                    lines = lines.Skip(1).ToList();
                }
                bool done = lines.Count > 0 && lines.All(x => x.Trim().StartsWith("✔"));
                var card = Card(head, sub, done ? Pill(Loc.T("✔ уже сделано"), true) : null);
                var body = CardBody(card);
                foreach (string raw in lines)
                {
                    string t = raw.TrimEnd();
                    if (t.Trim().Length == 0) continue;
                    if (done) { body.Children.Add(new TextBlock { Text = t.Trim().TrimStart('✔').Trim(), Foreground = B("#8FA0AE"), FontSize = 12.5, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap }); continue; }
                    if (t.StartsWith(Loc.T("Путь:")))
                    {
                        body.Children.Add(new Border
                        {
                            Background = B("#14213A"), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 2, 0, 8),
                            Child = new TextBlock { Text = "📍 " + t.Substring(Loc.T("Путь:").Length).Trim(), Foreground = B("#99F6E4"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap }
                        });
                    }
                    else if (t.StartsWith("  ") && t.Contains("="))
                    {
                        body.Children.Add(new Border
                        {
                            Background = B("#0A0E13"), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 4),
                            Child = new TextBlock { Text = t.Trim(), FontFamily = new FontFamily("Consolas"), FontSize = 13, Foreground = B("#E7EDF3"), TextWrapping = TextWrapping.Wrap }
                        });
                    }
                    else
                    {
                        bool indent = t.StartsWith("  ");
                        body.Children.Add(new TextBlock { Text = t.Trim(), TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19, Foreground = B(indent ? "#A6B3BE" : "#D2DBE3"), Margin = new Thickness(indent ? 14 : 0, 0, 0, 6) });
                    }
                }
                PanelBios.Children.Add(card);
            }
        }
        void ApplyOpt()
        {
            if (info == null) { Scan(); return; }
            if (optJob != null) { SetStatus(Loc.T("Фоновое задание ещё идёт.")); return; }
            var sel = optRows.Where(r => r.Check.IsChecked == true).Select(r => r.Item).ToList();
            if (sel.Count == 0) { SetStatus(Loc.T("Ничего не отмечено.")); return; }
            var quick = sel.Where(t => t.Apply != null).ToList(); var job = sel.Where(t => t.Job != null).ToList();
            var irr = sel.Where(t => t.Irreversible && t.Job != "SFC" && t.Job != "DISM").ToList();
            string groups = string.Join("\n", sel.GroupBy(t => t.Group).Select(x => "• " + x.Key + ": " + x.Count()));
            string q = Loc.T("Будет выполнено пунктов: ") + sel.Count + "\n" + groups + "\n\n"
                + (irr.Count > 0 ? Loc.T("Без возможности отката (очистка/удаление): ") + irr.Count + ".\n" : "")
                + (job.Count > 0 ? Loc.T("В фоне: ") + job.Count + Loc.T(" (SFC/DISM/очистка могут идти 20–60 минут).\n") : "")
                + (sel.Any(t => t.CheckWarn != null) ? Loc.T("\n⚠ Отмечены пункты, которые могут помешать проверке ПК на читы на GTA 5 RP-серверах (Majestic и др.): ") + sel.Count(t => t.CheckWarn != null) + Loc.T(". Перед проверкой их лучше не применять.\n") : "")
                + Loc.T("\nПеред этим создаётся точка восстановления и резервная копия настроек. Продолжить?");
            if (!Ask(q, Loc.T("TuneKit — оптимизация"))) return;
            Cursor = Cursors.Wait; SetStatus(Loc.T("Оптимизация: точка восстановления…"));
            TxtOpt.Visibility = Visibility.Visible; TxtOpt.Clear();
            try
            {
                var c = new ChangeSet();
                TxtOpt.AppendText(c.RestorePoint(Loc.T("оптимизация Windows")) + "\r\n");
                if (quick.Count > 0)
                {
                    SetStatus(Loc.T("Оптимизация: применяю ") + quick.Count + Loc.T(" пунктов…"));
                    TxtOpt.AppendText(string.Join("\r\n", Optimize.ApplyQuick(quick, c)) + "\r\n");
                    TxtOpt.AppendText(Loc.T("Резервная копия: ") + c.Save() + "\r\n");
                }
            }
            catch (Exception ex) { TxtOpt.AppendText(Loc.T("Ошибка: ") + ex.Message + "\r\n"); }
            lastApply = TxtOpt.Text;
            Cursor = null;
            if (job.Count > 0)
            {
                optLog = System.IO.Path.Combine(Util.DataDir, "optimize-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                TxtOpt.AppendText(Loc.T("--- Фоновое задание (лог: ") + optLog + ") ---\r\n");
                optJobStart = DateTime.Now;
                var keys = job.Select(t => t.Job).ToList();
                string logFile = optLog;
                optJob = Optimize.RunJob(keys, s => { optQueue.Enqueue(s); try { File.AppendAllText(logFile, s + "\r\n", Encoding.UTF8); } catch { } }, () => { });
                BtnOptApply.IsEnabled = false;
                SetStatus(Loc.T("Оптимизация применена; идёт фоновое задание (проверка/очистка). Окно можно не закрывать."));
            }
            else SetStatus(Loc.T("Оптимизация применена. Перезагрузите ПК."));
        }

        void OptTick()
        {
            string s; bool any = false;
            while (optQueue.TryDequeue(out s)) { TxtOpt.AppendText(s + "\r\n"); any = true; }
            if (any) TxtOpt.ScrollToEnd();
            if (optJob == null) return;
            var el = DateTime.Now - optJobStart;
            if (!optJob.IsAlive && optQueue.IsEmpty)
            {
                TxtOptJob.Text = Loc.T("Фоновое задание завершено за ") + (int)el.TotalMinutes + Loc.T(" мин.");
                try { lastOptJob = File.ReadAllText(optLog, Encoding.UTF8); } catch { }
                optJob = null; BtnOptApply.IsEnabled = true;
                SetStatus(Loc.T("Оптимизация: фоновое задание завершено. Перезагрузите ПК, затем «Сканировать»."));
            }
            else TxtOptJob.Text = Loc.T("Идёт фоновое задание: ") + el.ToString(@"mm\:ss");
        }

        // ================================================================ 2. Тесты
        void SetTestButtons(bool running)
        {
            foreach (var b in new Button[] { BtnCpuAll, BtnCpuCore, BtnMem, BtnScan, BtnApply, BtnUndo }) b.IsEnabled = !running;
            BtnStop.IsEnabled = running;
        }

        bool TestBlocked()
        {
            if (info == null) { SetStatus(Loc.T("Сначала дождитесь окончания сканирования.")); if (!scanning) Scan(); return true; }
            if (bench != null && bench.Running) { Say(Loc.T("Сейчас идёт замер на вкладке «7. Замеры» — дождитесь его окончания.")); return true; }
            return false;
        }

        void StartCpuAll()
        {
            if (TestBlocked()) return;
            double min = ComboValue(CmbCpuMin);
            testStart = DateTime.Now; mhz = null;
            AddTestLog(Loc.T("=== Тест всех ядер, ") + min + Loc.T(" мин — ") + DateTime.Now.ToString("dd.MM HH:mm") + " ===\r\n");
            cpu.StartAll(min); activeTest = "cpu"; SetTestButtons(true);
            SetStatus(Loc.T("Идёт тест всех ядер. Следите за температурой на вкладке «Датчики». Не запускайте игры."));
        }

        void StartCpuCore()
        {
            if (TestBlocked()) return;
            double sec = ComboValue(CmbCoreSec); int loops = (int)ComboValue(CmbCoreLoops);
            int[] cpus = info.CoreFirstCpus();
            testStart = DateTime.Now; mhz = null;
            AddTestLog(Loc.T("=== Тест по ядрам: ") + cpus.Length + Loc.T(" ядер × ") + sec + Loc.T(" с × ") + loops + " — " + DateTime.Now.ToString("dd.MM HH:mm") + " ===\r\n");
            cpu.StartPerCore(cpus, sec, loops); activeTest = "cpu"; SetTestButtons(true);
            SetStatus(Loc.T("Идёт тест по ядрам: одно ядро под нагрузкой, оно бустит на максимум — так ловится нестабильный Curve Optimizer."));
        }

        void StartMem()
        {
            if (TestBlocked()) return;
            double freeMB = 0;
            try { freeMB = Util.L(Util.Wmi("SELECT FreePhysicalMemory FROM Win32_OperatingSystem")[0], "FreePhysicalMemory") / 1024.0; } catch { }
            long mb = (long)(freeMB * ComboValue(CmbMemPct) / 100);
            if (mb < 256) { SetStatus(Loc.T("Слишком мало свободной памяти для теста — закройте программы.")); return; }
            int passes = (int)ComboValue(CmbMemPass);
            testStart = DateTime.Now;
            AddTestLog(Loc.T("=== Тест памяти: ") + mb + Loc.T(" МБ, проходов ") + passes + " — " + DateTime.Now.ToString("dd.MM HH:mm") + " ===\r\n");
            mem.Start(mb, passes); activeTest = "mem"; SetTestButtons(true);
            SetStatus(Loc.T("Идёт тест памяти. Закройте браузер и игры."));
        }

        int? CpuMHz(string instance)
        {
            try
            {
                using (var pc = new PerformanceCounter("Processor Information", "% Processor Performance", instance))
                {
                    pc.NextValue(); System.Threading.Thread.Sleep(200);
                    return (int)(pc.NextValue() * info.BaseMHz / 100);
                }
            }
            catch { return null; }
        }

        void TestTick()
        {
            if (activeTest == "cpu")
            {
                AddTestLog(cpu.TakeLog());
                Prog.Value = cpu.Progress;
                int left = Math.Max(0, (int)(cpu.DurationSec * (1 - cpu.Progress)));
                string cur = cpu.Mode == "core" && cpu.CurrentCpu >= 0 ? Loc.T("сейчас ") + info.FormatCpu(cpu.CurrentCpu) + ", " : "";
                if ((DateTime.Now - lastMhzAt).TotalSeconds >= 4 && info.BaseMHz > 0)
                {
                    mhz = CpuMHz(cpu.Mode == "core" && cpu.CurrentCpu >= 0 ? "0," + cpu.CurrentCpu : "_Total"); lastMhzAt = DateTime.Now;
                }
                TxtLive.Text = cur + Loc.T("ошибок: ") + cpu.Errors + Loc.T(", осталось ~") + (left / 60) + ":" + (left % 60).ToString("D2") + (mhz.HasValue ? ", ≈" + mhz + Loc.T(" МГц") : "");
                if (!cpu.Running)
                {
                    AddTestLog(cpu.TakeLog());
                    AddTestLog(CpuSummary() + "\r\n\r\n");
                    activeTest = null; SetTestButtons(false);
                    if (cpu.Mode == "core" && info != null) BuildTweaksPanel();
                    SetStatus(Loc.T("Тест ЦП завершён."));
                }
            }
            else if (activeTest == "mem")
            {
                AddTestLog(mem.TakeLog());
                Prog.Value = mem.Progress;
                TxtLive.Text = mem.Phase + ", " + mem.AllocatedMB + Loc.T(" МБ, ошибок: ") + mem.Errors;
                if (!mem.Running)
                {
                    AddTestLog(mem.TakeLog());
                    int wh = WheaSince(testStart);
                    string v = mem.Errors > 0 || wh > 0 ? Loc.T("НЕСТАБИЛЬНО: ошибок ") + mem.Errors + ", WHEA " + wh + Loc.T(". Ослабьте последнее изменение таймингов/частоты памяти или FCLK.")
                             : mem.StopRequested ? Loc.T("Тест остановлен досрочно.")
                             : Loc.T("Ошибок нет. Это быстрая проверка — перед окончательным выводом прогоните TestMem5 (вкладка «3. Память»).");
                    AddTestLog(Loc.T("ИТОГ памяти: ") + mem.AllocatedMB + Loc.T(" МБ, проходов ") + mem.Passes + ". " + v + "\r\n\r\n");
                    activeTest = null; SetTestButtons(false);
                    SetStatus(Loc.T("Тест памяти завершён."));
                }
            }
        }

        string CpuSummary()
        {
            var L = new List<string>();
            int wh = WheaSince(testStart);
            double dur = Math.Round((cpu.Ended - cpu.Started).TotalMinutes, 1);
            L.Add(Loc.T("ИТОГ: ") + (cpu.Mode == "all" ? Loc.T("все ядра") : Loc.T("по одному ядру")) + ", " + dur.ToString(Ru) + Loc.T(" мин, ошибок вычислений: ") + cpu.Errors + Loc.T(", новых WHEA: ") + wh);
            if (cpu.Mode == "core")
            {
                Tweaks.CoreScores.Clear();
                for (int k = 0; k < cpu.CpuList.Length; k++)
                {
                    int c = cpu.CpuList[k], core = info.CoreOfCpu(c);
                    Tweaks.CoreScores[core] = cpu.Score[k];
                    L.Add(string.Format(Ru, Loc.T("  ядро {0} (CPU {1}): {2:F2} расч./с, ошибок {3}"), core, c, cpu.Score[k], c < cpu.ErrorsPerCpu.Length ? cpu.ErrorsPerCpu[c] : 0));
                }
            }
            if (cpu.Errors > 0 || wh > 0)
            {
                var bad = new List<string>();
                for (int k = 0; k < cpu.ErrorsPerCpu.Length; k++) if (cpu.ErrorsPerCpu[k] > 0) bad.Add(Loc.T("ядро ") + info.CoreOfCpu(k) + " (CPU " + k + ")");
                string adv = info.IsAmd
                    ? Loc.T("Если включён Curve Optimizer — ослабьте его (для этих ядер на 3–5 ближе к нулю) и повторите. Если CO не трогали — проверьте охлаждение и сбросьте разгон.")
                    : Loc.T("Если процессор разогнан или с андервольтом — верните настройки по умолчанию и повторите. Если нет — проверьте охлаждение и обновите BIOS.");
                L.Add(Loc.T("НЕСТАБИЛЬНО") + (bad.Count > 0 ? ": " + string.Join(", ", bad) : "") + ". " + adv);
            }
            else if (cpu.StopRequested) L.Add(Loc.T("Тест остановлен досрочно — результат неполный."));
            else L.Add(Loc.T("Стабильно на этом тесте.") + (info.IsAmd ? Loc.T(" Для окончательной проверки Curve Optimizer запустите CoreCycler на ночь (6–8 ч).") : ""));
            return string.Join("\r\n", L);
        }

        void OpenSession()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Запись игровой сессии (*.csv)|*.csv"), Title = Loc.T("Выберите запись игровой сессии"), InitialDirectory = Util.DataDir };
            if (dlg.ShowDialog(this) != true) return;
            AnalyzeSession(dlg.FileName, Loc.T("=== Игровая сессия ==="));
        }

        void AnalyzeSession(string file, string head)
        {
            SetStatus(Loc.T("Анализ записи…"));
            try
            {
                lastCsv = SessionAnalyzer.Analyze(file, info);
                AddTestLog(head + "\r\n" + lastCsv + "\r\n\r\n");
                try { AddGameToLastMeasure(SessionAnalyzer.LastStats); } catch { }
                Tabs.SelectedIndex = 2;
                SetStatus(Loc.T("Сессия проанализирована — результат на вкладке «2. Тесты»."));
            }
            catch (Exception ex) { SetStatus(Loc.T("Не удалось прочитать запись: ") + ex.Message); }
        }

        // ================================================================ отчёт
        /// <summary>Отчёт можно отправлять: имя пользователя, имя ПК и почта заменены на заглушки.</summary>
        static string Anonymize(string html)
        {
            string s = Regex.Replace(html, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", "&lt;email&gt;");
            foreach (var w in new[] { Environment.UserName, Environment.MachineName }.Where(x => !string.IsNullOrEmpty(x) && x.Length >= 2).Distinct())
                s = Regex.Replace(s, @"(?<![\p{L}\p{N}])" + Regex.Escape(WebUtility.HtmlEncode(w)) + @"(?![\p{L}\p{N}])", w == Environment.MachineName ? "&lt;pc&gt;" : "&lt;user&gt;", RegexOptions.IgnoreCase);
            return s;
        }

        string Report()
        {
            Func<string, string> E = WebUtility.HtmlEncode;
            const string css = "body{font-family:Segoe UI,Arial,sans-serif;max-width:1000px;margin:24px auto;padding:0 16px;color:#222;line-height:1.45}h1{font-size:24px}h2{font-size:19px;margin-top:28px;border-bottom:1px solid #ddd;padding-bottom:4px}pre{background:#f6f6f4;padding:12px;border-radius:6px;white-space:pre-wrap;font-family:Consolas,monospace;font-size:13px}.bad{color:#b00020}.warn{color:#a15c00}.ok{color:#1b7f3b}li{margin-bottom:6px}";
            var sb = new StringBuilder();
            sb.Append(Loc.T("<!DOCTYPE html><html lang='ru'><head><meta charset='utf-8'><title>TuneKit — отчёт</title><style>") + css + "</style></head><body>");
            sb.Append(Loc.T("<h1>TuneKit — отчёт по ПК</h1><p>Сформирован ") + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + Loc.T(". Версия TuneKit ") + App.Version + ".</p>");
            if (info != null)
            {
                sb.Append(Loc.T("<h2>Рекомендации</h2><ul>"));
                foreach (var r in Recommendations.For(info)) sb.Append("<li class='" + r.Level + "'><b>" + E(r.Title) + "</b><br>" + E(r.Detail) + "</li>");
                sb.Append(Loc.T("</ul><h2>Система</h2><pre>") + E(info.Format()) + "</pre>");
            }
            if (testLog.Length > 0) sb.Append(Loc.T("<h2>Тесты</h2><pre>") + E(testLog.ToString()) + "</pre>");
            if (lastCsv != null) sb.Append(Loc.T("<h2>Анализ игровой сессии</h2><pre>") + E(lastCsv) + "</pre>");
            if (lastApply != null) sb.Append(Loc.T("<h2>Изменения Windows</h2><pre>") + E(lastApply) + "</pre>");
            if (lastOptJob != null) sb.Append(Loc.T("<h2>Проверка и очистка Windows</h2><pre>") + E(lastOptJob) + "</pre>");
            string mt = Measures.Text(); if (mt != null) sb.Append(Loc.T("<h2>Замеры до / после</h2><pre>") + E(mt) + "</pre>");
            if (info != null) sb.Append(Loc.T("<h2>Инструкция по BIOS</h2><pre>") + E(BiosGuide.Build(info)) + "</pre>");
            sb.Append("</body></html>");
            string f = System.IO.Path.Combine(Util.DataDir, Loc.T("TuneKit-отчёт-") + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".html");
            File.WriteAllText(f, Anonymize(sb.ToString()), new UTF8Encoding(true));
            return f;
        }

        // ================================================================ датчики
        static Geometry Arc(double f)
        {
            f = Math.Max(0, Math.Min(1, f));
            if (f < 0.002) return null;
            double cx = 70, cy = 66, r = 54, a0 = 135 * Math.PI / 180, a1 = (135 + 270 * f) * Math.PI / 180;
            var fig = new PathFigure { StartPoint = new Point(cx + r * Math.Cos(a0), cy + r * Math.Sin(a0)) };
            fig.Segments.Add(new ArcSegment(new Point(cx + r * Math.Cos(a1), cy + r * Math.Sin(a1)), new Size(r, r), 0, 270 * f > 180, SweepDirection.Clockwise, true));
            var geo = new PathGeometry(); geo.Figures.Add(fig); geo.Freeze();
            return geo;
        }

        Gauge NewGauge(string title, string unit, double max, string color)
        {
            var card = new Border { Background = B("#10161D"), BorderBrush = B("#1C2633"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Margin = new Thickness(5), Padding = new Thickness(6, 8, 6, 8) };
            var sp = new StackPanel();
            var grid = new Grid { Width = 140, Height = 118, HorizontalAlignment = HorizontalAlignment.Center };
            grid.Children.Add(new Path { Data = Arc(1), Stroke = B("#1A232E"), StrokeThickness = 11, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            var fg = new Path { Stroke = B(color), StrokeThickness = 11, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            };
            grid.Children.Add(fg);
            var vs = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            var val = new TextBlock { Text = "—", FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            vs.Children.Add(val);
            vs.Children.Add(new TextBlock { Text = unit, FontSize = 12, Foreground = B("#8FA0AE"), HorizontalAlignment = HorizontalAlignment.Center });
            grid.Children.Add(vs);
            var sub = new TextBlock { Text = " ", Foreground = B("#8FA0AE"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            sp.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = grid });
            sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -6, 0, 0) });
            sp.Children.Add(sub);
            card.Child = sp;
            GaugeGrid.Children.Add(card);
            return new Gauge { Arc = fg, Value = val, Sub = sub, Max = max, Color = color };
        }

        void SetGauge(Gauge G, double v, string text, string sub)
        {
            G.Sub.Text = string.IsNullOrEmpty(sub) ? " " : sub;
            if (double.IsNaN(v)) { G.Off = true; G.Value.Text = "—"; G.Arc.Data = null; G.Last = -1; return; }
            double f = Math.Max(0, Math.Min(1, v / G.Max));
            if (Anim.On)
            {
                if (G.Off || G.Last < 0) { G.ShownF = 0; G.ShownV = 0; }   // первое значение — стрелка «разгоняется» от нуля
                G.Off = false; G.TargetF = f; G.TargetV = v; G.Final = text; G.ArcOf = Arc;
                G.Fmt = text.Contains(Ru.NumberFormat.NumberDecimalSeparator) ? "0.0" : "0";
                G.Last = f;
                if (Math.Abs(f - G.ShownF) < 0.03) { G.ShownF = f; G.ShownV = v; G.Arc.Data = Arc(f); G.Value.Text = text; }   // мелкое колебание — без анимации, кадры не рисуем
                else Anim.Track(G);
            }
            else
            {
                G.Value.Text = text;
                if (Math.Abs(f - G.Last) > 0.003) { G.Arc.Data = Arc(f); G.Last = f; }
            }
            string c = G.Color;
            if (G.Hot > 0 && v >= G.Hot) c = "#EF4444"; else if (G.Warn > 0 && v >= G.Warn) c = "#F59E0B";
            G.Arc.Stroke = B(c);
        }

        Chart NewChart(Canvas canvas, double min, double max, string[] colors)
        {
            canvas.Children.Clear();
            var C = new Chart { Canvas = canvas, Min = min, Max = max };
            for (int k = 0; k <= 4; k++)
            {
                var l = new Line { Stroke = B("#1A232E"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection(new double[] { 3, 4 }) };
                var t = new TextBlock { FontSize = 10.5, Foreground = B("#5F6E7B"), Text = ((int)(max - (max - min) * k / 4)).ToString() };
                canvas.Children.Add(l); canvas.Children.Add(t); C.Grid.Add(Tuple.Create(l, t));
            }
            foreach (string c in colors)
            {
                var col = (Color)ColorConverter.ConvertFromString(c);
                var lg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                lg.GradientStops.Add(new GradientStop(Color.FromArgb(70, col.R, col.G, col.B), 0));
                lg.GradientStops.Add(new GradientStop(Color.FromArgb(0, col.R, col.G, col.B), 1));
                var area = new Polygon { Fill = lg };
                var pl = new Polyline { Stroke = B(c), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                canvas.Children.Add(area); canvas.Children.Add(pl); C.Lines.Add(Tuple.Create(pl, area));
            }
            return C;
        }

        static void UpdateChart(Chart C, params double[][] series)
        {
            double w = C.Canvas.ActualWidth, h = C.Canvas.ActualHeight;
            if (w < 20 || h < 20) return;
            double left = 28, pw = w - left - 4, ph = h - 16;
            for (int k = 0; k < 5; k++)
            {
                double y = 9 + ph * k / 4; var l = C.Grid[k].Item1; l.X1 = left; l.X2 = w; l.Y1 = y; l.Y2 = y;
                Canvas.SetLeft(C.Grid[k].Item2, 0); Canvas.SetTop(C.Grid[k].Item2, y - 8);
            }
            for (int s = 0; s < series.Length && s < C.Lines.Count; s++)
            {
                double[] d = series[s]; int n = d.Length;
                var pts = new PointCollection(); var area = new PointCollection();
                double firstX = double.NaN, lastX = 0;
                for (int i = 0; i < n; i++)
                {
                    if (double.IsNaN(d[i])) continue;
                    double x = left + pw * i / Math.Max(1, n - 1);
                    double v = Math.Max(C.Min, Math.Min(C.Max, d[i]));
                    pts.Add(new Point(x, 9 + ph * (1 - (v - C.Min) / (C.Max - C.Min))));
                    if (double.IsNaN(firstX)) firstX = x; lastX = x;
                }
                C.Lines[s].Item1.Points = pts;
                if (pts.Count > 1) { area.Add(new Point(firstX, ph + 9)); foreach (var p in pts) area.Add(p); area.Add(new Point(lastX, ph + 9)); }
                C.Lines[s].Item2.Points = area;
            }
        }

        void InitDashboard()
        {
            double baseMhz = 0;   // нет данных → частота ЦП покажется как «—», а не выдуманная
            try { baseMhz = Util.L(Util.Wmi("SELECT MaxClockSpeed, Manufacturer FROM Win32_Processor")[0], "MaxClockSpeed"); } catch { }
            try { isAmdCpu = (Util.S(Util.Wmi("SELECT Manufacturer FROM Win32_Processor")[0], "Manufacturer") ?? "").Contains("AMD"); } catch { }
            mon = new SensorMonitor(baseMhz);
            // встроенные датчики: нужны права администратора (драйвер PawnIO)
            if (isAdmin)
            {
                try { LhmSensors.Start(); SensorMonitor.External = LhmSensors.Provider(); }
                catch (Exception ex) { lhmState = Loc.T("датчики не запустились: ") + ex.Message; }
            }
            mon.Start();
            g["CpuLoad"] = NewGauge(Loc.T("Процессор"), "%", 100, "#38BDF8");
            g["CpuTemp"] = NewGauge(Loc.T("Темп. процессора"), "°C", 100, "#F59E0B");
            g["CpuPow"] = NewGauge(isAmdCpu ? Loc.T("Мощность ЦП (PPT)") : Loc.T("Мощность ЦП"), Loc.T("Вт"), 100, "#A78BFA");
            g["GpuLoad"] = NewGauge(Loc.T("Видеокарта"), "%", 100, "#34D399");
            g["GpuTemp"] = NewGauge(Loc.T("Темп. видеокарты"), "°C", 100, "#F472B6");
            g["Ram"] = NewGauge(Loc.T("Память"), "%", 100, "#22D3EE");
            g["CpuTemp"].Warn = 80; g["CpuTemp"].Hot = 90; g["GpuTemp"].Warn = 75; g["GpuTemp"].Hot = 85; g["Ram"].Warn = 85; g["Ram"].Hot = 95;
            chLoad = NewChart(ChartLoad, 0, 100, new[] { "#38BDF8", "#34D399" });
            chTemp = NewChart(ChartTemp, 20, 100, new[] { "#F59E0B", "#F472B6" });
            int n = mon.Threads;
            int rowsN = Math.Max(1, (int)Math.Ceiling(n / 32.0));
            barH = rowsN <= 1 ? 76 : Math.Max(24, 76 / rowsN + 10);
            CoreGrid.Rows = rowsN; CoreGrid.Columns = Math.Max(1, (int)Math.Ceiling(n / (double)rowsN));
            int maxEff = mon.EffClass.Length > 0 ? mon.EffClass.Max() : 0;
            for (int c = 0; c < n; c++)
            {
                var sp = new StackPanel { Margin = new Thickness(2, 0, 2, 0) };
                var pct = new TextBlock { FontSize = 10.5, Foreground = B("#8FA0AE"), HorizontalAlignment = HorizontalAlignment.Center, Text = "0" };
                var track = new Border { Height = barH, Background = B("#141C25"), CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 2, 0, 2) };
                var lg = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0, 0) };
                lg.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#14B8A6"), 0));
                lg.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#5EEAD4"), 1));
                var fill = new Border { VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(4), Height = 0, Background = lg };
                track.Child = fill;
                var lbl = new TextBlock { Text = c.ToString(), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11.5 };
                var tag = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 10, Foreground = B("#FBBF24"), Text = " " };
                int co = c < mon.CoreOf.Length ? mon.CoreOf[c] : -1;
                var core = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 9.5, Foreground = B("#5F6E7B"),
                    Text = co >= 0 ? (mon.Hybrid ? (c < mon.EffClass.Length && mon.EffClass[c] == maxEff ? "P" : "E") : Loc.T("яд.")) + co : "" };
                foreach (UIElement el in new UIElement[] { pct, track, lbl, core, tag }) sp.Children.Add(el);
                CoreGrid.Children.Add(sp);
                coreBars.Add(new CoreBar { Fill = fill, Pct = pct, Tag = tag });
            }
            string[] rows = { Loc.T("ЦП частота"), Loc.T("ЦП лимиты PBO"), Loc.T("ЦП напряжение"), Loc.T("ГП частота"), Loc.T("ГП мощность"), Loc.T("Видеопамять"), Loc.T("Вентилятор ГП"), Loc.T("ОЗУ"), Loc.T("Сеть"), Loc.T("Диски") };
            for (int r = 0; r < rows.Length; r++)
            {
                DetailGrid.RowDefinitions.Add(new RowDefinition());
                var k = new TextBlock { Text = rows[r], Foreground = B("#8FA0AE"), Margin = new Thickness(0, 2, 14, 2) };
                var v = new TextBlock { Text = "—", Margin = new Thickness(0, 2, 0, 2), FontFamily = new FontFamily("Segoe UI Semibold"), TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(k, r); Grid.SetRow(v, r); Grid.SetColumn(v, 1);
                DetailGrid.Children.Add(k); DetailGrid.Children.Add(v); det[rows[r]] = v;
            }
            UpdateSensHint();
        }

        string NoSensorText()
        {
            if (lhmState != "ok") return Loc.T("нет датчиков");
            if (!isAdmin) return Loc.T("нужны права админа");
            if (LhmSensors.DriverMissing) return Loc.T("нет драйвера датчиков");
            if (!LhmSensors.Ready) return Loc.T("запускаются…");
            return Loc.T("нет данных");
        }

        // подсказка под датчиками: показывается, только если встроенные датчики не работают
        void UpdateSensHint()
        {
            string key = mon != null && mon.HasCpuSensors ? "ok" : lhmState != "ok" ? "nolib" : !isAdmin ? "noadmin" : LhmSensors.DriverMissing ? "nodriver" : !LhmSensors.Ready ? "wait" : "nodata";
            if (key == hintKey) return;
            hintKey = key;
            SensHint.Visibility = key == "ok" || key == "wait" ? Visibility.Collapsed : Visibility.Visible;
            switch (key)
            {
                case "nodriver": BtnSensFix.Content = Loc.T("Установить драйвер датчиков"); TxtSensHint.Text = Loc.T("Для температуры, мощности и напряжения процессора нужен драйвер PawnIO (подписанный, с открытым кодом). Обычно его ставит установщик TuneKit; нажмите кнопку — TuneKit поставит его сам."); break;
                case "noadmin": BtnSensFix.Content = Loc.T("Перезапустить от администратора"); TxtSensHint.Text = Loc.T("Датчики процессора читаются только с правами администратора. Запустите TuneKit обычным способом (ярлык) и ответьте «Да» в запросе Windows."); break;
                case "nolib": BtnSensFix.Content = Loc.T("Скачать TuneKit"); TxtSensHint.Text = Loc.T("Встроенные датчики недоступны (") + lhmState + Loc.T("). Установите TuneKit заново с GitHub (TuneKit-Setup.exe)."); break;
                default: BtnSensFix.Content = Loc.T("Показать все датчики"); TxtSensHint.Text = Loc.T("Процессор не отдал температуру и мощность встроенным датчикам (состояние: ") + LhmSensors.Status + Loc.T("). Список того, что удалось прочитать, — по кнопке."); break;
            }
        }

        void SensFix()
        {
            if (hintKey == "nodriver") { StartDriverInstall(); BtnSensFix.Content = Loc.T("Устанавливаю…"); return; }
            if (hintKey == "noadmin")
            {
                try { Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--relaunch") { UseShellExecute = true, Verb = "runas" }); Close(); } catch { }
                return;
            }
            if (hintKey == "nolib") { Open("https://github.com/" + Updater.Repo + "/releases/latest"); return; }
            Tabs.SelectedIndex = 8; ShowSensorReport();
        }

        void UpdateIrqTags()
        {
            if (coreBars.Count == 0 || info == null) return;
            foreach (var b in coreBars) b.Tag.Text = " ";
            foreach (var d in info.Irq)
                foreach (int c in d.Cpus)
                    if (c < coreBars.Count)
                    {
                        var t = coreBars[c].Tag; var have = t.Text.Trim().Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                        if (!have.Contains(d.Role)) { have.Add(d.Role); t.Text = string.Join("+", have); }
                    }
        }

        void UpdateDashboard()
        {
            var m = mon;
            if (m == null || m.Samples < 1) return;
            SetGauge(g["CpuLoad"], m.CpuLoad, N(m.CpuLoad), N(m.CpuMHz) + Loc.T(" МГц"));
            string noSens = NoSensorText();
            SetGauge(g["CpuTemp"], m.CpuTemp, N(m.CpuTemp), m.HasCpuSensors ? (!double.IsNaN(m.CpuVolt) ? N(m.CpuVolt, "0.000") + Loc.T(" В") : "") : noSens);
            // шкала мощности ЦП: лимит из датчиков (мощность / % от лимита PPT), иначе — по максимуму, который видели
            double pw = m.CpuPower;
            if (!double.IsNaN(pw))
            {
                double lim = !double.IsNaN(m.PptPct) && m.PptPct > 15 ? pw / (m.PptPct / 100) : 0;
                double want = Math.Max(65.0, Math.Ceiling(Math.Max(lim, pw * 1.15) / 25.0) * 25.0);
                if (want > g["CpuPow"].Max) { g["CpuPow"].Max = want; g["CpuPow"].Last = -1; }
            }
            SetGauge(g["CpuPow"], pw, N(pw), !double.IsNaN(m.PptPct) ? Loc.T("лимит PPT: ") + N(m.PptPct) + "%" : !m.HasCpuSensors ? noSens : Loc.T("шкала до ") + g["CpuPow"].Max + Loc.T(" Вт"));
            bool gpuAny = m.HasNvml || m.HasPdhGpu || m.GpuFromLhm;
            SetGauge(g["GpuLoad"], m.GpuLoad, N(m.GpuLoad), !double.IsNaN(m.GpuMHz) ? N(m.GpuMHz) + Loc.T(" МГц") : gpuAny ? " " : Loc.T("нет данных"));
            SetGauge(g["GpuTemp"], m.GpuTemp, N(m.GpuTemp), !double.IsNaN(m.GpuPower) ? N(m.GpuPower) + Loc.T(" Вт") : !m.HasNvml && !m.GpuFromLhm ? noSens : " ");
            SetGauge(g["Ram"], m.RamLoad, N(m.RamLoad), N(m.RamUsedGB, "0.0") + " / " + N(m.RamTotalGB, "0.0") + Loc.T(" ГБ"));
            var cl = m.CoreLoad;
            for (int c = 0; c < Math.Min(cl.Length, coreBars.Count); c++) { coreBars[c].Fill.Height = Math.Round(barH * cl[c] / 100); coreBars[c].Pct.Text = ((int)cl[c]).ToString(); }
            string hw = m.HasCpuSensors ? null : noSens;
            det[Loc.T("ЦП частота")].Text = N(m.CpuMHz) + Loc.T(" МГц (оценка Windows)");
            det[Loc.T("ЦП лимиты PBO")].Text = !isAmdCpu ? Loc.T("есть только у AMD Ryzen") : hw ?? (double.IsNaN(m.PptPct)
                ? (!double.IsNaN(m.CpuTdcA) ? "TDC " + N(m.CpuTdcA) + Loc.T(" А") + (!double.IsNaN(m.CpuEdcA) ? "  ·  EDC " + N(m.CpuEdcA) + Loc.T(" А") : "") : Loc.T("процессор не отдаёт"))
                : "PPT " + N(m.PptPct) + "%  ·  TDC " + N(m.TdcPct) + "%  ·  EDC " + N(m.EdcPct) + Loc.T("% от лимита"));
            det[Loc.T("ЦП напряжение")].Text = hw ?? N(m.CpuVolt, "0.000") + Loc.T(" В");
            det[Loc.T("ГП частота")].Text = m.HasNvml ? Loc.T("ядро ") + N(m.GpuMHz) + Loc.T(" МГц  ·  память ") + N(m.GpuMemMHz) + Loc.T(" МГц") : !double.IsNaN(m.GpuMHz) ? Loc.T("ядро ") + N(m.GpuMHz) + Loc.T(" МГц") : "—";
            det[Loc.T("ГП мощность")].Text = double.IsNaN(m.GpuPower) ? "—" : N(m.GpuPower, "0.0") + Loc.T(" Вт");
            double vt = m.VramTotalMB; if (double.IsNaN(vt) && info != null && info.GpuVramMB > 0) vt = info.GpuVramMB;
            det[Loc.T("Видеопамять")].Text = double.IsNaN(m.VramUsedMB) ? "—" : double.IsNaN(vt) ? Loc.T("занято ") + N(m.VramUsedMB / 1024, "0.0") + Loc.T(" ГБ") : N(m.VramUsedMB / 1024, "0.0") + Loc.T(" из ") + N(vt / 1024, "0.0") + Loc.T(" ГБ");
            det[Loc.T("Вентилятор ГП")].Text = m.HasNvml && !double.IsNaN(m.GpuFan) ? (m.GpuFan == 0 ? Loc.T("0% — стоит, в простое это норма") : N(m.GpuFan) + "%") : "—";
            det[Loc.T("ОЗУ")].Text = N(m.RamUsedGB, "0.0") + Loc.T(" из ") + N(m.RamTotalGB, "0.0") + Loc.T(" ГБ");
            det[Loc.T("Сеть")].Text = "↓ " + N(m.NetDownKBs / 1024, "0.00") + Loc.T(" МБ/с   ↑ ") + N(m.NetUpKBs / 1024, "0.00") + Loc.T(" МБ/с");
            det[Loc.T("Диски")].Text = Loc.T("чтение ") + N(m.DiskReadMBs, "0.0") + Loc.T(" МБ/с   запись ") + N(m.DiskWriteMBs, "0.0") + Loc.T(" МБ/с");
            if (m.Samples % 2 == 0) UpdateSensHint();
            UpdateChart(chLoad, m.Snapshot("cpu"), m.Snapshot("gpu"));
            UpdateChart(chTemp, m.Snapshot("cputemp"), m.Snapshot("gputemp"));
        }

        void RecordSession()
        {
            if (rec != null && rec.Running)
            {
                string f = System.IO.Path.Combine(Util.DataDir, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv");
                string saved = rec.Stop(f);
                CmbCores.IsEnabled = true;
                BtnRec.Content = Loc.T("● Записать игровую сессию");
                if (string.IsNullOrEmpty(saved)) { TxtRec2.Text = Loc.T("Запись пустая — датчики не отдавали данные."); return; }
                TxtRec2.Text = Loc.T("Сохранено: ") + f;
                AnalyzeSession(f, Loc.T("=== Игровая сессия (") + DateTime.Now.ToString("dd.MM HH:mm") + ", " + rec.Rows + Loc.T(" с) ==="));
                return;
            }
            if (mon != null && (mon.HasCpuSensors || mon.HasNvml || mon.GpuFromLhm)) rec = new BuiltinRecorder(mon, isAmdCpu, CmbCores.SelectedItem as CoreSet);
            else { Say(Loc.T("Датчики процессора и видеокарты сейчас не отдают данные (") + NoSensorText() + Loc.T("), записывать нечего.\n\nПодсказка — внизу вкладки «Датчики»."), Loc.T("TuneKit — запись сессии")); return; }
            rec.Start();
            CmbCores.IsEnabled = false;
            BtnRec.Content = Loc.T("■ Остановить и проанализировать");
        }

        void FillCoreSets()
        {
            object was = CmbCores.SelectedItem;
            CmbCores.Items.Clear();
            foreach (var c in CoreSet.Build(info)) CmbCores.Items.Add(c);
            int k = 0;
            if (was is CoreSet) for (int i = 0; i < CmbCores.Items.Count; i++) if (((CoreSet)CmbCores.Items[i]).Mask == ((CoreSet)was).Mask) k = i;
            CmbCores.SelectedIndex = k;
        }

        void ShowSensorReport()
        {
            TxtSensReport.Visibility = Visibility.Visible;
            try { TxtSensReport.Text = lhmState == "ok" ? LhmSensors.Report() : lhmState; } catch (Exception ex) { TxtSensReport.Text = ex.Message; }
        }

        // ================================================================ 3. Память
        void InitMemoryTab()
        {
            var snaps = Tools.ZenSnapshots();
            lastZen = null;
            if (snaps.Count > 0) { lastZen = snaps[snaps.Count - 1]; ShowZen(lastZen, snaps.Count > 1 ? snaps[snaps.Count - 2] : null, Loc.T("считано ") + lastZen.Time); }
            try { cpuNameMem = (Util.S(Util.Wmi("SELECT Name FROM Win32_Processor")[0], "Name") ?? "").Trim(); } catch { }
            zenSupported = Regex.IsMatch(cpuNameMem, @"Ryzen|Threadripper|EPYC|Athlon (Gold|Silver|\d{4})");
            UpdateMemTools();
            UpdateMemHistory();
        }

        void ShowZen(ZenSnap S, ZenSnap prev, string when)
        {
            PanelZen.Children.Clear();
            var diff = new Dictionary<string, string>();
            if (prev != null) foreach (var kv in S.T) { string o = prev.Get(kv.Key); if (o != null && o != kv.Value) diff[kv.Key] = o; }
            var head = new[] { S.Cpu, (S.Type + " " + S.Speed).Trim(), when }.Where(x => !string.IsNullOrWhiteSpace(x));
            var chg = Tools.CompareZen(prev, S);
            TxtZenHead.Text = string.Join("  ·  ", head) + (prev != null ? (chg.Count > 0 ? Loc.T("\nИзменилось с прошлого чтения (") + prev.Time + "): " + string.Join(", ", chg) : Loc.T("\nС прошлого чтения (") + prev.Time + Loc.T(") тайминги не менялись.")) : "");
            foreach (var grp in Tools.ZenGroups)
            {
                var card = new Border { Background = B("#10161D"), BorderBrush = B("#1A232E"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 8, 8), Width = 196 };
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = grp[0], Foreground = B("#8FA0AE"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
                foreach (string k in grp.Skip(1))
                {
                    string v = S.Get(k); if (v == null) continue;
                    var row = new DockPanel();
                    var kt = new TextBlock { Text = k, Foreground = B("#A6B3BE") };
                    var vt = new TextBlock { Text = v, HorizontalAlignment = HorizontalAlignment.Right, FontWeight = FontWeights.SemiBold };
                    if (diff.ContainsKey(k)) { vt.Foreground = B("#FBBF24"); vt.ToolTip = Loc.T("было: ") + diff[k]; vt.Text = v + " ●"; }
                    row.Children.Add(kt); row.Children.Add(vt); sp.Children.Add(row);
                }
                card.Child = sp; PanelZen.Children.Add(card);
            }
            TxtZenNotes.Text = string.Join("\n", Tools.TimingNotes(S));
        }

        void UpdateMemHistory()
        {
            var h = Tools.MemTests(); h = h.Skip(Math.Max(0, h.Count - 8)).Reverse().ToList();
            if (h.Count == 0) { TxtMemHist.Text = Loc.T("Пока пусто. Результат каждого теста сохранится здесь вместе с таймингами, на которых он прошёл."); return; }
            TxtMemHist.Text = string.Join("\n", h.Select(r =>
            {
                string v = Loc.T(Loc.Back(r.Verdict ?? "")), v0 = Loc.Back(r.Verdict ?? ""); string mark = v0.StartsWith("пройден") ? "✔" : v0.StartsWith("ОШИБК") ? "✖" : "⏸";
                return mark + " " + r.Date + "  ·  " + Regex.Replace(r.Config ?? "", @"\.cfg$", "") + "  ·  " + r.Elapsed + Loc.T("  ·  ошибок ") + r.Errors + "  ·  " + v + "\n      " + r.Timings;
            }));
        }

        void UpdateMemTools()
        {
            if (zen != null || (tm5 != null && !tm5.Done)) return;   // идёт чтение или тест — не трогаем
            zenMissing = false; tm5Missing = false;
            BtnZenOpen.Content = Loc.T("Открыть ZenTimings"); BtnTm5Start.Content = Loc.T("▶ Запустить тест");
            string tools = Util.ToolsDir;
            if (!zenSupported)
            {
                BtnZenRead.IsEnabled = false; BtnZenOpen.IsEnabled = false;
                TxtZenHead.Text = Loc.T("ZenTimings работает только с процессорами AMD Ryzen, а у вас: ") + cpuNameMem + Loc.T(". Тайминги памяти можно посмотреть в CPU-Z (вкладка Memory). Тест памяти TestMem5 справа работает на любом процессоре.");
            }
            else if (Tools.ToolPath("ZenTimings") == null)
            {
                zenMissing = true;
                BtnZenRead.IsEnabled = false; BtnZenOpen.IsEnabled = !toolJobs.Contains("ZenTimings"); BtnZenOpen.Content = Loc.T("Скачать ZenTimings");
                TxtZenHead.Text = toolJobs.Contains("ZenTimings")
                    ? Loc.T("ZenTimings скачивается автоматически с официальной страницы (github.com/irusanov/ZenTimings)… Через несколько секунд он появится здесь сам.")
                    : Loc.T("ZenTimings не найден. Нажмите «Скачать ZenTimings», и TuneKit сам скачает его с официальной страницы на GitHub (irusanov/ZenTimings) в папку\n") + tools + "\\ZenTimings.";
            }
            else if (!isAdmin)
            {
                BtnZenRead.IsEnabled = false; BtnZenOpen.IsEnabled = true;
                TxtZenHead.Text = Loc.T("Чтобы прочитать тайминги, ZenTimings нужны права администратора: перезапустите TuneKit и ответьте «Да» в запросе Windows.");
            }
            else
            {
                BtnZenRead.IsEnabled = true; BtnZenOpen.IsEnabled = true;
                if (lastZen == null) TxtZenHead.Text = Loc.T("Нажмите «Считать тайминги» — TuneKit сам откроет ZenTimings, прочитает все значения и закроет его.");
            }
            string prevSel = CmbTm5.SelectedItem as string;
            var cfgs = Tools.Tm5Configs();
            CmbTm5.Items.Clear(); foreach (var c in cfgs) CmbTm5.Items.Add(c);
            if (cfgs.Count == 0)
            {
                tm5Missing = true;
                CmbTm5.IsEnabled = false; BtnTm5Start.IsEnabled = !toolJobs.Contains("TM5"); BtnTm5Start.Content = Loc.T("Скачать TestMem5");
                TxtTm5State.Text = toolJobs.Contains("TM5")
                    ? Loc.T("TestMem5 скачивается автоматически с официальной страницы (github.com/CoolCmd/TestMem5)… Через несколько секунд он появится здесь сам.")
                    : Loc.T("TestMem5 не найден. Нажмите «Скачать TestMem5» — TuneKit сам скачает его с официальной страницы на GitHub (CoolCmd/TestMem5) в папку\n") + tools + Loc.T("\\TestMem5 и добавит конфиг Extreme @ anta777.\nПока можно сделать быструю проверку на вкладке «2. Тесты».");
                return;
            }
            CmbTm5.IsEnabled = true; BtnTm5Start.IsEnabled = true;
            int ix = prevSel != null ? cfgs.IndexOf(prevSel) : -1;
            if (ix < 0) ix = cfgs.IndexOf(Tools.Tm5ExtremeName);
            if (ix < 0)
            {
                ix = 0;
                TxtTm5State.Text = Loc.T("⚠ Конфига Extreme @ anta777 нет, и TuneKit не смог его создать (нет прав на папку TestMem5\\bin). Выбран «") + Regex.Replace(cfgs[0], @"\.cfg$", "") + Loc.T("» — он тоже рабочий, но проверка мягче.");
            }
            else if (string.IsNullOrEmpty(TxtTm5State.Text) || new[] { "⚠ Конфига", "TestMem5 не найден", "TestMem5 скачивается" }.Any(x => TxtTm5State.Text.StartsWith(x) || TxtTm5State.Text.StartsWith(Loc.T(x).Substring(0, Math.Min(Loc.T(x).Length, 14)))))
                TxtTm5State.Text = Loc.T("Перед тестом закройте игры и браузер. Extreme @ anta777 — 3 цикла, около 1,5 часа для 32 ГБ.");
            CmbTm5.SelectedIndex = ix;
        }

        async void InstallToolUi(string name, TextBlock status)
        {
            if (toolJobs.Contains(name)) return;
            var t = Tools.Repos[name];
            toolJobs.Add(name);
            status.Text = Loc.T("Скачиваю ") + t[2] + Loc.T(" с GitHub (") + t[0] + ")…";
            UpdateMemTools();
            try
            {
                string got = await Task.Run(() => Tools.Install(name));
                toolJobs.Remove(name); UpdateMemTools();
                status.Text = t[2] + Loc.T(" установлен (") + got + Loc.T(") в ") + Util.ToolsDir + "\\" + t[2] + ". " + status.Text;
            }
            catch (Exception ex)
            {
                toolJobs.Remove(name); UpdateMemTools();
                status.Text = Loc.T("Не удалось скачать ") + t[2] + Loc.T(" автоматически: ") + ex.Message + Loc.T(".\nОткрываю страницу загрузки: распакуйте архив в папку ") + Util.ToolsDir + "\\" + t[2] + Loc.T(" и снова откройте эту вкладку.");
                try { Directory.CreateDirectory(System.IO.Path.Combine(Util.ToolsDir, t[2])); } catch { }
                Open(Tools.Urls[name]);
            }
        }

        // при запуске: недостающие программы скачиваются сами, молча
        async void ToolAutoInstall()
        {
            foreach (string name in new[] { "TM5", "ZenTimings" })
            {
                if (name == "ZenTimings" && !zenSupported) continue;
                if (name == "TM5" ? Tools.Tm5Configs().Count > 0 : Tools.ToolPath(name) != null) continue;
                toolJobs.Add(name); UpdateMemTools();
                string n = name;
                try { await Task.Run(() => Tools.Install(n)); } catch { }
                toolJobs.Remove(name); UpdateMemTools();
            }
        }

        void StartTm5()
        {
            if (tm5Missing) { InstallToolUi("TM5", TxtTm5State); return; }
            string cfg = CmbTm5.SelectedItem as string; if (cfg == null) return;
            string q = Loc.T("Запустить TestMem5 с конфигом «") + Regex.Replace(cfg, @"\.cfg$", "") + Loc.T("»?\n\nПеред стартом закройте игры, браузер и всё тяжёлое — тест занимает почти всю свободную память. ")
                + (cfg.Contains("Extreme") ? Loc.T("Extreme @ anta777: 3 цикла, около 1,5 часа для 32 ГБ.") : "");
            if (!Ask(q, "TuneKit — TestMem5")) return;
            try
            {
                tm5 = Tools.StartTm5(cfg);
                tm5Watch = new Tm5Watch(); tm5Watch.Start(tm5.Process.Id);
                BtnTm5Start.IsEnabled = false; BtnTm5Stop.IsEnabled = true;
                TxtTm5State.Text = Loc.T("TestMem5 запущен. Не пользуйтесь компьютером во время теста.");
                TxtTm5Log.Clear(); TmErrors.Foreground = B("#E7EDF3");
                SetStatus("TestMem5: " + cfg);
            }
            catch (Exception ex) { Say(ex.Message, "TuneKit — TestMem5"); }
        }

        void CompleteTm5(string verdict)
        {
            var r = tm5; if (r == null || r.Done) return;
            r.Done = true; r.Verdict = verdict;
            var w = tm5Watch;
            var res = new MemTestResult
            {
                Date = r.Started.ToString("dd.MM.yyyy HH:mm"), Config = r.Config,
                Elapsed = w != null && !string.IsNullOrEmpty(w.Elapsed) ? w.Elapsed : (DateTime.Now - r.Started).ToString(@"h\:mm\:ss"),
                Errors = w != null && !string.IsNullOrEmpty(w.Errors) ? w.Errors : "?", Verdict = verdict,
                Timings = lastZen != null ? lastZen.Short() : Loc.T("тайминги не считаны"), Snapshot = lastZen
            };
            Tools.SaveMemTest(res);
            UpdateMemHistory();
            if (w != null) w.Stop();
            BtnTm5Start.IsEnabled = true; BtnTm5Stop.IsEnabled = false;
            TxtTm5State.Text = Loc.Back(verdict).StartsWith("пройден") ? Loc.T("✔ Тест пройден без ошибок (") + res.Elapsed + Loc.T("). Эти тайминги стабильны — можно делать следующий шаг в BIOS и снова «Считать тайминги».")
                : Loc.Back(verdict).StartsWith("ОШИБК") ? Loc.T("✖ Найдены ошибки (") + res.Errors + Loc.T("). Последнее изменение памяти нестабильно: верните прошлое значение (или добавьте VDIMM +0,01–0,02 В) и повторите тест.")
                : Loc.T("⏸ Тест не завершён (") + res.Elapsed + Loc.T("). Для вывода о стабильности нужен полный прогон.");
            SetStatus("TestMem5: " + verdict);
        }

        void UpdateTm5()
        {
            var r = tm5; var w = tm5Watch;
            if (r == null || r.Done) return;
            int errs = 0;
            if (w.WindowSeen)
            {
                TmElapsed.Text = w.Elapsed; TmRemain.Text = w.Remain; TmErrors.Text = w.Errors;
                TmCycle.Text = string.IsNullOrEmpty(w.Cycle) ? "—" : w.Cycle; TmTest.Text = string.IsNullOrEmpty(w.Test) ? "—" : w.Test; TmMB.Text = string.IsNullOrEmpty(w.TestedMB) ? "—" : w.TestedMB + Loc.T(" МБ");
                var e = Tools.Tm5Time(w.Elapsed); var rm = Tools.Tm5Time(w.Remain);
                if ((e + rm).TotalSeconds > 0) TmProg.Value = e.TotalSeconds / (e + rm).TotalSeconds;
                int.TryParse(Regex.Replace(w.Errors ?? "", @"\D", ""), out errs);
                TmErrors.Foreground = B(errs > 0 ? "#EF4444" : "#4ADE80");
            }
            var lines = Tools.ReadTm5Log(r);
            string txt = string.Join("\r\n", lines.Skip(1));
            if (txt != TxtTm5Log.Text) { TxtTm5Log.Text = txt; TxtTm5Log.ScrollToEnd(); }
            // строки журнала TestMem5 — русские и английские
            bool started = lines.Any(l => Regex.IsMatch(l, @"Тестируется|^\S+\s+Testing \d"));
            int logErr = lines.Count(l => Regex.IsMatch(l, "Ошибка в тесте|Error in test"));
            if (!started && !r.StallWarned && (DateTime.Now - r.Started).TotalMinutes > 3)
            {
                r.StallWarned = true;
                TxtTm5State.Text = Loc.T("⚠ TestMem5 уже 3 минуты не может начать тест — ему не хватает свободной памяти. Закройте браузер, Discord, игры и лаунчеры; если не помогло — остановите тест и перезагрузите ПК.");
            }
            bool exited = true; try { exited = r.Process.HasExited; } catch { }
            errs = 0; int.TryParse(Regex.Replace(w.Errors ?? "", @"\D", ""), out errs);
            if (logErr > errs) errs = logErr;   // окно не прочиталось — ошибки берём из журнала
            if (errs > 0 && w.Errors != errs.ToString()) w.Errors = errs.ToString();
            bool aborted = lines.Any(l => Regex.IsMatch(l, "прерван|stopped|abort"));
            bool finished = (w.WindowSeen && w.Remain == "0:00:00" && Tools.Tm5Time(w.Elapsed).TotalMinutes >= 1) || lines.Any(l => Regex.IsMatch(l, "Тестирование закончено|заверш|Testing completed"));
            if (finished && !aborted) { CompleteTm5(errs > 0 ? Loc.T("ОШИБКИ") : Loc.T("пройден")); return; }
            if (exited) CompleteTm5(errs > 0 ? Loc.T("ОШИБКИ") : r.UserStopped || aborted ? Loc.T("прерван") : Loc.T("прерван (окно закрыто)"));
        }

        void CompleteZenRead()
        {
            var z = zen; zen = null;
            BtnZenRead.IsEnabled = isAdmin && zenSupported && !zenMissing;
            if (!string.IsNullOrEmpty(z.Error)) { TxtZenHead.Text = Loc.T("Не получилось: ") + z.Error + Loc.T(" Откройте ZenTimings вручную и проверьте, что он показывает тайминги."); return; }
            var snap = Tools.ParseZen((z.Texts ?? new List<string>()).ToArray());
            var prev = lastZen;
            try { Tools.SaveZen(snap); } catch { }
            lastZen = snap;
            ShowZen(snap, prev, Loc.T("считано ") + snap.Time);
            SetStatus(Loc.T("Тайминги считаны и сохранены."));
        }

        void ToolsTick()
        {
            if (zen != null) { if (zen.Running) TxtZenHead.Text = zen.Status; else CompleteZenRead(); }
            if (tm5 != null && !tm5.Done) UpdateTm5();
            UpdTick();
            UpdateSettingsTab();
            try { MeasureTick(); }
            catch (Exception ex) { measPending = null; bench = null; BtnMeasure.Content = Loc.T("▶ Сделать замер (~1,5 мин)"); TxtMeasState.Text = Loc.T("Замер прерван ошибкой: ") + ex.Message; }
            if (rec != null && rec.Running)
            {
                var el = DateTime.Now - rec.Started;
                string g = string.IsNullOrEmpty(rec.Game) ? (rec.Cap != null ? Loc.T(" Игра пока не найдена — переключитесь в игру.") : "") : Loc.T(" Игра: ") + rec.Game + (double.IsNaN(rec.LastFps) ? "" : ", " + Math.Round(rec.LastFps) + " FPS") + ".";
                TxtRec2.Text = Loc.T("Идёт запись: ") + el.ToString(@"hh\:mm\:ss") + Loc.T(", точек: ") + rec.Rows + "." + g + (string.IsNullOrEmpty(rec.AffinityNote) ? "" : " " + rec.AffinityNote + ".") + Loc.T(" В конце нажмите «Остановить и проанализировать».") + (string.IsNullOrEmpty(rec.LastError) ? "" : "  ⚠ " + rec.LastError);
            }
        }

        // ================================================================ обновления, драйвер
        void StartUpdateCheck(bool manual)
        {
            if (updTask != null && !updTask.IsCompleted) return;
            if (Updater.Current != null && Updater.Current.State == "ready") return;
            updManual = manual;
            if (manual) TxtUpdState.Text = Loc.T("Проверяю обновления…");
            updTask = Updater.CheckAsync();
        }

        void UpdTick()
        {
            if (updTask != null && updTask.IsCompleted)
            {
                var r = updTask.Status == TaskStatus.RanToCompletion ? updTask.Result : new UpdateInfo { State = "error", Error = Loc.T("проверка не вернула ответа") };
                updTask = null;
                switch (r.State)
                {
                    case "ready":
                        TxtUpd.Text = Loc.T("Обновление ") + r.Version + Loc.T(" скачано — установится при закрытии TuneKit");
                        UpdBar.Visibility = Visibility.Visible; TxtHead.Visibility = Visibility.Collapsed;   // иначе в окне не помещается кнопка
                        TxtUpdState.Text = Loc.T("Скачана версия ") + r.Version + Loc.T(". Установится сама при закрытии TuneKit или кнопкой «Перезапустить и обновить» сверху.");
                        SetStatus(Loc.T("Скачано обновление TuneKit ") + r.Version + ".");
                        break;
                    case "latest": TxtUpdState.Text = Loc.T("У вас последняя версия (") + App.Version + Loc.T("). Проверено ") + DateTime.Now.ToString("HH:mm") + "."; break;
                    case "noasset": TxtUpdState.Text = Loc.T("Вышла версия ") + r.Version + Loc.T(", но установщик ещё собирается на GitHub — TuneKit проверит позже."); break;
                    default: TxtUpdState.Text = Loc.T("Не удалось проверить обновления: ") + r.Error; if (updManual) SetStatus(Loc.T("Обновления: ") + r.Error); break;
                }
            }
            if (drvTask != null && drvTask.IsCompleted)
            {
                string o = drvTask.Status == TaskStatus.RanToCompletion ? drvTask.Result : "";
                drvTask = null;
                if (lhmState == "ok" && LhmSensors.PawnIoInstalled())
                {
                    try { LhmSensors.Stop(); LhmSensors.Start(); } catch { }
                    SetStatus(Loc.T("Драйвер датчиков установлен — датчики перезапущены."));
                }
                else SetStatus(Loc.T("Драйвер датчиков установить не удалось. ") + string.Join(" ", o.Split('\n').Where(x => x.Trim().Length > 0).Reverse().Take(2).Reverse()));
                hintKey = null; sensKey = null;
            }
        }

        void StartDriverInstall()
        {
            if (drvTask != null) return;
            drvTask = Updater.InstallDriverAsync();
            BtnDriver.Content = Loc.T("Устанавливаю…");
            SetStatus(Loc.T("Устанавливаю драйвер датчиков PawnIO (официальный пакет, около минуты)…"));
        }

        void UpdateSettingsTab()
        {
            if (Tabs.SelectedIndex != 8 && sensKey != null) return;
            bool drv = false; string st = lhmState;
            if (lhmState == "ok") { try { drv = LhmSensors.PawnIoInstalled(); } catch { } st = LhmSensors.Status; }
            string k = st + "|" + drv + "|" + (drvTask != null);
            if (k == sensKey) return;
            sensKey = k;
            TxtSensState.Text = Loc.T("Состояние: ") + st + Loc.T(". Драйвер PawnIO: ") + (drv ? Loc.T("установлен") : Loc.T("не установлен")) + Loc.T(". Права администратора: ") + (isAdmin ? Loc.T("есть") : Loc.T("нет")) + Loc.T(".\nТемпература, мощность и напряжение процессора, лимиты PBO на Ryzen и датчики видеокарт читаются встроенной библиотекой LibreHardwareMonitor через драйвер PawnIO.");
            BtnDriver.Visibility = drv || lhmState != "ok" ? Visibility.Collapsed : Visibility.Visible;
            if (drvTask == null) BtnDriver.Content = Loc.T("Установить драйвер датчиков");
        }

        // ================================================================ 7. Замеры
        void ShowMeasures()
        {
            PanelMeasCharts.Children.Clear(); PanelMeasStages.Children.Clear(); PanelMeasLegend.Children.Clear();
            var st = Measures.Load();
            TxtMeasName.Text = st.Count == 0 ? Measures.Presets[0] : Loc.T("Этап ") + (st.Count + 1);
            TxtMeasStagesHead.Visibility = st.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (st.Count == 0) { PanelMeasCharts.Children.Add(TB(Loc.T("Замеров пока нет. Сделайте первый — «Исходное состояние» — до любых изменений."), "#8FA0AE")); return; }
            var colors = Measures.Colors;
            for (int k = 0; k < st.Count; k++)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 4) };
                sp.Children.Add(new Rectangle { Width = 12, Height = 12, RadiusX = 3, RadiusY = 3, Fill = B(colors[k % colors.Length]), Margin = new Thickness(0, 0, 6, 0) });
                sp.Children.Add(TB((k + 1) + ". " + st[k].Name, "#C3CDD6", 12.5));
                PanelMeasLegend.Children.Add(sp);
            }
            var all = st.Select(s => s.All()).ToList();
            var keys = new List<Metric>();
            foreach (string grp in Measures.Groups) foreach (var ms in all) foreach (var m in ms) if (m.Group == grp && !keys.Any(x => x.Key == m.Key)) keys.Add(m);
            foreach (var proto in keys)
            {
                var vals = all.Select(ms => ms.FirstOrDefault(x => x.Key == proto.Key)).ToList();
                double max = vals.Where(v => v != null).Select(v => v.Value).DefaultIfEmpty(0).Max();
                if (max <= 0) continue;
                var card = new Border { Background = B("#10161D"), BorderBrush = B("#1C2633"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 10, 10), Width = 548 };
                var sp = new StackPanel();
                var hd = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var h2 = TB(proto.Neutral ? Loc.T("для сведения") : proto.HigherBetter ? Loc.T("↑ больше — лучше") : Loc.T("↓ меньше — лучше"), "#5F6E7B", 11.5); DockPanel.SetDock(h2, Dock.Right); hd.Children.Add(h2);
                hd.Children.Add(TB(proto.Group + " · " + proto.Title, "#E7EDF3", 13.5, FontWeights.SemiBold));
                sp.Children.Add(hd);
                Metric first = null, prev = null;
                for (int k = 0; k < st.Count; k++)
                {
                    var v = vals[k];
                    var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                    foreach (double w in new double[] { 26, 230, 112 }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.Children.Add(TB((k + 1) + ".", "#8FA0AE", 12));
                    var track = new Border { Height = 14, CornerRadius = new CornerRadius(4), Background = B("#141C25"), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(track, 1);
                    var txt = TB("", "#E7EDF3", 12.5, FontWeights.SemiBold); txt.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(txt, 2);
                    var dl = TB("", "#8FA0AE", 12); dl.Margin = new Thickness(4, 0, 0, 0); Grid.SetColumn(dl, 3);
                    if (v != null)
                    {
                        track.Child = new Border { Height = 14, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Background = B(colors[k % colors.Length]), Width = Math.Max(3, 230 * v.Value / max) };
                        txt.Text = v.Format();
                        string tip = st[k].Name + Loc.T("\nПрогоны: ") + string.Join(" / ", v.Runs.Select(x => x.ToString("0.##", Ru)));
                        if (first == null) { dl.Text = Loc.T("база"); first = v; }
                        else
                        {
                            var c = Measures.Compare(first, v);
                            if (c != null)
                            {
                                dl.Text = (c.Verdict == "same" ? "≈ " : "") + Measures.Pct(c.Pct);
                                dl.Foreground = B(c.Verdict == "better" ? "#4ADE80" : c.Verdict == "worse" ? "#F87171" : "#8FA0AE");
                                tip += Loc.T("\nК замеру 1: ") + Measures.Pct(c.Pct) + Loc.T(" (погрешность ±") + c.Noise.ToString("0.0", Ru) + " %)";
                                if (prev != null) { var c2 = Measures.Compare(prev, v); if (c2 != null) tip += Loc.T("\nК прошлому замеру: ") + Measures.Pct(c2.Pct) + (c2.Verdict == "same" ? Loc.T(" — в пределах погрешности") : ""); }
                                if (c.Verdict == "same") tip += Loc.T("\n≈ разница меньше погрешности — изменения нет");
                            }
                        }
                        row.ToolTip = tip; prev = v;
                    }
                    else { txt.Text = Loc.T("нет данных"); txt.Foreground = B("#5F6E7B"); }
                    row.Children.Add(track); row.Children.Add(txt); row.Children.Add(dl);
                    sp.Children.Add(row);
                }
                card.Child = sp;
                PanelMeasCharts.Children.Add(card);
            }
            for (int k = st.Count - 1; k >= 0; k--)
            {
                var s = st[k]; var p = k > 0 ? st[k - 1] : null;
                var card = new Border { Background = B("#10161D"), BorderBrush = B(colors[k % colors.Length]), BorderThickness = new Thickness(3, 1, 1, 1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8) };
                var sp = new StackPanel();
                var hd = new DockPanel();
                var del = new Button { Content = Loc.T("Удалить"), Tag = s.Id, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
                del.Click += (o, e) => RemoveMeasure((string)((Button)o).Tag);
                DockPanel.SetDock(del, Dock.Right); hd.Children.Add(del);
                hd.Children.Add(TB((k + 1) + ". " + s.Name + "   ·   " + s.Time, "#E7EDF3", 14, FontWeights.SemiBold));
                sp.Children.Add(hd);
                Action<string, string, double> add = (text, color, size) => { var t = TB(text, color, size); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 4, 0, 0); sp.Children.Add(t); };
                if (!string.IsNullOrEmpty(s.Note)) add(Loc.T("Заметка: ") + s.Note, "#C3CDD6", 12.5);
                if (!string.IsNullOrEmpty(s.Hogs)) add(Loc.T("⚠ При замере в фоне работали: ") + s.Hogs + Loc.T(" — результаты этого этапа менее точные."), "#FBBF24", 12.5);
                if (p != null)
                {
                    var chg = Measures.CompareState(p.State, s.State);
                    add(chg.Count > 0 ? Loc.T("Что изменилось с замера ") + k + ":\n" + string.Join("\n", chg.Select(x => "  • " + x))
                        : Loc.T("Настройки, которые видит TuneKit, с замера ") + k + Loc.T(" не менялись (изменения в BIOS — PBO, Curve Optimizer — Windows не видит; запишите их в заметку)."), "#C3CDD6", 12.5);
                    var good = new List<string>(); var bad = new List<string>();
                    var pm = p.All();
                    foreach (var m in s.All())
                    {
                        var c = Measures.Compare(pm.FirstOrDefault(x => x.Key == m.Key), m); if (c == null) continue;
                        if (c.Verdict == "better") good.Add(m.Title + " " + Measures.Pct(c.Pct)); else if (c.Verdict == "worse") bad.Add(m.Title + " " + Measures.Pct(c.Pct));
                    }
                    var parts = new List<string>(); if (good.Count > 0) parts.Add(Loc.T("лучше: ") + string.Join(", ", good)); if (bad.Count > 0) parts.Add(Loc.T("хуже: ") + string.Join(", ", bad));
                    add(Loc.T("Итог к замеру ") + k + ": " + (parts.Count > 0 ? string.Join("   ·   ", parts) : Loc.T("остальное — в пределах погрешности, заметной разницы нет")),
                        bad.Count > 0 && good.Count == 0 ? "#F87171" : good.Count > 0 ? "#4ADE80" : "#8FA0AE", 12.5);
                }
                else add(Loc.T("Базовый замер — с ним сравниваются все следующие."), "#8FA0AE", 12.5);
                if (s.Game == null) add(Loc.T("Игра не записана: «Датчики» → «Записать игровую сессию» (одна и та же сцена каждый раз) — FPS добавится к последнему замеру."), "#5F6E7B", 12);
                card.Child = sp;
                PanelMeasStages.Children.Add(card);
            }
        }

        void RemoveMeasure(string id)
        {
            var st = Measures.Load(); var s = st.FirstOrDefault(x => x.Id == id);
            if (s == null) return;
            if (!Ask(Loc.T("Удалить замер «") + s.Name + "» (" + s.Time + Loc.T(")? Это нельзя отменить."), Loc.T("TuneKit — замеры"))) return;
            if (!Ask(Loc.T("Точно удалить замер «") + s.Name + Loc.T("»? Вернуть его будет невозможно."), Loc.T("TuneKit — замеры"), MessageBoxImage.Warning)) return;
            st.Remove(s); Measures.Save(st); ShowMeasures();
        }

        async void StartMeasure()
        {
            if (bench != null && bench.Running) { bench.Cancel = true; TxtMeasState.Text = Loc.T("Останавливаю…"); return; }
            if (measPending != null) return;
            if (activeTest != null) { Say(Loc.T("Сейчас идёт тест на вкладке «2. Тесты» — дождитесь его окончания."), Loc.T("TuneKit — замеры")); return; }
            if (tm5 != null && !tm5.Done) { Say(Loc.T("Сейчас идёт TestMem5 — дождитесь его окончания."), Loc.T("TuneKit — замеры")); return; }
            if (info == null) { Say(Loc.T("Дождитесь окончания сканирования системы."), Loc.T("TuneKit — замеры")); return; }
            string name = (TxtMeasName.Text ?? "").Trim(); if (name.Length == 0) name = Loc.T("Этап ") + (Measures.Load().Count + 1);
            TxtMeasState.Text = Loc.T("Проверяю, что работает в фоне…"); SetStatus(Loc.T("Замер: проверка фона"));
            BtnMeasure.IsEnabled = false;
            var hogs = await Task.Run(() => Measures.BackgroundHogs(2000));
            BtnMeasure.IsEnabled = true;
            var warn = new List<string>();
            if (hogs.Count > 0) warn.Add(Loc.T("В фоне грузят процессор: ") + string.Join(", ", hogs.Take(5).Select(h => h.Key + " — " + h.Value + " %")) + ".");
            try { if (Util.Wmi("SELECT BatteryStatus FROM Win32_Battery").Any(b => Util.L(b, "BatteryStatus") == 1)) warn.Add(Loc.T("Ноутбук работает от батареи — подключите зарядку, иначе процессор будет медленнее.")); } catch { }
            if (warn.Count > 0 && !Ask(string.Join("\n", warn) + Loc.T("\n\nРезультат будет занижен и неточен. Закройте их и нажмите «Нет», затем снова «Сделать замер».\nНажмите «Да», чтобы замерить всё равно."), Loc.T("TuneKit — замеры"), MessageBoxImage.Warning))
            { TxtMeasState.Text = Loc.T("Замер отменён — закройте лишние программы и запустите снова."); SetStatus(Loc.T("Замер отменён")); return; }
            measPending = new MeasPending { Name = name, Note = (TxtMeasNote.Text ?? "").Trim(), Hogs = string.Join(", ", hogs.Select(h => h.Key + " " + h.Value + " %")) };
            BtnMeasure.Content = Loc.T("■ Остановить");
            // тайминги могли поменяться в BIOS — сначала считываем их (если ZenTimings доступен), потом тест
            string zt = Tools.ToolPath("ZenTimings");
            if (zenSupported && isAdmin && zt != null && zen == null)
            {
                TxtMeasState.Text = Loc.T("Шаг 0: считываю тайминги памяти (ZenTimings откроется и закроется сам)…");
                zen = new ZenReader(); zen.Start(zt); BtnZenRead.IsEnabled = false;
            }
        }

        void MeasureTick()
        {
            var p = measPending;
            if (p == null) return;
            if (bench == null)
            {
                if (zen != null) return;   // ждём ZenTimings
                TxtMeasState.Text = Loc.T("Собираю настройки системы…"); SetStatus(Loc.T("Замер: настройки системы"));
                try { p.State = Measures.State(info, lastZen, optRows.Select(r => r.Item).ToList(), mon); }
                catch (Exception ex) { p.State = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(Loc.T("Ошибка"), ex.Message) }; }
                bench = new Bench(); bench.Start();
                return;
            }
            var b = bench;
            MeasProg.Value = Math.Min(1.0, Math.Max(0, (b.Step - 0.5) / b.Steps));
            if (b.Running)
            {
                TxtMeasState.Text = Loc.T("Шаг ") + b.Step + Loc.T(" из ") + b.Steps + ": " + b.Status + Loc.T(". Не пользуйтесь компьютером ~1 минуту.");
                SetStatus(Loc.T("Замер: ") + b.Status);
                if (b.Phase == "cpuN" && mon != null) p.Load.Add(new[] { mon.CpuMHz, mon.CpuTemp, mon.CpuPower });
                return;
            }
            measPending = null; bench = null;
            BtnMeasure.Content = Loc.T("▶ Сделать замер (~1,5 мин)"); MeasProg.Value = 0;
            if (b.Phase == "cancelled") { TxtMeasState.Text = Loc.T("Замер остановлен — ничего не сохранено."); SetStatus(Loc.T("Замер остановлен")); return; }
            var metrics = b.Results.Select(r => new Metric { Key = r.Key, Group = r.Group, Title = r.Title, Unit = r.Unit, HigherBetter = r.HigherBetter, Runs = (r.Runs ?? new double[0]).ToList(), Value = r.Value }).ToList();
            // частота, температура и мощность ЦП во время теста всех потоков (25-й, 50-й и 75-й перцентили)
            Func<int, double[]> q = ix =>
            {
                var s = p.Load.Select(x => x[ix]).Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
                return s.Count < 3 ? null : new[] { s[(int)(s.Count * 0.25)], s[s.Count / 2], s[(int)(s.Count * 0.75)] };
            };
            var mz = q(0); if (mz != null) metrics.Add(Metric.Make("load_mhz", Loc.T("Под нагрузкой"), Loc.T("Частота ЦП на всех ядрах"), Loc.T("МГц"), true, mz));
            var tt = q(1); if (tt != null) metrics.Add(Metric.Make("load_temp", Loc.T("Под нагрузкой"), Loc.T("Температура ЦП на всех ядрах"), "°C", false, tt));
            var ww = q(2); if (ww != null) metrics.Add(Metric.Make("load_power", Loc.T("Под нагрузкой"), Loc.T("Мощность ЦП на всех ядрах"), Loc.T("Вт"), true, ww, true));
            var stage = new Stage { Id = DateTime.Now.ToString("yyyyMMddHHmmss"), Name = p.Name, Note = p.Note, Time = DateTime.Now.ToString("dd.MM.yyyy HH:mm"), Hogs = p.Hogs, Errors = b.Error, Metrics = metrics, State = p.State ?? new List<KeyValuePair<string, string>>(), Threads = b.Threads, MemLatMB = b.MemLatMB };
            var all = Measures.Load(); all.Add(stage); Measures.Save(all);
            TxtMeasNote.Text = "";
            ShowMeasures();
            TxtMeasState.Text = Loc.T("✔ Замер «") + p.Name + Loc.T("» сохранён.") + (string.IsNullOrEmpty(b.Error) ? "" : Loc.T(" Часть тестов не прошла: ") + b.Error.Trim()) + Loc.T(" Наведите на строку графика — прогоны и разница к прошлому замеру.");
            SetStatus(Loc.T("Замер «") + p.Name + Loc.T("» сохранён"));
        }

        void AddGameToLastMeasure(SessionStats s)
        {
            var st = Measures.Load(); if (st.Count == 0 || s == null || !(s.FpsAvg > 0)) return;
            var last = st[st.Count - 1];
            string q = Loc.T("Добавить результат игры к замеру «") + last.Name + "» (" + last.Time + Loc.T(")?\n\nFPS средний ") + Math.Round(s.FpsAvg.Value) + (s.Fps1 > 0 ? ", 1% low " + Math.Round(s.Fps1.Value) : "") + Loc.T(", точек в записи: ") + s.Rows + Loc.T(".\n\nСравнивать FPS честно, только если каждый раз одна и та же сцена/место и те же настройки графики.");
            if (!Ask(q, Loc.T("TuneKit — замеры"))) return;
            last.Game = s; Measures.Save(st); ShowMeasures();
        }
    }
}
