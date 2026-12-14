using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

namespace TuneKit
{
    public class CpuFamily
    {
        public string Gen = "unknown";   // Zen, Zen+, Zen2..Zen5, Ryzen, Intel, unknown
        public bool X3D, Tdp65, Mobile;
        public string Model = "";
        public bool IsZen { get { return Gen.StartsWith("Zen"); } }
        public bool PboCapable { get { return Gen == "Zen2" || Gen == "Zen3" || Gen == "Zen4" || Gen == "Zen5"; } }
        public int IntelGen;             // 12, 13, 14 … для Core iX-NNNNN

        public static CpuFamily Detect(string name)
        {
            var f = new CpuFamily();
            Match m = Regex.Match(name, @"Ryzen\s+\d+\s+(PRO\s+)?(\d{4})(\w*)");
            if (m.Success)
            {
                int num = int.Parse(m.Groups[2].Value); string suf = m.Groups[3].Value;
                f.Model = num + suf;
                f.X3D = suf.Contains("X3D");
                switch (num / 1000)
                {
                    case 1: f.Gen = "Zen"; break;
                    case 2: f.Gen = "Zen+"; break;
                    case 3: case 4: f.Gen = "Zen2"; break;
                    case 5: f.Gen = "Zen3"; break;
                    case 7: case 8: f.Gen = "Zen4"; break;
                    case 9: f.Gen = "Zen5"; break;
                    default: f.Gen = "Ryzen"; break;
                }
                if (Regex.IsMatch(suf, "^(H|HS|HX|U|HX3D)$")) f.Mobile = true;
                f.Tdp65 = !f.X3D && (suf == "" || suf == "G" || new[] { "3600X", "5600X", "5700X", "9600X", "9700X" }.Contains(f.Model));
                return f;
            }
            m = Regex.Match(name, @"Core\(TM\)\s+i\d-(\d{4,5})(\w*)");
            if (m.Success)
            {
                f.Gen = "Intel"; f.Model = m.Groups[1].Value + m.Groups[2].Value;
                string n = m.Groups[1].Value;
                f.IntelGen = n.Length == 5 ? int.Parse(n.Substring(0, 2)) : int.Parse(n.Substring(0, 1));
                if (Regex.IsMatch(m.Groups[2].Value, "^(H|HK|HX|U|P|G\\d)")) f.Mobile = true;
                return f;
            }
            m = Regex.Match(name, @"Core\(TM\)\s+Ultra\s+\d\s+(\d{3})(\w*)");
            if (m.Success) { f.Gen = "Intel"; f.Model = m.Groups[1].Value + m.Groups[2].Value; f.Mobile = Regex.IsMatch(m.Groups[2].Value, "^(H|U|V)"); return f; }
            if (name.Contains("Intel")) f.Gen = "Intel";
            return f;
        }
    }

    public class RamModule { public string Slot, Vendor, Part; public int GB, Speed, Configured, Type; }
    public class GpuInfo { public string Name, Driver; public int VramMB; }
    public class DiskInfo { public string Name, Bus, Media, Health; public int GB; public int? Wear, Temp, Hours, Spare; public long? ReadErr, WriteErr; public double? WrittenTB; }
    public class VolumeInfo { public string Letter; public int SizeGB, FreeGB, FreePct; }
    public class PowerPlan { public string Guid, Name; }

    public class IrqDevice
    {
        public string Role, Name, Id, Base;
        public int? Policy, Msi;
        public int[] Cpus = new int[0];
        /// <summary>Для USB-контроллера: что к нему подключено (название устройства + что это: мышь, клавиатура…).</summary>
        public List<UsbAttached> Attached = new List<UsbAttached>();
        public bool HasKind(string k) { return Attached.Any(a => a.Kinds.Contains(k)); }
    }

    public class UsbAttached { public string Name; public List<string> Kinds = new List<string>(); }

    /// <summary>Снимок системы: процессор, плата/BIOS, память, видеокарта, диски, настройки Windows.</summary>
    public class SystemInfo
    {
        public string CpuName = "", CpuVendor = "";
        public int Cores, Threads, Tpc = 1, BaseMHz;
        public int[] CoreOf = new int[0];
        public int[] EffClass = new int[0];   // класс ядра у гибридных Intel: больший = P-ядро
        public bool Hybrid, Laptop;
        public CpuFamily Family = new CpuFamily();

        public string BoardVendor = "", BoardModel = "", BiosVersion = "", BoardBrand = "Other";
        public DateTime? BiosDate;

        public List<RamModule> RamModules = new List<RamModule>();
        public int RamGB, RamNow;
        public string RamType = "DDR?";
        public int? RamRated;
        public bool? XmpOn;

        public List<GpuInfo> Gpus = new List<GpuInfo>();
        public string GpuName = "", GpuDriver = "";
        public int GpuVramMB;
        public bool? ReBar;
        public string GpuVendor { get { return Regex.IsMatch(GpuName, "NVIDIA|GeForce|RTX|GTX", RegexOptions.IgnoreCase) ? "NVIDIA" : Regex.IsMatch(GpuName, "Radeon|AMD", RegexOptions.IgnoreCase) ? "AMD" : Regex.IsMatch(GpuName, "Intel|Arc", RegexOptions.IgnoreCase) ? "Intel" : "?"; } }

        public List<DiskInfo> Disks = new List<DiskInfo>();
        public List<VolumeInfo> Volumes = new List<VolumeInfo>();

        public string Os = "";
        public int OsBuild;
        public double FreeRamGB;
        public DateTime? LastBoot;
        public string PowerGuid = "", PowerName = "";
        public List<PowerPlan> PowerPlans = new List<PowerPlan>();
        public int? HAGS, GameMode, GameDVR, AppCapture;
        public bool VBS, HVCI;
        /// <summary>Для античитов (Vanguard, FACEIT, EAC, BattlEye): Secure Boot, TPM 2.0, тестовый режим и отладка ядра.</summary>
        public bool? SecureBoot, Tpm2;
        public bool TestSigning, KernelDebug;
        /// <summary>Устройства с ошибкой в диспетчере устройств: имя, код ошибки.</summary>
        public List<string[]> BadDevices = new List<string[]>();
        public int Whea, KP41, Unexpected, AppCrash;
        public List<IrqDevice> Irq = new List<IrqDevice>();
        public DateTime ScannedAt;

        public bool IsAmd { get { return CpuVendor == "AMD"; } }
        public bool Desktop { get { return !Laptop && !Family.Mobile; } }

        // ------------------------------------------------------------------
        public static SystemInfo Scan(Action<string> progress = null)
        {
            Action<string> P = progress ?? (s => { });
            var i = new SystemInfo();
            P(Loc.T("процессор"));
            var cpus = Util.Wmi("SELECT Name,Manufacturer,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed FROM Win32_Processor");
            if (cpus.Count > 0)
            {
                var c = cpus[0];
                i.CpuName = Regex.Replace(Util.S(c, "Name"), @"\s+", " ");
                i.Cores = (int)cpus.Sum(x => Util.L(x, "NumberOfCores"));
                i.Threads = (int)cpus.Sum(x => Util.L(x, "NumberOfLogicalProcessors"));
                string man = Util.S(c, "Manufacturer");
                i.CpuVendor = man.Contains("AMD") ? "AMD" : man.Contains("Intel") ? "Intel" : man;
                i.BaseMHz = (int)Util.L(c, "MaxClockSpeed");
            }
            i.Tpc = Math.Max(1, i.Threads / Math.Max(1, i.Cores));
            try
            {
                var topo = new SensorMonitor(0);
                i.CoreOf = topo.CoreOf; i.EffClass = topo.EffClass; i.Hybrid = topo.Hybrid;
                if (topo.Threads > i.Threads) i.Threads = topo.Threads;
            }
            catch { }
            int[] lapCh = { 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 };
            foreach (var e in Util.Wmi("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
            {
                try { foreach (ushort t in (ushort[])e["ChassisTypes"]) if (lapCh.Contains(t)) i.Laptop = true; } catch { }
            }
            if (Util.Wmi("SELECT Name FROM Win32_Battery").Count > 0) i.Laptop = true;
            i.Family = CpuFamily.Detect(i.CpuName);

            P(Loc.T("плата и BIOS"));
            foreach (var b in Util.Wmi("SELECT Manufacturer,Product FROM Win32_BaseBoard")) { i.BoardVendor = Util.S(b, "Manufacturer"); i.BoardModel = Util.S(b, "Product"); break; }
            foreach (var b in Util.Wmi("SELECT SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS")) { i.BiosVersion = Util.S(b, "SMBIOSBIOSVersion"); i.BiosDate = Util.WmiDate(b, "ReleaseDate"); break; }
            string bv = i.BoardVendor;
            i.BoardBrand = Regex.IsMatch(bv, "Micro-Star|MSI", RegexOptions.IgnoreCase) ? "MSI"
                : Regex.IsMatch(bv, "ASUS", RegexOptions.IgnoreCase) ? "ASUS"
                : Regex.IsMatch(bv, "Gigabyte", RegexOptions.IgnoreCase) ? "Gigabyte"
                : Regex.IsMatch(bv, "ASRock", RegexOptions.IgnoreCase) ? "ASRock" : "Other";

            P(Loc.T("память"));
            long cap = 0;
            foreach (var m in Util.Wmi("SELECT BankLabel,DeviceLocator,Manufacturer,PartNumber,Capacity,Speed,ConfiguredClockSpeed,SMBIOSMemoryType FROM Win32_PhysicalMemory"))
            {
                string part = Util.S(m, "PartNumber"), ven = Util.S(m, "Manufacturer");
                if (ven.Length == 0 || Regex.IsMatch(ven, "Unknown|^0+$|Undefined")) ven = VendorFromPart(part);
                long c = Util.L(m, "Capacity"); cap += c;
                i.RamModules.Add(new RamModule
                {
                    Slot = (Util.S(m, "BankLabel") + " " + Util.S(m, "DeviceLocator")).Trim(), Vendor = ven, Part = part,
                    GB = (int)Math.Round(c / 1073741824.0), Speed = (int)Util.L(m, "Speed"),
                    Configured = (int)Util.L(m, "ConfiguredClockSpeed"), Type = (int)Util.L(m, "SMBIOSMemoryType")
                });
            }
            i.RamGB = (int)(cap / 1073741824L);
            int t0 = i.RamModules.Count > 0 ? i.RamModules[0].Type : 0;
            i.RamType = t0 == 34 ? "DDR5" : t0 == 35 ? "LPDDR5" : t0 == 26 ? "DDR4" : t0 == 30 ? "LPDDR4" : t0 == 24 ? "DDR3" : t0 == 29 ? "LPDDR3" : "DDR?";
            foreach (var m in i.RamModules) { int? r = RatedSpeed(m.Part); if (r.HasValue) { i.RamRated = r; break; } }
            int cfg = i.RamModules.Count > 0 ? i.RamModules.Min(x => x.Configured) : 0;
            if (i.RamRated.HasValue && Math.Abs(cfg * 2 - i.RamRated.Value) < 150) cfg *= 2;
            i.RamNow = cfg;
            if (i.RamRated.HasValue) i.XmpOn = i.RamNow >= i.RamRated.Value - 100;

            P(Loc.T("видеокарта"));
            var vramOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            const string gpuClass = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            foreach (string sk in Util.RegSubKeys(gpuClass))
            {
                string p = gpuClass + "\\" + sk;
                object desc = Util.RegGet(p, "DriverDesc");
                object q = Util.RegGet(p, "HardwareInformation.qwMemorySize");
                double bytes = 0;
                if (q is long) bytes = (long)q;
                else
                {
                    object q2 = Util.RegGet(p, "HardwareInformation.MemorySize");
                    if (q2 is byte[] && ((byte[])q2).Length >= 4) bytes = BitConverter.ToUInt32((byte[])q2, 0);
                    else if (q2 is int) bytes = (uint)(int)q2;
                }
                if (desc != null && bytes > 0) vramOf[desc.ToString()] = (int)(bytes / 1048576);
            }
            foreach (var v in Util.Wmi("SELECT Name,DriverVersion,PNPDeviceID FROM Win32_VideoController"))
            {
                if (!Util.S(v, "PNPDeviceID").StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) continue;
                string n = Util.S(v, "Name"); int vr; vramOf.TryGetValue(n, out vr);
                i.Gpus.Add(new GpuInfo { Name = n, Driver = Util.S(v, "DriverVersion"), VramMB = vr });
            }
            var main = i.Gpus.OrderByDescending(g => g.VramMB).FirstOrDefault();
            if (main != null) { i.GpuName = main.Name; i.GpuVramMB = main.VramMB; i.GpuDriver = main.Driver; }
            string smi = new[] { Util.Sys32("nvidia-smi.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvidia-smi.exe") }.FirstOrDefault(File.Exists);
            if (smi != null)
            {
                try
                {
                    string q = Util.Run(smi, "--query-gpu=name,memory.total,driver_version --format=csv,noheader,nounits", 15000).Split('\n')[0];
                    string[] pp = q.Split(',');
                    if (pp.Length >= 3) { i.GpuName = pp[0].Trim(); int vm; if (int.TryParse(pp[1].Trim(), out vm)) i.GpuVramMB = vm; i.GpuDriver = pp[2].Trim(); }
                    string[] mq = Util.Run(smi, "-q -d MEMORY", 15000).Split('\n');
                    for (int k = 0; k < mq.Length - 1; k++)
                        if (mq[k].Contains("BAR1 Memory Usage"))
                        {
                            Match mm = Regex.Match(mq[k + 1], @":\s*(\d+)\s*MiB");
                            if (mm.Success) i.ReBar = int.Parse(mm.Groups[1].Value) > 512;
                            break;
                        }
                }
                catch { }
            }

            P(Loc.T("диски"));
            foreach (var d in Util.Wmi("SELECT * FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
            {
                var di = new DiskInfo
                {
                    Name = Util.S(d, "FriendlyName"), GB = (int)Math.Round(Util.L(d, "Size") / 1073741824.0),
                    Bus = BusName((int)Util.L(d, "BusType")), Media = MediaName((int)Util.L(d, "MediaType")),
                    Health = HealthName((int)Util.L(d, "HealthStatus"))
                };
                try
                {
                    foreach (ManagementObject r in d.GetRelated("MSFT_StorageReliabilityCounter"))
                    {
                        di.Wear = NInt(r, "Wear"); di.Temp = NInt(r, "Temperature"); di.Hours = NInt(r, "PowerOnHours");
                        object re = r["ReadErrorsUncorrected"]; if (re != null) di.ReadErr = Convert.ToInt64(re);
                        object we = r["WriteErrorsUncorrected"]; if (we != null) di.WriteErr = Convert.ToInt64(we);
                        if (di.Temp == 0) di.Temp = null;
                        break;
                    }
                }
                catch { }
                i.Disks.Add(di);
            }
            // SMART напрямую (запас, ресурс, записано) — через встроенную библиотеку датчиков, если она есть
            try
            {
                var smart = LhmSensors.StorageSmart();
                foreach (var di in i.Disks)
                {
                    var kv = smart.FirstOrDefault(x => Norm(x.Key).Length > 4 && (Norm(di.Name).Contains(Norm(x.Key)) || Norm(x.Key).Contains(Norm(di.Name))));
                    if (kv.Value == null) continue;
                    var s = kv.Value; double v;
                    if (s.TryGetValue("Level|Available Spare", out v)) di.Spare = (int)Math.Round(v);
                    if (!di.Wear.HasValue && s.TryGetValue("Level|Percentage Used", out v)) di.Wear = (int)Math.Round(v);
                    if (!di.Wear.HasValue && s.TryGetValue("Level|Remaining Life", out v)) di.Wear = 100 - (int)Math.Round(v);
                    if (!di.Temp.HasValue) { var t = s.Where(x => x.Key.StartsWith("Temperature|")).Select(x => x.Value).FirstOrDefault(); if (t > 0 && t < 120) di.Temp = (int)Math.Round(t); }
                    var w = s.Where(x => x.Key.StartsWith("Data|") && (x.Key.Contains("Written") || x.Key.Contains("Writes"))).Select(x => x.Value).FirstOrDefault();
                    if (w > 0) di.WrittenTB = w / 1024.0;   // LHM отдаёт ГБ
                }
            }
            catch { }
            foreach (var dr in DriveInfo.GetDrives())
            {
                try
                {
                    if (dr.DriveType != DriveType.Fixed || !dr.IsReady || dr.TotalSize <= 0) continue;
                    i.Volumes.Add(new VolumeInfo
                    {
                        Letter = dr.Name.Substring(0, 1), SizeGB = (int)Math.Round(dr.TotalSize / 1073741824.0),
                        FreeGB = (int)Math.Round(dr.TotalFreeSpace / 1073741824.0), FreePct = (int)Math.Round(100.0 * dr.TotalFreeSpace / dr.TotalSize)
                    });
                }
                catch { }
            }

            P("Windows");
            foreach (var o in Util.Wmi("SELECT Caption,BuildNumber,FreePhysicalMemory,LastBootUpTime FROM Win32_OperatingSystem"))
            {
                i.Os = Util.S(o, "Caption") + Loc.T(" (сборка ") + Util.S(o, "BuildNumber") + ")";
                int b; int.TryParse(Util.S(o, "BuildNumber"), out b); i.OsBuild = b;
                i.FreeRamGB = Math.Round(Util.L(o, "FreePhysicalMemory") / 1048576.0, 1);
                i.LastBoot = Util.WmiDate(o, "LastBootUpTime");
            }
            ReadPower(i);
            i.HAGS = Util.RegInt(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
            i.GameMode = Util.RegInt(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled");
            i.GameDVR = Util.RegInt(@"HKCU\System\GameConfigStore", "GameDVR_Enabled");
            i.AppCapture = Util.RegInt(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
            foreach (var g in Util.Wmi("SELECT VirtualizationBasedSecurityStatus,SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard"))
            {
                i.VBS = Util.L(g, "VirtualizationBasedSecurityStatus") == 2;
                try { var run = g["SecurityServicesRunning"] as Array; if (run != null) foreach (object x in run) if (Convert.ToInt32(x) == 2) i.HVCI = true; } catch { }
            }

            // требования античитов
            int? sb = Util.RegInt(@"HKLM\SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            i.SecureBoot = sb.HasValue ? sb == 1 : (bool?)false;   // ключа нет — старый режим BIOS (Legacy/CSM)
            try
            {
                foreach (var t in Util.Wmi("SELECT IsEnabled_InitialValue, SpecVersion FROM Win32_Tpm", @"root\cimv2\security\microsofttpm"))
                {
                    bool en = Convert.ToBoolean(t["IsEnabled_InitialValue"] ?? false);
                    i.Tpm2 = en && Convert.ToString(t["SpecVersion"]).TrimStart().StartsWith("2.");
                }
            }
            catch { }
            foreach (var tok in (Convert.ToString(Util.RegGet(@"HKLM\SYSTEM\CurrentControlSet\Control", "SystemStartOptions")) ?? "").ToUpperInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (tok == "TESTSIGNING") i.TestSigning = true;
                if (tok == "DEBUG" || tok.StartsWith("DEBUGPORT")) i.KernelDebug = true;
            }
            P(Loc.T("устройства"));
            try
            {
                foreach (var d in Util.Wmi("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
                {
                    int code = (int)Util.L(d, "ConfigManagerErrorCode");
                    if (code == 22 || code == 45) continue;   // 22 — отключено вручную, 45 — сейчас не подключено
                    i.BadDevices.Add(new[] { Util.S(d, "Name"), code.ToString() });
                }
            }
            catch { }

            P(Loc.T("журналы событий"));
            long ms7 = 7L * 24 * 3600 * 1000;
            string tc = "TimeCreated[timediff(@SystemTime) <= " + ms7 + "]";
            i.Whea = Util.CountEvents("System", "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and " + tc + "]]");
            i.KP41 = Util.CountEvents("System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41) and " + tc + "]]");
            i.Unexpected = Util.CountEvents("System", "*[System[(EventID=6008) and " + tc + "]]");
            i.AppCrash = Util.CountEvents("Application", "*[System[Provider[@Name='Application Error'] and (EventID=1000) and " + tc + "]]");

            P(Loc.T("прерывания"));
            i.Irq = ReadIrq();
            i.ScannedAt = DateTime.Now;
            return i;
        }

        public static void ReadPower(SystemInfo i)
        {
            string pc = Util.Sys32("powercfg.exe");
            string act = Util.Run(pc, "/getactivescheme", 10000);
            Match m = Regex.Match(act, "([0-9a-fA-F-]{36})");
            i.PowerGuid = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";
            m = Regex.Match(act, @"\((.+)\)\s*$", RegexOptions.Multiline);
            i.PowerName = m.Success ? m.Groups[1].Value.Trim() : act.Trim();
            i.PowerPlans.Clear();
            foreach (string line in Util.Run(pc, "/list", 10000).Split('\n'))
            {
                Match x = Regex.Match(line, @"([0-9a-fA-F-]{36})\s+\((.+?)\)\s*\*?\s*$");
                if (x.Success) i.PowerPlans.Add(new PowerPlan { Guid = x.Groups[1].Value.ToLowerInvariant(), Name = x.Groups[2].Value });
            }
        }

        public static List<IrqDevice> ReadIrq()
        {
            var list = new List<IrqDevice>();
            foreach (var d in Util.Wmi("SELECT Name,PNPClass,DeviceID,Status,Present FROM Win32_PnPEntity WHERE DeviceID LIKE 'PCI%'"))
            {
                if (Util.S(d, "Status") != "OK") continue;
                string cls = Util.S(d, "PNPClass"), name = Util.S(d, "Name"), id = Util.S(d, "DeviceID");
                string role = null;
                if (cls == "Display") role = "GPU";
                else if (cls == "USB" && Regex.IsMatch(name, "xHCI|eXtensible|USB 3|USB3|расширяем", RegexOptions.IgnoreCase)) role = "USB";
                else if (cls == "Net") role = "NET";
                if (role == null) continue;
                string b = @"HKLM\SYSTEM\CurrentControlSet\Enum\" + id + @"\Device Parameters\Interrupt Management";
                var dev = new IrqDevice
                {
                    Role = role, Name = name, Id = id, Base = b,
                    Policy = Util.RegInt(b + @"\Affinity Policy", "DevicePolicy"),
                    Msi = Util.RegInt(b + @"\MessageSignaledInterruptProperties", "MSISupported")
                };
                if (dev.Policy == 4) dev.Cpus = MaskToCpus(Util.RegGet(b + @"\Affinity Policy", "AssignmentSetOverride"));
                list.Add(dev);
            }
            try { ReadUsbAttached(list); } catch { }
            return list;
        }

        static string RefId(string r)
        {
            Match m = Regex.Match(r ?? "", "DeviceID=\"(.+)\"$");
            return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : "";
        }

        /// <summary>Какие устройства подключены к каждому USB-контроллеру — настоящие названия (как их сообщает само устройство).</summary>
        static void ReadUsbAttached(List<IrqDevice> list)
        {
            var usb = list.Where(d => d.Role == "USB").ToList();
            if (usb.Count == 0) return;
            var deps = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in Util.Wmi("SELECT Antecedent, Dependent FROM Win32_USBControllerDevice"))
            {
                string c = RefId(Util.S(a, "Antecedent")), d = RefId(Util.S(a, "Dependent"));
                if (c.Length == 0 || d.Length == 0) continue;
                List<string> l; if (!deps.TryGetValue(c, out l)) deps[c] = l = new List<string>();
                l.Add(d);
            }
            var kindOf = new Dictionary<string, string> { { "Mouse", Loc.T("мышь") }, { "Keyboard", Loc.T("клавиатура") }, { "MEDIA", Loc.T("звук") }, { "AudioEndpoint", Loc.T("звук") }, { "Camera", Loc.T("камера") }, { "Image", Loc.T("камера") }, { "Bluetooth", "Bluetooth" }, { "DiskDrive", Loc.T("накопитель") }, { "Net", Loc.T("сеть") } };
            foreach (var dev in usb)
            {
                List<string> ids; if (!deps.TryGetValue(dev.Id, out ids)) continue;
                var roots = new Dictionary<string, UsbAttached>(StringComparer.OrdinalIgnoreCase);   // VID_xxxx&PID_xxxx → устройство
                foreach (string id in ids)
                {
                    Match m = Regex.Match(id, @"^USB\\(VID_[0-9A-F]{4}&PID_[0-9A-F]{4})\\", RegexOptions.IgnoreCase);
                    if (!m.Success || roots.ContainsKey(m.Groups[1].Value)) continue;
                    var o = Util.Wmi("SELECT DeviceID, Name, PNPClass FROM Win32_PnPEntity WHERE DeviceID='" + id.Replace("\\", "\\\\").Replace("'", "\\'") + "'").FirstOrDefault();
                    if (o == null) continue;
                    string name = Util.S(o, "Name");
                    if (Regex.IsMatch(name, "Hub|Концентратор", RegexOptions.IgnoreCase)) continue;
                    try
                    {
                        var inp = o.GetMethodParameters("GetDeviceProperties");
                        inp["devicePropertyKeys"] = new[] { "DEVPKEY_Device_BusReportedDeviceDesc" };
                        var outp = o.InvokeMethod("GetDeviceProperties", inp, null);
                        var props = outp["deviceProperties"] as ManagementBaseObject[];
                        string bus = props != null && props.Length > 0 ? props[0]["Data"] as string : null;
                        if (!string.IsNullOrWhiteSpace(bus)) name = bus.Trim();
                    }
                    catch { }
                    roots[m.Groups[1].Value] = new UsbAttached { Name = name };
                }
                foreach (string id in ids)
                {
                    Match m = Regex.Match(id, @"(VID_[0-9A-F]{4}&PID_[0-9A-F]{4})", RegexOptions.IgnoreCase);
                    UsbAttached r;
                    if (!m.Success || !roots.TryGetValue(m.Groups[1].Value, out r)) continue;
                    var o = Util.Wmi("SELECT PNPClass FROM Win32_PnPEntity WHERE DeviceID='" + id.Replace("\\", "\\\\").Replace("'", "\\'") + "'").FirstOrDefault();
                    string k; if (o != null && kindOf.TryGetValue(Util.S(o, "PNPClass"), out k) && !r.Kinds.Contains(k)) r.Kinds.Add(k);
                }
                dev.Attached = roots.Values.OrderByDescending(r => r.Kinds.Count > 0).ToList();
            }
        }

        public static int[] MaskToCpus(object v)
        {
            var r = new List<int>();
            if (v == null) return r.ToArray();
            byte[] b = v as byte[];
            if (b == null) { try { b = BitConverter.GetBytes(Convert.ToUInt64(v)); } catch { return r.ToArray(); } }
            for (int i = 0; i < b.Length; i++) for (int j = 0; j < 8; j++) if ((b[i] & (1 << j)) != 0) r.Add(i * 8 + j);
            return r.ToArray();
        }

        public static byte[] CpuToMask(int cpu) { var b = new byte[8]; b[cpu / 8] = (byte)(1 << (cpu % 8)); return b; }

        static string Norm(string s) { return System.Text.RegularExpressions.Regex.Replace((s ?? "").ToUpperInvariant(), "[^A-Z0-9]", ""); }
        static int? NInt(ManagementBaseObject o, string p) { try { object v = o[p]; return v == null ? (int?)null : Convert.ToInt32(v); } catch { return null; } }
        static string BusName(int b) { switch (b) { case 1: return "SCSI"; case 3: return "ATA"; case 7: return "USB"; case 8: return "RAID"; case 10: return "SAS"; case 11: return "SATA"; case 12: return "SD"; case 17: return "NVMe"; default: return "?"; } }
        static string MediaName(int m) { return m == 3 ? "HDD" : m == 4 ? "SSD" : m == 5 ? "SCM" : "?"; }
        static string HealthName(int h) { return h == 0 ? "Healthy" : h == 1 ? "Warning" : h == 2 ? "Unhealthy" : "Unknown"; }

        static string VendorFromPart(string part)
        {
            if (Regex.IsMatch(part, "^F[345]-")) return "G.Skill";
            if (part.StartsWith("CM")) return "Corsair";
            if (Regex.IsMatch(part, "^(KF|KHX|KVR)")) return "Kingston";
            if (Regex.IsMatch(part, "^(BL|CT|CP)")) return "Crucial";
            if (Regex.IsMatch(part, "^(TF|TL)")) return "TeamGroup";
            if (Regex.IsMatch(part, "^M[34]")) return "Samsung";
            if (Regex.IsMatch(part, "^HMA|^HMCG")) return "SK Hynix";
            return "?";
        }

        public static int? RatedSpeed(string part)
        {
            string p = (part ?? "").Trim().ToUpperInvariant();
            Match m;
            if ((m = Regex.Match(p, @"^F[45]-(\d{4})")).Success) return int.Parse(m.Groups[1].Value);
            if ((m = Regex.Match(p, @"^KF[45](\d{2})C")).Success) return int.Parse(m.Groups[1].Value) * 100;
            if ((m = Regex.Match(p, @"^(BL|CP|CT)\w*?G(\d{2})C")).Success) return int.Parse(m.Groups[2].Value) * 100;
            if ((m = Regex.Match(p, @"^CM\w+?(\d{4})C\d")).Success) return int.Parse(m.Groups[1].Value);
            if ((m = Regex.Match(p, @"(\d{4})C\d{2}")).Success) return int.Parse(m.Groups[1].Value);
            if ((m = Regex.Match(p, @"DDR[45]-?(\d{4})")).Success) return int.Parse(m.Groups[1].Value);
            return null;
        }

        // ---------- топология ----------
        public int CoreOfCpu(int c)
        {
            if (CoreOf != null && c < CoreOf.Length && CoreOf[c] >= 0) return CoreOf[c];
            return c / Math.Max(1, Tpc);
        }

        /// <summary>Первый логический процессор каждого физического ядра (группа 0, до 64).</summary>
        public int[] CoreFirstCpus()
        {
            var seen = new HashSet<int>(); var r = new List<int>();
            int n = Math.Min(64, Threads);
            for (int c = 0; c < n; c++) if (seen.Add(CoreOfCpu(c))) r.Add(c);
            return r.ToArray();
        }

        public string FormatCpu(int c) { return "CPU " + c + Loc.T(" (ядро ") + CoreOfCpu(c) + ")"; }

        // ---------- текст для вкладки «Анализ» ----------
        static string Lb(string ru) { return (Loc.T(ru) + "  ").PadRight(12); }

        public string Format()
        {
            var L = new List<string>();
            L.Add(Lb("ПРОЦЕССОР") + CpuName);
            L.Add("            " + Cores + Loc.T(" ядер / ") + Threads + Loc.T(" потоков") + (Hybrid ? Loc.T(" (гибридный: P- и E-ядра)") : "") + Loc.T(", база ") + BaseMHz + Loc.T(" МГц, семейство ") + Family.Gen + (Family.X3D ? " X3D" : "") + (Laptop ? Loc.T(", ноутбук") : ""));
            L.Add(Lb("ПЛАТА") + BoardVendor + " " + BoardModel + ", BIOS " + BiosVersion + (BiosDate.HasValue ? Loc.T(" от ") + BiosDate.Value.ToString("dd.MM.yyyy") : ""));
            string xmp = !XmpOn.HasValue ? Loc.T("номинал по маркировке не распознан") : XmpOn.Value ? Loc.T("по маркировке ") + RamRated + Loc.T(" → XMP/EXPO включён") : Loc.T("по маркировке ") + RamRated + Loc.T(" → XMP/EXPO ВЫКЛЮЧЕН");
            L.Add(Lb("ПАМЯТЬ") + RamGB + Loc.T(" ГБ ") + RamType + Loc.T(", модулей ") + RamModules.Count + Loc.T(", сейчас ") + RamNow + Loc.T(" МТ/с, ") + xmp);
            foreach (var m in RamModules) L.Add("            " + m.Slot + ": " + m.Vendor + " " + m.Part + " " + m.GB + Loc.T(" ГБ"));
            L.Add(Lb("ВИДЕОКАРТА") + GpuName + (GpuVramMB > 0 ? ", " + Math.Round(GpuVramMB / 1024.0) + Loc.T(" ГБ") : "") + (GpuDriver.Length > 0 ? Loc.T(", драйвер ") + GpuDriver : "") + (ReBar.HasValue ? ", Resizable BAR: " + Util.OnOff(ReBar.Value) : ""));
            foreach (var d in Disks)
            {
                L.Add(Lb("ДИСК") + d.Name + " (" + d.Bus + ", " + d.GB + Loc.T(" ГБ): ") + d.Health + ", " + (d.Wear.HasValue ? Loc.T("износ ") + d.Wear + "%" : Loc.T("износ н/д")) + (d.Temp.HasValue ? ", " + d.Temp + " °C" : ""));
                var ex = new List<string>();
                if (d.Hours.HasValue && d.Hours > 0) ex.Add(Loc.F("{0} ч работы", d.Hours));
                if (d.WrittenTB.HasValue) ex.Add(Loc.F("записано {0} ТБ", d.WrittenTB.Value.ToString("0.#", Loc.Culture)));
                if (d.Spare.HasValue) ex.Add(Loc.F("резерв {0}%", d.Spare));
                if ((d.ReadErr ?? 0) + (d.WriteErr ?? 0) > 0) ex.Add(Loc.F("неисправленных ошибок: {0}", (d.ReadErr ?? 0) + (d.WriteErr ?? 0)));
                if (ex.Count > 0) L.Add("            " + string.Join(", ", ex));
            }
            foreach (var v in Volumes) L.Add("            " + v.Letter + Loc.T(": свободно ") + v.FreeGB + Loc.T(" из ") + v.SizeGB + Loc.T(" ГБ (") + v.FreePct + "%)");
            L.Add("WINDOWS     " + Os + Loc.T(", свободно ОЗУ ") + FreeRamGB + Loc.T(" ГБ"));
            L.Add(Loc.T("            план питания: ") + PowerName);
            L.Add("            HAGS: " + (HAGS == 2 ? Loc.T("вкл") : Loc.T("выкл")) + Loc.T(", игровой режим: ") + (GameMode == 0 ? Loc.T("выкл") : Loc.T("вкл")) + Loc.T(", запись в фоне: ") + (AppCapture == 1 || GameDVR == 1 ? Loc.T("вкл") : Loc.T("выкл")));
            L.Add("            VBS: " + Util.OnOff(VBS) + Loc.T(", целостность памяти (HVCI): ") + Util.OnOff(HVCI));
            L.Add("            Secure Boot: " + (SecureBoot == true ? Loc.T("вкл") : Loc.T("выкл")) + ", TPM 2.0: " + (Tpm2 == null ? Loc.T("н/д") : Tpm2.Value ? Loc.T("вкл") : Loc.T("нет")) + (TestSigning ? Loc.T(", ТЕСТОВЫЙ РЕЖИМ драйверов") : "") + (KernelDebug ? Loc.T(", ОТЛАДКА ядра") : ""));
            L.Add(Loc.T("ПРЕРЫВАНИЯ"));
            foreach (var d in Irq)
                L.Add("            [" + d.Role + "] " + d.Name + ": " + (d.Cpus.Length > 0 ? string.Join(", ", d.Cpus.Select(c => "CPU " + c)) : Loc.T("не задано (решает Windows)")) + ", MSI: " + (d.Msi == 1 ? Loc.T("да") : Loc.T("нет/н/д")));
            L.Add(Loc.T("СОБЫТИЯ за 7 дней: WHEA ") + Whea + ", Kernel-Power 41: " + KP41 + Loc.T(", неожиданные выключения (6008): ") + Unexpected + Loc.T(", сбои программ (1000): ") + AppCrash);
            if (LastBoot.HasValue) L.Add(Loc.T("Последняя загрузка: ") + LastBoot.Value.ToString("dd.MM.yyyy HH:mm"));
            return string.Join("\r\n", L);
        }
    }
}
