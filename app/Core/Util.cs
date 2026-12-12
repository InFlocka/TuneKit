using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace TuneKit
{
    /// <summary>Общие помощники: реестр, WMI, процессы, пути.</summary>
    public static class Util
    {
        public static readonly bool IsAdmin =
            new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        public static string DataDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TuneKit");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string LocalDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TuneKit");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string ToolsDir { get { string d = Path.Combine(LocalDir, "tools"); Directory.CreateDirectory(d); return d; } }

        // ---------- реестр ----------
        static RegistryKey Root(string path, out string sub)
        {
            int i = path.IndexOf('\\');
            string hive = i < 0 ? path : path.Substring(0, i);
            sub = i < 0 ? "" : path.Substring(i + 1);
            switch (hive.ToUpperInvariant().TrimEnd(':'))
            {
                case "HKLM": case "HKEY_LOCAL_MACHINE": return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                case "HKCU": case "HKEY_CURRENT_USER": return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
                case "HKCR": return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64);
                default: throw new ArgumentException("неизвестный раздел реестра: " + hive);
            }
        }

        public static object RegGet(string path, string name)
        {
            try
            {
                string sub; using (var r = Root(path, out sub)) using (var k = r.OpenSubKey(sub))
                    return k == null ? null : k.GetValue(name);
            }
            catch { return null; }
        }

        public static int? RegInt(string path, string name)
        {
            object v = RegGet(path, name);
            if (v == null) return null;
            try { return Convert.ToInt32(v); } catch { return null; }
        }

        public static bool RegExists(string path)
        {
            try { string sub; using (var r = Root(path, out sub)) using (var k = r.OpenSubKey(sub)) return k != null; }
            catch { return false; }
        }

        public static void RegSet(string path, string name, object value, RegistryValueKind kind)
        {
            string sub; using (var r = Root(path, out sub)) using (var k = r.CreateSubKey(sub, true))
                k.SetValue(name, value, kind);
        }

        public static void RegDelete(string path, string name)
        {
            try { string sub; using (var r = Root(path, out sub)) using (var k = r.OpenSubKey(sub, true)) if (k != null) k.DeleteValue(name, false); }
            catch { }
        }

        public static string[] RegSubKeys(string path)
        {
            try { string sub; using (var r = Root(path, out sub)) using (var k = r.OpenSubKey(sub)) return k == null ? new string[0] : k.GetSubKeyNames(); }
            catch { return new string[0]; }
        }

        // ---------- WMI ----------
        public static List<ManagementObject> Wmi(string query, string scope = @"root\cimv2")
        {
            var list = new List<ManagementObject>();
            try
            {
                using (var s = new ManagementObjectSearcher(scope, query))
                    foreach (ManagementObject o in s.Get()) list.Add(o);
            }
            catch { }
            return list;
        }

        public static string S(ManagementBaseObject o, string p)
        {
            try { object v = o[p]; return v == null ? "" : v.ToString().Trim(); } catch { return ""; }
        }

        public static long L(ManagementBaseObject o, string p)
        {
            try { object v = o[p]; return v == null ? 0 : Convert.ToInt64(v); } catch { return 0; }
        }

        public static DateTime? WmiDate(ManagementBaseObject o, string p)
        {
            try { string v = S(o, p); if (v.Length == 0) return null; return ManagementDateTimeConverter.ToDateTime(v); } catch { return null; }
        }

        // ---------- процессы ----------
        public static string Run(string exe, string args, int timeoutMs = 30000)
        {
            int code; return Run(exe, args, timeoutMs, out code);
        }

        public static string Run(string exe, string args, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = OemEncoding, StandardErrorEncoding = OemEncoding
                };
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return o; }
                    exitCode = p.ExitCode;
                    return o + err.Result;
                }
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Кодировка консольных программ Windows (powercfg, bcdedit, schtasks).</summary>
        public static Encoding OemEncoding
        {
            get
            {
                try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
                catch { return Encoding.Default; }
            }
        }

        public static string Sys32(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        public static int CountEvents(string log, string xpath)
        {
            try
            {
                var q = new System.Diagnostics.Eventing.Reader.EventLogQuery(log, System.Diagnostics.Eventing.Reader.PathType.LogName, xpath);
                int n = 0;
                using (var r = new System.Diagnostics.Eventing.Reader.EventLogReader(q))
                    for (var e = r.ReadEvent(); e != null; e = r.ReadEvent()) { n++; e.Dispose(); }
                return n;
            }
            catch { return 0; }
        }

        public static string OnOff(bool v) { return v ? "вкл" : "выкл"; }

        public static string F(double v, string fmt = "0") { return double.IsNaN(v) ? "—" : v.ToString(fmt, System.Globalization.CultureInfo.GetCultureInfo("ru-RU")); }
    }
}
