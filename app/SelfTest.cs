using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace TuneKit
{
    /// <summary>Проверка без окна: TuneKit.exe --selftest [файл]. Сканирует систему, строит рекомендации,
    /// гайд по BIOS и список оптимизации (без изменений), пишет всё в файл. Код возврата 0 — без ошибок.</summary>
    public static class SelfTest
    {
        static List<DpcDriver> FakeDpc(double max)
        {
            return new List<DpcDriver> { new DpcDriver { Name = "nvlddmkm.sys", Count = 5000, MaxUs = max, TotalMs = 40 }, new DpcDriver { Name = "ndis.sys", Count = 900, MaxUs = 80, TotalMs = 3 } };
        }

        public static int Run(string[] args)
        {
            int ix = Array.IndexOf(args, "--selftest");
            string outFile = ix >= 0 && ix + 1 < args.Length ? args[ix + 1] : Path.Combine(Util.DataDir, "selftest.txt");
            var sb = new StringBuilder();
            int errors = 0;
            // файл дописывается после каждого шага: если процесс оборвётся, видно, на чём
            var enc = new UTF8Encoding(true);
            Action flush = () => { try { File.WriteAllText(outFile, sb.ToString(), enc); } catch { } };
            AppDomain.CurrentDomain.UnhandledException += (o, e) => { sb.AppendLine("НЕПОЙМАННАЯ ОШИБКА: " + e.ExceptionObject); flush(); };
            Action<string, Func<string>> step = (name, f) =>
            {
                var t = DateTime.Now;
                sb.AppendLine("=== " + name + " …"); flush();
                try { string r = f(); sb.AppendLine("--- готово за " + (int)(DateTime.Now - t).TotalMilliseconds + " мс"); sb.AppendLine(r); }
                catch (Exception ex) { errors++; sb.AppendLine("--- ОШИБКА " + ex); }
                sb.AppendLine(); flush();
            };
            sb.AppendLine("TuneKit " + App.Version + " — самопроверка " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + ", админ: " + Util.IsAdmin);
            flush();
            SystemInfo i = null;
            step("Сканирование", () => { i = SystemInfo.Scan(); return i.Format(); });
            if (i != null)
            {
                step("Рекомендации", () => Recommendations.Format(Recommendations.For(i)));
                step("BIOS", () => BiosGuide.Build(i));
                step("Настройка Windows", () => string.Join("\n", Tweaks.For(i).Select(t => t.Kind + " | " + t.Title + " | по умолчанию " + t.Default + " | " + t.State)));
                step("Оптимизация", () => string.Join("\n", Optimize.Items(i).Select(t => t.Group + " | " + t.Title + (t.Done ? " | уже сделано" : "") + (string.IsNullOrEmpty(t.Status) ? "" : " | " + t.Status))));
                step("Снимок для замеров", () => string.Join("\n", Measures.State(i, null, null, null).Select(k => k.Key + " = " + k.Value)));
                step("Следы Windows для проверки на читы", () =>
                {
                    var tr = TraceCheck.Run();
                    if (tr.Count < 8) throw new Exception("пунктов проверки меньше 8: " + tr.Count);
                    return string.Join("\n", tr.Select(t => (t.Ok ? "OK   " : "НЕТ  ") + t.Title + (t.Ok ? "" : " — " + t.Problem)));
                });
                step("Ядра для теста игры", () =>
                {
                    var l3 = CoreSet.L3Groups();
                    return "Группы L3: " + string.Join("; ", l3.Select(g => CoreSet.Describe(g.Key) + " = " + g.Value / 1024 + " МБ")) + "\n" +
                        string.Join("\n", CoreSet.Build(i).Select(c => c.Name + " | маска 0x" + c.Mask.ToString("X")));
                });
            }
            step("Кадры: расчёт 1% / 0,1% low и подпись частоты", () =>
            {
                // 1000 кадров по 10 мс и 10 кадров по 30 мс: средний FPS ≈ 98, 1% low = 100 (99-й перцентиль = 10 мс), 0,1% low ≈ 33
                var fr = new System.Collections.Generic.List<FrameRow>();
                for (int k = 0; k < 1010; k++) fr.Add(new FrameRow { Ft = k % 101 == 100 ? 30 : 10, Disp = 10, CpuBusy = 9, GpuBusy = 5, DispLat = 20, InLat = double.NaN });
                var s = FrameSummary.From(fr);
                if (Math.Abs(s.FpsAvg - 1000.0 / ((1000 * 10 + 10 * 30) / 1010.0)) > 0.01 || Math.Abs(s.Fps1 - 100) > 0.01 || Math.Abs(s.Fps01 - 1000.0 / 30) > 0.01 || s.Stutters != 10)
                    throw new Exception("неверный расчёт: FPS " + s.FpsAvg + ", 1% " + s.Fps1 + ", 0,1% " + s.Fps01 + ", рывков " + s.Stutters);
                // старая запись TuneKit: частота должна подписываться как оценка Windows
                string dir = Path.Combine(Path.GetTempPath(), "TuneKitSelfTest"); Directory.CreateDirectory(dir);
                string f = Path.Combine(dir, "old-session.csv");
                File.WriteAllText(f, "Date,Time,CPU (Tctl/Tdie) [°C],CPU Package Power [W],CPU PPT [W],CPU PPT Limit [%],CPU TDC [A],CPU TDC Limit [%],CPU EDC [A],CPU EDC Limit [%],Average Effective Clock [MHz],Total CPU Usage [%],Max CPU/Thread Usage [%],GPU Core Load [%],GPU Temperature [°C],GPU Power [W],GPU D3D Memory Dedicated [MB],Physical Memory Available [MB]\r\n" +
                    "12.12.2026,18:31:17.143,67.5,46.057,46.057,,,,,,4716.7,39.038,64.615,40,43,22.356,6947.227,13105.465\r\n", new UTF8Encoding(true));
                string a = SessionAnalyzer.Analyze(f, null);
                try { File.Delete(f); } catch { }
                if (!a.Contains("оценка Windows") || a.Contains("Эффективная частота")) throw new Exception("частота подписана неверно:\n" + a);
                return "FPS " + Math.Round(s.FpsAvg, 2) + ", 1% low " + s.Fps1 + ", 0,1% low " + Math.Round(s.Fps01, 2) + ", рывков " + s.Stutters + ", упор: " + s.Bound() + "\nСтарая запись: подпись частоты верная.";
            });
            step("Прерывания: примеры других ПК", () =>
            {
                // проверка логики без реального железа: 8 ядер/16 потоков со встроенной графикой и много USB; 4 ядра без SMT
                Func<string, string, string[], IrqDevice> dev = (role, name, kinds) =>
                {
                    var d = new IrqDevice { Role = role, Name = name, Id = name, Base = "" };
                    if (kinds != null) foreach (var k in kinds) { var a = new UsbAttached { Name = k.Split(':')[0] }; if (k.Contains(":")) a.Kinds.Add(k.Split(':')[1]); d.Attached.Add(a); }
                    return d;
                };
                var ex = new System.Text.StringBuilder();
                foreach (var cfg in new[] { new[] { 8, 2 }, new[] { 4, 1 } })
                {
                    var f = new SystemInfo { Cores = cfg[0], Threads = cfg[0] * cfg[1], Tpc = cfg[1] };
                    f.Irq = new System.Collections.Generic.List<IrqDevice>
                    {
                        dev("GPU", "AMD Radeon(TM) Graphics", null),
                        dev("GPU", "NVIDIA GeForce RTX 5060 Ti", null),
                        dev("USB", "xHCI 1", new[] { "USB Receiver:мышь", "fifine Microphone:звук" }),
                        dev("USB", "xHCI 2", new[] { "802.11ac NIC:сеть", "Mix 87-III:клавиатура" }),
                        dev("USB", "xHCI 3", new string[0]),
                        dev("USB", "xHCI 4", new[] { "LED Controller" }),
                        dev("NET", "Realtek Gaming 2.5GbE Family Controller", null),
                    };
                    ex.AppendLine("--- " + f.Cores + " ядер / " + f.Threads + " потоков");
                    foreach (var t in Tweaks.For(f).Where(x => x.Kind == "irq"))
                        ex.AppendLine((t.Key ? "ВАЖНОЕ " : "       ") + t.Title + " → рекомендуем CPU " + t.RecCpu + " (ядро " + f.CoreOfCpu(t.RecCpu) + "), отмечено: " + t.Default + " | " + t.Why);
                }
                return ex.ToString().TrimEnd();
            });
            step("Языки интерфейса: все тексты переведены", () =>
            {
                // Для каждого языка прогоняем те же части, что и выше, и собираем русские тексты без перевода.
                string was = Loc.Code; var rep = new StringBuilder(); int miss = 0;
                int enCount = Loc.Table("en").Count;
                foreach (var lang in Loc.All.Where(a => a.Code != "ru"))
                {
                    var tbl = Loc.Table(lang.Code);
                    if (tbl.Count == 0) throw new Exception("нет таблицы перевода " + lang.Code);
                    var lost = Loc.Table("en").Keys.Where(k => !tbl.ContainsKey(k)).ToList();
                    Loc.Set(lang.Code); Loc.Missing.Clear(); Loc.TrackMissing = true;
                    try
                    {
                        if (i != null)
                        {
                            i.Format(); Recommendations.Format(Recommendations.For(i)); BiosGuide.Build(i);
                            foreach (var t in Tweaks.For(i)) { var x = t.Title + t.Why + t.State; }
                            foreach (var t in Optimize.Items(i)) { var x = t.Title + t.Status; }
                            Measures.State(i, null, null, null);
                            foreach (var t in TraceCheck.Run()) { var x = t.Title + t.Detail + t.Problem; }
                            NetTest.Format(new List<NetTarget> {
                                new NetTarget { Name = Loc.T("Роутер"), Host = "192.168.0.1", Sent = 4, Lost = 4 },
                                new NetTarget { Name = Loc.T("Провайдер (первый узел)"), Host = "10.0.0.1", Sent = 4, Lost = 4 },
                                new NetTarget { Name = "Cloudflare", Host = "1.1.1.1", Sent = 4, Lost = 0, Rtt = { 20, 21 } },
                                new NetTarget { Name = Loc.T("Ваш адрес"), Host = "x", Sent = 4, Lost = 4 } });
                            NetTest.Format(new List<NetTarget> { new NetTarget { Name = Loc.T("Роутер"), Host = "1", Sent = 4, Rtt = { 30, 1, 40, 1 } },
                                new NetTarget { Name = "Cloudflare", Host = "1.1.1.1", Sent = 4, Lost = 2, Rtt = { 20, 90 } } });
                            DpcTrace.Format(FakeDpc(1500), 10); DpcTrace.Format(FakeDpc(120), 10);
                            foreach (var n in new[] { "nvlddmkm.sys", "amdkmdag.sys", "igdkmd64.sys", "dxgkrnl.sys", "ndis.sys", "storport.sys", "ACPI.sys", "Wdf01000.sys", "USBXHCI.SYS", "HDAudBus.sys", "ntoskrnl.exe" }) DpcTrace.What(n);
                            foreach (var c in new[] { "28", "10", "43", "31", "1", "12", "99" }) Rec.Code(c);
                        }
                    }
                    finally { Loc.TrackMissing = false; }
                    miss += Loc.Missing.Count + lost.Count;
                    rep.AppendLine(lang.Code + ": строк в таблице " + tbl.Count + " (en " + enCount + "), нет в таблице " + lost.Count + ", без перевода при работе " + Loc.Missing.Count);
                    foreach (var m in Loc.Missing.Concat(lost).Take(30)) rep.AppendLine("   · " + m.Replace("\n", " ⏎ "));
                }
                Loc.Set(was);
                if (miss > 0) throw new Exception("есть тексты без перевода:\n" + rep);
                return rep.ToString().TrimEnd();
            });
            step("Сеть: формат и выводы", () =>
            {
                var fake = new List<NetTarget> {
                    new NetTarget { Name = Loc.T("Роутер"), Host = "192.168.0.1", Sent = 4, Lost = 0, Rtt = { 1, 2, 1, 1 } },
                    new NetTarget { Name = "Cloudflare", Host = "1.1.1.1", Sent = 4, Lost = 1, Rtt = { 20, 45, 22 } } };
                string f = NetTest.Format(fake);
                if (!f.Contains("1.1.1.1")) throw new Exception("нет строки цели");
                var gw = NetTest.Gateway();
                return f + "\nОсновной шлюз: " + (gw == null ? "нет" : gw.ToString());
            });
            step("Задержки драйверов (DPC)", () =>
            {
                string f = DpcTrace.Format(FakeDpc(1500), 10);
                if (!f.Contains("nvlddmkm.sys")) throw new Exception("нет строки драйвера");
                if (!Util.IsAdmin) return f + "\nНастоящий замер пропущен: нет прав администратора.";
                string err;
                var r = DpcTrace.Run(10, null, out err);
                if (r == null) throw new Exception("замер не удался: " + err);
                return DpcTrace.Format(r, 10);
            });
            step("Точки восстановления, устройства, античиты", () =>
            {
                var rp = RestorePoints.List();
                var i2 = i ?? SystemInfo.Scan(null);
                return "Точек восстановления: " + (rp == null ? "нет доступа" : rp.Count.ToString()) + "\nУстройства с ошибкой: " + i2.BadDevices.Count +
                    "\nSecure Boot: " + i2.SecureBoot + ", TPM 2.0: " + i2.Tpm2 + ", тест. режим: " + i2.TestSigning + ", отладка: " + i2.KernelDebug +
                    "\nДиски: " + string.Join("; ", i2.Disks.Select(d => d.Name + " t=" + d.Temp + " h=" + d.Hours + " spare=" + d.Spare + " TB=" + d.WrittenTB));
            });
            step("Замеры (файл)", () => Measures.Text() ?? "замеров нет");
            step("ZenTimings / TestMem5", () => "ZenTimings: " + (Tools.ToolPath("ZenTimings") ?? "нет") + "\nTestMem5 конфиги: " + string.Join(", ", Tools.Tm5Configs()));
            step("Датчики", () =>
            {
                if (!Util.IsAdmin) return "нет прав администратора — датчики ЦП не запускаются";
                LhmSensors.Start();
                for (int k = 0; k < 40 && !LhmSensors.Ready; k++) System.Threading.Thread.Sleep(250);
                System.Threading.Thread.Sleep(1500);
                string r = "Статус: " + LhmSensors.Status + "\n" + LhmSensors.Report();
                LhmSensors.Stop();
                return r;
            });
            sb.AppendLine("ИТОГ: ошибок " + errors);
            flush();
            return errors == 0 ? 0 : 1;
        }
    }
}
