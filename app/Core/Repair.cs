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
