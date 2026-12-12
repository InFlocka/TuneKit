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
