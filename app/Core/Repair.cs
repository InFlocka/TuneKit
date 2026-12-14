// «Ремонт Windows»: частые быстрые исправления. Только стандартные команды Windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;

namespace TuneKit
{
    public static class Repair
    {
        static string Run(string exe, string args)
        {
            string o = Util.Run(Util.Sys32(exe), args, 60000) ?? "";
            o = o.Trim();
            return "> " + exe + " " + args + (o.Length > 0 ? "\r\n" + (o.Length > 600 ? o.Substring(0, 600) + "…" : o) : "");
        }

        /// <summary>Очистить кэш DNS — безопасно, перезагрузка не нужна.</summary>
        public static string FlushDns() { return Run("ipconfig.exe", "/flushdns"); }

        /// <summary>Сброс сети: DNS, Winsock, TCP/IP. Нужна перезагрузка. Сбрасывает и вручную заданные IP-настройки.</summary>
        public static string ResetNetwork()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Run("ipconfig.exe", "/flushdns"));
            sb.AppendLine(Run("netsh.exe", "winsock reset"));
            sb.AppendLine(Run("netsh.exe", "int ip reset"));
            sb.AppendLine(Run("netsh.exe", "int ipv6 reset"));
            sb.AppendLine(Loc.T("Готово. Перезагрузите ПК, чтобы сброс сети вступил в силу."));
            return sb.ToString();
        }

        /// <summary>Перезапуск служб звука: помогает, когда пропал звук или микрофон.</summary>
        public static string RestartAudio()
        {
            var sb = new StringBuilder();
            foreach (string s in new[] { "Audiosrv", "AudioEndpointBuilder" })
                try
                {
                    using (var sc = new ServiceController(s))
                        if (sc.Status != ServiceControllerStatus.Stopped) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
                }
                catch (Exception ex) { sb.AppendLine(s + ": " + ex.Message); }
            foreach (string s in new[] { "AudioEndpointBuilder", "Audiosrv" })
                try
                {
                    using (var sc = new ServiceController(s)) { sc.Start(); sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15)); sb.AppendLine(s + Loc.T(": перезапущена")); }
                }
                catch (Exception ex) { sb.AppendLine(s + ": " + ex.Message); }
            return sb.ToString().Trim();
        }

        // ---------- устройства: перезапуск через pnputil (Windows 10 2004+ / 11)
        static List<string[]> Devices(string pnpClass, Func<string, bool> filter = null)
        {
            var L = new List<string[]>();
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT Name, PNPDeviceID, Present FROM Win32_PnPEntity WHERE PNPClass = '" + pnpClass + "'"))
                    foreach (System.Management.ManagementObject o in s.Get())
                    {
                        string id = Convert.ToString(o["PNPDeviceID"]), nm = Convert.ToString(o["Name"]);
                        if (string.IsNullOrEmpty(id) || id.StartsWith("SWD\\") || id.StartsWith("ROOT\\")) continue;   // только настоящие устройства
                        if (filter != null && !filter(nm)) continue;
                        if (o["Present"] is bool && !(bool)o["Present"]) continue;   // отключённые «призраки» не трогаем
                        L.Add(new[] { nm, id });
                    }
            }
            catch { }
            return L;
        }

        static string RestartDevices(List<string[]> devs, string none)
        {
            if (devs.Count == 0) return none;
            var sb = new StringBuilder();
            foreach (var d in devs)
            {
                int code;
                Util.Run(Util.Sys32("pnputil.exe"), "/restart-device \"" + d[1] + "\"", 60000, out code);
                sb.AppendLine(d[0] + ": " + (code == 0 || code == 3010 ? Loc.T("перезапущено") : Loc.T("не удалось (код ") + code + Loc.T("). На старых версиях Windows 10 перезапуск устройства не поддерживается — перезагрузите ПК.")));
            }
            return sb.ToString().Trim();
        }

        /// <summary>Перезапуск видеодрайвера: экран погаснет на пару секунд. Помогает при «чёрном экране», артефактах, зависшем драйвере.</summary>
        public static string RestartGpuDriver() { return RestartDevices(Devices("Display"), Loc.T("Видеокарта не найдена.")); }

        static void RestartService(string name, StringBuilder sb)
        {
            try
            {
                using (var sc = new ServiceController(name))
                {
                    if (sc.Status != ServiceControllerStatus.Stopped) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20)); }
                    sc.Start(); sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                    sb.AppendLine(name + Loc.T(": перезапущена"));
                }
            }
            catch (Exception ex) { sb.AppendLine(name + ": " + ex.Message); }
        }

        /// <summary>Wi-Fi: перезапуск службы WLAN и самого адаптера.</summary>
        public static string RepairWifi()
        {
            var wifi = Devices("Net", n => System.Text.RegularExpressions.Regex.IsMatch(n ?? "", "Wi-?Fi|Wireless|WLAN|802\\.11", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            if (wifi.Count == 0) return Loc.T("Wi-Fi адаптер не найден.");
            var sb = new StringBuilder();
            RestartService("WlanSvc", sb);
            sb.AppendLine(RestartDevices(wifi, ""));
            return sb.ToString().Trim();
        }

        /// <summary>Bluetooth: перезапуск службы поддержки Bluetooth и адаптера.</summary>
        public static string RepairBluetooth()
        {
            var bt = Devices("Bluetooth", n => !System.Text.RegularExpressions.Regex.IsMatch(n ?? "", "Enumerator|Перечислител|LE Generic|RFCOMM|Avrcp", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            if (bt.Count == 0) return Loc.T("Bluetooth-адаптер не найден.");
            var sb = new StringBuilder();
            RestartService("bthserv", sb);
            sb.AppendLine(RestartDevices(bt.Take(3).ToList(), ""));
            return sb.ToString().Trim();
        }

        /// <summary>Печать: остановить диспетчер печати, очистить зависшую очередь, запустить снова.</summary>
        public static string RepairPrint()
        {
            var sb = new StringBuilder();
            try { using (var sc = new ServiceController("Spooler")) if (sc.Status != ServiceControllerStatus.Stopped) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20)); } }
            catch (Exception ex) { sb.AppendLine("Spooler: " + ex.Message); }
            int n = 0;
            try { foreach (var f in new DirectoryInfo(Path.Combine(Environment.SystemDirectory, @"spool\PRINTERS")).GetFiles()) try { f.Delete(); n++; } catch { } } catch { }
            sb.AppendLine(Loc.F("Удалено зависших заданий печати: {0}", n));
            try
            {
                Util.Run(Util.Sys32("sc.exe"), "config Spooler start= auto", 10000);
                using (var sc = new ServiceController("Spooler")) { sc.Start(); sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20)); }
                sb.AppendLine(Loc.T("Диспетчер печати запущен."));
            }
            catch (Exception ex) { sb.AppendLine("Spooler: " + ex.Message); }
            return sb.ToString().Trim();
        }

        /// <summary>Счётчики производительности: пересобрать (нужны TuneKit для загрузки ядер, диска и сети).</summary>
        public static string RebuildPerfCounters()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Run("lodctr.exe", "/R"));
            string wow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SysWOW64\lodctr.exe");
            if (File.Exists(wow)) { string o = Util.Run(wow, "/R", 60000) ?? ""; sb.AppendLine("> SysWOW64\\lodctr.exe /R" + (o.Trim().Length > 0 ? "\r\n" + o.Trim() : "")); }
            sb.AppendLine(Run("winmgmt.exe", "/resyncperf"));
            sb.AppendLine(Loc.T("Готово. Перезапустите TuneKit, чтобы датчики перечитали счётчики."));
            return sb.ToString().Trim();
        }

        static IEnumerable<string> ShaderDirs()
        {
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string lowLocal = Path.Combine(Path.GetDirectoryName(la), "LocalLow");
            return new[] {
                Path.Combine(la, "D3DSCache"),
                Path.Combine(la, "NVIDIA", "DXCache"), Path.Combine(la, "NVIDIA", "GLCache"),
                Path.Combine(lowLocal, "NVIDIA", "PerDriverVersion", "DXCache"),
                Path.Combine(la, "AMD", "DxCache"), Path.Combine(la, "AMD", "DxcCache"), Path.Combine(la, "AMD", "VkCache"), Path.Combine(la, "AMD", "GLCache"),
                Path.Combine(lowLocal, "Intel", "ShaderCache") }.Where(Directory.Exists);
        }

        /// <summary>Размер кэша шейдеров, МБ.</summary>
        public static double ShaderCacheMB()
        {
            long b = 0;
            foreach (var d in ShaderDirs())
                try { foreach (var f in new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories)) try { b += f.Length; } catch { } } catch { }
            return b / 1048576.0;
        }

        /// <summary>Очистить кэш шейдеров DirectX/NVIDIA/AMD/Intel. Занятые файлы пропускаются.</summary>
        public static string ClearShaderCache()
        {
            long b = 0; int n = 0, busy = 0;
            foreach (var d in ShaderDirs())
                try
                {
                    foreach (var f in new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).ToList())
                        try { long l = f.Length; f.Delete(); b += l; n++; } catch { busy++; }
                }
                catch { }
            return Loc.F("Кэш шейдеров очищен: файлов {0}, {1} МБ. Пропущено занятых: {2} (закройте игры и повторите, если нужно). Первые запуски игр будут чуть дольше — кэш соберётся заново.", n, (b / 1048576.0).ToString("0", Loc.Culture), busy);
        }
    }
}
