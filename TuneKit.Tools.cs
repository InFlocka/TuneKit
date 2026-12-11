// TuneKit external tools: ZenTimings (memory timings via UI Automation), TestMem5 (live progress via UI Automation),
// HWiNFO (game session recorder from shared memory). C# 5, compiled by Windows PowerShell 5.1 Add-Type
// with references UIAutomationClient, UIAutomationTypes, WindowsBase.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace TuneKit
{
    public static class Win
    {
        delegate bool EnumCb(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumCb f, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);

        public static string Title(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(512);
            GetWindowText(h, sb, 512);
            return sb.ToString();
        }

        // Visible top-level windows of a process (optionally: title starts with prefix)
        public static List<IntPtr> Windows(int pid, string prefix)
        {
            List<IntPtr> o = new List<IntPtr>();
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p == (uint)pid && IsWindowVisible(h))
                {
                    if (string.IsNullOrEmpty(prefix) || Title(h).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) o.Add(h);
                }
                return true;
            }, IntPtr.Zero);
            return o;
        }

        public static List<string> Texts(IntPtr h)
        {
            List<string> o = new List<string>();
            AutomationElement el = AutomationElement.FromHandle(h);
            AutomationElementCollection all = el.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            foreach (AutomationElement a in all)
            {
                string n = null;
                try { n = a.Current.Name; } catch { }
                if (!string.IsNullOrEmpty(n)) o.Add(n.Trim());
            }
            return o;
        }
    }

    // Starts ZenTimings (or uses a running one), waits until timings are shown, reads all labels, closes it if we started it.
    public class ZenReader
    {
        public volatile bool Running;
        public string Status = "";
        public string Error;
        public List<string> Texts;

        public void Start(string exe)
        {
            Running = true; Error = null; Texts = null; Status = "Запуск ZenTimings…";
            Thread t = new Thread(delegate()
            {
                Process started = null;
                try
                {
                    Process[] ex = Process.GetProcessesByName("ZenTimings");
                    List<int> pids = new List<int>();
                    foreach (Process p in ex) pids.Add(p.Id);
                    if (pids.Count == 0)
                    {
                        ProcessStartInfo si = new ProcessStartInfo(exe);
                        si.WorkingDirectory = Path.GetDirectoryName(exe);
                        si.UseShellExecute = true;
                        started = Process.Start(si);
                    }
                    DateTime until = DateTime.UtcNow.AddSeconds(90);
                    List<string> best = null;
                    while (DateTime.UtcNow < until)
                    {
                        Thread.Sleep(1500);
                        if (started != null) { pids.Clear(); foreach (Process p in Process.GetProcessesByName("ZenTimings")) pids.Add(p.Id); }
                        foreach (int pid in pids)
                        {
                            foreach (IntPtr h in Win.Windows(pid, "ZenTimings"))
                            {
                                List<string> tx;
                                try { tx = Win.Texts(h); } catch { continue; }
                                int i = tx.IndexOf("tCL");
                                if (i >= 0 && i + 1 < tx.Count)
                                {
                                    int v;
                                    if (int.TryParse(tx[i + 1], out v) && v > 0) { best = tx; break; }
                                }
                                Status = "Ждём, пока ZenTimings прочитает тайминги…";
                            }
                            if (best != null) break;
                        }
                        if (best != null) break;
                    }
                    if (best == null) Error = "ZenTimings не показал тайминги за 90 секунд.";
                    else Texts = best;
                }
                catch (Exception e) { Error = e.Message; }
                finally
                {
                    if (started != null)
                    {
                        try
                        {
                            foreach (Process p in Process.GetProcessesByName("ZenTimings"))
                            {
                                p.CloseMainWindow();
                                if (!p.WaitForExit(8000)) p.Kill();
                            }
                        }
                        catch { }
                    }
                    Status = Error == null ? "Готово" : "Ошибка";
                    Running = false;
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }

    // Watches a running TestMem5 window: state, elapsed, remaining, cycle, test, errors.
    public class Tm5Watch
    {
        public volatile bool Running;
        public int Pid;
        public string State = "", Elapsed = "", Remain = "", Cycle = "", Test = "", Errors = "", TestedMB = "", Config = "";
        public DateTime LastUpdate;
        public bool WindowSeen;

        static readonly string[] Labels = { "Конфигурация", "Тестируется, MB", "Потоков ЦП", "Потоков использ.", "Свободно, MB", "Не выделено, MB",
            "Страниц в сек.", "Состояние", "Прошло", "Осталось", "Цикл", "Тест", "Ошибок", "Журнал", "Настройки",
            // English labels as stored in TM5.dll 0.13.1 dialog resources
            "Configuration", "Tested, MB", "CPU threads", "Used threads", "Free, MB", "Uncommitted, MB", "Pages per second", "Status", "Elapsed", "Remaining", "Cycle", "Test", "Errors", "Log", "Settings", "Got It" };

        static string ValueAfter(List<string> tx, string ru, string en)
        {
            int i = tx.IndexOf(ru);
            if (i < 0) i = tx.IndexOf(en);
            if (i < 0 || i + 1 >= tx.Count) return "";
            string v = tx[i + 1];
            return Array.IndexOf(Labels, v) >= 0 ? "" : v;
        }

        public void Start(int pid)
        {
            Pid = pid; Running = true; WindowSeen = false;
            Thread t = new Thread(delegate()
            {
                while (Running)
                {
                    try
                    {
                        Process p = null;
                        try { p = Process.GetProcessById(Pid); } catch { }
                        if (p == null || p.HasExited) break;
                        foreach (IntPtr h in Win.Windows(Pid, null))
                        {
                            List<string> tx = Win.Texts(h);
                            if (tx.IndexOf("Ошибок") < 0 && tx.IndexOf("Errors") < 0) continue;
                            WindowSeen = true;
                            Config = ValueAfter(tx, "Конфигурация", "Configuration");
                            TestedMB = ValueAfter(tx, "Тестируется, MB", "Tested, MB");
                            State = ValueAfter(tx, "Состояние", "Status");
                            Elapsed = ValueAfter(tx, "Прошло", "Elapsed");
                            Remain = ValueAfter(tx, "Осталось", "Remaining");
                            Cycle = ValueAfter(tx, "Цикл", "Cycle");
                            Test = ValueAfter(tx, "Тест", "Test");
                            Errors = ValueAfter(tx, "Ошибок", "Errors");
                            LastUpdate = DateTime.Now;
                            break;
                        }
                    }
                    catch { }
                    Thread.Sleep(2000);
                }
                Running = false;
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public void Stop() { Running = false; }
    }

    // Records every HWiNFO reading once per second (shared memory) and writes an HWiNFO-style CSV on Stop.
    public class HwRecorder
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint hi, uint lo, UIntPtr size);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public volatile bool Running;
        public int Rows;
        public string LastError;
        public DateTime Started;

        private readonly List<string> keys = new List<string>();
        private readonly Dictionary<string, int> keyIndex = new Dictionary<string, int>();
        private readonly List<string> headers = new List<string>();
        private readonly List<DateTime> times = new List<DateTime>();
        // one compact array per second (NaN = no value); ~3 MB per hour for 400 sensors
        private readonly List<float[]> data = new List<float[]>();
        private readonly object lk = new object();

        public static bool Available()
        {
            IntPtr h = OpenFileMapping(4, false, @"Global\HWiNFO_SENS_SM2");
            if (h == IntPtr.Zero) return false;
            CloseHandle(h);
            return true;
        }

        public void Start()
        {
            lock (lk) { keys.Clear(); keyIndex.Clear(); headers.Clear(); times.Clear(); data.Clear(); Rows = 0; }
            LastError = null; Started = DateTime.Now; Running = true;
            Thread t = new Thread(delegate()
            {
                while (Running)
                {
                    try { Sample(); } catch (Exception e) { LastError = e.Message; }
                    Thread.Sleep(1000);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private static string Ansi(IntPtr p, int len)
        {
            byte[] b = new byte[len];
            Marshal.Copy(p, b, 0, len);
            int z = Array.IndexOf(b, (byte)0); if (z < 0) z = len;
            return Encoding.GetEncoding(1252).GetString(b, 0, z).Trim();
        }

        private void Sample()
        {
            IntPtr h = OpenFileMapping(4, false, @"Global\HWiNFO_SENS_SM2");
            if (h == IntPtr.Zero) { LastError = "HWiNFO: общая память недоступна"; return; }
            IntPtr p = MapViewOfFile(h, 4, 0, 0, UIntPtr.Zero);
            if (p == IntPtr.Zero) { CloseHandle(h); return; }
            try
            {
                int offR = Marshal.ReadInt32(p, 32), sizeR = Marshal.ReadInt32(p, 36), numR = Marshal.ReadInt32(p, 40);
                if (numR <= 0 || sizeR < 316 || numR > 100000) return;
                lock (lk)
                {
                    double[] vals = new double[numR]; int[] cols = new int[numR];
                    for (int i = 0; i < numR; i++)
                    {
                        long r = p.ToInt64() + offR + (long)i * sizeR;
                        int sensor = Marshal.ReadInt32(new IntPtr(r + 4)), id = Marshal.ReadInt32(new IntPtr(r + 8));
                        string key = sensor + ":" + id;
                        int col;
                        if (!keyIndex.TryGetValue(key, out col))
                        {
                            string label = Ansi(new IntPtr(r + 12), 128);
                            string unit = Ansi(new IntPtr(r + 12 + 256), 16);
                            col = keys.Count; keys.Add(key); keyIndex[key] = col;
                            headers.Add(unit.Length > 0 ? label + " [" + unit + "]" : label);
                        }
                        cols[i] = col; vals[i] = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(new IntPtr(r + 284)));
                    }
                    float[] row = new float[keys.Count];
                    for (int c = 0; c < row.Length; c++) row[c] = float.NaN;
                    for (int i = 0; i < numR; i++) row[cols[i]] = (float)vals[i];
                    times.Add(DateTime.Now); data.Add(row); Rows = data.Count;
                }
                LastError = null;
            }
            finally { UnmapViewOfFile(p); CloseHandle(h); }
        }

        public string Stop(string path)
        {
            Running = false;
            Thread.Sleep(1200);
            lock (lk)
            {
                if (data.Count == 0) return null;
                StringBuilder sb = new StringBuilder();
                sb.Append("\"Date\",\"Time\"");
                foreach (string hd in headers) sb.Append(",\"").Append(hd.Replace("\"", "'")).Append('"');
                sb.Append("\r\n");
                System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
                for (int i = 0; i < data.Count; i++)
                {
                    sb.Append(times[i].ToString("d.M.yyyy", inv)).Append(',').Append(times[i].ToString("HH:mm:ss.fff", inv));
                    for (int c = 0; c < headers.Count; c++)
                    {
                        sb.Append(',');
                        if (c < data[i].Length && !float.IsNaN(data[i][c])) sb.Append(((double)data[i][c]).ToString("0.###", inv));
                    }
                    sb.Append("\r\n");
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                data.Clear(); times.Clear();
                return path;
            }
        }
    }
}
