// TuneKit external tools: ZenTimings (memory timings via UI Automation), TestMem5 (live progress via UI Automation),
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
            Running = true; Error = null; Texts = null; Status = Loc.T("Запуск ZenTimings…");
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
                                Status = Loc.T("Ждём, пока ZenTimings прочитает тайминги…");
                            }
                            if (best != null) break;
                        }
                        if (best != null) break;
                    }
                    if (best == null) Error = Loc.T("ZenTimings не показал тайминги за 90 секунд.");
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
                    Status = Error == null ? Loc.T("Готово") : Loc.T("Ошибка");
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
}
