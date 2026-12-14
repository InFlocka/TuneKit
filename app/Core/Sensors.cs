// TuneKit — встроенные датчики (без HWiNFO): температура, мощность и напряжение ЦП,
// токи TDC/EDC и лимиты PBO на Ryzen, температура/мощность/частота видеокарт AMD и Intel.
// Источник — библиотека LibreHardwareMonitorLib (MPL-2.0), драйвер — PawnIO (ставит установщик TuneKit).
// C# 5 (компилирует Windows PowerShell 5.1 через Add-Type с -ReferencedAssemblies LibreHardwareMonitorLib.dll).
// Опрос идёт в своём фоновом потоке раз в секунду; SensorMonitor забирает готовые значения через Provider().
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace TuneKit
{
    public static class LhmSensors
    {
        // Индексы массива значений (его же читает SensorMonitor.ApplyExternal в TuneKit.Engine.cs)
        //  0 CpuTemp  1 CpuPower  2 PptPct  3 TdcPct  4 EdcPct  5 CpuVolt
        //  6 GpuTemp  7 GpuPower  8 GpuMHz  9 GpuLoad  10 TdcA  11 EdcA
        public const int Count = 12;
        static readonly object lk = new object();
        static double[] last = Empty();
        static Thread worker;
        static volatile bool stop;
        static Computer pc;
        public static volatile string Status = Loc.T("не запущены");
        public static volatile bool Ready;
        public static volatile bool DriverMissing;
        public static string GpuName = "", CpuName = "", PmTable = "", GpuPowerLabel = "";
        public static string LastError = "";

        static double[] Empty()
        {
            double[] v = new double[Count];
            for (int i = 0; i < Count; i++) v[i] = double.NaN;
            return v;
        }

        public static double[] Snapshot()
        {
            lock (lk) { return (double[])last.Clone(); }
        }

        public static Func<double[]> Provider() { return new Func<double[]>(Snapshot); }

        public static void Start()
        {
            if (worker != null) return;
            stop = false; Ready = false; DriverMissing = false; Status = Loc.T("запускаются…");
            smu = null; getPm = null; pmBroken = false; PmTable = "";
            lock (lk) { last = Empty(); }
            worker = new Thread(Run);
            worker.IsBackground = true;
            worker.Name = "TuneKit sensors";
            worker.Start();
        }

        /// <summary>SMART дисков через LibreHardwareMonitor (нужны права администратора): имя диска → «тип|датчик» → значение.</summary>
        public static Dictionary<string, Dictionary<string, double>> StorageSmart()
        {
            var R = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
            Computer c = null;
            try
            {
                c = new Computer(); c.IsStorageEnabled = true; c.Open();
                foreach (IHardware h in c.Hardware)
                {
                    if (h.HardwareType != HardwareType.Storage) continue;
                    h.Update();
                    var d = new Dictionary<string, double>();
                    foreach (ISensor s in h.Sensors)
                        if (s.Value.HasValue) { string k = s.SensorType + "|" + s.Name; if (!d.ContainsKey(k)) d[k] = s.Value.Value; }
                    R[h.Name] = d;
                }
            }
            catch { }
            finally { try { if (c != null) c.Close(); } catch { } }
            return R;
        }

        public static void Stop()
        {
            stop = true;
            Thread w = worker;
            if (w != null) { try { w.Join(3000); } catch { } }
            worker = null;
        }

        static void Run()
        {
            try
            {
                Status = Loc.T("запускаются…");
                pc = new Computer();
                pc.IsCpuEnabled = true;
                pc.IsGpuEnabled = true;
                pc.Open();
                foreach (IHardware h in pc.Hardware)
                    if (h.HardwareType == HardwareType.Cpu && CpuName.Length == 0) CpuName = h.Name;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                Status = Loc.T("не запустились: ") + ex.Message;
                return;
            }
            int n = 0;
            while (!stop)
            {
                DateTime t0 = DateTime.UtcNow;
                try { Poll(); n++; }
                catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; }
                if (n == 2)
                {
                    double[] s = Snapshot();
                    DriverMissing = double.IsNaN(s[0]) && double.IsNaN(s[1]) && !PawnIoInstalled();
                    Status = !double.IsNaN(s[0]) || !double.IsNaN(s[1]) ? Loc.T("работают")
                           : DriverMissing ? Loc.T("нет драйвера PawnIO") : Loc.T("процессор не отдаёт данные");
                    Ready = true;   // после Status: интерфейс не должен увидеть Ready со старым «запускаются…»
                }
                int ms = 1000 - (int)(DateTime.UtcNow - t0).TotalMilliseconds;
                if (ms > 0) Thread.Sleep(ms);
            }
            try { pc.Close(); } catch { }
        }

        public static bool PawnIoInstalled()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"))
                    return k != null;
            }
            catch { return false; }
        }

        static double V(ISensor s) { return s != null && s.Value.HasValue ? (double)s.Value.Value : double.NaN; }

        static ISensor Find(IHardware h, SensorType type, params string[] names)
        {
            foreach (string nm in names)
                foreach (ISensor s in h.Sensors)
                    if (s.SensorType == type && s.Name == nm && s.Value.HasValue) return s;
            return null;
        }

        static void Poll()
        {
            double[] v = Empty();
            IHardware gpu = null;
            foreach (IHardware h in pc.Hardware)
            {
                if (h.HardwareType == HardwareType.Cpu)
                {
                    h.Update();
                    v[0] = V(Find(h, SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core (Tdie)", "Core (Tctl)", "Core Max", "Core Average"));
                    v[1] = V(Find(h, SensorType.Power, "Package", "CPU Package"));
                    v[5] = V(Find(h, SensorType.Voltage, "Core (SVI2 TFN)", "CPU Core", "Core #1 VID"));
                    v[10] = V(Find(h, SensorType.Current, "TDC"));
                    v[11] = V(Find(h, SensorType.Current, "EDC"));
                    ReadPbo(h, v);
                }
                else if (h.HardwareType == HardwareType.GpuAmd || h.HardwareType == HardwareType.GpuNvidia || h.HardwareType == HardwareType.GpuIntel)
                {
                    // дискретная видеокарта важнее встроенной Intel
                    if (gpu == null || (gpu.HardwareType == HardwareType.GpuIntel && h.HardwareType != HardwareType.GpuIntel)) gpu = h;
                }
            }
            if (gpu != null)
            {
                gpu.Update();
                GpuName = gpu.Name;
                v[6] = V(Find(gpu, SensorType.Temperature, "GPU Core", "GPU Hot Spot", "GPU Package"));
                ISensor p = Find(gpu, SensorType.Power, "GPU Package", "GPU Power", "GPU Core", "GPU Total");
                v[7] = V(p); GpuPowerLabel = p != null ? p.Name : "";
                v[8] = V(Find(gpu, SensorType.Clock, "GPU Core"));
                v[9] = V(Find(gpu, SensorType.Load, "GPU Core", "D3D 3D"));
            }
            lock (lk) { last = v; }
        }

        // Лимиты PBO (PPT/TDC в % от лимита) — из таблицы SMU, которую LibreHardwareMonitor уже читает.
        // Публичного API для лимитов в библиотеке нет, поэтому берём её внутренний объект RyzenSMU через
        // отражение. У настольных Zen 2 / Zen 3 таблица начинается одинаково: [0] лимит PPT, [1] PPT,
        // [2] лимит TDC, [3] TDC, [8] лимит EDC, [9] EDC. Каждую секунду PPT из таблицы сверяется с
        // мощностью пакета, которую библиотека считает сама: не сошлось — проценты не показываем
        // (лучше «—», чем неправда). EDC в таблице без пересчёта неточен — его процент не показываем.
        static readonly uint[] PmKnown = { 0x00240802, 0x00240803, 0x00240902, 0x00240903,
            0x002D0803, 0x002D0903, 0x00380804, 0x00380805, 0x00380904, 0x00380905 };
        public static string PmHead = "";
        static bool pmBroken;
        static object smu; static MethodInfo getPm; static uint pmVer;
        static void ReadPbo(IHardware cpu, double[] v)
        {
            if (pmBroken) return;
            try
            {
                if (smu == null)
                {
                    FieldInfo f = cpu.GetType().GetField("_smu", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (f == null) { pmBroken = true; return; }
                    smu = f.GetValue(cpu);
                    if (smu == null) { pmBroken = true; return; }
                    FieldInfo fv = smu.GetType().GetField("_pmTableVersion", BindingFlags.Instance | BindingFlags.NonPublic);
                    getPm = smu.GetType().GetMethod("GetPmTable", BindingFlags.Instance | BindingFlags.Public);
                    if (fv == null || getPm == null) { pmBroken = true; return; }
                    pmVer = (uint)fv.GetValue(smu);
                    PmTable = "0x" + pmVer.ToString("X8");
                    if (Array.IndexOf(PmKnown, pmVer) < 0) { pmBroken = true; return; }
                }
                float[] t = getPm.Invoke(smu, null) as float[];
                if (t == null || t.Length < 10) return;
                StringBuilder hb = new StringBuilder();
                for (int i = 0; i < 10; i++) hb.Append(i == 0 ? "" : " ").Append(t[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
                PmHead = hb.ToString();
                double pptL = t[0], ppt = t[1], tdcL = t[2], tdc = t[3], edcL = t[8];
                // проверка раскладки: PPT из таблицы ≈ мощность пакета, TDC из таблицы = датчик TDC библиотеки
                bool ok = pptL >= 15 && pptL <= 1000 && tdcL >= 10 && tdcL <= 1000 && edcL >= 10 && edcL <= 1000;
                if (ok && !double.IsNaN(v[1]) && v[1] > 5) ok = Math.Abs(ppt - v[1]) <= Math.Max(6, v[1] * 0.25);
                if (ok && !double.IsNaN(v[10])) ok = Math.Abs(tdc - v[10]) <= Math.Max(2, v[10] * 0.05);
                if (!ok) return;
                v[2] = ppt / pptL * 100; v[3] = tdc / tdcL * 100;
                if (double.IsNaN(v[10])) v[10] = tdc;
            }
            catch (Exception ex) { pmBroken = true; LastError = "PBO: " + ex.Message; }
        }

        // Для самопроверки и отчёта: все датчики, которые видит библиотека
        public static string Report()
        {
            StringBuilder sb = new StringBuilder();
            Computer c = pc;
            if (c == null) return Loc.T("датчики не запущены");
            foreach (IHardware h in c.Hardware)
            {
                sb.AppendLine("[" + h.HardwareType + "] " + h.Name);
                foreach (ISensor s in h.Sensors)
                    if (s.Value.HasValue) sb.AppendLine("  " + s.SensorType + " | " + s.Name + " = " + s.Value.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            }
            sb.AppendLine("PM table: " + PmTable + (pmBroken ? Loc.T(" (лимиты PBO не читаются)") : "") + (PmHead.Length > 0 ? "; [0..9] = " + PmHead : ""));
            if (LastError.Length > 0) sb.AppendLine(Loc.T("Последняя ошибка: ") + LastError);
            return sb.ToString();
        }
    }
}
