using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TuneKit
{
    public class SessionStats { public double? FpsAvg, Fps1, GpuAvg; public int Rows; }

    /// <summary>Разбор CSV игровой сессии: лимиты PBO, температуры, загрузка GPU, видеопамять → узкое место.</summary>
    public static class SessionAnalyzer
    {
        public static SessionStats LastStats;

        class St { public double Avg, Max, Min, P95, P1; }

        public static string Analyze(string path, SystemInfo info)
        {
            var lines = new List<string>();
            using (var sr = new StreamReader(path, Encoding.Default, true))
                while (!sr.EndOfStream) lines.Add(sr.ReadLine());
            if (lines.Count < 2) throw new Exception("в файле нет данных");
            var splitRx = new Regex(",(?=(?:[^\"]*\"[^\"]*\")*[^\"]*$)");
            string[] hdr = splitRx.Split(lines[0]).Select(h => h.Trim().Trim('"').Trim()).ToArray();
            Func<string, int> col = rx => { for (int k = 0; k < hdr.Length; k++) if (Regex.IsMatch(hdr[k], rx)) return k; return -1; };
            var C = new Dictionary<string, int>
            {
                { "PPT", col(@"^(CPU|ЦП) PPT \[W\]$") },
                { "PPTp", col(@"^(CPU|ЦП) PPT Limit \[%\]$|^Предел PPT ЦП \[%\]$") },
                { "TDC", col(@"^(CPU|ЦП) TDC \[A\]$") },
                { "TDCp", col(@"^CPU TDC Limit \[%\]$|^Предел TDC ЦП \[%\]$") },
                { "EDC", col(@"^(CPU|ЦП) EDC \[A\]$") },
                { "EDCp", col(@"^CPU EDC Limit \[%\]$|^Предел EDC ЦП \[%\]$") },
                { "Tctl", col(@"^(CPU|ЦП) \(Tctl(/Tdie)?\)") },
                { "Pkg", col(@"^(CPU|ЦП) Package \[") },
                { "PkgW", col(@"^CPU Package Power \[W\]$|^Мощность пакета ЦП \[W\]$") },
                { "Clk", col(@"^Average Effective Clock|^Средняя эффективная частота") },
                { "Use", col(@"^Total CPU Usage|^Общая загрузка ЦП") },
                { "Thr", col(@"^Max CPU/Thread Usage|^Макс\. загрузка ЦП/потоков") },
                { "GpuT", col(@"^GPU Temperature \[|^Температура ГП \[") },
                { "Vram", col(@"^GPU (D3D Memory Dedicated|Memory Allocated) \[MB\]|^Выделенная память (D3D )?ГП") },
                { "Fps", col(@"^Framerate( Presented)? \(avg\)|^Framerate \[FPS\]|^Частота кадров представлена \(avg\)|^Framerate \(?Presented\)? ?\[FPS\]$") },
                { "Fps1", col(@"^Framerate( Presented)? \(1% low\)|^Частота кадров представлена \(1% low\)|^Framerate 1% Low.*\[FPS\]$") },
                { "Ram", col(@"^Physical Memory Available|^Доступная физическая память") },
            };
            C["ClkW"] = col(@"^CPU Clock \(Windows estimate\)");
            // старые записи TuneKit (до 2.0.2) подписывали оценку Windows как «Average Effective Clock» — это не эффективная частота
            if (hdr.Length == 18 && hdr[10] == "Average Effective Clock [MHz]" && hdr[17] == "Physical Memory Available [MB]") { C["ClkW"] = C["Clk"]; C["Clk"] = -1; }
            int g0 = col(@"^GPU (Core )?(Load|Utilization) \[%\]|^Нагрузка на ядро ГП");
            C["Gpu"] = g0 >= 0 ? g0 : col(@"^GPU D3D Usage \[%\]");

            var S = C.Keys.ToDictionary(k => k, k => new List<double>());
            var implied = new Dictionary<string, List<double>> { { "PPT", new List<double>() }, { "TDC", new List<double>() }, { "EDC", new List<double>() } };
            int rows = 0;
            for (int n = 1; n < lines.Count; n++)
            {
                string[] f = splitRx.Split(lines[n]);
                if (f.Length < 3 || !f[1].Contains(":")) continue;
                rows++;
                var val = new Dictionary<string, double>();
                foreach (var kv in C)
                {
                    int ix = kv.Value; if (ix < 0 || ix >= f.Length) continue;
                    double d;
                    if (double.TryParse(f[ix].Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    {
                        if (kv.Key.StartsWith("Fps") && d <= 0) continue;
                        S[kv.Key].Add(d); val[kv.Key] = d;
                    }
                }
                foreach (string p in new[] { "PPT", "TDC", "EDC" })
                    if (val.ContainsKey(p) && val.ContainsKey(p + "p") && val[p + "p"] > 15) implied[p].Add(val[p] / (val[p + "p"] / 100));
            }
            Func<string, St> st = k =>
            {
                var a = S[k]; if (a.Count == 0) return null;
                var s = a.ToArray(); Array.Sort(s);
                return new St { Avg = s.Average(), Max = s[s.Length - 1], Min = s[0], P95 = s[Math.Min(s.Length - 1, (int)(s.Length * 0.95))], P1 = s[(int)(s.Length * 0.01)] };
            };
            Func<List<double>, double?> med = list => { if (list.Count == 0) return null; var s = list.ToArray(); Array.Sort(s); return s[s.Length / 2]; };
            Func<double?, int, string> fmt = (x, d) => x.HasValue ? Math.Round(x.Value, d).ToString(CultureInfo.GetCultureInfo("ru-RU")) : "н/д";
            Func<double, string> r0 = x => Math.Round(x).ToString(CultureInfo.InvariantCulture);

            var L = new List<string>(); var V = new List<string>();
            L.Add("Лог: " + path);
            L.Add("Строк данных: " + rows);
            bool powerLimited = false;
            foreach (string p in new[] { "PPT", "TDC", "EDC" })
            {
                St a = st(p), b = st(p + "p"); double? lim = med(implied[p]);
                if (a == null) continue;
                string u = p == "PPT" ? "Вт" : "А";
                L.Add(string.Format("{0}: среднее {1} {2}, макс {3}; от лимита: среднее {4}%, 95-й перцентиль {5}%, макс {6}%; лимит ≈ {7} {2}",
                    p, fmt(a.Avg, 1), u, fmt(a.Max, 1), fmt(b == null ? (double?)null : b.Avg, 0), fmt(b == null ? (double?)null : b.P95, 0), fmt(b == null ? (double?)null : b.Max, 0), fmt(lim, 0)));
                if (b != null && b.P95 >= 95) { powerLimited = true; V.Add("Процессор упирается в лимит " + p + " (" + r0(b.P95) + "% в 5% времени). Поднимите лимиты PBO в BIOS (вкладка «BIOS»)."); }
            }
            if (st("PPT") == null) { var pw = st("PkgW"); if (pw != null) L.Add("Мощность ЦП (пакет): среднее " + fmt(pw.Avg, 1) + " Вт, макс " + fmt(pw.Max, 1) + " Вт"); }
            var t = st("Tctl") ?? st("Pkg");
            if (t != null)
            {
                L.Add("Температура ЦП: среднее " + r0(t.Avg) + " °C, макс " + r0(t.Max) + " °C");
                if (t.Max >= 90) V.Add("ЦП греется до " + r0(t.Max) + " °C. Для многих процессоров (Ryzen 7000/9000, Intel) 95–100 °C — штатный предел, но рядом с ним буст снижается; лучшее охлаждение даст стабильнее частоты.");
            }
            var c = st("Clk"); if (c != null) L.Add("Эффективная частота ЦП: среднее " + r0(c.Avg) + " МГц, макс " + r0(c.Max) + " МГц");
            var cw = st("ClkW"); if (cw != null) L.Add("Частота ЦП (оценка Windows, не реальная частота ядер): среднее " + r0(cw.Avg) + " МГц");
            var use = st("Use"); var th = st("Thr");
            if (use != null) L.Add("Загрузка ЦП: среднее " + r0(use.Avg) + "%" + (th != null ? ", самый загруженный поток: среднее " + r0(th.Avg) + "%" : ""));
            var g = st("Gpu"); var gt = st("GpuT"); var vr = st("Vram");
            if (g != null) L.Add("Загрузка GPU: среднее " + r0(g.Avg) + "%, 1-й перцентиль " + r0(g.P1) + "%");
            if (gt != null) { L.Add("Температура GPU: макс " + r0(gt.Max) + " °C"); if (gt.Max >= 83) V.Add("Видеокарта греется до " + r0(gt.Max) + " °C — проверьте обдув корпуса и кривую вентиляторов."); }
            if (vr != null) { L.Add("Видеопамять: макс " + r0(vr.Max) + " МБ"); if (info != null && info.GpuVramMB > 0 && vr.Max >= 0.92 * info.GpuVramMB) V.Add("Видеопамять заполнена почти полностью — снизьте качество текстур, иначе будут фризы."); }
            var fp = st("Fps"); var f1 = st("Fps1");
            if (fp != null) L.Add("FPS (в игре): среднее " + r0(fp.Avg) + (f1 != null ? ", 1% low в среднем " + r0(f1.Avg) : "") + ", строк с FPS: " + S["Fps"].Count);
            // кадры игры (PresentMon): файл *-frames.csv рядом с записью
            FrameSummary fs = null; string fGame = "", fCores = "";
            string ff = BuiltinRecorder.FramesPath(path);
            if (File.Exists(ff))
            {
                try
                {
                    var fl = File.ReadAllLines(ff);
                    var fr = new List<FrameRow>();
                    Func<string, double> nm = x => { double d; return double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.NaN; };
                    for (int k = 1; k < fl.Length; k++)
                    {
                        var a = fl[k].Split(','); if (a.Length < 9) continue;
                        if (fGame == "") { fGame = a[0]; fCores = a[1]; }
                        fr.Add(new FrameRow { T = nm(a[2]), Ft = nm(a[3]), Disp = nm(a[4]), CpuBusy = nm(a[5]), GpuBusy = nm(a[6]), DispLat = nm(a[7]), InLat = nm(a[8]) });
                    }
                    fs = FrameSummary.From(fr);
                }
                catch (Exception ex) { L.Add("Файл кадров не прочитан: " + ex.Message); }
            }
            Func<double, string> r1 = x => double.IsNaN(x) ? "н/д" : Math.Round(x, 1).ToString(CultureInfo.GetCultureInfo("ru-RU"));
            if (fs != null)
            {
                L.Add("");
                L.Add("КАДРЫ ИГРЫ (PresentMon): " + fGame + ", ядра: " + fCores + ", кадров " + fs.Frames + " за " + r1(fs.Seconds / 60) + " мин");
                L.Add("FPS средний " + r0(fs.FpsAvg) + ", 1% low " + r0(fs.Fps1) + ", 0,1% low " + r0(fs.Fps01) + (double.IsNaN(fs.DispFps) ? "" : ", показано на экране " + r0(fs.DispFps) + " к/с"));
                L.Add("Время кадра: среднее " + r1(fs.FtAvg) + " мс, 99% кадров быстрее " + r1(fs.FtP99) + " мс, самый долгий " + r0(fs.FtMax) + " мс; рывков (кадр > 2,5× обычного и > 25 мс): " + fs.Stutters);
                if (!double.IsNaN(fs.CpuBusy) || !double.IsNaN(fs.GpuBusy)) L.Add("Работа над кадром: процессор " + r1(fs.CpuBusy) + " мс, видеокарта " + r1(fs.GpuBusy) + " мс");
                L.Add("Задержка показа кадра на экране (по PresentMon): " + (double.IsNaN(fs.DispLat) ? "нет данных" : "среднее " + r1(fs.DispLat) + " мс, 95% — до " + r1(fs.DispLatP95) + " мс"));
                L.Add("Отклик (от мыши/клавиатуры до экрана): " + (double.IsNaN(fs.InLat) ? "нет данных (игра или Windows не отдали события ввода)" : "среднее " + r1(fs.InLat) + " мс, 95% — до " + r1(fs.InLatP95) + " мс"));
                if (fs.Stutters > fs.Seconds / 60 * 10) V.Add("Много рывков (" + fs.Stutters + "). Частые причины: подгрузка текстур при полной видеопамяти, фоновые программы, нестабильный разгон памяти.");
            }
            else if (File.Exists(ff) == false && C["Fps"] < 0) L.Add("Кадры игры не записаны (нет файла " + Path.GetFileName(ff) + ").");
            var rm = st("Ram");
            if (rm != null) { L.Add("Свободная ОЗУ: минимум " + r0(rm.Min) + " МБ"); if (rm.Min < 2048) V.Add("Свободной оперативной памяти оставалось меньше 2 ГБ — закройте лишние программы (браузер, Discord) или добавьте ОЗУ."); }
            string fb = fs == null ? null : fs.Bound();
            if (fb != null) V.Add("По кадрам игра упирается в: " + fb + ".");
            if (g != null && fb == null)
            {
                if (g.Avg >= 95) V.Add("Узкое место — видеокарта (загрузка ≥95%). Настройки процессора FPS почти не добавят; снижайте графику или включайте апскейлинг (DLSS / FSR / XeSS).");
                else if (powerLimited && g.Avg < 90) V.Add("Узкое место — процессор: он упирается в лимит мощности, а видеокарта загружена в среднем на " + r0(g.Avg) + "%. Поднимите лимиты PBO, затем Curve Optimizer и тайминги памяти.");
                else if (th != null && th.Avg >= 80) V.Add("Узкое место — процессор (один поток загружен почти полностью, GPU недогружен). " + (info != null && info.IsAmd && !info.Laptop ? "Помогут PBO/Curve Optimizer и тайминги памяти." : "Помогут более быстрая память (XMP/EXPO, тайминги) и меньше фоновых программ."));
                else if (g.Avg < 85) V.Add("GPU недогружен, а процессор не на пределе: вероятно, ограничение FPS (V-Sync, лимит в игре/драйвере) или задержки самой игры/сервера.");
            }
            if (V.Count == 0) V.Add("Явного узкого места не видно.");
            // сравнение записей этой игры на разных ядрах
            var cmp = new List<string>();
            if (fs != null)
            {
                var all = GameTest.Save(ff, fGame, fCores, File.GetLastWriteTime(path), fs).Where(x => x.Game == fGame && x.Fps1.HasValue && x.FpsAvg.HasValue).ToList();
                var last = all.Skip(Math.Max(0, all.Count - 10)).ToList();
                if (last.Count >= 1)
                {
                    var bestx = last.OrderByDescending(x => x.Fps1.Value).First();
                    var basex = last.LastOrDefault(x => x.Cores == "все ядра");
                    cmp.Add("");
                    cmp.Add("СРАВНЕНИЕ ЯДЕР — " + fGame + " (последние записи с кадрами, лучшая по 1% low отмечена ★):");
                    foreach (var x in last)
                    {
                        string d = basex != null && x != basex ? string.Format(" ({0}{1}% по 1% low к «все ядра»)", x.Fps1 >= basex.Fps1 ? "+" : "", Math.Round((x.Fps1.Value / basex.Fps1.Value - 1) * 100, 1).ToString(CultureInfo.GetCultureInfo("ru-RU"))) : "";
                        cmp.Add((x == bestx && last.Count > 1 ? "★ " : "  ") + x.Time + " · " + x.Cores + " · " + x.Minutes.ToString(CultureInfo.GetCultureInfo("ru-RU")) + " мин: FPS " + r0(x.FpsAvg.Value) + ", 1% low " + r0(x.Fps1.Value) + (x.Fps01.HasValue ? ", 0,1% low " + r0(x.Fps01.Value) : "") +
                            (x.DispLat.HasValue ? ", задержка " + r1(x.DispLat.Value) + " мс" : "") + (x.InLat.HasValue ? ", отклик " + r1(x.InLat.Value) + " мс" : "") + ", рывков " + x.Stutters + d);
                    }
                    cmp.Add(last.Count == 1 ? "Это первая запись этой игры. Сделайте ещё записи с другим вариантом ядер — в том же месте игры и с теми же настройками."
                        : "Честно сравнивать можно только записи в одном месте игры, с теми же настройками и примерно одинаковой длины. Разница меньше 3–5% — это обычный разброс, а не эффект ядер.");
                }
            }
            LastStats = new SessionStats
            {
                FpsAvg = fs != null ? Math.Round(fs.FpsAvg, 1) : fp == null ? (double?)null : Math.Round(fp.Avg, 1), Fps1 = fs != null ? Math.Round(fs.Fps1, 1) : f1 == null ? (double?)null : Math.Round(f1.Avg, 1),
                GpuAvg = g == null ? (double?)null : Math.Round(g.Avg, 1), Rows = rows
            };
            return string.Join("\r\n", L) + "\r\n\r\nВЫВОДЫ:\r\n" + string.Join("\r\n", V.Select(v => "• " + v)) + (cmp.Count > 0 ? "\r\n" + string.Join("\r\n", cmp) : "");
        }
    }
}
