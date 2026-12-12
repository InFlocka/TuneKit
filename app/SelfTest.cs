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
            }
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
