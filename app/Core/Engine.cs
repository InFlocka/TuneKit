// TuneKit test engine: CPU computation-check stress (all cores / one core at a time) and RAM pattern test.
// C# 5 (compiled by Windows PowerShell 5.1 Add-Type). No external dependencies.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TuneKit
{
    public static class Native
    {
        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll")]
        public static extern UIntPtr SetThreadAffinityMask(IntPtr hThread, UIntPtr mask);

        public static void Pin(int cpu)
        {
            Thread.BeginThreadAffinity();
            SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(1UL << cpu));
        }
    }

    public class CpuTest
    {
        public volatile bool StopRequested;
        public volatile bool Running;
        public volatile int CurrentCpu = -1;
        public string Mode = "";
        public int Threads;
        public double DurationSec;
        public DateTime Started;
        public DateTime Ended;
        public int[] CpuList = new int[0];
        public double[] Score = new double[0];
        public int[] ErrorsPerCpu = new int[64];

        private int errors;
        private long totalIt;
        private int done;
        private string log = "";
        private readonly object lk = new object();
        private ulong[] reference;

        private static readonly ulong[] Seeds = {
            0x9E3779B97F4A7C15UL, 0xD1B54A32D192ED03UL, 0xABCDEF1234567890UL, 0x1234567890ABCDEFUL,
            0x0F1E2D3C4B5A6978UL, 0x7766554433221100UL };
        private const int N = 300000;

        public int Errors { get { return Thread.VolatileRead(ref errors); } }
        public long TotalIterations { get { return Interlocked.Read(ref totalIt); } }

        public double Progress
        {
            get
            {
                if (DurationSec <= 0) return 0;
                DateTime end = Running ? DateTime.UtcNow : Ended;
                double p = (end - Started).TotalSeconds / DurationSec;
                return p > 1 ? 1 : (p < 0 ? 0 : p);
            }
        }

        // Deterministic integer + floating-point mix. A stable CPU always returns the same value.
        public static ulong Work(ulong seed, int n)
        {
            ulong x = seed;
            double d = 1.0, e = 0.5;
            for (int i = 0; i < n; i++)
            {
                x ^= x << 13; x ^= x >> 7; x ^= x << 17;
                d = d * 1.0000001 + (double)(x & 0xFFFF) * 1e-9;
                e = Math.Sqrt(e + d) * 0.7;
                if (d > 2.0) d -= 1.0;
                x += (ulong)(e * 1000000.0);
            }
            return x ^ (ulong)BitConverter.DoubleToInt64Bits(d) ^ (ulong)BitConverter.DoubleToInt64Bits(e);
        }

        public void AddLog(string s)
        {
            lock (lk) { log += DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n"; }
        }

        public string TakeLog()
        {
            lock (lk) { string s = log; log = ""; return s; }
        }

        private void Reset()
        {
            StopRequested = false;
            errors = 0; totalIt = 0; done = 0;
            ErrorsPerCpu = new int[64];
            reference = new ulong[Seeds.Length];
            for (int i = 0; i < Seeds.Length; i++)
            {
                ulong a = Work(Seeds[i], N);
                ulong b = Work(Seeds[i], N);
                reference[i] = a;
                if (a != b) { Interlocked.Increment(ref errors); AddLog(Loc.T("ОШИБКА: расхождение уже при расчёте эталона")); }
            }
        }

        private long Loop(int cpu, DateTime untilUtc)
        {
            long it = 0;
            int k = cpu;
            while (!StopRequested && DateTime.UtcNow < untilUtc)
            {
                int s = k % Seeds.Length; k++;
                ulong r = Work(Seeds[s], N);
                if (r != reference[s])
                {
                    Interlocked.Increment(ref errors);
                    lock (lk) { if (cpu >= 0 && cpu < 64) ErrorsPerCpu[cpu]++; }
                    AddLog(Loc.T("ОШИБКА вычислений на CPU ") + cpu);
                }
                it++;
            }
            return it;
        }

        private void Finish()
        {
            Ended = DateTime.UtcNow;
            CurrentCpu = -1;
            Running = false;
        }

        public void StartAll(double minutes)
        {
            Mode = "all";
            Threads = Environment.ProcessorCount;
            DurationSec = minutes * 60.0;
            Reset();
            Started = DateTime.UtcNow;
            Running = true;
            DateTime until = Started.AddSeconds(DurationSec);
            for (int c = 0; c < Threads; c++)
            {
                int cpu = c;
                Thread t = new Thread(delegate()
                {
                    Native.Pin(cpu);
                    long it = Loop(cpu, until);
                    Interlocked.Add(ref totalIt, it);
                    if (Interlocked.Increment(ref done) == Threads) Finish();
                });
                t.IsBackground = true;
                t.Priority = ThreadPriority.BelowNormal;
                t.Start();
            }
            AddLog(Loc.T("Старт: все ") + Threads + Loc.T(" потоков, ") + minutes + Loc.T(" мин"));
        }

        public void StartPerCore(int[] cpus, double secPerCpu, int loops)
        {
            Mode = "core";
            CpuList = cpus;
            Threads = 1;
            Score = new double[cpus.Length];
            DurationSec = secPerCpu * cpus.Length * loops;
            Reset();
            Started = DateTime.UtcNow;
            Running = true;
            AddLog(Loc.T("Старт: по одному ядру, ") + secPerCpu + Loc.T(" с на ядро, циклов ") + loops);
            Thread t = new Thread(delegate()
            {
                for (int l = 0; l < loops && !StopRequested; l++)
                {
                    for (int i = 0; i < cpus.Length && !StopRequested; i++)
                    {
                        int cpu = cpus[i];
                        CurrentCpu = cpu;
                        Native.Pin(cpu);
                        Thread.Sleep(50);
                        DateTime t0 = DateTime.UtcNow;
                        int before = Errors;
                        long it = Loop(cpu, t0.AddSeconds(secPerCpu));
                        double sec = (DateTime.UtcNow - t0).TotalSeconds;
                        double sc = it / Math.Max(0.001, sec);
                        if (sc > Score[i]) Score[i] = sc;
                        Interlocked.Add(ref totalIt, it);
                        AddLog(string.Format(Loc.T("CPU {0,2}: {1,6:F2} расч./с, ошибок {2}"), cpu, sc, Errors - before));
                    }
                }
                Finish();
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    public class MemTest
    {
        public volatile bool StopRequested;
        public volatile bool Running;
        public long AllocatedMB;
        public int Pass;
        public int Passes;
        public double Progress;
        public string Phase = "";
        public DateTime Started;

        private int errors;
        private string log = "";
        private readonly object lk = new object();
        private List<ulong[]> blocks;
        private const int BlockLen = 8 * 1024 * 1024; // 64 MB of ulong

        public int Errors { get { return Thread.VolatileRead(ref errors); } }

        public void AddLog(string s)
        {
            lock (lk) { log += DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n"; }
        }

        public string TakeLog()
        {
            lock (lk) { string s = log; log = ""; return s; }
        }

        public void Start(long targetMB, int passes)
        {
            Passes = passes;
            StopRequested = false;
            errors = 0;
            Progress = 0;
            AllocatedMB = 0;
            Started = DateTime.UtcNow;
            Running = true;
            Thread t = new Thread(delegate()
            {
                try { Run(targetMB); }
                catch (Exception ex) { AddLog(Loc.T("Сбой теста: ") + ex.Message); }
                finally
                {
                    blocks = null;
                    GC.Collect();
                    Phase = Loc.T("Готово");
                    Running = false;
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private static ulong Val(int mode, ulong pat, ulong idx, ulong salt)
        {
            if (mode < 4) return pat;
            if (mode == 4) return idx ^ salt;
            ulong x = idx * 0x9E3779B97F4A7C15UL + salt;
            x ^= x >> 31; x *= 0xBF58476D1CE4E5B9UL; x ^= x >> 29;
            return x;
        }

        private void Run(long targetMB)
        {
            blocks = new List<ulong[]>();
            Phase = Loc.T("Выделение памяти");
            long n = targetMB / 64;
            for (long i = 0; i < n && !StopRequested; i++)
            {
                try { blocks.Add(new ulong[BlockLen]); }
                catch (OutOfMemoryException) { AddLog(Loc.T("Больше памяти выделить не удалось")); break; }
                AllocatedMB = blocks.Count * 64L;
            }
            AddLog(Loc.T("Выделено ") + AllocatedMB + Loc.T(" МБ"));
            ulong[] pats = { 0UL, ~0UL, 0xAAAAAAAAAAAAAAAAUL, 0x5555555555555555UL, 0UL, 0UL };
            string[] names = { Loc.T("нули"), Loc.T("единицы"), "1010…", "0101…", Loc.T("адрес"), Loc.T("случайный") };
            int total = Passes * pats.Length * 2;
            int step = 0;
            ParallelOptions po = new ParallelOptions();
            po.MaxDegreeOfParallelism = Environment.ProcessorCount;
            for (Pass = 1; Pass <= Passes && !StopRequested; Pass++)
            {
                for (int p = 0; p < pats.Length && !StopRequested; p++)
                {
                    int mode = p;
                    ulong pat = pats[p];
                    ulong salt = (ulong)Pass * 0x9E3779B97F4A7C15UL + (ulong)p;
                    Phase = Loc.T("Проход ") + Pass + "/" + Passes + Loc.T(", шаблон «") + names[p] + Loc.T("»: запись");
                    Parallel.For(0, blocks.Count, po, delegate(int b)
                    {
                        if (StopRequested) return;
                        ulong[] a = blocks[b];
                        ulong baseIdx = (ulong)b * BlockLen;
                        for (int i = 0; i < a.Length; i++) a[i] = Val(mode, pat, baseIdx + (ulong)i, salt);
                    });
                    step++; Progress = (double)step / total;
                    Phase = Loc.T("Проход ") + Pass + "/" + Passes + Loc.T(", шаблон «") + names[p] + Loc.T("»: проверка");
                    Parallel.For(0, blocks.Count, po, delegate(int b)
                    {
                        if (StopRequested) return;
                        ulong[] a = blocks[b];
                        ulong baseIdx = (ulong)b * BlockLen;
                        int bad = 0;
                        for (int i = 0; i < a.Length; i++)
                            if (a[i] != Val(mode, pat, baseIdx + (ulong)i, salt)) bad++;
                        if (bad > 0)
                        {
                            Interlocked.Add(ref errors, bad);
                            AddLog(string.Format(Loc.T("ОШИБКА: блок {0}, несовпадений {1}, шаблон «{2}»"), b, bad, names[mode]));
                        }
                    });
                    step++; Progress = (double)step / total;
                }
                if (!StopRequested) AddLog(Loc.T("Проход ") + Pass + Loc.T(" завершён, ошибок всего: ") + Errors);
            }
            if (StopRequested) AddLog(Loc.T("Тест остановлен"));
        }
    }

    // Live sensors for the dashboard. Locale-independent sources only:
    // NtQuerySystemInformation (per-thread load), PDH English counters (clock, disk),
    // GlobalMemoryStatusEx (RAM), NetworkInterface (network), NVML (NVIDIA GPU),
    // HWiNFO shared memory (CPU temperature / PPT / TDC / EDC) if HWiNFO runs with "Shared Memory Support".
    public class SensorMonitor
    {
        [DllImport("ntdll.dll")]
        static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        [DllImport("ntdll.dll")]
        static extern int NtQuerySystemInformationEx(int cls, ref ushort group, int inLen, IntPtr buf, int len, out int ret);
        [DllImport("kernel32.dll")] static extern ushort GetActiveProcessorGroupCount();
        [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformationEx(int rel, IntPtr buf, ref int len);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref int bufSize, out int count, IntPtr items);

        [StructLayout(LayoutKind.Sequential)]
        struct MEMSTAT { public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys; public ulong a, b, c, d, e; }
        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);

        [StructLayout(LayoutKind.Explicit)]
        struct PDHVAL { [FieldOffset(0)] public uint CStatus; [FieldOffset(8)] public double Value; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhOpenQuery(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")]
        static extern int PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")]
        static extern int PdhGetFormattedCounterValue(IntPtr c, uint fmt, IntPtr type, out PDHVAL v);

        [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint gpu; public uint mem; }
        [StructLayout(LayoutKind.Sequential)] struct NvMem { public ulong total; public ulong free; public ulong used; }
        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] static extern int nvmlInit();
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int nvmlGetHandle(uint i, out IntPtr h);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")] static extern int nvmlUtil(IntPtr h, out NvUtil u);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] static extern int nvmlTemp(IntPtr h, int sensor, out uint t);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo")] static extern int nvmlClock(IntPtr h, int type, out uint mhz);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] static extern int nvmlPower(IntPtr h, out uint mw);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] static extern int nvmlMem(IntPtr h, out NvMem m);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed")] static extern int nvmlFan(IntPtr h, out uint pct);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint hi, uint lo, UIntPtr size);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public const int History = 120;
        public int Threads;
        public double BaseMHz;
        public volatile bool Running;

        // Latest values (NaN = no data)
        public double CpuLoad = double.NaN, CpuMHz = double.NaN, CpuTemp = double.NaN, CpuPower = double.NaN;
        public double PptPct = double.NaN, TdcPct = double.NaN, EdcPct = double.NaN, CpuVolt = double.NaN;
        public double GpuLoad = double.NaN, GpuTemp = double.NaN, GpuMHz = double.NaN, GpuMemMHz = double.NaN, GpuPower = double.NaN, GpuFan = double.NaN;
        public double VramUsedMB = double.NaN, VramTotalMB = double.NaN;
        public double RamLoad = double.NaN, RamUsedGB = double.NaN, RamTotalGB = double.NaN;
        public double NetDownKBs = double.NaN, NetUpKBs = double.NaN, DiskReadMBs = double.NaN, DiskWriteMBs = double.NaN;
        public double[] CoreLoad = new double[0];
        public bool HasNvml, HasHwinfo, HasPdhGpu, GpuFromHwinfo;
        // Встроенные датчики TuneKit (LibreHardwareMonitor, TuneKit.Sensors.cs) — когда HWiNFO не запущен
        public static Func<double[]> External;
        public bool HasLhm, GpuFromLhm;
        public bool UseHwinfo;
        public double CpuTdcA = double.NaN, CpuEdcA = double.NaN;
        public bool HasCpuSensors { get { return HasHwinfo || HasLhm; } }
        public string CpuSensorSource { get { return HasHwinfo ? "HWiNFO" : HasLhm ? "TuneKit" : ""; } }
        public string GpuName = "", GpuSource = "", GpuPowerLabel = "";
        // logical CPU -> physical core number, and efficiency class (hybrid CPUs: higher = performance core)
        public int[] CoreOf = new int[0];
        public int[] EffClass = new int[0];
        public bool Hybrid;
        public bool DisableNvml;   // for testing the non-NVIDIA path
        private ushort groups = 1;
        private int[] groupSize = new int[] { 0 };
        public int Samples;

        public double[] HCpuLoad = new double[History], HGpuLoad = new double[History], HCpuTemp = new double[History], HGpuTemp = new double[History];
        public double[] HCpuPower = new double[History], HGpuPower = new double[History];

        private readonly object lk = new object();
        private long[] lastIdle, lastTotal;
        private IntPtr pdhQ, cPerf, cDiskR, cDiskW, cGpu3d, cGpuMem, nvh;
        private long lastRx = -1, lastTx = -1;
        private DateTime lastNet;

        public SensorMonitor(double baseMHz)
        {
            BaseMHz = baseMHz;
            Threads = Environment.ProcessorCount;
            // >64 logical CPUs: Windows splits them into processor groups; Environment.ProcessorCount sees only one group
            try
            {
                groups = GetActiveProcessorGroupCount();
                if (groups < 1) groups = 1;
                groupSize = new int[groups];
                int tot = 0;
                for (ushort g = 0; g < groups; g++) { groupSize[g] = (int)GetActiveProcessorCount(g); tot += groupSize[g]; }
                if (tot > 0) Threads = tot; else { groups = 1; groupSize = new int[] { Threads }; }
            }
            catch { groups = 1; groupSize = new int[] { Threads }; }
            BuildCoreMap();
            CoreLoad = new double[Threads];
            for (int i = 0; i < History; i++) { HCpuLoad[i] = HGpuLoad[i] = HCpuTemp[i] = HGpuTemp[i] = HCpuPower[i] = HGpuPower[i] = double.NaN; }
        }

        public void Start()
        {
            if (Running) return;
            Running = true;
            Thread t = new Thread(delegate()
            {
                Init();
                while (Running)
                {
                    try { Sample(); } catch { }
                    Thread.Sleep(1000);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        public void Stop() { Running = false; }

        // Physical core of every logical CPU (works for SMT on/off, hybrid P/E cores and processor groups)
        private void BuildCoreMap()
        {
            int n = Threads;
            CoreOf = new int[n]; EffClass = new int[n];
            for (int i = 0; i < n; i++) CoreOf[i] = -1;
            try
            {
                int len = 0;
                GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
                if (len <= 0) return;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return;
                    int[] gOff = new int[groupSize.Length];
                    for (int g = 1; g < groupSize.Length; g++) gOff[g] = gOff[g - 1] + groupSize[g - 1];
                    int affSize = IntPtr.Size == 8 ? 16 : 12;
                    int off = 0, core = 0, minE = int.MaxValue, maxE = int.MinValue;
                    while (off < len)
                    {
                        int size = Marshal.ReadInt32(buf, off + 4);
                        if (size <= 0) break;
                        int eff = Marshal.ReadByte(buf, off + 9);
                        int gc = Marshal.ReadInt16(buf, off + 30);
                        for (int k = 0; k < gc; k++)
                        {
                            int a = off + 32 + k * affSize;
                            ulong mask = IntPtr.Size == 8 ? (ulong)Marshal.ReadInt64(buf, a) : (uint)Marshal.ReadInt32(buf, a);
                            int grp = Marshal.ReadInt16(buf, a + IntPtr.Size);
                            if (grp < 0 || grp >= gOff.Length) continue;
                            for (int b = 0; b < 64; b++)
                            {
                                if ((mask & (1UL << b)) == 0) continue;
                                int li = gOff[grp] + b;
                                if (li < n) { CoreOf[li] = core; EffClass[li] = eff; }
                            }
                        }
                        if (eff < minE) minE = eff; if (eff > maxE) maxE = eff;
                        core++; off += size;
                    }
                    Hybrid = maxE > minE;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { }
        }

        private void Init()
        {
            try
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out pdhQ) == 0)
                {
                    PdhAddEnglishCounter(pdhQ, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out cPerf);
                    PdhAddEnglishCounter(pdhQ, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", IntPtr.Zero, out cDiskR);
                    PdhAddEnglishCounter(pdhQ, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out cDiskW);
                    PdhCollectQueryData(pdhQ);
                }
            }
            catch { pdhQ = IntPtr.Zero; }
            try
            {
                if (!DisableNvml && nvmlInit() == 0 && nvmlGetHandle(0, out nvh) == 0) HasNvml = true;
            }
            catch { HasNvml = false; }
            if (HasNvml) GpuSource = "NVIDIA NVML";
            else if (pdhQ != IntPtr.Zero)
            {
                // Any vendor (AMD, Intel, NVIDIA without NVML): the same counters Task Manager uses (WDDM 2.0+, Windows 10 1709+)
                try
                {
                    if (PdhAddEnglishCounter(pdhQ, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out cGpu3d) != 0) cGpu3d = IntPtr.Zero;
                    if (PdhAddEnglishCounter(pdhQ, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out cGpuMem) != 0) cGpuMem = IntPtr.Zero;
                    PdhCollectQueryData(pdhQ);
                    HasPdhGpu = cGpu3d != IntPtr.Zero;
                    if (HasPdhGpu) GpuSource = Loc.T("Windows (как в диспетчере задач)");
                }
                catch { HasPdhGpu = false; }
            }
            ReadCpuTimes();
        }

        private double Pdh(IntPtr c, double fallback)
        {
            if (c == IntPtr.Zero) return fallback;
            PDHVAL v;
            if (PdhGetFormattedCounterValue(c, 0x200 | 0x8000, IntPtr.Zero, out v) == 0) return v.Value;  // DOUBLE | NOCAP100
            return fallback;
        }

        // Sums per-instance values of a wildcard counter, grouped by GPU adapter (luid); returns the largest group
        private double PdhMaxByLuid(IntPtr c)
        {
            if (c == IntPtr.Zero) return double.NaN;
            int size = 0, count;
            PdhGetFormattedCounterArray(c, 0x200 | 0x8000, ref size, out count, IntPtr.Zero);
            if (size <= 0) return double.NaN;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (PdhGetFormattedCounterArray(c, 0x200 | 0x8000, ref size, out count, buf) != 0) return double.NaN;
                Dictionary<string, double> sum = new Dictionary<string, double>();
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = new IntPtr(buf.ToInt64() + i * 24);
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                    if (Marshal.ReadInt32(item, 8) > 1) continue;   // CStatus: 0 valid, 1 new data
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                    int a = name.IndexOf("luid_");
                    string key = a >= 0 && name.Length >= a + 26 ? name.Substring(a, 26) : name;
                    double s; sum.TryGetValue(key, out s); sum[key] = s + v;
                }
                if (sum.Count == 0) return double.NaN;
                double best = 0; foreach (double v in sum.Values) if (v > best) best = v;
                return best;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private void ReadCpuTimes()
        {
            int n = Threads, sz = 48;
            IntPtr buf = Marshal.AllocHGlobal(n * sz);
            try
            {
                int ret;
                long[] idle = new long[n], total = new long[n];
                int got = 0;
                if (groups > 1)
                {
                    // one query per processor group
                    for (ushort g = 0; g < groups; g++)
                    {
                        ushort gg = g;
                        int cnt = groupSize[g];
                        if (NtQuerySystemInformationEx(8, ref gg, 2, buf, cnt * sz, out ret) != 0) return;
                        for (int i = 0; i < cnt && got < n; i++, got++)
                        {
                            idle[got] = Marshal.ReadInt64(buf, i * sz);
                            total[got] = Marshal.ReadInt64(buf, i * sz + 8) + Marshal.ReadInt64(buf, i * sz + 16);
                        }
                    }
                }
                else
                {
                    if (NtQuerySystemInformation(8, buf, n * sz, out ret) != 0) return;
                    for (int i = 0; i < n; i++)
                    {
                        idle[i] = Marshal.ReadInt64(buf, i * sz);
                        total[i] = Marshal.ReadInt64(buf, i * sz + 8) + Marshal.ReadInt64(buf, i * sz + 16);   // kernel time includes idle
                    }
                }
                if (lastIdle != null)
                {
                    double sum = 0;
                    double[] cl = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        long dt = total[i] - lastTotal[i], di = idle[i] - lastIdle[i];
                        double l = dt > 0 ? 100.0 * (1.0 - (double)di / dt) : 0;
                        if (l < 0) l = 0; if (l > 100) l = 100;
                        cl[i] = l; sum += l;
                    }
                    CoreLoad = cl;
                    CpuLoad = sum / n;
                }
                lastIdle = idle; lastTotal = total;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private void ReadHwinfo()
        {
            IntPtr h = OpenFileMapping(4, false, @"Global\HWiNFO_SENS_SM2");
            if (h == IntPtr.Zero) { ClearHw(); return; }
            IntPtr p = MapViewOfFile(h, 4, 0, 0, UIntPtr.Zero);
            if (p == IntPtr.Zero) { CloseHandle(h); ClearHw(); return; }
            try
            {
                // header (pack 1): sig, ver, rev, int64 poll_time, offSensors, sizeSensor, numSensors, offReadings, sizeReading, numReadings
                int offR = Marshal.ReadInt32(p, 32), sizeR = Marshal.ReadInt32(p, 36), numR = Marshal.ReadInt32(p, 40);
                if (numR <= 0 || sizeR < 316 || numR > 100000) { ClearHw(); return; }
                double temp = double.NaN, pw = double.NaN, ppt = double.NaN, tdc = double.NaN, edc = double.NaN, v = double.NaN;
                double gT = double.NaN, gP = double.NaN, gC = double.NaN, gL = double.NaN; string gPL = "";
                byte[] lb = new byte[128];
                for (int i = 0; i < numR; i++)
                {
                    IntPtr r = new IntPtr(p.ToInt64() + offR + (long)i * sizeR);
                    int type = Marshal.ReadInt32(r, 0);
                    Marshal.Copy(new IntPtr(r.ToInt64() + 12), lb, 0, 128);
                    int z = Array.IndexOf(lb, (byte)0); if (z < 0) z = 128;
                    string label = System.Text.Encoding.ASCII.GetString(lb, 0, z);
                    double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(r, 12 + 128 + 128 + 16));
                    if (type == 1 && Marshal.ReadByte(r, 12 + 256 + 1) == (byte)'F') val = (val - 32) * 5 / 9;   // unit "°F" -> Celsius
                    // labelOrig is always the English label, whatever HWiNFO's interface language is
                    if (type == 1 && double.IsNaN(temp) && (label == "CPU (Tctl/Tdie)" || label == "CPU Package" || label == "CPU (Tdie)" || label == "CPU (Tctl)")) temp = val;
                    else if (type == 5 && double.IsNaN(pw) && (label == "CPU PPT" || label == "CPU Package Power")) pw = val;
                    else if (label == "CPU PPT Limit" && double.IsNaN(ppt)) ppt = val;
                    else if (label == "CPU TDC Limit" && double.IsNaN(tdc)) tdc = val;
                    else if (label == "CPU EDC Limit" && double.IsNaN(edc)) edc = val;
                    else if (type == 2 && double.IsNaN(v) && (label.StartsWith("CPU Core Voltage") || label == "Vcore")) v = val;
                    else if (type == 1 && double.IsNaN(gT) && label == "GPU Temperature") gT = val;
                    else if (type == 5 && double.IsNaN(gP) && (label == "GPU Power" || label == "Total Board Power (TBP)" || label == "Total Graphics Power (TGP)" || label == "GPU ASIC Power")) { gP = val; gPL = label; }
                    else if (type == 6 && double.IsNaN(gC) && label == "GPU Clock") gC = val;
                    else if (type == 7 && double.IsNaN(gL) && (label == "GPU Core Load" || label == "GPU Utilization" || label == "GPU D3D Usage")) gL = val;
                }
                CpuTemp = temp; CpuPower = pw; PptPct = ppt; TdcPct = tdc; EdcPct = edc; CpuVolt = v;
                HasHwinfo = !double.IsNaN(temp) || !double.IsNaN(pw);
                if (!HasHwinfo) { ApplyExternal(); return; }   // HWiNFO запущен, но без нужных датчиков
                HasLhm = false; GpuFromLhm = false; CpuTdcA = CpuEdcA = double.NaN;
                // GPU without NVML (AMD / Intel): take temperature, power and clock from HWiNFO
                GpuFromHwinfo = !HasNvml && (!double.IsNaN(gT) || !double.IsNaN(gP) || !double.IsNaN(gC));
                if (!HasNvml)
                {
                    GpuTemp = gT; GpuPower = gP; GpuMHz = gC; GpuPowerLabel = gPL;
                    if (!HasPdhGpu) GpuLoad = gL;
                }
            }
            finally { UnmapViewOfFile(p); CloseHandle(h); }
        }

        private void ClearHw()
        {
            HasHwinfo = false; GpuFromHwinfo = false;
            CpuTemp = CpuPower = PptPct = TdcPct = EdcPct = CpuVolt = double.NaN;
            if (!HasNvml) { GpuTemp = GpuPower = GpuMHz = double.NaN; if (!HasPdhGpu) GpuLoad = double.NaN; }
            ApplyExternal();
        }

        // Значения встроенных датчиков (порядок индексов — в TuneKit.Sensors.cs)
        private void ApplyExternal()
        {
            HasLhm = false; GpuFromLhm = false; CpuTdcA = CpuEdcA = double.NaN;
            Func<double[]> f = External;
            if (f == null) return;
            double[] v;
            try { v = f(); } catch { return; }
            if (v == null || v.Length < 12) return;
            CpuTemp = v[0]; CpuPower = v[1]; PptPct = v[2]; TdcPct = v[3]; EdcPct = v[4]; CpuVolt = v[5];
            CpuTdcA = v[10]; CpuEdcA = v[11];
            HasLhm = !double.IsNaN(v[0]) || !double.IsNaN(v[1]);
            if (!HasNvml && (!double.IsNaN(v[6]) || !double.IsNaN(v[7]) || !double.IsNaN(v[8])))
            {
                GpuFromLhm = true;
                GpuTemp = v[6]; GpuPower = v[7]; GpuMHz = v[8]; GpuPowerLabel = Loc.T("датчик TuneKit");
                if (!HasPdhGpu) GpuLoad = v[9];
            }
        }

        private void ReadNvml()
        {
            if (!HasNvml) return;
            NvUtil u; uint t, c, m, pw, fan; NvMem mem;
            GpuLoad = nvmlUtil(nvh, out u) == 0 ? u.gpu : double.NaN;
            GpuTemp = nvmlTemp(nvh, 0, out t) == 0 ? t : double.NaN;
            GpuMHz = nvmlClock(nvh, 0, out c) == 0 ? c : double.NaN;
            GpuMemMHz = nvmlClock(nvh, 2, out m) == 0 ? m : double.NaN;
            GpuPower = nvmlPower(nvh, out pw) == 0 ? pw / 1000.0 : double.NaN;
            GpuFan = nvmlFan(nvh, out fan) == 0 ? fan : double.NaN;
            if (nvmlMem(nvh, out mem) == 0) { VramUsedMB = mem.used / 1048576.0; VramTotalMB = mem.total / 1048576.0; }
        }

        private void ReadNet()
        {
            long rx = 0, tx = 0;
            foreach (System.Net.NetworkInformation.NetworkInterface ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
                try { System.Net.NetworkInformation.IPInterfaceStatistics st = ni.GetIPStatistics(); rx += st.BytesReceived; tx += st.BytesSent; } catch { }
            }
            DateTime now = DateTime.UtcNow;
            if (lastRx >= 0)
            {
                double s = (now - lastNet).TotalSeconds;
                if (s > 0) { NetDownKBs = Math.Max(0, (rx - lastRx) / 1024.0 / s); NetUpKBs = Math.Max(0, (tx - lastTx) / 1024.0 / s); }
            }
            lastRx = rx; lastTx = tx; lastNet = now;
        }

        private void Sample()
        {
            ReadCpuTimes();
            if (pdhQ != IntPtr.Zero)
            {
                PdhCollectQueryData(pdhQ);
                double perf = Pdh(cPerf, double.NaN);
                CpuMHz = double.IsNaN(perf) || BaseMHz <= 0 ? double.NaN : perf * BaseMHz / 100.0;
                DiskReadMBs = Pdh(cDiskR, double.NaN) / 1048576.0;
                DiskWriteMBs = Pdh(cDiskW, double.NaN) / 1048576.0;
                if (!HasNvml && HasPdhGpu)
                {
                    try { double g = PdhMaxByLuid(cGpu3d); GpuLoad = double.IsNaN(g) ? double.NaN : Math.Min(100, g); } catch { GpuLoad = double.NaN; }
                    try { double vm = PdhMaxByLuid(cGpuMem); VramUsedMB = double.IsNaN(vm) ? double.NaN : vm / 1048576.0; } catch { }
                }
            }
            MEMSTAT ms = new MEMSTAT(); ms.dwLength = (uint)Marshal.SizeOf(typeof(MEMSTAT));
            if (GlobalMemoryStatusEx(ref ms))
            {
                RamTotalGB = ms.ullTotalPhys / 1073741824.0;
                RamUsedGB = (ms.ullTotalPhys - ms.ullAvailPhys) / 1073741824.0;
                RamLoad = 100.0 * RamUsedGB / RamTotalGB;
            }
            try { ReadNvml(); } catch { HasNvml = false; }
            // источник датчиков ЦП — встроенный (TuneKit.Sensors.cs); чтение общей памяти HWiNFO выключено
            if (UseHwinfo) { try { ReadHwinfo(); } catch { HasHwinfo = false; } } else ClearHw();
            try { ReadNet(); } catch { }
            lock (lk)
            {
                Push(HCpuLoad, CpuLoad); Push(HGpuLoad, GpuLoad); Push(HCpuTemp, CpuTemp); Push(HGpuTemp, GpuTemp);
                Push(HCpuPower, CpuPower); Push(HGpuPower, GpuPower);
                Samples++;
            }
        }

        private static void Push(double[] a, double v) { Array.Copy(a, 1, a, 0, a.Length - 1); a[a.Length - 1] = v; }

        public double[] Snapshot(string which)
        {
            lock (lk)
            {
                double[] src = which == "cpu" ? HCpuLoad : which == "gpu" ? HGpuLoad : which == "cputemp" ? HCpuTemp : which == "gputemp" ? HGpuTemp : which == "cpupow" ? HCpuPower : HGpuPower;
                return (double[])src.Clone();
            }
        }
    }

    // One benchmark metric. Every test runs 3 times: Value = median, Runs show the noise.
    public class BenchResult
    {
        public string Key, Title, Unit, Group;
        public bool HigherBetter;
        public double[] Runs;
        public double Value;
    }

    // Repeatable "before / after" benchmark (~1.5 min): background load, scheduler latency,
    // memory latency and bandwidth, CPU single-thread and all-thread throughput.
    // Same code and same amount of work on every run, so results of different stages are comparable.
    public class Bench
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [StructLayout(LayoutKind.Sequential)]
        struct MEMSTAT { public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys; public ulong a, b, c, d, e; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);

        public volatile bool Running, Cancel;
        public volatile string Phase = "", Status = "";
        public volatile int Step;
        public int Steps = 6;
        public string Error = "";
        public int Threads;
        public int MemLatMB;
        public List<BenchResult> Results = new List<BenchResult>();
        private static long sink;

        public void Start()
        {
            if (Running) return;
            Running = true; Cancel = false; Error = ""; Results = new List<BenchResult>(); Step = 0;
            Threads = Environment.ProcessorCount;
            Thread t = new Thread(delegate()
            {
                try
                {
                    Run("idle", Loc.T("Фон системы (10 с — ничего не трогайте)"), Background);
                    Run("lat", Loc.T("Отклик системы (пробуждение потока)"), Latency);
                    Run("memlat", Loc.T("Задержка памяти"), MemLatency);
                    Run("membw", Loc.T("Скорость памяти"), MemBandwidth);
                    Run("cpu1", Loc.T("Процессор, 1 поток"), Cpu1);
                    Run("cpuN", Loc.T("Процессор, все потоки"), CpuN);
                }
                finally { Phase = Cancel ? "cancelled" : "done"; Status = Cancel ? Loc.T("Остановлено") : Loc.T("Готово"); Running = false; }
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.AboveNormal;
            t.Start();
        }

        private void Run(string phase, string title, Action a)
        {
            if (Cancel) return;
            Phase = phase; Status = title; Step++;
            try { a(); }
            catch (Exception e) { Error += title + ": " + e.Message + "\n"; }
            finally { GC.Collect(); GC.WaitForPendingFinalizers(); }
        }

        private void Add(string key, string group, string title, string unit, bool higher, double[] runs)
        {
            if (runs == null || runs.Length == 0) return;
            double[] s = (double[])runs.Clone(); Array.Sort(s);
            BenchResult r = new BenchResult();
            r.Key = key; r.Group = group; r.Title = title; r.Unit = unit; r.HigherBetter = higher; r.Runs = runs; r.Value = s[s.Length / 2];
            lock (Results) Results.Add(r);
        }

        private bool Sleep(int ms)
        {
            DateTime until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until) { if (Cancel) return false; Thread.Sleep(50); }
            return true;
        }

        // --- 1. background: CPU used by everything else, RAM used, number of processes ---
        private void Background()
        {
            double[] cpu = new double[3], ram = new double[3], proc = new double[3];
            for (int r = 0; r < 3; r++)
            {
                long i0, k0, u0, i1, k1, u1;
                GetSystemTimes(out i0, out k0, out u0);
                if (!Sleep(3300)) return;
                GetSystemTimes(out i1, out k1, out u1);
                long total = (k1 - k0) + (u1 - u0), idle = i1 - i0;
                cpu[r] = total > 0 ? 100.0 * (total - idle) / total : 0;
                MEMSTAT m = new MEMSTAT(); m.dwLength = (uint)Marshal.SizeOf(typeof(MEMSTAT));
                if (GlobalMemoryStatusEx(ref m)) ram[r] = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                proc[r] = System.Diagnostics.Process.GetProcesses().Length;
            }
            Add("bg_cpu", Loc.T("Фон Windows"), Loc.T("Загрузка ЦП в простое"), "%", false, cpu);
            Add("bg_ram", Loc.T("Фон Windows"), Loc.T("Занято ОЗУ в простое"), Loc.T("ГБ"), false, ram);
            Add("bg_proc", Loc.T("Фон Windows"), Loc.T("Процессов запущено"), Loc.T("шт."), false, proc);
        }

        // --- 2. wake-up latency: one thread signals, another (waiting, its core may sleep) starts running.
        //     Depends on power plan, C-states / core parking, interrupt load — what the Windows tweaks change.
        private void Latency()
        {
            double[] med = new double[3], p99 = new double[3];
            double tick = 1e6 / System.Diagnostics.Stopwatch.Frequency;   // microseconds per Stopwatch tick
            for (int r = 0; r < 3; r++)
            {
                if (Cancel) return;
                AutoResetEvent go = new AutoResetEvent(false), back = new AutoResetEvent(false);
                long sent = 0; bool stop = false;
                List<double> d = new List<double>(2000);
                Thread w = new Thread(delegate()
                {
                    while (true)
                    {
                        go.WaitOne();
                        if (stop) break;
                        long now = System.Diagnostics.Stopwatch.GetTimestamp();
                        d.Add((now - Interlocked.Read(ref sent)) * tick);
                        back.Set();
                    }
                });
                w.IsBackground = true; w.Priority = ThreadPriority.Highest; w.Start();
                DateTime until = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < until && !Cancel)
                {
                    Thread.Sleep(2);   // let the waiting core go idle, like a game thread between frames
                    Interlocked.Exchange(ref sent, System.Diagnostics.Stopwatch.GetTimestamp());
                    go.Set();
                    back.WaitOne(200);
                }
                stop = true; go.Set(); w.Join(500);
                if (d.Count < 20) return;
                d.Sort();
                med[r] = d[d.Count / 2]; p99[r] = d[(int)(d.Count * 0.99)];
            }
            Add("wake_med", Loc.T("Отклик системы"), Loc.T("Пробуждение потока, обычно"), Loc.T("мкс"), false, med);
            Add("wake_p99", Loc.T("Отклик системы"), Loc.T("Пробуждение потока, худшие 1%"), Loc.T("мкс"), false, p99);
        }

        // --- 3. memory latency: pointer chasing through a random cycle far bigger than the CPU cache ---
        private void MemLatency()
        {
            MEMSTAT m = new MEMSTAT(); m.dwLength = (uint)Marshal.SizeOf(typeof(MEMSTAT));
            GlobalMemoryStatusEx(ref m);
            double freeGB = m.ullAvailPhys / 1073741824.0;
            int mb = freeGB > 3 ? 256 : 128;
            MemLatMB = mb;
            int n = mb * 1024 * 1024 / 4;
            int[] next = new int[n];
            for (int i = 0; i < n; i++) next[i] = i;
            ulong s = 0x9E3779B97F4A7C15UL;
            for (int i = n - 1; i > 0; i--)   // Sattolo: one big cycle, fixed seed = same pattern every time
            {
                s ^= s << 13; s ^= s >> 7; s ^= s << 17;
                int j = (int)(s % (ulong)i);
                int t = next[i]; next[i] = next[j]; next[j] = t;
                if ((i & 0xFFFFF) == 0 && Cancel) return;
            }
            int steps = 20000000, p = 0;
            for (int k = 0; k < 2000000; k++) p = next[p];   // warm-up
            double[] ns = new double[3];
            for (int r = 0; r < 3; r++)
            {
                if (Cancel) return;
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                for (int k = 0; k < steps; k++) p = next[p];
                sw.Stop();
                ns[r] = sw.Elapsed.TotalMilliseconds * 1e6 / steps;
            }
            sink += p;
            Add("mem_lat", Loc.T("Память"), Loc.T("Задержка памяти"), Loc.T("нс"), false, ns);
        }

        // --- 4. memory bandwidth: all threads read / copy a 256 MB buffer ---
        private void MemBandwidth()
        {
            int T = Threads;
            long[] a = new long[32 * 1024 * 1024];   // 256 MB
            byte[] src = new byte[128 * 1024 * 1024], dst = new byte[128 * 1024 * 1024];
            for (int i = 0; i < a.Length; i += 512) a[i] = i;
            for (int i = 0; i < src.Length; i += 4096) { src[i] = 1; dst[i] = 1; }
            double[] rd = new double[3], cp = new double[3];
            for (int r = 0; r < 3; r++)
            {
                if (Cancel) return;
                rd[r] = Parallel(T, 1500, delegate(int id, int count)
                {
                    int len = a.Length / count, from = id * len, to = from + len; long sum = 0;
                    for (int i = from; i < to; i++) sum += a[i];
                    Interlocked.Add(ref sink, sum);
                    return (long)len * 8;
                });
                cp[r] = Parallel(T, 1500, delegate(int id, int count)
                {
                    int len = src.Length / count, from = id * len;
                    Buffer.BlockCopy(src, from, dst, from, len);
                    return (long)len * 2;   // read + write
                });
            }
            Add("mem_read", Loc.T("Память"), Loc.T("Скорость чтения памяти"), Loc.T("ГБ/с"), true, rd);
            Add("mem_copy", Loc.T("Память"), Loc.T("Скорость копирования памяти"), Loc.T("ГБ/с"), true, cp);
        }

        // runs body on T threads in passes for ~ms milliseconds; returns GB/s
        private double Parallel(int T, int ms, Func<int, int, long> body)
        {
            long bytes = 0;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms && !Cancel)
            {
                long[] got = new long[T];
                Thread[] th = new Thread[T];
                for (int t = 0; t < T; t++)
                {
                    int id = t;
                    th[t] = new Thread(delegate() { got[id] = body(id, T); });
                    th[t].IsBackground = true; th[t].Start();
                }
                for (int t = 0; t < T; t++) th[t].Join();
                for (int t = 0; t < T; t++) bytes += got[t];
            }
            return bytes / sw.Elapsed.TotalSeconds / 1e9;
        }

        // --- 5/6. CPU: fixed mixed integer / floating point / branchy / L1-cache work ---
        private static double Work(ref ulong s, int[] tbl, int iters)
        {
            double f = 1.0001; long acc = 0;
            for (int i = 0; i < iters; i++)
            {
                s ^= s << 13; s ^= s >> 7; s ^= s << 17;
                int k = (int)(s & 4095);
                tbl[k] = tbl[k] * 31 + (int)(s >> 40);
                if ((s & 1) == 0) acc += tbl[(k * 7) & 4095]; else acc -= tbl[k];
                f = f * 1.0000001 + Math.Sqrt((double)(s & 0xFFFF));
            }
            return f + acc;
        }

        private double CpuRun(int T, int ms)
        {
            long units = 0;
            Thread[] th = new Thread[T];
            long[] cnt = new long[T];
            DateTime start = DateTime.UtcNow, until = start.AddMilliseconds(ms);
            for (int t = 0; t < T; t++)
            {
                int id = t;
                th[t] = new Thread(delegate()
                {
                    ulong s = 0x2545F4914F6CDD1DUL + (ulong)id; int[] tbl = new int[4096]; double d = 0; long c = 0;
                    while (DateTime.UtcNow < until && !Cancel) { d += Work(ref s, tbl, 4000); c++; }
                    cnt[id] = c; Interlocked.Add(ref sink, (long)d);
                });
                th[t].IsBackground = true; th[t].Start();
            }
            for (int t = 0; t < T; t++) th[t].Join();
            for (int t = 0; t < T; t++) units += cnt[t];
            return units / (DateTime.UtcNow - start).TotalSeconds / 1000.0;   // thousands of work units per second
        }

        private void Cpu1()
        {
            double[] v = new double[3];
            CpuRun(1, 500);   // warm-up / boost ramp
            for (int r = 0; r < 3; r++) { if (Cancel) return; v[r] = CpuRun(1, 4000); }
            Add("cpu1", Loc.T("Процессор"), Loc.T("Процессор, 1 поток"), Loc.T("очков"), true, v);
        }

        private void CpuN()
        {
            double[] v = new double[3];
            for (int r = 0; r < 3; r++) { if (Cancel) return; v[r] = CpuRun(Threads, 4000); if (r < 2) Sleep(500); }
            Add("cpuN", Loc.T("Процессор"), Loc.T("Процессор, все потоки"), Loc.T("очков"), true, v);
        }
    }

    // Библиотеки встроенных датчиков (папка lib): подбираем зависимости по имени, без app.config
    public static class LibResolver
    {
        static string dir;
        public static void Install(string d)
        {
            if (dir != null) return;
            dir = d;
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }
        static System.Reflection.Assembly Resolve(object sender, ResolveEventArgs e)
        {
            try
            {
                string n = new System.Reflection.AssemblyName(e.Name).Name;
                string p = System.IO.Path.Combine(dir, n + ".dll");
                if (System.IO.File.Exists(p)) return System.Reflection.Assembly.LoadFrom(p);
            }
            catch { }
            return null;
        }
    }

    // Запись игровой сессии из встроенных датчиков + кадры игры (PresentMon).
    // Раз в секунду: датчики SensorMonitor и сводка кадров игры за эту секунду. Все кадры игры
    // пишутся отдельным файлом *-frames.csv — по нему честно считаются 1% и 0,1% low за всю запись.
    // Если выбран набор ядер, игре на время записи ставится привязка к этим ядрам, после — возвращается.
    public class BuiltinRecorder
    {
        readonly SensorMonitor m;
        readonly List<string> rows = new List<string>();
        Thread th;
        public volatile bool Running;
        public DateTime Started;
        public int Rows { get { lock (rows) return rows.Count; } }
        public string LastError = "";
        bool amd;

        // кадры и ядра
        public FrameCapture Cap;
        public readonly CoreSet Cores;
        readonly Dictionary<int, List<FrameRow>> frames = new Dictionary<int, List<FrameRow>>();
        readonly Dictionary<int, string> gameNames = new Dictionary<int, string>();
        public volatile string Game = "";
        public volatile int GamePid;
        public double LastFps = double.NaN;
        public string AffinityNote = ""; bool pinFailed;
        int pinnedPid; IntPtr pinnedOld;

        public BuiltinRecorder(SensorMonitor mon, bool isAmd, CoreSet cores) { m = mon; amd = isAmd; Cores = cores; }

        static readonly string[] Cols = {
            "Date", "Time", "CPU (Tctl/Tdie) [°C]", "CPU Package Power [W]", "CPU PPT [W]", "CPU PPT Limit [%]",
            "CPU TDC [A]", "CPU TDC Limit [%]", "CPU EDC [A]", "CPU EDC Limit [%]", "CPU Clock (Windows estimate) [MHz]",
            "Total CPU Usage [%]", "Max CPU/Thread Usage [%]", "GPU Core Load [%]", "GPU Temperature [°C]",
            "GPU Power [W]", "GPU D3D Memory Dedicated [MB]", "Physical Memory Available [MB]",
            "Game", "Game Cores", "Framerate Presented [FPS]", "Framerate Displayed [FPS]", "Frame Time [ms]", "Frame Time Max [ms]",
            "Frame CPU Busy [ms]", "Frame GPU Busy [ms]", "Display Latency [ms]", "Input To Photon Latency [ms]" };

        static string F(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) ? "" : v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        static double Avg(List<FrameRow> l, Func<FrameRow, double> s)
        {
            double sum = 0; int n = 0;
            foreach (var r in l) { double x = s(r); if (!double.IsNaN(x) && x >= 0 && x < 5000) { sum += x; n++; } }
            return n > 0 ? sum / n : double.NaN;
        }

        public void Start()
        {
            if (Running) return;
            Running = true; Started = DateTime.Now;
            Cap = new FrameCapture();
            if (!Cap.Start()) { LastError = Cap.Error; Cap = null; }
            th = new Thread(Loop); th.IsBackground = true; th.Name = "TuneKit recorder"; th.Start();
        }

        // Привязать игру к выбранным ядрам (один раз на процесс); прежнюю привязку вернуть при остановке
        void Pin(int pid, string name)
        {
            if (Cores == null || Cores.Mask == 0 || pid == pinnedPid) return;
            Unpin();
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    pinnedOld = p.ProcessorAffinity;
                    p.ProcessorAffinity = new IntPtr((long)Cores.Mask);
                    pinnedPid = pid;
                    AffinityNote = name + Loc.T(": ядра ") + CoreSet.Describe(Cores.Mask);
                }
            }
            catch (Exception ex) { pinnedPid = pid; pinFailed = true; AffinityNote = Loc.T("не удалось сменить ядра у ") + name + " (" + ex.Message + Loc.T(") — возможно, мешает античит; запись идёт на всех ядрах"); }
        }

        void Unpin()
        {
            if (pinnedPid == 0 || pinnedOld == IntPtr.Zero) { pinnedPid = 0; return; }
            try { using (var p = Process.GetProcessById(pinnedPid)) p.ProcessorAffinity = pinnedOld; } catch { }
            pinnedPid = 0; pinnedOld = IntPtr.Zero;
        }

        bool PinnedOk { get { return pinnedPid != 0 && pinnedOld != IntPtr.Zero; } }

        void Loop()
        {
            while (Running)
            {
                DateTime t0 = DateTime.Now;
                try
                {
                    double maxThr = double.NaN;
                    double[] cl = m.CoreLoad;
                    if (cl != null) foreach (double x in cl) if (double.IsNaN(maxThr) || x > maxThr) maxThr = x;
                    double ramAvail = (m.RamTotalGB - m.RamUsedGB) * 1024;
                    string game = "", cores = "";
                    double fps = double.NaN, dfps = double.NaN, ft = double.NaN, ftMax = double.NaN, cb = double.NaN, gb = double.NaN, dl = double.NaN, il = double.NaN;
                    if (Cap != null)
                    {
                        int pid; string name;
                        var fr = Cap.Take(FrameCapture.ForegroundPid(), out pid, out name);
                        if (pid != 0 && fr.Count > 0)
                        {
                            Pin(pid, name);
                            List<FrameRow> all; if (!frames.TryGetValue(pid, out all)) frames[pid] = all = new List<FrameRow>();
                            all.AddRange(fr); gameNames[pid] = name;
                            Game = name; GamePid = pid; game = name.Replace(",", " ");
                            cores = PinnedOk ? CoreSet.Describe(Cores.Mask).Replace(",", " ") : Loc.T("все ядра");
                            double sum = 0; ftMax = 0; int shown = 0;
                            foreach (var r in fr) { if (r.Ft > 0 && r.Ft < 5000) { sum += r.Ft; if (r.Ft > ftMax) ftMax = r.Ft; } if (r.Disp > 0) shown++; }
                            ft = sum / fr.Count; fps = sum > 0 ? 1000.0 * fr.Count / sum : double.NaN;
                            dfps = sum > 0 ? 1000.0 * shown / sum : double.NaN;
                            cb = Avg(fr, r => r.CpuBusy); gb = Avg(fr, r => r.GpuBusy); dl = Avg(fr, r => r.DispLat); il = Avg(fr, r => r.InLat);
                        }
                        LastFps = fps;
                        if (!string.IsNullOrEmpty(Cap.Error)) LastError = Cap.Error;
                    }
                    string[] f = {
                        t0.ToString("dd.MM.yyyy"), t0.ToString("HH:mm:ss.fff"),
                        F(m.CpuTemp), F(m.CpuPower), amd ? F(m.CpuPower) : "", F(m.PptPct),
                        F(m.CpuTdcA), F(m.TdcPct), F(m.CpuEdcA), F(m.EdcPct), F(m.CpuMHz),
                        F(m.CpuLoad), F(maxThr), F(m.GpuLoad), F(m.GpuTemp), F(m.GpuPower), F(m.VramUsedMB), F(ramAvail),
                        game, cores, F(fps), F(dfps), F(ft), F(ftMax), F(cb), F(gb), F(dl), F(il) };
                    lock (rows) rows.Add(string.Join(",", f));
                }
                catch (Exception ex) { LastError = ex.Message; }
                int ms = 1000 - (int)(DateTime.Now - t0).TotalMilliseconds;
                if (ms > 0) Thread.Sleep(ms);
            }
        }

        /// <summary>Путь к файлу кадров рядом с записью сессии.</summary>
        public static string FramesPath(string sessionCsv) { return Path.Combine(Path.GetDirectoryName(sessionCsv), Path.GetFileNameWithoutExtension(sessionCsv) + "-frames.csv"); }

        // Возвращает путь к файлу или null, если записывать нечего
        public string Stop(string path)
        {
            Running = false;
            if (th != null) { try { th.Join(2000); } catch { } }
            if (Cap != null) Cap.Stop();
            Unpin();
            lock (rows)
            {
                if (rows.Count == 0) return null;
                var sb = new StringBuilder();
                sb.AppendLine(string.Join(",", Cols));
                foreach (string r in rows) sb.AppendLine(r);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            }
            // кадры главной игры (больше всего кадров)
            if (frames.Count > 0)
            {
                var main = frames.OrderByDescending(kv => kv.Value.Count).First();
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.AppendLine("Game,Game Cores,T [s],Frame Time [ms],Displayed Interval [ms],CPU Busy [ms],GPU Busy [ms],Display Latency [ms],Input To Photon Latency [ms]");
                string g = gameNames[main.Key].Replace(",", " "), c = (Cores != null && Cores.Mask != 0 && !pinFailed ? CoreSet.Describe(Cores.Mask) : Loc.T("все ядра")).Replace(",", " ");
                foreach (var r in main.Value)
                    sb.Append(g).Append(',').Append(c).Append(',').Append(r.T.ToString("0.000", ci)).Append(',').Append(F(r.Ft)).Append(',').Append(F(r.Disp)).Append(',')
                      .Append(F(r.CpuBusy)).Append(',').Append(F(r.GpuBusy)).Append(',').Append(F(r.DispLat)).Append(',').Append(F(r.InLat)).AppendLine();
                File.WriteAllText(FramesPath(path), sb.ToString(), new UTF8Encoding(true));
            }
            return path;
        }
    }
}
