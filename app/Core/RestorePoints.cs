// Точки восстановления Windows: список и откат (WMI root\\default:SystemRestore).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;

namespace TuneKit
{
    public class RestorePoint { public uint Seq; public string Description; public DateTime Created; public bool ByTuneKit; }

    public static class RestorePoints
    {
        /// <summary>Список точек, новые сверху. null — нет доступа (нужны права администратора).</summary>
        public static List<RestorePoint> List()
        {
            try
            {
                var L = new List<RestorePoint>();
                using (var s = new ManagementObjectSearcher(@"\\.\root\default", "SELECT * FROM SystemRestore"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var p = new RestorePoint { Seq = Convert.ToUInt32(o["SequenceNumber"]), Description = Convert.ToString(o["Description"]) };
                        try { p.Created = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["CreationTime"])); } catch { }
                        p.ByTuneKit = p.Description.StartsWith("TuneKit");
                        L.Add(p);
                    }
                return L.OrderByDescending(x => x.Created).ToList();
            }
            catch (ManagementException ex) { if (ex.ErrorCode == ManagementStatus.AccessDenied) return null; return new List<RestorePoint>(); }
            catch (UnauthorizedAccessException) { return null; }
            catch { return new List<RestorePoint>(); }
        }

        /// <summary>Назначить откат к точке; выполнится при перезагрузке. Возвращает текст ошибки или null.</summary>
        public static string Restore(uint seq)
        {
            try
            {
                using (var sr = new ManagementClass(@"\\.\root\default", "SystemRestore", null))
                {
                    var inp = sr.GetMethodParameters("Restore");
                    inp["SequenceNumber"] = seq;
                    var r = sr.InvokeMethod("Restore", inp, null);
                    uint code = Convert.ToUInt32(r["ReturnValue"]);
                    return code == 0 ? null : Loc.T("код ") + code;
                }
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
