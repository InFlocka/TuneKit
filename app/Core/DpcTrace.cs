// «Какой драйвер вызывает фризы»: замер задержек драйверов (DPC и прерывания), как в LatencyMon.
// Источник — системная трассировка Windows (ETW, «NT Kernel Logger»): для каждого DPC/ISR известны
// время выполнения и адрес функции драйвера; адрес сопоставляется с загруженными драйверами.
// Нужны права администратора. Ничего не меняет в системе.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TuneKit
{
    public class DpcDriver
    {
        public string Name;
        public long Count;
        public double MaxUs, TotalMs;
        public double PerSec(double sec) { return sec > 0 ? Count / sec : 0; }
    }

    public static class DpcTrace
    {
        const string KernelLogger = "NT Kernel Logger";
        // Своя системная трассировка (Windows 8+): работает рядом с чужими, классическую «NT Kernel Logger» часто держит другая программа
        const string OwnLogger = "TuneKit Driver Latency";
        const uint EVENT_TRACE_SYSTEM_LOGGER_MODE = 0x02000000;
        static readonly Guid SystemTraceControlGuid = new Guid("9e814aad-3204-11d2-9a82-006008a86939");
        static readonly Guid PerfInfoGuid = new Guid("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
        const uint EVENT_TRACE_FLAG_DPC = 0x20, EVENT_TRACE_FLAG_INTERRUPT = 0x40;
        const uint EVENT_TRACE_REAL_TIME_MODE = 0x100, WNODE_FLAG_TRACED_GUID = 0x20000;
        const uint PROCESS_TRACE_MODE_REAL_TIME = 0x100, PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x1000, PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        const int PropsSize = 120, NameBytes = 1024;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint StartTraceW(out ulong handle, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong handle, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")] static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);
        [DllImport("psapi.dll")] static extern bool EnumDeviceDrivers([Out] IntPtr[] bases, uint cb, out uint needed);
        [DllImport("psapi.dll", CharSet = CharSet.Unicode)] static extern uint GetDeviceDriverBaseNameW(IntPtr b, StringBuilder name, uint size);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void EventRecordCallback(IntPtr rec);

        static IntPtr NewProps(Guid guid, uint mode)
        {
            IntPtr p = Marshal.AllocHGlobal(PropsSize + NameBytes);
            for (int i = 0; i < PropsSize + NameBytes; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, 0, PropsSize + NameBytes);                 // Wnode.BufferSize
            Marshal.Copy(guid.ToByteArray(), 0, p + 24, 16);                 // Wnode.Guid
            Marshal.WriteInt32(p, 40, 1);                                    // Wnode.ClientContext: 1 = QPC
            Marshal.WriteInt32(p, 44, unchecked((int)WNODE_FLAG_TRACED_GUID));
            Marshal.WriteInt32(p, 48, 256);                                  // BufferSize, КБ
            Marshal.WriteInt32(p, 52, 64); Marshal.WriteInt32(p, 56, 256);   // Min/MaxBuffers
            Marshal.WriteInt32(p, 64, unchecked((int)mode));
            Marshal.WriteInt32(p, 68, 1);                                    // FlushTimer, с
            Marshal.WriteInt32(p, 72, unchecked((int)(EVENT_TRACE_FLAG_DPC | EVENT_TRACE_FLAG_INTERRUPT)));
            Marshal.WriteInt32(p, 116, PropsSize);                           // LoggerNameOffset
            return p;
        }

        /// <summary>Загруженные драйверы: адрес начала → имя файла.</summary>
        static List<KeyValuePair<ulong, string>> Drivers()
        {
            try { Process.EnterDebugMode(); } catch { }   // без SeDebugPrivilege новые Windows отдают нулевые адреса
            var L = new List<KeyValuePair<ulong, string>>();
            uint need;
            EnumDeviceDrivers(new IntPtr[1], (uint)IntPtr.Size, out need);
            var arr = new IntPtr[need / IntPtr.Size + 16];
            if (!EnumDeviceDrivers(arr, (uint)(arr.Length * IntPtr.Size), out need)) return L;
            int n = (int)(need / IntPtr.Size);
            for (int i = 0; i < n; i++)
            {
                if (arr[i] == IntPtr.Zero) continue;
                var sb = new StringBuilder(260);
                if (GetDeviceDriverBaseNameW(arr[i], sb, 260) > 0) L.Add(new KeyValuePair<ulong, string>((ulong)arr[i].ToInt64(), sb.ToString()));
            }
            return L.OrderBy(x => x.Key).ToList();
        }

        static string Owner(List<KeyValuePair<ulong, string>> drv, ulong addr)
        {
            int lo = 0, hi = drv.Count - 1, best = -1;
            while (lo <= hi) { int m = (lo + hi) / 2; if (drv[m].Key <= addr) { best = m; lo = m + 1; } else hi = m - 1; }
            return best >= 0 ? drv[best].Value : null;
        }

        /// <summary>Замер на seconds секунд. Ошибка — в error, результат — драйверы по убыванию максимальной задержки.</summary>
        public static List<DpcDriver> Run(int seconds, Action<string> progress, out string error)
        {
            error = null;
            if (!Util.IsAdmin) { error = Loc.T("нужны права администратора"); return null; }
            var drv = Drivers();
            if (drv.Count == 0) { error = Loc.T("Windows не отдала список драйверов"); return null; }

            var raw = new Dictionary<ulong, long[]>();   // адрес функции → [число, сумма тиков, максимум тиков]
            long freq = Stopwatch.Frequency;
            EventRecordCallback cb = rec =>
            {
                try
                {
                    var g = new byte[16]; Marshal.Copy(rec + 24, g, 0, 16);
                    if (new Guid(g) != PerfInfoGuid) return;
                    byte op = Marshal.ReadByte(rec, 45);
                    if (op != 66 && op != 67 && op != 68 && op != 69 && op != 50) return;   // DPC, ISR, таймерный DPC, потоковый DPC, ISR-MSI
                    int len = Marshal.ReadInt16(rec, 86);
                    if (len < 16) return;
                    IntPtr ud = Marshal.ReadIntPtr(rec, 96);
                    long ts = Marshal.ReadInt64(rec, 16), start = Marshal.ReadInt64(ud, 0);
                    ulong routine = (ulong)Marshal.ReadInt64(ud, 8);
                    long d = ts - start;
                    if (d < 0 || d > freq) return;   // мусор или больше секунды
                    long[] a;
                    if (!raw.TryGetValue(routine, out a)) raw[routine] = a = new long[3];
                    a[0]++; a[1] += d; if (d > a[2]) a[2] = d;
                }
                catch { }
            };

            string logger = OwnLogger;
            IntPtr props = NewProps(Guid.NewGuid(), EVENT_TRACE_REAL_TIME_MODE | EVENT_TRACE_SYSTEM_LOGGER_MODE);
            IntPtr logfile = IntPtr.Zero, namePtr = IntPtr.Zero;
            ulong session;
            bool started = false;   // чужую трассировку (LatencyMon и т. п.) не останавливаем
            try
            {
                uint rc = StartTraceW(out session, logger, props);
                if (rc == 183)   // осталась наша же сессия от прошлого (например, после сбоя) — закрываем её и пробуем снова
                {
                    ControlTraceW(0, logger, props, 1);
                    Marshal.FreeHGlobal(props); props = NewProps(Guid.NewGuid(), EVENT_TRACE_REAL_TIME_MODE | EVENT_TRACE_SYSTEM_LOGGER_MODE);
                    rc = StartTraceW(out session, logger, props);
                }
                if (rc != 0 && rc != 183 && rc != 5)   // старая Windows без своих системных сессий — классический способ
                {
                    logger = KernelLogger;
                    Marshal.FreeHGlobal(props); props = NewProps(SystemTraceControlGuid, EVENT_TRACE_REAL_TIME_MODE);
                    rc = StartTraceW(out session, logger, props);
                }
                if (rc == 183) { error = Loc.T("системная трассировка занята другой программой (например, LatencyMon, Process Monitor, Process Lasso) — закройте её и повторите"); return null; }
                if (rc != 0) { error = Loc.T("не удалось запустить трассировку (код ") + rc + ")"; return null; }
                started = true;

                logfile = Marshal.AllocHGlobal(448);
                for (int i = 0; i < 448; i++) Marshal.WriteByte(logfile, i, 0);
                namePtr = Marshal.StringToHGlobalUni(logger);
                Marshal.WriteIntPtr(logfile, 8, namePtr);                                                        // LoggerName
                Marshal.WriteInt32(logfile, 28, unchecked((int)(PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_RAW_TIMESTAMP | PROCESS_TRACE_MODE_EVENT_RECORD)));
                Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(cb));                    // EventRecordCallback
                ulong h = OpenTraceW(logfile);
                if (h == ulong.MaxValue) { error = Loc.T("не удалось открыть трассировку"); return null; }
                var th = new Thread(() => { try { ProcessTrace(new[] { h }, 1, IntPtr.Zero, IntPtr.Zero); } catch { } }) { IsBackground = true };
                th.Start();
                for (int s = 0; s < seconds; s++) { Thread.Sleep(1000); if (progress != null) progress(Loc.F("слушаю драйверы… {0} из {1} с", s + 1, seconds)); }
                ControlTraceW(0, logger, props, 1);   // стоп
                th.Join(5000);
                CloseTrace(h);
            }
            finally
            {
                if (started) try { ControlTraceW(0, logger, props, 1); } catch { }
                Marshal.FreeHGlobal(props);
                if (logfile != IntPtr.Zero) Marshal.FreeHGlobal(logfile);
                if (namePtr != IntPtr.Zero) Marshal.FreeHGlobal(namePtr);
                GC.KeepAlive(cb);
            }

            var by = new Dictionary<string, DpcDriver>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in raw)
            {
                string name = Owner(drv, kv.Key) ?? "?";
                DpcDriver x;
                if (!by.TryGetValue(name, out x)) by[name] = x = new DpcDriver { Name = name };
                x.Count += kv.Value[0];
                x.TotalMs += kv.Value[1] * 1000.0 / freq;
                x.MaxUs = Math.Max(x.MaxUs, kv.Value[2] * 1e6 / freq);
            }
            if (by.Count == 0) { error = Loc.T("событий не пришло — возможно, трассировку блокирует антивирус или политика"); return null; }
            return by.Values.OrderByDescending(x => x.MaxUs).ToList();
        }

        /// <summary>Что это за драйвер — по имени файла, самые частые.</summary>
        public static string What(string file)
        {
            string f = file.ToLowerInvariant();
            if (f.StartsWith("nvlddmkm")) return Loc.T("видеодрайвер NVIDIA");
            if (f.StartsWith("amdkmdag") || f.StartsWith("atikmdag")) return Loc.T("видеодрайвер AMD");
            if (f.StartsWith("igdkmd")) return Loc.T("видеодрайвер Intel");
            if (f == "dxgkrnl.sys") return Loc.T("графическое ядро Windows");
            if (f == "ndis.sys" || f == "tcpip.sys" || f.StartsWith("rt") && f.Contains("64") || f.StartsWith("e1") || f.StartsWith("netwtw") || f.StartsWith("rtwlan") || f.StartsWith("mt7")) return Loc.T("сеть (проводная или Wi-Fi)");
            if (f == "storport.sys" || f == "stornvme.sys" || f == "storahci.sys" || f.StartsWith("iastor") || f.StartsWith("amdsata")) return Loc.T("диски");
            if (f == "acpi.sys" || f == "intelppm.sys" || f == "amdppm.sys") return Loc.T("питание и ACPI (BIOS)");
            if (f == "wdf01000.sys") return Loc.T("общий драйвер устройств (часто USB, тачпад, датчики)");
            if (f.StartsWith("usb") || f.StartsWith("ucx") || f.StartsWith("xhci")) return "USB";
            if (f.StartsWith("hdaudbus") || f.StartsWith("rtkvhd") || f.StartsWith("portcls") || f.StartsWith("nvhda") || f.StartsWith("atihdw")) return Loc.T("звук");
            if (f == "ntoskrnl.exe") return Loc.T("ядро Windows (таймеры)");
            return null;
        }

        public static string Format(List<DpcDriver> list, int seconds)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Loc.F("Задержки драйверов за {0} с (DPC и прерывания). Норма — до 500 мкс; больше 1000 мкс — драйвер может давать фризы и треск звука.", seconds));
            foreach (var d in list.Take(10))
            {
                string w = What(d.Name);
                sb.AppendLine(string.Format(Loc.Culture, "  {0,-22} {1,8:0} {2}  {3,9:0.0} {4}  {5,7:0}/{6}{7}",
                    d.Name, d.MaxUs, Loc.T("мкс макс."), d.TotalMs, Loc.T("мс всего"), d.PerSec(seconds), Loc.T("с"), w != null ? "   " + w : ""));
            }
            var worst = list.FirstOrDefault();
            sb.AppendLine();
            if (worst == null || worst.MaxUs < 500) sb.AppendLine("• " + Loc.T("Драйверы в норме: ни один не задерживает систему дольше 0,5 мс."));
            else
            {
                string w = What(worst.Name);
                sb.AppendLine("• " + Loc.F("Самый медленный — {0}{1}: до {2} мкс.", worst.Name, w != null ? " (" + w + ")" : "", worst.MaxUs.ToString("0", Loc.Culture)) + " " +
                    (worst.MaxUs >= 1000 ? Loc.T("Это может давать фризы. Обновите или переустановите этот драйвер (с сайта производителя), отключите лишнее устройство.") : Loc.T("Пограничное значение: заметно только при чувствительном звуке или стрельбе.")));
                sb.AppendLine("• " + Loc.T("Повторите замер во время игры или при фризе — так видно, кто виноват именно в нём."));
            }
            return sb.ToString().TrimEnd();
        }
    }
}
