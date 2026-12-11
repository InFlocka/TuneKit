// TuneKit.exe — запускает TuneKit одним файлом.
// Внутри exe лежат скрипты TuneKit (ресурсы). При запуске они распаковываются в
// %LOCALAPPDATA%\TuneKit\app\<хэш> (только если изменились) и запускаются через
// встроенный Windows PowerShell 5.1 без консольного окна. Права администратора exe
// запрашивает сам (app.manifest), поэтому TuneKit не перезапускается второй раз.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("TuneKit")]
[assembly: AssemblyProduct("TuneKit")]
[assembly: AssemblyDescription("Анализ ПК, тесты стабильности и настройка Windows для игр")]
[assembly: AssemblyCompany("TuneKit")]
[assembly: AssemblyCopyright("TuneKit")]
[assembly: AssemblyVersion(TuneKitLauncher.Program.Version)]
[assembly: AssemblyFileVersion(TuneKitLauncher.Program.Version)]
[assembly: AssemblyInformationalVersion(TuneKitLauncher.Program.Version)]

namespace TuneKitLauncher
{
    static class Program
    {
        public const string Version = "0.0.0.0"; // подставляет build.ps1

        static readonly string[] Files = {
            "TuneKit.ps1", "TuneKit.Engine.cs", "TuneKit.Tools.cs", "TuneKit.Tools.ps1",
            "TuneKit.Optimize.ps1", "TuneKit.Measure.ps1", "TuneKit.Update.ps1", "TuneKit.Sensors.cs", "README.txt"
        };

        [STAThread]
        static int Main(string[] args)
        {
            // Мьютекс «TuneKit работает»: установщик обновления ждёт, пока TuneKit закроется (TuneKit.iss)
            bool created;
            using (var running = new System.Threading.Mutex(false, "TuneKitLauncher", out created))
                return Run(args);
        }

        static int Run(string[] args)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TuneKit");
            string appDir, libDir = null;
            try { appDir = Extract(root); }
            catch (Exception ex)
            {
                Fail("Не удалось распаковать TuneKit в\n" + root + "\n\n" + ex.Message);
                return 1;
            }

            try { libDir = ExtractLib(root); } catch { } // без библиотеки TuneKit работает, только без встроенных датчиков

            string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(ps))
            {
                Fail("Не найден Windows PowerShell 5.1:\n" + ps + "\n\nОн входит в Windows 10/11. Включите его: «Компоненты Windows» → «Windows PowerShell 2.0/5.1».");
                return 1;
            }

            var sb = new StringBuilder("-NoProfile -ExecutionPolicy Bypass -STA -File \"" + Path.Combine(appDir, "TuneKit.ps1") + "\"");
            foreach (string a in args) sb.Append(' ').Append(Quote(a));

            var psi = new ProcessStartInfo(ps, sb.ToString())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = appDir
            };
            psi.EnvironmentVariables["TUNEKIT_TOOLS"] = Path.Combine(root, "tools");
            psi.EnvironmentVariables["TUNEKIT_EXE"] = Application.ExecutablePath;
            psi.EnvironmentVariables["TUNEKIT_VERSION"] = Version;
            if (libDir != null) psi.EnvironmentVariables["TUNEKIT_LIB"] = libDir;

            var err = new StringBuilder();
            DateTime started = DateTime.Now;
            int code;
            try
            {
                using (var p = new Process { StartInfo = psi })
                {
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) { if (err.Length < 20000) err.AppendLine(e.Data); } };
                    p.OutputDataReceived += (s, e) => { };
                    p.Start();
                    p.BeginErrorReadLine();
                    p.BeginOutputReadLine();
                    p.WaitForExit();
                    code = p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Fail("Не удалось запустить PowerShell:\n" + ex.Message);
                return 1;
            }

            // Окно TuneKit закрылось с ошибкой — показываем её, а не исчезаем молча.
            // Сообщения PowerShell всегда пишем в лог; окно с ошибкой — только если TuneKit
            // упал сразу при запуске (иначе это обычные предупреждения во время работы).
            string text = err.ToString().Trim();
            string log = Path.Combine(root, "last-run.log");
            try { File.WriteAllText(log, DateTime.Now + "  TuneKit " + Version + ", код выхода " + code + Environment.NewLine + text, new UTF8Encoding(true)); } catch { }
            if (text.Length > 0 && (DateTime.Now - started).TotalSeconds < 15)
            {
                if (text.Length > 1500) text = text.Substring(0, 1500) + " …";
                Fail("TuneKit не смог запуститься.\n\n" + text + "\n\nПолный текст: " + log);
            }
            return code;
        }

        static string Extract(string root)
        {
            var asm = Assembly.GetExecutingAssembly();
            var blobs = new Dictionary<string, byte[]>();
            using (var sha = SHA256.Create())
            {
                foreach (string f in Files)
                {
                    using (Stream s = asm.GetManifestResourceStream(f))
                    {
                        if (s == null) throw new FileNotFoundException("в exe нет файла " + f);
                        var ms = new MemoryStream(); s.CopyTo(ms);
                        byte[] b = ms.ToArray(); blobs[f] = b;
                        byte[] name = Encoding.UTF8.GetBytes(f);
                        sha.TransformBlock(name, 0, name.Length, null, 0);
                        sha.TransformBlock(b, 0, b.Length, null, 0);
                    }
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                string hash = BitConverter.ToString(sha.Hash).Replace("-", "").Substring(0, 12).ToLowerInvariant();
                string appRoot = Path.Combine(root, "app");
                string dir = Path.Combine(appRoot, hash);
                string done = Path.Combine(dir, ".ok");
                if (!File.Exists(done))
                {
                    Directory.CreateDirectory(dir);
                    foreach (var kv in blobs) File.WriteAllBytes(Path.Combine(dir, kv.Key), kv.Value);
                    File.WriteAllText(done, Version);
                }
                // старые версии больше не нужны
                try
                {
                    foreach (string d in Directory.GetDirectories(appRoot))
                        if (!string.Equals(Path.GetFileName(d), hash, StringComparison.OrdinalIgnoreCase))
                            try { Directory.Delete(d, true); } catch { }
                }
                catch { }
                Directory.CreateDirectory(Path.Combine(root, "tools"));
                try { ExtractBundledTool(asm, root, "ZenTimings", "ZenTimings.exe"); } catch { } // не страшно: TuneKit скачает сам
                return dir;
            }
        }

        // Библиотека встроенных датчиков (LibreHardwareMonitorLib, MPL-2.0 и её зависимости): ресурсы lib.zip и
        // lib.version. Распаковывается в lib\<версия>: старая копия может быть занята запущенным TuneKit.
        static string ExtractLib(string root)
        {
            var asm = Assembly.GetExecutingAssembly();
            string ver;
            using (Stream vs = asm.GetManifestResourceStream("lib.version"))
            {
                if (vs == null) return null;
                using (var r = new StreamReader(vs)) ver = r.ReadToEnd().Trim();
            }
            string libRoot = Path.Combine(root, "lib");
            string dir = Path.Combine(libRoot, ver);
            string done = Path.Combine(dir, ".ok");
            if (!File.Exists(done))
            {
                Directory.CreateDirectory(libRoot);
                string tmp = dir + ".tmp-" + Guid.NewGuid().ToString("N");
                string zip = tmp + ".zip";
                try
                {
                    using (Stream zs = asm.GetManifestResourceStream("lib.zip"))
                    using (var f = File.Create(zip)) zs.CopyTo(f);
                    ZipFile.ExtractToDirectory(zip, tmp);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.Move(tmp, dir);
                    File.WriteAllText(done, ver);
                }
                finally
                {
                    try { File.Delete(zip); } catch { }
                    try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                }
            }
            try
            {
                foreach (string d in Directory.GetDirectories(libRoot))
                    if (!string.Equals(Path.GetFileName(d), ver, StringComparison.OrdinalIgnoreCase))
                        try { Directory.Delete(d, true); } catch { }
            }
            catch { }
            return dir;
        }

        // Встроенные программы (сейчас ZenTimings, GPL-3) — распаковываются в tools\<имя>,
        // если там другой версии нет. Ресурсы: <имя>.zip и <имя>.version (кладёт build.ps1).
        static void ExtractBundledTool(Assembly asm, string root, string name, string exeName)
        {
            string ver;
            using (Stream vs = asm.GetManifestResourceStream(name + ".version"))
            {
                if (vs == null) return;
                using (var r = new StreamReader(vs)) ver = r.ReadToEnd().Trim();
            }
            string dest = Path.Combine(Path.Combine(root, "tools"), name);
            string mark = Path.Combine(dest, ".tunekit-bundled");
            if (File.Exists(Path.Combine(dest, exeName)) && File.Exists(mark) && File.ReadAllText(mark).Trim() == ver) return;
            if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName)).Length > 0) return; // запущен — файлы заняты
            string tmp = Path.Combine(Path.GetTempPath(), "TuneKit-" + Guid.NewGuid().ToString("N"));
            try
            {
                string zip = tmp + ".zip";
                using (Stream zs = asm.GetManifestResourceStream(name + ".zip"))
                using (var f = File.Create(zip)) zs.CopyTo(f);
                ZipFile.ExtractToDirectory(zip, tmp);
                File.Delete(zip);
                string[] found = Directory.GetFiles(tmp, exeName, SearchOption.AllDirectories);
                if (found.Length == 0) return;
                string srcDir = Path.GetDirectoryName(found[0]);
                foreach (string f in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
                {
                    string to = Path.Combine(dest, f.Substring(srcDir.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Copy(f, to, true);
                }
                File.WriteAllText(mark, ver);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
                try { File.Delete(tmp + ".zip"); } catch { }
            }
        }

        static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        static void Fail(string msg)
        {
            MessageBox.Show(msg, "TuneKit " + Version, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
