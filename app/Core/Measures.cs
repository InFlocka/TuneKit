using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace TuneKit
{
    public class Metric
    {
        public string Key, Group, Title, Unit;
        public bool HigherBetter, Neutral;
        public List<double> Runs = new List<double>();
        public double Value;

        public static Metric Make(string key, string group, string title, string unit, bool higher, IEnumerable<double> runs, bool neutral = false)
        {
            var r = runs.ToList(); var s = r.OrderBy(x => x).ToList();
            return new Metric { Key = key, Group = group, Title = title, Unit = unit, HigherBetter = higher, Neutral = neutral, Runs = r, Value = s[s.Count / 2] };
        }

        public double Noise()
        {
            if (Runs.Count < 2 || Value == 0) return 0;
            return (Runs.Max() - Runs.Min()) / Math.Abs(Value);
        }

        public string Format()
        {
            double a = Math.Abs(Value);
            return Value.ToString(a >= 100 ? "0" : a >= 10 ? "0.0" : "0.00", Loc.Culture) + " " + Unit;
        }
    }

    public class Stage
    {
        public string Id, Name, Note, Time, Hogs, Errors;
        public List<Metric> Metrics = new List<Metric>();
        public SessionStats Game;
        public List<KeyValuePair<string, string>> State = new List<KeyValuePair<string, string>>();
        public int Threads, MemLatMB;

        public List<Metric> All()
        {
            var l = Metrics.ToList();
            if (Game != null)
            {
                if (Game.FpsAvg > 0) l.Add(new Metric { Key = "fps", Group = Loc.T("Игра"), Title = Loc.T("FPS в игре, средний"), Unit = Loc.T("к/с"), HigherBetter = true, Runs = { Game.FpsAvg.Value }, Value = Game.FpsAvg.Value });
                if (Game.Fps1 > 0) l.Add(new Metric { Key = "fps1", Group = Loc.T("Игра"), Title = Loc.T("FPS в игре, 1% low"), Unit = Loc.T("к/с"), HigherBetter = true, Runs = { Game.Fps1.Value }, Value = Game.Fps1.Value });
                if (Game.GpuAvg > 0) l.Add(new Metric { Key = "gpu", Group = Loc.T("Игра"), Title = Loc.T("Загрузка видеокарты в игре"), Unit = "%", HigherBetter = true, Runs = { Game.GpuAvg.Value }, Value = Game.GpuAvg.Value });
            }
            return l;
        }
    }

    public class Cmp { public double Pct, Noise; public string Verdict; }

    /// <summary>Замеры «до / после»: хранение (measures.json, совместимо с прежними версиями), сравнение, снимок настроек.</summary>
    public static class Measures
    {
        public static readonly string[] Presets = {
            Loc.T("Исходное состояние (ничего не применено)"),
            Loc.T("После оптимизации Windows"),
            Loc.T("После оптимизации + ядра для прерываний GPU/USB"),
            Loc.T("После XMP/EXPO"),
            Loc.T("После лимитов PBO / Curve Optimizer"),
            Loc.T("После таймингов и напряжения памяти") };
        public static readonly string[] Groups = { Loc.T("Игра"), Loc.T("Процессор"), Loc.T("Под нагрузкой"), Loc.T("Память"), Loc.T("Отклик системы"), Loc.T("Фон Windows") };
        public static readonly string[] Colors = { "#64748B", "#38BDF8", "#34D399", "#A78BFA", "#F59E0B", "#F472B6", "#22D3EE", "#EF4444" };

        static string FileName { get { return Path.Combine(Util.DataDir, "measures.json"); } }

        static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : null; }
        static double Dbl(object v) { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }

        public static List<Stage> Load()
        {
            var list = new List<Stage>();
            if (!File.Exists(FileName)) return list;
            try
            {
                string json = File.ReadAllText(FileName).TrimStart('﻿').Trim();
                if (json.StartsWith("{")) json = "[" + json + "]";
                foreach (Dictionary<string, object> d in Tools.Json.Deserialize<ArrayList>(json))
                {
                    var s = new Stage { Id = Str(d, "Id"), Name = Str(d, "Name"), Note = Str(d, "Note"), Time = Str(d, "Time"), Hogs = Str(d, "Hogs"), Errors = Str(d, "Errors") };
                    object o;
                    if (d.TryGetValue("Metrics", out o) && o != null)
                    {
                        IEnumerable ms = o as ArrayList ?? (IEnumerable)new[] { o };
                        foreach (Dictionary<string, object> m in ms)
                        {
                            var mt = new Metric { Key = Str(m, "Key"), Group = Str(m, "Group"), Title = Str(m, "Title"), Unit = Str(m, "Unit"), HigherBetter = Str(m, "HigherBetter") == "True", Neutral = Str(m, "Neutral") == "True" };
                            object r; if (m.TryGetValue("Runs", out r) && r != null) { if (r is ArrayList) foreach (object x in (ArrayList)r) mt.Runs.Add(Dbl(x)); else mt.Runs.Add(Dbl(r)); }
                            object v; if (m.TryGetValue("Value", out v) && v != null) mt.Value = Dbl(v);
                            s.Metrics.Add(mt);
                        }
                    }
                    if (d.TryGetValue("Game", out o) && o is Dictionary<string, object>)
                    {
                        var g = (Dictionary<string, object>)o; Func<string, double?> gn = k => { object x; return g.TryGetValue(k, out x) && x != null ? Dbl(x) : (double?)null; };
                        s.Game = new SessionStats { FpsAvg = gn("FpsAvg"), Fps1 = gn("Fps1"), GpuAvg = gn("GpuAvg"), Rows = (int)(gn("Rows") ?? 0) };
                    }
                    if (d.TryGetValue("State", out o) && o is Dictionary<string, object>)
                        foreach (var kv in (Dictionary<string, object>)o) s.State.Add(new KeyValuePair<string, string>(kv.Key, kv.Value == null ? "" : kv.Value.ToString()));
                    if (d.TryGetValue("Threads", out o) && o != null) s.Threads = Convert.ToInt32(o);
                    if (d.TryGetValue("MemLatMB", out o) && o != null) s.MemLatMB = Convert.ToInt32(o);
                    list.Add(s);
                }
            }
            catch { }
            return list;
        }

        public static void Save(List<Stage> list)
        {
            var arr = list.Select(s => new Dictionary<string, object> {
                { "Id", s.Id }, { "Name", s.Name }, { "Note", s.Note }, { "Time", s.Time }, { "Hogs", s.Hogs }, { "Errors", s.Errors },
                { "Metrics", s.Metrics.Select(m => new Dictionary<string, object> { { "Key", m.Key }, { "Group", m.Group }, { "Title", m.Title }, { "Unit", m.Unit }, { "HigherBetter", m.HigherBetter }, { "Neutral", m.Neutral }, { "Runs", m.Runs }, { "Value", m.Value } }).ToList() },
                { "Game", s.Game == null ? null : new Dictionary<string, object> { { "FpsAvg", s.Game.FpsAvg }, { "Fps1", s.Game.Fps1 }, { "GpuAvg", s.Game.GpuAvg }, { "Rows", s.Game.Rows } } },
                { "State", s.State.ToDictionary(k => k.Key, k => (object)k.Value) }, { "Threads", s.Threads }, { "MemLatMB", s.MemLatMB } }).ToList();
            File.WriteAllText(FileName, Tools.Json.Serialize(arr), new UTF8Encoding(true));
        }

        public static Cmp Compare(Metric a, Metric b)
        {
            if (a == null || b == null || a.Value == 0) return null;
            double pct = 100 * (b.Value - a.Value) / Math.Abs(a.Value);
            double noise = 100 * Math.Max(0.02, Math.Max(a.Noise(), b.Noise()));
            string v = a.Neutral ? "neutral" : Math.Abs(pct) <= noise ? "same" : (pct > 0) == a.HigherBetter ? "better" : "worse";
            return new Cmp { Pct = pct, Noise = noise, Verdict = v };
        }

        public static string Pct(double p) { return (p > 0 ? "+" : "") + p.ToString("0.0", Loc.Culture) + " %"; }

        public static List<string> CompareState(List<KeyValuePair<string, string>> a, List<KeyValuePair<string, string>> b)
        {
            var o = new List<string>();
            if (a == null || b == null) return o;
            var da = new Dictionary<string, string>(); foreach (var kv in a) da[Loc.BackDeep(kv.Key)] = kv.Value;
            var db = new Dictionary<string, string>(); foreach (var kv in b) db[Loc.BackDeep(kv.Key)] = kv.Value;
            foreach (string k in db.Keys.Concat(da.Keys).Distinct())
            {
                if (k == "Тайминги считаны") continue;
                string x, y; da.TryGetValue(k, out x); db.TryGetValue(k, out y);
                if (Loc.BackDeep(x ?? "") != Loc.BackDeep(y ?? "")) o.Add(Loc.TDeep(k) + ": " + (string.IsNullOrEmpty(x) ? "—" : x) + " → " + (string.IsNullOrEmpty(y) ? "—" : y));
            }
            return o;
        }

        /// <summary>Снимок того, что влияет на результат; по нему видно «что изменилось» между замерами.</summary>
        public static List<KeyValuePair<string, string>> State(SystemInfo i, ZenSnap zen, List<OptItem> opt, SensorMonitor mon)
        {
            var s = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) => s.Add(new KeyValuePair<string, string>(k, v));
            add(Loc.T("План питания"), i.PowerName);
            add("HAGS", i.HAGS == 2 ? Loc.T("вкл") : Loc.T("выкл"));
            add(Loc.T("Игровой режим"), i.GameMode == 0 ? Loc.T("выкл") : Loc.T("вкл"));
            add(Loc.T("Фоновая запись Xbox"), i.AppCapture == 1 || i.GameDVR == 1 ? Loc.T("вкл") : Loc.T("выкл"));
            add(Loc.T("Целостность памяти (HVCI)"), Util.OnOff(i.HVCI));
            var used = new HashSet<string>();
            foreach (var d in i.Irq)
            {
                string k = Loc.T("Прерывания ") + d.Role + ": " + d.Name; int n = 2;
                while (!used.Add(k)) k = Loc.T("Прерывания ") + d.Role + ": " + d.Name + " (" + n++ + ")";
                add(k, (d.Cpus.Length > 0 ? string.Join(", ", d.Cpus.Select(c => "CPU " + c)) : Loc.T("не задано")) + ", MSI " + (d.Msi == 1 ? Loc.T("да") : Loc.T("нет")));
            }
            add(Loc.T("Память, скорость"), i.RamNow + Loc.T(" МТ/с"));
            if (zen != null)
            {
                add(Loc.T("Тайминги памяти"), zen.Short());
                if (zen.Get("VDIMM") != null) add(Loc.T("Напряжение памяти (VDIMM)"), zen.Get("VDIMM"));
                add(Loc.T("Тайминги считаны"), zen.Time);
            }
            add("BIOS", i.BiosVersion);
            if (i.GpuDriver.Length > 0) add(Loc.T("Драйвер видеокарты"), i.GpuDriver);
            if (opt != null) add(Loc.T("Оптимизация Windows"), Loc.T("сделано ") + opt.Count(t => t.Done && t.Job == null) + Loc.T(" из ") + opt.Count(t => t.Job == null) + Loc.T(" пунктов"));
            if (mon != null && !double.IsNaN(mon.PptPct) && mon.PptPct > 15 && !double.IsNaN(mon.CpuPower))
                add(Loc.T("Лимит мощности PPT (по датчикам)"), "≈ " + Math.Round(mon.CpuPower / (mon.PptPct / 100) / 5) * 5 + Loc.T(" Вт"));
            return s;
        }

        /// <summary>Программы, которые сейчас грузят процессор (замер при них будет занижен).</summary>
        public static List<KeyValuePair<string, int>> BackgroundHogs(int ms = 2000)
        {
            int n = Environment.ProcessorCount, me = Process.GetCurrentProcess().Id;
            var a = new Dictionary<int, double>();
            foreach (var p in Process.GetProcesses()) { try { a[p.Id] = p.TotalProcessorTime.TotalMilliseconds; } catch { } }
            Thread.Sleep(ms);
            var r = new Dictionary<string, double>();
            foreach (var p in Process.GetProcesses())
            {
                if (p.Id == me || p.Id == 0 || !a.ContainsKey(p.Id)) continue;
                double d; try { d = p.TotalProcessorTime.TotalMilliseconds - a[p.Id]; } catch { continue; }
                double pct = 100 * d / ms / n;
                if (pct > 0.3) { double cur; r.TryGetValue(p.ProcessName, out cur); r[p.ProcessName] = cur + pct; }
            }
            return r.Where(x => x.Value >= 3).OrderByDescending(x => x.Value).Select(x => new KeyValuePair<string, int>(x.Key, (int)Math.Round(x.Value))).ToList();
        }

        public static string Text()
        {
            var st = Load(); if (st.Count == 0) return null;
            var L = new List<string>();
            for (int k = 0; k < st.Count; k++) L.Add((k + 1) + ". " + st[k].Name + " — " + st[k].Time + (string.IsNullOrEmpty(st[k].Note) ? "" : " (" + st[k].Note + ")"));
            L.Add("");
            var keys = new List<Metric>();
            foreach (var s in st) foreach (var m in s.All()) if (!keys.Any(x => x.Key == m.Key)) keys.Add(m);
            foreach (var proto in keys)
            {
                var row = new StringBuilder(proto.Title + ":"); Metric first = null;
                for (int k = 0; k < st.Count; k++)
                {
                    var m = st[k].All().FirstOrDefault(x => x.Key == proto.Key);
                    if (m == null) { row.Append("  [" + (k + 1) + "] —"); continue; }
                    row.Append("  [" + (k + 1) + "] " + m.Format());
                    if (first != null) { var c = Compare(first, m); if (c != null) row.Append(" (" + (c.Verdict == "same" ? "≈ " : "") + Pct(c.Pct) + ")"); } else first = m;
                }
                L.Add(row.ToString());
            }
            for (int k = 1; k < st.Count; k++)
            {
                var chg = CompareState(st[k - 1].State, st[k].State);
                if (chg.Count > 0) { L.Add(""); L.Add(Loc.T("Изменения перед замером ") + (k + 1) + ":"); foreach (var c in chg) L.Add("  • " + c); }
            }
            return string.Join("\r\n", L);
        }
    }
}
