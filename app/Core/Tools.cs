using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace TuneKit
{
    /// <summary>Снимок таймингов ZenTimings (формат совместим с timings-*.json прежних версий).</summary>
    public class ZenSnap
    {
        public string Time { get; set; }
        public string Cpu { get; set; }
        public string Board { get; set; }
        public string Speed { get; set; }
        public string Type { get; set; }
        public Dictionary<string, string> T { get; set; }
        public ZenSnap() { T = new Dictionary<string, string>(); }

        public double? Num(string key)
        {
            string v; if (T == null || !T.TryGetValue(key, out v) || v == null) return null;
            Match m = Regex.Match(v, @"[-+]?\d+(?:[.,]\d+)?");
            if (!m.Success) return null;
            return double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        }

        public string Get(string k) { string v; return T != null && T.TryGetValue(k, out v) ? v : null; }

        public string Short()
        {
            return (Speed ?? "").Replace(" MT/s", "") + " CL" + Get("tCL") + "-" + Get("tRCDRD") + "-" + Get("tRP") + "-" + Get("tRAS") + ", tRFC " + Get("tRFC");
        }
    }

    public class MemTestResult
    {
        public string Date { get; set; }
        public string Config { get; set; }
        public string Elapsed { get; set; }
        public string Errors { get; set; }
        public string Verdict { get; set; }
        public string Timings { get; set; }
        public ZenSnap Snapshot { get; set; }
    }

    public class Tm5Run
    {
        public Process Process; public string Log, Config; public long LogPos;
        public DateTime Started; public bool Done, StallWarned, UserStopped; public string Verdict;
    }

    /// <summary>Внешние программы: ZenTimings (встроен), TestMem5 (скачивается с GitHub автора), их данные.</summary>
    public static class Tools
    {
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // свойство, а не поле: поле Tools создаётся раньше, чем выбран язык (Tools.Json читает настройки)
        public static string[][] ZenGroups { get { return new[] {
            new[] { Loc.T("Частоты"), "MCLK", "FCLK", "UCLK" },
            new[] { Loc.T("Основные"), "tCL", "tRCDRD", "tRCDWR", "tRP", "tRAS", "tRC", "Cmd2T", "GDM" },
            new[] { Loc.T("Вторичные"), "tRFC", "tRFC (ns)", "tRRDS", "tRRDL", "tFAW", "tWTRS", "tWTRL", "tWR", "tRTP", "tCWL", "tREFI" },
            new[] { Loc.T("Третичные"), "tRDRDSCL", "tWRWRSCL", "tRDWR", "tWRRD", "tRDRDSC", "tRDRDSD", "tRDRDDD", "tWRWRSC", "tWRWRSD", "tWRWRDD", "tCKE" },
            new[] { Loc.T("Напряжения"), "VDIMM", "VSOC (SVI2)", "VDDG CCD", "VDDG IOD", "CLDO VDDP", "MEM VTT" },
            new[] { Loc.T("Сопротивления"), "ProcOdt", "RttNom", "RttWr", "RttPark", "ClkDrvStr", "AddrCmdDrvStr", "CsOdtDrvStr", "CkeDrvStr" } }; } }

        static readonly HashSet<string> ZenLabels = new HashSet<string> { "MCLK", "FCLK", "UCLK", "tCL", "tRCDRD", "tRCDWR", "tRP", "tRAS", "tRC", "Cmd2T", "GDM", "BGS", "BGS Alt", "PowerDown", "Capacity",
            "tRFC", "tRFC (ns)", "tRFC2", "tRFC4", "tRRDS", "tRRDL", "tFAW", "tWTRS", "tWTRL", "tWR", "tRTP", "tCWL", "tREFI", "Refresh", "tSTAG", "tMRD", "tMRDPDA",
            "tMOD", "tMODPDA", "tPHYWRD", "tPHYWRL", "tPHYRDL", "tRDRDSCL", "tWRWRSCL", "tRDWR", "tWRRD", "tRDRDSC", "tRDRDSD", "tRDRDDD", "tWRWRSC", "tWRWRSD", "tWRWRDD", "tCKE",
            "VDIMM", "VSOC (SVI2)", "VSOC", "VDDG CCD", "VDDG IOD", "CLDO VDDP", "MEM VTT", "ProcOdt", "RttNom", "RttWr", "RttPark", "ClkDrvStr", "AddrCmdDrvStr", "CsOdtDrvStr", "CkeDrvStr",
            "AddrCmdSetup", "CsOdtSetup", "CkeSetup" };

        public const string Tm5ExtremeName = "Extreme @ anta777.cfg";

        // ---------- пути ----------
        public static string ToolPath(string name)
        {
            string hide = Environment.GetEnvironmentVariable("TUNEKIT_HIDE_TOOLS");
            if (hide != null && hide.Split(',').Contains(name)) return null;
            string t = Util.ToolsDir;
            string p = name == "ZenTimings" ? Path.Combine(t, @"ZenTimings\ZenTimings.exe") : name == "TM5" ? Path.Combine(t, @"TestMem5\TM5.exe") : null;
            if (p != null && File.Exists(p)) return p;
            if (name == "ZenTimings") { ExtractBundledZen(); if (p != null && File.Exists(p)) return p; }
            return null;
        }

        /// <summary>ZenTimings (GPL-3) встроен в TuneKit.exe ресурсом ZenTimings.zip — распаковка в tools\ZenTimings.</summary>
        public static void ExtractBundledZen()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string ver;
                using (Stream vs = asm.GetManifestResourceStream("ZenTimings.version")) { if (vs == null) return; using (var r = new StreamReader(vs)) ver = r.ReadToEnd().Trim(); }
                string dest = Path.Combine(Util.ToolsDir, "ZenTimings"), mark = Path.Combine(dest, ".tunekit-bundled");
                if (File.Exists(Path.Combine(dest, "ZenTimings.exe")) && File.Exists(mark) && File.ReadAllText(mark).Trim() == ver) return;
                if (Process.GetProcessesByName("ZenTimings").Length > 0) return;
                string tmp = Path.Combine(Path.GetTempPath(), "TuneKit-" + Guid.NewGuid().ToString("N"));
                try
                {
                    using (Stream zs = asm.GetManifestResourceStream("ZenTimings.zip"))
                    using (var za = new ZipArchive(zs)) za.ExtractToDirectory(tmp);
                    string[] found = Directory.GetFiles(tmp, "ZenTimings.exe", SearchOption.AllDirectories);
                    if (found.Length == 0) return;
                    string src = Path.GetDirectoryName(found[0]);
                    foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                    {
                        string to = Path.Combine(dest, f.Substring(src.Length + 1));
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        File.Copy(f, to, true);
                    }
                    File.WriteAllText(mark, ver);
                }
                finally { try { Directory.Delete(tmp, true); } catch { } }
            }
            catch { }
        }

        // ---------- установка TestMem5 / ZenTimings с GitHub ----------
        public static readonly Dictionary<string, string[]> Repos = new Dictionary<string, string[]> {
            { "ZenTimings", new[] { "irusanov/ZenTimings", @"^ZenTimings[^/]*\.zip$", "ZenTimings", "ZenTimings.exe" } },
            { "TM5", new[] { "CoolCmd/TestMem5", @"\.(zip|7z)$", "TestMem5", "TM5.exe" } } };
        public static readonly Dictionary<string, string> Urls = new Dictionary<string, string> {
            { "ZenTimings", "https://github.com/irusanov/ZenTimings/releases" }, { "TM5", "https://github.com/CoolCmd/TestMem5/releases" } };

        public static WebClient Web()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var w = new WebClient { Encoding = Encoding.UTF8 };
            w.Headers[HttpRequestHeader.UserAgent] = "TuneKit/" + App.Version;
            return w;
        }

        public static string Install(string name)
        {
            var t = Repos[name];
            Dictionary<string, object> rel;
            using (var w = Web()) rel = Json.Deserialize<Dictionary<string, object>>(w.DownloadString("https://api.github.com/repos/" + t[0] + "/releases/latest"));
            var assets = ((System.Collections.ArrayList)rel["assets"]).Cast<Dictionary<string, object>>().ToList();
            var asset = assets.FirstOrDefault(a => Regex.IsMatch((string)a["name"], t[1]));
            if (asset == null) throw new Exception(Loc.T("в выпуске ") + rel["tag_name"] + Loc.T(" нет архива программы"));
            string tmp = Path.Combine(Path.GetTempPath(), "TuneKit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string file = Path.Combine(tmp, (string)asset["name"]);
                using (var w = Web()) w.DownloadFile((string)asset["browser_download_url"], file);
                // контрольная сумма: digest из API GitHub или файл .sha256 рядом
                string want = null;
                object dg; if (asset.TryGetValue("digest", out dg) && dg != null && dg.ToString().StartsWith("sha256:")) want = dg.ToString().Substring(7);
                var shaA = assets.FirstOrDefault(a => (string)a["name"] == (string)asset["name"] + ".sha256");
                if (want == null && shaA != null)
                    using (var w = Web()) { Match m = Regex.Match(Encoding.UTF8.GetString(w.DownloadData((string)shaA["browser_download_url"])), @"\b[0-9a-fA-F]{64}\b"); if (!m.Success) throw new Exception(Loc.T("не удалось прочитать контрольную сумму архива — скачивание отменено")); want = m.Value; }
                if (want != null && !want.Equals(Sha256(file), StringComparison.OrdinalIgnoreCase)) throw new Exception(Loc.T("контрольная сумма архива не совпала — файл повреждён, скачивание отменено"));
                string outDir = Path.Combine(tmp, "x"); Directory.CreateDirectory(outDir);
                if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) ZipFile.ExtractToDirectory(file, outDir);
                else
                {
                    string tar = Util.Sys32("tar.exe");
                    if (!File.Exists(tar)) throw new Exception(Loc.T("для распаковки .7z нужен tar.exe из Windows 11"));
                    int code; Util.Run(tar, "-xf \"" + file + "\" -C \"" + outDir + "\"", 120000, out code);
                    if (code != 0) throw new Exception(Loc.T("эта версия Windows не умеет распаковывать .7z"));
                }
                string[] exe = Directory.GetFiles(outDir, t[3], SearchOption.AllDirectories);
                if (exe.Length == 0) throw new Exception(Loc.T("в архиве нет ") + t[3]);
                string src = Path.GetDirectoryName(exe[0]), dest = Path.Combine(Util.ToolsDir, t[2]);
                foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    string to = Path.Combine(dest, f.Substring(src.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Copy(f, to, true);
                }
                return t[0] + " " + rel["tag_name"];
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        public static string Sha256(string file)
        {
            using (var s = SHA256.Create()) using (var f = File.OpenRead(file)) return BitConverter.ToString(s.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        // ---------- ZenTimings ----------
        public static ZenSnap ParseZen(string[] tx)
        {
            var s = new ZenSnap { Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
            for (int i = 0; i < tx.Length - 1; i++)
                if (ZenLabels.Contains(tx[i]) && !s.T.ContainsKey(tx[i]) && !ZenLabels.Contains(tx[i + 1])) s.T[tx[i]] = tx[i + 1];
            s.Cpu = tx.FirstOrDefault(x => Regex.IsMatch(x, "Ryzen|Threadripper|EPYC|Athlon"));
            s.Board = tx.FirstOrDefault(x => x.Contains("BIOS") && x.Contains("|"));
            s.Speed = tx.FirstOrDefault(x => Regex.IsMatch(x, @"^\d{4} MT/s$"));
            s.Type = tx.FirstOrDefault(x => Regex.IsMatch(x, @"^DDR\d$"));
            return s;
        }

        public static void SaveZen(ZenSnap s)
        {
            File.WriteAllText(Path.Combine(Util.DataDir, "timings-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"), Json.Serialize(s), new UTF8Encoding(true));
        }

        public static List<ZenSnap> ZenSnapshots()
        {
            var r = new List<ZenSnap>();
            foreach (var f in new DirectoryInfo(Util.DataDir).GetFiles("timings-*.json").OrderBy(f => f.Name))
                try { r.Add(Json.Deserialize<ZenSnap>(File.ReadAllText(f.FullName).TrimStart('﻿'))); } catch { }
            return r;
        }

        public static List<string> CompareZen(ZenSnap old, ZenSnap now)
        {
            var o = new List<string>();
            if (old == null || now == null) return o;
            foreach (var kv in now.T)
            {
                string ov = old.Get(kv.Key);
                if (ov != null && ov != kv.Value && !Regex.IsMatch(kv.Key, "^(VSOC|VDDG|CLDO|MEM VTT|VDIMM)")) o.Add(kv.Key + ": " + ov + " → " + kv.Value);
            }
            return o;
        }

        public static List<string> TimingNotes(ZenSnap s)
        {
            var n = new List<string>();
            if (s == null) return n;
            double? mclk = s.Num("MCLK"), fclk = s.Num("FCLK"), uclk = s.Num("UCLK");
            bool ddr5 = s.Type == "DDR5" || (string.IsNullOrEmpty(s.Type) && mclk >= 2200);
            if (mclk.HasValue && fclk.HasValue && uclk.HasValue)
            {
                if (ddr5)
                {
                    if (Math.Abs(mclk.Value - uclk.Value) < 5) n.Add("✔ UCLK = MCLK (" + (int)mclk + Loc.T(" МГц) — контроллер памяти в режиме 1:1. FCLK ") + (int)fclk + Loc.T(" МГц (для DDR5 он независимый; обычно 2000–2100 МГц)."));
                    else n.Add("⚠ UCLK (" + (int)uclk + ") ≠ MCLK (" + (int)mclk + Loc.T(") — контроллер памяти в режиме 1:2, задержки выше. На DDR5 до ~6000–6400 МТ/с обычно можно UCLK = MCLK (в BIOS: UCLK DIV1 MODE = UCLK=MEMCLK)."));
                }
                else if (Math.Abs(mclk.Value - fclk.Value) < 5 && Math.Abs(mclk.Value - uclk.Value) < 5) n.Add(Loc.T("✔ Частоты синхронны 1:1:1 (MCLK = FCLK = UCLK = ") + (int)mclk + Loc.T(" МГц) — так и нужно для Ryzen с DDR4."));
                else n.Add(Loc.T("⚠ Частоты не синхронны: MCLK ") + (int)mclk + ", FCLK " + (int)fclk + ", UCLK " + (int)uclk + Loc.T(". Для Ryzen 3000/5000 с DDR4 лучше FCLK = MCLK (обычно до 1800–1900 МГц) и UCLK = MCLK."));
            }
            if (s.Get("GDM") == "Enabled") n.Add(Loc.T("• GDM включён (") + s.Get("Cmd2T") + Loc.T("): стабильнее, особенно с нечётным tCL. Выключать — только вместе с 2T или тонкой настройкой сопротивлений."));
            double? tcl = s.Num("tCL");
            if (tcl.HasValue && mclk.HasValue) n.Add(Loc.T("• Первичная задержка tCL: ") + Math.Round(tcl.Value * 1000 / mclk.Value, 2).ToString(Loc.Culture) + Loc.T(" нс."));
            double? rfcns = s.Num("tRFC (ns)"), rfc = s.Num("tRFC");
            if (rfc.HasValue && mclk.HasValue && !rfcns.HasValue) rfcns = rfc * 1000 / mclk;
            if (rfcns.HasValue && mclk.HasValue && rfc.HasValue)
            {
                string cur = "tRFC = " + (int)rfc + " (" + Math.Round(rfcns.Value) + Loc.T(" нс)");
                if (ddr5)
                    n.Add(rfcns > 250 ? "⬇ " + cur + Loc.T(" — это заводское значение (JEDEC ~295 нс). Обычно его можно снижать; сколько — зависит от чипов памяти (оценка: Hynix A/M-die 160–200 нс, Samsung/Micron — выше). Снижайте шагами по 20–40 тактов с TestMem5 после каждого шага.")
                                      : "✔ " + cur + Loc.T(" — уже подтянут. Дальше — только маленькими шагами с тестом."));
                else if (rfcns > 330)
                {
                    int target = (int)(Math.Round(322 * mclk.Value / 1000 / 2) * 2);
                    n.Add("⬇ " + cur + Loc.T(" — большой запас (заводские 350 нс). Осторожный первый шаг: tRFC = ") + target + Loc.T(" (≈322 нс), затем TestMem5. Это оценка, а не гарантия: предел зависит от чипов (примерно: Hynix/Micron 16 Гбит 260–320 нс, Samsung B-die 160–200 нс)."));
                }
                else if (rfcns > 250) n.Add("✔ " + cur + Loc.T(" — уже подтянут. Ниже — только с тестом после каждого шага."));
                else n.Add("✔ " + cur + Loc.T(" — очень плотно (уровень B-die)."));
            }
            double? vdimm = s.Num("VDIMM");
            if (vdimm.HasValue)
            {
                double vmax = ddr5 ? 1.45 : 1.5;
                n.Add(vdimm > vmax ? "⚠ VDIMM " + vdimm + Loc.T(" В — высоко для повседневной работы (обычно до ") + (ddr5 ? "1,40–1,45" : "1,45–1,50") + Loc.T(" В с хорошим обдувом).") : "• VDIMM " + vdimm + Loc.T(" В."));
            }
            double? vsoc = s.Num("VSOC (SVI2)") ?? s.Num("VSOC");
            if (vsoc.HasValue) { double smax = ddr5 ? 1.3 : 1.2; if (vsoc > smax) n.Add("⚠ VSOC " + vsoc + Loc.T(" В — выше ") + smax.ToString("0.0#", Loc.Culture) + Loc.T(" В на этом поколении Ryzen держать не стоит.")); }
            n.Add(Loc.T("Порядок: меняйте один параметр за раз → TestMem5 (Extreme @ anta777, 0 ошибок) → «Считать тайминги» → следующий шаг."));
            return n;
        }

        // ---------- TestMem5 ----------
        static void RestoreTm5Config()
        {
            string exe = ToolPath("TM5"); if (exe == null) return;
            string bin = Path.Combine(Path.GetDirectoryName(exe), "bin"), f = Path.Combine(bin, Tm5ExtremeName);
            if (File.Exists(f)) return;
            try
            {
                Directory.CreateDirectory(bin);
                using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tm5Extreme.cfg")) using (var o = File.Create(f)) rs.CopyTo(o);
            }
            catch { }
        }

        public static List<string> Tm5Configs()
        {
            string exe = ToolPath("TM5"); if (exe == null) return new List<string>();
            RestoreTm5Config();
            try { return new DirectoryInfo(Path.Combine(Path.GetDirectoryName(exe), "bin")).GetFiles("*.cfg").Select(f => f.Name).OrderBy(x => x).ToList(); }
            catch { return new List<string>(); }
        }

        public static Tm5Run StartTm5(string config)
        {
            string exe = ToolPath("TM5");
            if (exe == null) throw new Exception(Loc.T("TestMem5 не найден."));
            if (Process.GetProcessesByName("TM5").Length > 0) throw new Exception(Loc.T("TestMem5 уже запущен — закройте его окно или дождитесь окончания."));
            string dir = Path.GetDirectoryName(exe), log = Path.Combine(dir, "Log.txt");
            var p = Process.Start(new ProcessStartInfo(exe, "Config File=\"" + config + "\"") { WorkingDirectory = dir, UseShellExecute = true });
            return new Tm5Run { Process = p, Log = log, Config = config, Started = DateTime.Now };
        }

        public static List<string> ReadTm5Log(Tm5Run r)
        {
            try
            {
                string all;
                using (var fs = new FileStream(r.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var sr = new StreamReader(fs, Encoding.UTF8, true)) all = sr.ReadToEnd();
                int start = all.LastIndexOf("-------- TestMem5", StringComparison.Ordinal);
                if (start < 0) return new List<string>();
                return Regex.Split(all.Substring(start), "\r?\n").Where(l => l.Trim().Length > 0).ToList();
            }
            catch { return new List<string>(); }
        }

        public static TimeSpan Tm5Time(string s) { TimeSpan t; return s != null && TimeSpan.TryParse(s, out t) ? t : TimeSpan.Zero; }

        public static List<MemTestResult> MemTests()
        {
            string f = Path.Combine(Util.DataDir, "memtests.json");
            try { return File.Exists(f) ? Json.Deserialize<List<MemTestResult>>(File.ReadAllText(f).TrimStart('﻿')) ?? new List<MemTestResult>() : new List<MemTestResult>(); }
            catch { return new List<MemTestResult>(); }
        }

        public static void SaveMemTest(MemTestResult r)
        {
            var all = MemTests(); all.Add(r);
            File.WriteAllText(Path.Combine(Util.DataDir, "memtests.json"), Json.Serialize(all), new UTF8Encoding(true));
        }
    }
}
