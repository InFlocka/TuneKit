using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TuneKit
{
    public class Rec
    {
        // коды ошибок диспетчера устройств — самые частые
        public static string Code(string c)
        {
            switch (c)
            {
                case "28": return Loc.T("нет драйвера");
                case "10": return Loc.T("не запускается");
                case "43": return Loc.T("устройство сообщило об ошибке");
                case "31": case "39": return Loc.T("драйвер не загрузился");
                case "1": case "3": return Loc.T("драйвер повреждён или не настроен");
                case "12": return Loc.T("конфликт ресурсов");
                default: return Loc.T("ошибка, код ") + c;
            }
        }
        public string Level, Title, Detail;   // bad / warn / info / ok
        public Rec(string l, string t, string d) { Level = l; Title = t; Detail = d; }
    }

    public static class Recommendations
    {
        public static List<Rec> For(SystemInfo i)
        {
            var R = new List<Rec>();
            Action<string, string, string> rec = (l, t, d) => R.Add(new Rec(l, t, d));
            if (i.Whea > 0) rec("bad", "WHEA: " + i.Whea + Loc.T(" ошибок железа за 7 дней"), Loc.T("Признак нестабильности (CO, разгон памяти, FCLK). Ослабьте последнее изменение в BIOS и повторите тесты."));
            if (i.KP41 > 0 || i.Unexpected > 0) rec("warn", Loc.T("Аварийные перезагрузки: Kernel-Power 41 — ") + i.KP41 + ", 6008 — " + i.Unexpected, Loc.T("Если это не вы выключали питание — проверьте стабильность (вкладка «Тесты») и блок питания."));
            if (i.XmpOn == false)
            {
                if (i.Laptop) rec("info", Loc.T("Память работает на ") + i.RamNow + Loc.T(" МТ/с, по маркировке модуля — ") + i.RamRated, Loc.T("В BIOS большинства ноутбуков профиля XMP нет — память работает на скорости, которую разрешает ноутбук. Если в BIOS есть XMP/EXPO — включите."));
                else rec("bad", Loc.T("Память работает на ") + i.RamNow + Loc.T(" МТ/с вместо ") + i.RamRated, Loc.T("Включите профиль XMP/EXPO в BIOS (вкладка «BIOS»). Это самый большой бесплатный прирост."));
            }
            if (i.RamModules.Count == 1 && !i.RamType.StartsWith("LP"))
                rec(i.Laptop ? "warn" : "bad", Loc.T("Один модуль памяти — одноканальный режим"), i.Laptop
                    ? Loc.T("Если в ноутбуке есть второй слот — поставьте такой же модуль: в играх двухканал даёт +15–30% к минимальному FPS.")
                    : Loc.T("Поставьте второй такой же модуль: в играх двухканал даёт +15–30% к минимальному FPS."));
            if (i.RamGB > 0 && i.RamGB < 16) rec("warn", Loc.T("Мало памяти: ") + i.RamGB + Loc.T(" ГБ"), Loc.T("Для современных игр и RP-серверов нужно 16–32 ГБ."));
            foreach (var d in i.Disks)
            {
                if (d.Health != "Healthy" && d.Health != "Unknown") rec("bad", Loc.T("Диск ") + d.Name + Loc.T(": состояние ") + d.Health, Loc.T("Сделайте резервную копию данных и проверьте диск в CrystalDiskInfo."));
                if (d.Wear >= 80) rec("warn", Loc.T("Диск ") + d.Name + Loc.T(": износ ") + d.Wear + "%", Loc.T("Ресурс почти выработан — планируйте замену."));
                if (d.Temp >= 70) rec("warn", Loc.T("Диск ") + d.Name + ": " + d.Temp + " °C", Loc.T("Перегрев NVMe: радиатор или обдув."));
                if (d.Spare.HasValue && d.Spare < 20) rec("bad", Loc.T("Диск ") + d.Name + Loc.F(": резерв {0}%", d.Spare), Loc.T("Запасных ячеек почти не осталось. Сохраните данные и замените диск."));
                if ((d.ReadErr ?? 0) + (d.WriteErr ?? 0) > 0) rec("bad", Loc.T("Диск ") + d.Name + Loc.T(": ошибки чтения/записи"), Loc.T("Диск не смог исправить часть данных. Сохраните важное и проверьте диск."));
            }
            foreach (var v in i.Volumes) if (v.FreePct < 10 && v.SizeGB > 30) rec("warn", Loc.T("На диске ") + v.Letter + Loc.T(": свободно только ") + v.FreePct + "%", Loc.T("SSD замедляется при заполнении: освободите хотя бы 15–20%."));
            if (i.ReBar == false) rec("warn", Loc.T("Resizable BAR выключен"), Loc.T("Включите в BIOS (вкладка «BIOS»): +0–10% FPS в части игр."));
            if (i.HVCI) rec("info", Loc.T("Включена целостность памяти (HVCI)"), Loc.T("Стоит 0–5% FPS, в основном когда упор в процессор. Нужна для Valorant и FACEIT — если играете в них, не выключайте. TuneKit её не трогает."));
            if (i.BadDevices.Count > 0) rec("warn", Loc.F("Устройства с ошибкой: {0}", i.BadDevices.Count), string.Join("\n", i.BadDevices.Take(6).Select(d => d[0] + " — " + Rec.Code(d[1]))) + Loc.T("\nОбновите драйвер с сайта производителя или в «Диспетчере устройств»."));
            if (i.TestSigning) rec("bad", Loc.T("Включён тестовый режим драйверов"), Loc.T("С ним не запустятся античиты (Vanguard, FACEIT, EAC, BattlEye). Выключить: bcdedit /set testsigning off и перезагрузка."));
            if (i.KernelDebug) rec("bad", Loc.T("Включена отладка ядра"), Loc.T("Античиты не запустятся. Выключить: bcdedit /debug off и перезагрузка."));
            if (i.SecureBoot == false) rec("info", Loc.T("Secure Boot выключен"), Loc.T("Нужен для Valorant и FACEIT на Windows 11. Включается в BIOS (вкладка «6. BIOS»). На GTA 5 RP не влияет."));
            if (i.Tpm2 == false) rec("info", Loc.T("TPM 2.0 не включён"), Loc.T("Нужен для Valorant и FACEIT. Включается в BIOS: AMD fTPM или Intel PTT."));
            if (i.HAGS != 2) rec("info", Loc.T("Аппаратное планирование GPU (HAGS) выключено"), Loc.T("Можно включить на вкладке «Windows» (нужно для DLSS Frame Generation)."));
            if (i.AppCapture == 1 || i.GameDVR == 1) rec("warn", Loc.T("Включена фоновая запись Xbox Game Bar"), Loc.T("Отнимает ресурсы GPU и диска. Выключается на вкладке «Windows»."));
            if (i.GameMode == 0) rec("info", Loc.T("Игровой режим выключен"), Loc.T("Включается на вкладке «Windows»."));
            var gpu = i.Irq.FirstOrDefault(d => d.Role == "GPU");
            if (gpu != null && (gpu.Cpus.Length == 0 || gpu.Cpus.Contains(0))) rec("info", Loc.T("Прерывания видеокарты на CPU 0 / не закреплены"), Loc.T("CPU 0 загружен системой. Закрепление на другом ядре — вкладка «Windows»."));
            if (i.BiosDate.HasValue && i.BiosDate.Value < DateTime.Now.AddMonths(-18)) rec("info", Loc.T("BIOS от ") + i.BiosDate.Value.ToString("MM.yyyy"), Loc.T("Есть смысл обновить BIOS с сайта производителя платы (новые AGESA/микрокод, стабильность памяти)."));
            if (i.Family.PboCapable && i.Desktop) rec("info", Loc.T("Процессор Ryzen: есть запас в BIOS"), Loc.T("PBO, Curve Optimizer и тайминги памяти — инструкция на вкладке «BIOS», проверка — вкладки «Тесты» и «Память»."));
            if (i.Family.Gen == "Intel" && i.Desktop && i.Family.Model.EndsWith("K")) rec("info", Loc.T("Процессор Intel с разблокированным множителем"), Loc.T("Undervolt и лимиты мощности — инструкция на вкладке «BIOS»."));
            if (R.Count == 0) rec("ok", Loc.T("Явных проблем не найдено"), "");
            return R;
        }

        public static string Format(List<Rec> R)
        {
            var sb = new StringBuilder();
            foreach (var r in R)
            {
                string m = r.Level == "bad" ? "[!!]" : r.Level == "warn" ? "[!] " : r.Level == "info" ? "[i] " : "[OK]";
                sb.Append(m).Append(' ').Append(r.Title).Append("\r\n      ").Append(r.Detail).Append("\r\n\r\n");
            }
            return sb.ToString();
        }
    }
}
