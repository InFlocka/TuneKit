using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;

namespace TuneKit
{
    public static class App
    {
        public const string Version = "2.3.0";
        public static Mutex Single;

        [STAThread]
        public static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbedded;
            try { Directory.CreateDirectory(Util.DataDir); Directory.CreateDirectory(Util.LocalDir); Directory.CreateDirectory(Util.ToolsDir); } catch { }
            // язык интерфейса: из настроек (по умолчанию английский); самопроверка — русский или --lang xx
            int li = Array.IndexOf(args, "--lang");
            if (li >= 0 && li + 1 < args.Length) Loc.Set(args[li + 1]);   // на один запуск, в настройки не пишется
            else if (Array.IndexOf(args, "--selftest") >= 0) Loc.Set("ru");
            else Loc.Set(Settings.Load().Language);
            // самопроверка без окна работает и тогда, когда TuneKit уже открыт
            if (Array.IndexOf(args, "--selftest") >= 0) return SelfTest.Run(args);
            // --revert-all: без окна вернуть все изменения TuneKit (вызывает удаление программы)
            if (Array.IndexOf(args, "--revert-all") >= 0)
            {
                string r;
                try { r = ChangeSet.UndoAll(); } catch (Exception ex) { r = ex.Message; }
                try { File.AppendAllText(Path.Combine(Util.DataDir, "revert-all.log"), DateTime.Now + "  " + r + "\r\n"); } catch { }
                return 0;
            }
            // тот же мьютекс, что у прежнего TuneKit: установщик закрывает/ждёт программу по нему
            bool created;
            Single = new Mutex(true, "TuneKitLauncher", out created);
            if (!created && Array.IndexOf(args, "--relaunch") < 0)
            {
                WinApi.ActivateExisting();
                return 0;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) =>
            {
                try { File.AppendAllText(Path.Combine(Util.LocalDir, "error.log"), DateTime.Now + "  " + e.Exception + "\r\n\r\n"); } catch { }
                MessageBox.Show(e.Exception.Message, "TuneKit " + Version, MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            return app.Run(new MainWindow());
        }

        // библиотеки датчиков встроены в exe ресурсами lib.<имя>.dll
        static Assembly ResolveEmbedded(object sender, ResolveEventArgs e)
        {
            string name = new AssemblyName(e.Name).Name + ".dll";
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("lib." + name))
            {
                if (s == null) return null;
                var b = new byte[s.Length]; int o = 0;
                while (o < b.Length) { int r = s.Read(b, o, b.Length - o); if (r <= 0) break; o += r; }
                return Assembly.Load(b);
            }
        }
    }
}
