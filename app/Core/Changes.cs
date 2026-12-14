using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace TuneKit
{
    /// <summary>Запись резервной копии (формат совместим с backup-*.json прежних версий TuneKit).</summary>
    public class BackupItem
    {
        public string Type { get; set; }      // reg / power / task / hibernate / lastaccess
        public string Path { get; set; }
        public string Name { get; set; }
        public bool Existed { get; set; }
        public string Kind { get; set; }
        public object Value { get; set; }
        public string Guid { get; set; }
        public bool Was { get; set; }
        /// <summary>К какому пункту относится запись (русское название) — для отката одного пункта.</summary>
        public string Item { get; set; }
    }

    /// <summary>
    /// Применение изменений с резервной копией. В режиме DryRun ничего не меняет, только считает,
    /// что ещё отличается от нужного (так TuneKit понимает, какие пункты «уже сделаны»).
    /// </summary>
    public class ChangeSet
    {
        public bool DryRun;
        public List<string> Diff = new List<string>();
        public List<BackupItem> Backup = new List<BackupItem>();
        /// <summary>Пункт, который сейчас применяется: каждая запись копии помечается им.</summary>
        public string CurrentItem;
        public void Add(BackupItem b) { b.Item = CurrentItem; Backup.Add(b); }
        /// <summary>Стабильный ключ пункта: русское название без счётчиков «(N шт.)».</summary>
        public static string ItemKey(string title) { return System.Text.RegularExpressions.Regex.Replace(Loc.BackDeep(title ?? ""), @"\s*\(\d+ шт\.\)", "").Trim(); }

        public static readonly string[] NeverTouchServices = {
            "Audiosrv","AudioEndpointBuilder","PlugPlay","Power","ProfSvc","Themes","UserManager","Winmgmt","RpcSs","DcomLaunch",
            "wuauserv","BITS","CryptSvc","TrustedInstaller","UsoSvc","WaaSMedicSvc","DoSvc",
            "WinDefend","WdNisSvc","Sense","mpssvc","SecurityHealthService","wscsvc","BFE",
            "Dhcp","Dnscache","NlaSvc","nsi","LanmanWorkstation","WlanSvc","bthserv","BluetoothUserService",
            "hidserv","DeviceInstall","DsmSvc","StorSvc","EventLog","Schedule","SENS","ShellHWDetection","SystemEventsBroker","TimeBrokerSvc",
            "WpnService","WpnUserService","StateRepository","AppXSvc","ClipSVC","LicenseManager","InstallService","camsvc",
            "TextInputManagementService","TabletInputService","MsKeyboardFilter",
            "RtkAudUService","NVDisplay.ContainerLocalSystem","AMD External Events Utility","igfxCUIService",
            "PcaSvc","serial","serenum","usbser","ftdibus","ftser2k","SysMain","WSearch","WbioSrv",
            "XblAuthManager","XblGameSave","XboxNetApiSvc","XboxGipSvc","GameInputSvc","GamingServices","GamingServicesNet",
            "SharedAccess","FrameServer","CDPSvc","BcastDVRUserService" };

        static bool RegEqual(object cur, object want)
        {
            if (cur == null) return false;
            if (want is byte[] || cur is byte[])
            {
                var a = cur as byte[]; var b = want as byte[];
                return a != null && b != null && a.SequenceEqual(b);
            }
            if (want is string) return cur.ToString() == (string)want;
            try { return (Convert.ToInt64(cur) & 0xffffffffL) == (Convert.ToInt64(want) & 0xffffffffL); }
            catch { return cur.ToString() == want.ToString(); }
        }

        static string Show(object v)
        {
            if (v == null) return Loc.T("нет");
            var b = v as byte[]; if (b != null) return string.Join(",", b);
            return v.ToString();
        }

        public void SetReg(string path, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord)
        {
            object cur = Util.RegGet(path, name);
            if (DryRun)
            {
                if (!RegEqual(cur, value)) Diff.Add(path.Substring(path.LastIndexOf('\\') + 1) + "\\" + name + " = " + Show(cur) + " → " + Show(value));
                return;
            }
            BackupReg(path, name);
            if (kind == RegistryValueKind.DWord && !(value is int)) value = unchecked((int)Convert.ToUInt32(value));
            Util.RegSet(path, name, value, kind);
        }

        void BackupReg(string path, string name)
        {
            var bi = new BackupItem { Type = "reg", Path = path, Name = name };
            try
            {
                string hive = path.Split('\\')[0].TrimEnd(':').ToUpperInvariant();
                using (var root = RegistryKey.OpenBaseKey(hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = root.OpenSubKey(path.Substring(path.IndexOf('\\') + 1)))
                    if (k != null && k.GetValueNames().Contains(name))
                    {
                        bi.Existed = true; bi.Kind = k.GetValueKind(name).ToString();
                        object v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        bi.Value = v is byte[] ? Convert.ToBase64String((byte[])v) : v is string[] ? string.Join("\n", (string[])v) : v;
                    }
            }
            catch { }
            Add(bi);
        }

        /// <summary>Тип запуска службы: 4 — отключена, 3 — вручную (только для автоматических).</summary>
        public bool SetServiceStart(string name, int start)
        {
            if (NeverTouchServices.Contains(name)) return false;
            string p = @"HKLM\SYSTEM\CurrentControlSet\Services\" + name;
            if (!Util.RegExists(p)) return false;
            int? cur = Util.RegInt(p, "Start");
            if (start == 3 && cur != 2) return false;
            if (cur == start) return false;
            if (DryRun) { Diff.Add(Loc.T("служба ") + name); return true; }
            SetReg(p, "Start", start);
            if (start == 4) { try { using (var sc = new ServiceController(name)) if (sc.Status != ServiceControllerStatus.Stopped) sc.Stop(); } catch { } }
            return true;
        }

        public bool DisableTask(string folder, string name)
        {
            bool? en = Tasks.IsEnabled(folder, name);
            if (en != true) return false;
            if (DryRun) { Diff.Add(Loc.T("задача ") + name); return true; }
            Tasks.SetEnabled(folder, name, false);
            Add(new BackupItem { Type = "task", Path = folder, Name = name });
            return true;
        }

        /// <summary>Включить задачу планировщика (обратное к DisableTask; откат снова выключит).</summary>
        public bool EnableTask(string folder, string name)
        {
            bool? en = Tasks.IsEnabled(folder, name);
            if (en != false) return false;
            if (DryRun) { Diff.Add(Loc.T("задача ") + name); return true; }
            Tasks.SetEnabled(folder, name, true);
            Add(new BackupItem { Type = "taskon", Path = folder, Name = name });
            return true;
        }

        /// <summary>Вернуть службе рабочий тип запуска и запустить её (для служб, которые нельзя отключать).</summary>
        public bool RestoreService(string name, int start)
        {
            string p = @"HKLM\SYSTEM\CurrentControlSet\Services\" + name;
            if (!Util.RegExists(p)) return false;
            int? cur = Util.RegInt(p, "Start");
            if (cur != 4) return false;
            if (DryRun) { Diff.Add(Loc.T("служба ") + name); return true; }
            SetReg(p, "Start", start);
            try { using (var sc = new ServiceController(name)) if (sc.Status == ServiceControllerStatus.Stopped && start <= 2) sc.Start(); } catch { }
            return true;
        }

        public void SetPowerPlan(string current, string target)
        {
            if (DryRun) { if (current != target) Diff.Add(Loc.T("план питания")); return; }
            Add(new BackupItem { Type = "power", Guid = current });
            int code;
            Util.Run(Util.Sys32("powercfg.exe"), "/setactive " + target, 10000, out code);
            if (code != 0) { Util.Run(Util.Sys32("powercfg.exe"), "-duplicatescheme " + target, 10000); Util.Run(Util.Sys32("powercfg.exe"), "/setactive " + target, 10000); }
        }

        public string Save()
        {
            string f = System.IO.Path.Combine(Util.DataDir, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
            File.WriteAllText(f, new JavaScriptSerializer().Serialize(Backup), new System.Text.UTF8Encoding(true));
            return f;
        }

        static FileInfo[] BackupFiles()
        {
            try { return new DirectoryInfo(Util.DataDir).GetFiles("backup-*.json").OrderByDescending(x => x.Name).ToArray(); }
            catch { return new FileInfo[0]; }
        }

        /// <summary>Сколько резервных копий ещё не откачено.</summary>
        public static int BackupCount() { return BackupFiles().Length; }

        public static string UndoLast()
        {
            var f = BackupFiles().FirstOrDefault();
            if (f == null) return Loc.T("Резервных копий нет — откатывать нечего.");
            int n = UndoFile(f);
            return Loc.T("Откат выполнен: возвращено значений — ") + n + Loc.T(" (копия ") + f.Name + Loc.T("). Перезагрузите ПК.");
        }

        /// <summary>Откатить ВСЕ изменения TuneKit: копии от новой к старой, поэтому в конце остаются самые первые (исходные) значения.</summary>
        public static string UndoAll()
        {
            var files = BackupFiles();
            if (files.Length == 0) return Loc.T("Резервных копий нет — откатывать нечего.");
            int n = 0;
            foreach (var f in files) n += UndoFile(f);
            return Loc.F("Откачены все изменения TuneKit: копий — {0}, возвращено значений — {1}. Перезагрузите ПК.", files.Length, n);
        }

        static int UndoFile(FileInfo f)
        {
            var items = ReadFile(f);
            items.Reverse();
            int n = 0;
            foreach (var b in items) if (RestoreEntry(b)) n++;
            try { File.Move(f.FullName, System.IO.Path.Combine(f.DirectoryName, f.Name.Replace("backup-", "undone-"))); } catch { }
            return n;
        }

        static List<Dictionary<string, object>> ReadFile(FileInfo f)
        {
            string json = File.ReadAllText(f.FullName).TrimStart('\uFEFF');
            return new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(json.TrimStart().StartsWith("{") ? "[" + json + "]" : json);
        }

        static string ItemOf(Dictionary<string, object> b) { object v; return b.TryGetValue("Item", out v) && v != null ? v.ToString() : null; }

        /// <summary>Пункты, у которых есть неоткаченные изменения TuneKit.</summary>
        public static HashSet<string> BackedItems()
        {
            var set = new HashSet<string>();
            foreach (var f in BackupFiles()) try { foreach (var b in ReadFile(f)) { var it = ItemOf(b); if (it != null) set.Add(it); } } catch { }
            return set;
        }

        /// <summary>Откатить один пункт: его записи из всех копий, от новой к старой (в итоге — исходное значение).</summary>
        public static int UndoItem(string key)
        {
            int n = 0;
            foreach (var f in BackupFiles())
            {
                List<Dictionary<string, object>> items;
                try { items = ReadFile(f); } catch { continue; }
                var mine = items.Where(b => ItemOf(b) == key).ToList();
                if (mine.Count == 0) continue;
                mine.Reverse();
                foreach (var b in mine) if (RestoreEntry(b)) n++;
                var rest = items.Where(b => ItemOf(b) != key).ToList();
                try
                {
                    if (rest.Count == 0) File.Move(f.FullName, System.IO.Path.Combine(f.DirectoryName, f.Name.Replace("backup-", "undone-")));
                    else File.WriteAllText(f.FullName, new JavaScriptSerializer().Serialize(rest), new System.Text.UTF8Encoding(true));
                }
                catch { }
            }
            return n;
        }

        static bool RestoreEntry(Dictionary<string, object> b)
        {
            {
                Func<string, string> g = k => b.ContainsKey(k) && b[k] != null ? b[k].ToString() : null;
                string type = g("Type");
                try
                {
                    switch (type)
                    {
                        case "power": Util.Run(Util.Sys32("powercfg.exe"), "/setactive " + g("Guid"), 10000); break;
                        case "task": Tasks.SetEnabled(g("Path"), g("Name"), true); break;
                        case "taskon": Tasks.SetEnabled(g("Path"), g("Name"), false); break;
                        case "hibernate": if (g("Was") == "True") Util.Run(Util.Sys32("powercfg.exe"), "/hibernate on", 20000); break;
                        case "lastaccess": Util.Run(Util.Sys32("fsutil.exe"), "behavior set disablelastaccess " + g("Value"), 10000); break;
                        default:
                            string path = g("Path"), name = g("Name");
                            if (g("Existed") == "True")
                            {
                                var kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), g("Kind"));
                                object v = b["Value"];
                                if (kind == RegistryValueKind.Binary) v = Convert.FromBase64String(v.ToString());
                                else if (kind == RegistryValueKind.DWord) v = unchecked((int)Convert.ToInt64(v));
                                else if (kind == RegistryValueKind.QWord) v = Convert.ToInt64(v);
                                else if (kind == RegistryValueKind.MultiString) v = v.ToString().Split('\n');
                                else v = v.ToString();
                                Util.RegSet(path, name, v, kind);
                            }
                            else Util.RegDelete(path, name);
                            break;
                    }
                    return true;
                }
                catch { return false; }
            }
        }

        public string RestorePoint(string what)
        {
            try
            {
                try { using (var sr = new ManagementClass(@"\\.\root\default", "SystemRestore", null)) sr.InvokeMethod("Enable", new object[] { Path.GetPathRoot(Environment.SystemDirectory) }); } catch { }
                SetReg(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency", 0);
                using (var sr = new ManagementClass(@"\\.\root\default", "SystemRestore", null))
                {
                    var inp = sr.GetMethodParameters("CreateRestorePoint");
                    inp["Description"] = Loc.T("TuneKit — перед: ") + what; inp["RestorePointType"] = 12; inp["EventType"] = 100;
                    var r = sr.InvokeMethod("CreateRestorePoint", inp, null);
                    uint code = Convert.ToUInt32(r["ReturnValue"]);
                    if (code != 0) throw new Exception(Loc.T("код ") + code);
                }
                return Loc.T("Создана точка восстановления Windows.");
            }
            catch (Exception ex) { return Loc.T("Точку восстановления создать не удалось (") + ex.Message + Loc.T("). Резервная копия значений всё равно сохраняется."); }
        }
    }

    /// <summary>Планировщик заданий Windows через COM (Schedule.Service).</summary>
    public static class Tasks
    {
        static dynamic Service()
        {
            dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            s.Connect();
            return s;
        }

        public static bool? IsEnabled(string folder, string name)
        {
            try { dynamic t = Service().GetFolder(folder.TrimEnd('\\').Length == 0 ? "\\" : folder.TrimEnd('\\')).GetTask(name); return (bool)t.Enabled; }
            catch { return null; }
        }

        public static void SetEnabled(string folder, string name, bool on)
        {
            dynamic t = Service().GetFolder(folder.TrimEnd('\\').Length == 0 ? "\\" : folder.TrimEnd('\\')).GetTask(name);
            t.Enabled = on;
        }

        /// <summary>Все задания: (папка с завершающим \, имя, включено).</summary>
        public static List<Tuple<string, string, bool>> All()
        {
            var r = new List<Tuple<string, string, bool>>();
            try { Walk(Service().GetFolder("\\"), r); } catch { }
            return r;
        }

        static void Walk(dynamic f, List<Tuple<string, string, bool>> r)
        {
            string path = (string)f.Path; if (!path.EndsWith("\\")) path += "\\";
            try { foreach (dynamic t in f.GetTasks(1)) r.Add(Tuple.Create(path, (string)t.Name, (bool)t.Enabled)); } catch { }
            try { foreach (dynamic sub in f.GetFolders(0)) Walk(sub, r); } catch { }
        }
    }
}
