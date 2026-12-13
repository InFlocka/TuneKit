// Захват кадров игры (FPS, время кадра, задержки) через PresentMon (Intel, MIT) и привязка игры к ядрам
// для сравнения записей «на каких ядрах игра работает лучше».
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TuneKit
{
    /// <summary>Один кадр игры из PresentMon (NaN = нет данных).</summary>
    public struct FrameRow
    {
        public double T;          // секунды от начала записи
        public double Ft;         // время между кадрами (MsBetweenPresents), мс
        public double Disp;       // время между показами на экране (MsBetweenDisplayChange), мс; 0/NaN — кадр не показан
        public double CpuBusy, GpuBusy;   // мс работы ЦП и ГП над кадром
        public double DispLat;    // задержка до показа на экране (MsUntilDisplayed), мс
        public double InLat;      // от ввода (мышь/клавиатура) до экрана, мс — только кадры с вводом
    }

    /// <summary>Итог по кадрам игры за всю запись.</summary>
    public class FrameSummary
    {
        public int Frames; public double Seconds;
        public double FpsAvg, Fps1, Fps01, FtAvg, FtP99, FtMax, DispFps;
        public double CpuBusy = double.NaN, GpuBusy = double.NaN, DispLat = double.NaN, DispLatP95 = double.NaN, InLat = double.NaN, InLatP95 = double.NaN;
        public int Stutters;      // кадры дольше 2,5× медианы и дольше 25 мс

        public static FrameSummary From(List<FrameRow> f)
        {
            if (f == null || f.Count < 30) return null;
            var ft = f.Select(x => x.Ft).Where(x => x > 0 && x < 5000).ToArray();
            if (ft.Length < 30) return null;
            var s = new FrameSummary { Frames = ft.Length, Seconds = ft.Sum() / 1000.0 };
            var srt = (double[])ft.Clone(); Array.Sort(srt);
            Func<double[], double, double> pct = (a, p) => a[Math.Min(a.Length - 1, (int)Math.Floor(a.Length * p))];
            s.FtAvg = ft.Average(); s.FpsAvg = 1000.0 / s.FtAvg;
            s.FtP99 = pct(srt, 0.99); s.Fps1 = 1000.0 / s.FtP99; s.Fps01 = 1000.0 / pct(srt, 0.999); s.FtMax = srt[srt.Length - 1];
            double med = srt[srt.Length / 2];
            s.Stutters = ft.Count(x => x > med * 2.5 && x > 25);
            int shown = f.Count(x => x.Disp > 0);
            s.DispFps = shown > 0 && s.Seconds > 0 ? shown / s.Seconds : double.NaN;
            Func<Func<FrameRow, double>, double[]> col = sel => f.Select(sel).Where(x => !double.IsNaN(x) && x >= 0 && x < 5000).ToArray();
            var cb = col(x => x.CpuBusy); if (cb.Length > f.Count / 2) s.CpuBusy = cb.Average();
            var gb = col(x => x.GpuBusy); if (gb.Length > f.Count / 2) s.GpuBusy = gb.Average();
            var dl = col(x => x.DispLat); if (dl.Length > f.Count / 4) { s.DispLat = dl.Average(); Array.Sort(dl); s.DispLatP95 = pct(dl, 0.95); }
            var il = col(x => x.InLat); if (il.Length >= 20) { s.InLat = il.Average(); Array.Sort(il); s.InLatP95 = pct(il, 0.95); }
            return s;
        }

        /// <summary>Во что упирается игра по данным кадров (null — нельзя сказать уверенно).</summary>
        public string Bound()
        {
            if (double.IsNaN(GpuBusy) || FtAvg <= 0) return null;
            double g = GpuBusy / FtAvg;
            if (g >= 0.9) return Loc.T("видеокарта (она занята ") + Math.Round(g * 100) + Loc.T("% времени кадра)");
            if (g <= 0.75 && !double.IsNaN(CpuBusy) && CpuBusy / FtAvg >= 0.85) return Loc.T("процессор (видеокарта занята только ") + Math.Round(g * 100) + Loc.T("% времени кадра)");
            if (g <= 0.75) return Loc.T("не видеокарта (она занята ") + Math.Round(g * 100) + Loc.T("% времени кадра) — процессор, лимит FPS или V-Sync");
            return null;
        }
    }

    /// <summary>PresentMon в фоне: читает CSV из stdout и раскладывает кадры по процессам.</summary>
    public class FrameCapture
    {
        Process p;
        Thread th;
        readonly object lk = new object();
        readonly Dictionary<int, List<FrameRow>> pending = new Dictionary<int, List<FrameRow>>();
        readonly Dictionary<int, string> names = new Dictionary<int, string>();
        readonly Stopwatch sw = new Stopwatch();
        public volatile string Error = "";
        public volatile bool Working;   // кадры приходят
        public string Version = "";

        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "dwm.exe", "TuneKit.exe", "explorer.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe",
            "TextInputHost.exe", "ApplicationFrameHost.exe", "SystemSettings.exe", "LockApp.exe", "PresentMon.exe", "csrss.exe" };

        /// <summary>Путь к PresentMon из ресурсов TuneKit (null — в этой сборке его нет).</summary>
        public static string ExtractTool(out string version)
        {
            version = "";
            var asm = Assembly.GetExecutingAssembly();
            using (Stream vs = asm.GetManifestResourceStream("PresentMon.version")) { if (vs != null) using (var r = new StreamReader(vs)) version = r.ReadToEnd().Trim(); }
            using (Stream rs = asm.GetManifestResourceStream("PresentMon.exe"))
            {
                if (rs == null) return null;
                string dir = Path.Combine(Util.ToolsDir, "PresentMon"); Directory.CreateDirectory(dir);
                string exe = Path.Combine(dir, "PresentMon.exe");
                if (!File.Exists(exe) || new FileInfo(exe).Length != rs.Length)
                    using (var o = File.Create(exe)) rs.CopyTo(o);
                using (Stream ls = asm.GetManifestResourceStream("PresentMon.LICENSE.txt"))
                    if (ls != null) { string lf = Path.Combine(dir, "LICENSE.txt"); if (!File.Exists(lf)) using (var o = File.Create(lf)) ls.CopyTo(o); }
                return exe;
            }
        }

        public bool Start()
        {
            string ver;
            string exe;
            try { exe = ExtractTool(out ver); Version = ver; }
            catch (Exception ex) { Error = Loc.T("не удалось распаковать PresentMon: ") + ex.Message; return false; }
            if (exe == null) { Error = Loc.T("в этой сборке TuneKit нет PresentMon — FPS не записывается"); return false; }
            if (!Util.IsAdmin) { Error = Loc.T("FPS пишется только с правами администратора (так работает трассировка Windows)"); return false; }
            var psi = new ProcessStartInfo(exe, "--output_stdout --no_console_stats --session_name TuneKit_FPS --stop_existing_session")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            try { p = Process.Start(psi); }
            catch (Exception ex) { Error = Loc.T("PresentMon не запустился: ") + ex.Message; return false; }
            sw.Start();
            p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data) && string.IsNullOrEmpty(Error)) Error = "PresentMon: " + e.Data.Trim(); };
            p.BeginErrorReadLine();
            th = new Thread(ReadLoop) { IsBackground = true, Name = "TuneKit frames" };
            th.Start();
            return true;
        }

        public void Stop()
        {
            try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch { }
            // сессия трассировки могла остаться — PresentMon сам снимет её при следующем запуске (--stop_existing_session)
            try { if (th != null) th.Join(2000); } catch { }
        }

        static double Num(string s)
        {
            double d;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.NaN;
        }

        void ReadLoop()
        {
            try
            {
                string head = p.StandardOutput.ReadLine();
                if (head == null) { if (string.IsNullOrEmpty(Error)) Error = Loc.T("PresentMon сразу завершился (код ") + SafeExit() + ")"; return; }
                string[] h = head.Split(',').Select(x => x.Trim()).ToArray();
                Func<string[], int> ix = alts => { foreach (string a in alts) { int k = Array.FindIndex(h, x => string.Equals(x, a, StringComparison.OrdinalIgnoreCase)); if (k >= 0) return k; } return -1; };
                int cApp = ix(new[] { "Application" }), cPid = ix(new[] { "ProcessID" });
                int cFt = ix(new[] { "MsBetweenPresents", "FrameTime" }), cDisp = ix(new[] { "MsBetweenDisplayChange" });
                int cCpu = ix(new[] { "MsCPUBusy" }), cGpu = ix(new[] { "MsGPUBusy" });
                int cDl = ix(new[] { "MsDisplayLatency", "MsUntilDisplayed" }), cIn = ix(new[] { "MsAllInputToPhotonLatency", "MsClickToPhotonLatency" });
                if (cPid < 0 || cFt < 0) { Error = Loc.T("PresentMon выдал неизвестный формат: ") + head; return; }
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    string[] f = line.Split(',');
                    if (f.Length <= Math.Max(cPid, cFt)) continue;
                    int pid; if (!int.TryParse(f[cPid], out pid)) continue;
                    Func<int, double> v = c => c >= 0 && c < f.Length ? Num(f[c]) : double.NaN;
                    var r = new FrameRow { T = sw.Elapsed.TotalSeconds, Ft = v(cFt), Disp = v(cDisp), CpuBusy = v(cCpu), GpuBusy = v(cGpu), DispLat = v(cDl), InLat = v(cIn) };
                    lock (lk)
                    {
                        List<FrameRow> l; if (!pending.TryGetValue(pid, out l)) pending[pid] = l = new List<FrameRow>();
                        l.Add(r);
                        if (cApp >= 0 && !names.ContainsKey(pid)) names[pid] = f[cApp];
                    }
                    Working = true;
                }
            }
            catch (Exception ex) { if (string.IsNullOrEmpty(Error)) Error = "PresentMon: " + ex.Message; }
        }

        string SafeExit() { try { return p.HasExited ? p.ExitCode.ToString() : "?"; } catch { return "?"; } }

        public string NameOf(int pid) { lock (lk) { string n; return names.TryGetValue(pid, out n) ? n : ""; } }

        /// <summary>Забрать накопленные кадры: игра — процесс на переднем плане, иначе тот, у кого больше всего кадров.</summary>
        public List<FrameRow> Take(int preferPid, out int pid, out string name)
        {
            pid = 0; name = "";
            lock (lk)
            {
                int best = 0, bestN = 0;
                foreach (var kv in pending)
                {
                    string n; names.TryGetValue(kv.Key, out n);
                    if (n != null && Skip.Contains(n)) continue;
                    int cnt = kv.Value.Count + (kv.Key == preferPid ? 1000000 : 0);
                    if (kv.Value.Count >= 3 && cnt > bestN) { best = kv.Key; bestN = cnt; }
                }
                List<FrameRow> res = null;
                if (best != 0) { res = pending[best]; pid = best; names.TryGetValue(best, out name); }
                pending.Clear();
                return res ?? new List<FrameRow>();
            }
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
        public static int ForegroundPid() { uint p; GetWindowThreadProcessId(GetForegroundWindow(), out p); return (int)p; }
    }

    /// <summary>Наборы ядер для теста игры, построенные по топологии этого процессора.</summary>
    public class CoreSet
    {
        public string Name; public ulong Mask;   // Mask = 0 — не менять
        public override string ToString() { return Name; }

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformationEx(int rel, IntPtr buf, ref int len);

        /// <summary>Группы потоков с общим L3 (у Ryzen с двумя CCD — две группы). Только группа процессоров 0.</summary>
        public static List<KeyValuePair<ulong, int>> L3Groups()
        {
            var r = new List<KeyValuePair<ulong, int>>();
            try
            {
                int len = 0; GetLogicalProcessorInformationEx(2, IntPtr.Zero, ref len);
                if (len <= 0) return r;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (!GetLogicalProcessorInformationEx(2, buf, ref len)) return r;
                    int off = 0;
                    while (off < len)
                    {
                        int size = Marshal.ReadInt32(buf, off + 4); if (size <= 0) break;
                        int level = Marshal.ReadByte(buf, off + 8);
                        int kb = Marshal.ReadInt32(buf, off + 12) / 1024;
                        int gc = Marshal.ReadInt16(buf, off + 38); if (gc <= 0) gc = 1;
                        if (level == 3)
                            for (int k = 0; k < gc; k++)
                            {
                                int a = off + 40 + k * 16;
                                if (a + 10 > off + size) break;
                                ulong mask = (ulong)Marshal.ReadInt64(buf, a); int grp = Marshal.ReadInt16(buf, a + 8);
                                if (grp == 0 && mask != 0) r.Add(new KeyValuePair<ulong, int>(mask, kb));
                            }
                        off += size;
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { }
            return r;
        }

        static string List(ulong m)
        {
            var c = new List<int>(); for (int b = 0; b < 64; b++) if ((m & (1UL << b)) != 0) c.Add(b);
            var parts = new List<string>();
            for (int i = 0; i < c.Count; )
            {
                int j = i; while (j + 1 < c.Count && c[j + 1] == c[j] + 1) j++;
                parts.Add(j > i ? c[i] + "–" + c[j] : c[i].ToString()); i = j + 1;
            }
            return "CPU " + string.Join(", ", parts);
        }

        public static string Describe(ulong m) { return m == 0 ? Loc.T("все ядра") : List(m); }

        public static List<CoreSet> Build(SystemInfo info)
        {
            var l = new List<CoreSet> { new CoreSet { Name = Loc.T("Ядра: как есть (не менять)"), Mask = 0 } };
            if (info == null) return l;
            int n = Math.Min(64, Math.Max(info.Threads, 1));
            ulong all = n == 64 ? ulong.MaxValue : (1UL << n) - 1;
            ulong core0 = 0, first = 0, pcores = 0; var seen = new HashSet<int>();
            for (int c = 0; c < n; c++)
            {
                int core = info.CoreOfCpu(c);
                if (core == info.CoreOfCpu(0)) core0 |= 1UL << c;
                if (seen.Add(core)) first |= 1UL << c;
                if (info.Hybrid && info.EffClass != null && c < info.EffClass.Length && info.EffClass[c] == info.EffClass.Max()) pcores |= 1UL << c;
            }
            Action<string, ulong> add = (name, m) =>
            {
                if (m == 0 || m == all || l.Any(x => x.Mask == m)) return;
                l.Add(new CoreSet { Name = name + " — " + List(m), Mask = m });
            };
            add(Loc.T("Все, кроме ядра 0"), all & ~core0);
            if (info.Threads > info.Cores) { add(Loc.T("По одному потоку на ядро (без SMT)"), first); add(Loc.T("Без SMT и без ядра 0"), first & ~core0); }
            if (info.Hybrid) { add(Loc.T("Только P-ядра"), pcores); add(Loc.T("Только P-ядра, без ядра 0"), pcores & ~core0); }
            var l3 = L3Groups();
            if (l3.Count >= 2)
            {
                int maxKb = l3.Max(x => x.Value);
                for (int i = 0; i < l3.Count; i++)
                {
                    bool big = l3[i].Value == maxKb && l3.Any(x => x.Value < maxKb);
                    add(Loc.T("Только кристалл ") + (i + 1) + " (L3 " + l3[i].Value / 1024 + Loc.T(" МБ") + (big ? Loc.T(", больше кэша") : "") + ")", l3[i].Key & all);
                }
            }
            return l;
        }
    }

    /// <summary>Итоги записей с кадрами — для таблицы «на каких ядрах игра лучше».</summary>
    public class GameTest
    {
        public string Time, File, Game, Cores;
        public double Minutes;
        public double? FpsAvg, Fps1, Fps01, FtAvg, DispLat, InLat, CpuBusy, GpuBusy;
        public int Stutters, Frames;

        static string FileName { get { return Path.Combine(Util.DataDir, "game-tests.json"); } }
        static double? N(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? (double?)null : Math.Round(v, 2); }

        public static List<GameTest> Load()
        {
            try { return System.IO.File.Exists(FileName) ? Tools.Json.Deserialize<List<GameTest>>(System.IO.File.ReadAllText(FileName).TrimStart('\uFEFF')) ?? new List<GameTest>() : new List<GameTest>(); }
            catch { return new List<GameTest>(); }
        }

        /// <summary>Записать итог (одна строка на файл кадров — повторное открытие не дублирует).</summary>
        public static List<GameTest> Save(string framesFile, string game, string cores, DateTime when, FrameSummary s)
        {
            var l = Load();
            l.RemoveAll(x => string.Equals(x.File, framesFile, StringComparison.OrdinalIgnoreCase));
            l.Add(new GameTest
            {
                Time = when.ToString("dd.MM.yyyy HH:mm"), File = framesFile, Game = game, Cores = cores, Minutes = Math.Round(s.Seconds / 60.0, 1),
                FpsAvg = N(s.FpsAvg), Fps1 = N(s.Fps1), Fps01 = N(s.Fps01), FtAvg = N(s.FtAvg), DispLat = N(s.DispLat), InLat = N(s.InLat),
                CpuBusy = N(s.CpuBusy), GpuBusy = N(s.GpuBusy), Stutters = s.Stutters, Frames = s.Frames
            });
            try { System.IO.File.WriteAllText(FileName, Tools.Json.Serialize(l), new UTF8Encoding(true)); } catch { }
            return l;
        }
    }
}
