using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TuneKit
{
    public class Rec
    {
        public string Level, Title, Detail;   // bad / warn / info / ok
        public Rec(string l, string t, string d) { Level = l; Title = t; Detail = d; }
    }

    public static class Recommendations
    {
        public static List<Rec> For(SystemInfo i)
        {
            var R = new List<Rec>();
            Action<string, string, string> rec = (l, t, d) => R.Add(new Rec(l, t, d));
            if (i.Whea > 0) rec("bad", "WHEA: " + i.Whea + " ошибок железа за 7 дней", "Признак нестабильности (CO, разгон памяти, FCLK). Ослабьте последнее изменение в BIOS и повторите тесты.");
            if (i.KP41 > 0 || i.Unexpected > 0) rec("warn", "Аварийные перезагрузки: Kernel-Power 41 — " + i.KP41 + ", 6008 — " + i.Unexpected, "Если это не вы выключали питание — проверьте стабильность (вкладка «Тесты») и блок питания.");
            if (i.XmpOn == false)
            {
                if (i.Laptop) rec("info", "Память работает на " + i.RamNow + " МТ/с, по маркировке модуля — " + i.RamRated, "В BIOS большинства ноутбуков профиля XMP нет — память работает на скорости, которую разрешает ноутбук. Если в BIOS есть XMP/EXPO — включите.");
                else rec("bad", "Память работает на " + i.RamNow + " МТ/с вместо " + i.RamRated, "Включите профиль XMP/EXPO в BIOS (вкладка «BIOS»). Это самый большой бесплатный прирост.");
            }
            if (i.RamModules.Count == 1 && !i.RamType.StartsWith("LP"))
                rec(i.Laptop ? "warn" : "bad", "Один модуль памяти — одноканальный режим", i.Laptop
                    ? "Если в ноутбуке есть второй слот — поставьте такой же модуль: в играх двухканал даёт +15–30% к минимальному FPS."
                    : "Поставьте второй такой же модуль: в играх двухканал даёт +15–30% к минимальному FPS.");
            if (i.RamGB > 0 && i.RamGB < 16) rec("warn", "Мало памяти: " + i.RamGB + " ГБ", "Для современных игр и RP-серверов нужно 16–32 ГБ.");
            foreach (var d in i.Disks)
            {
                if (d.Health != "Healthy" && d.Health != "Unknown") rec("bad", "Диск " + d.Name + ": состояние " + d.Health, "Сделайте резервную копию данных и проверьте диск в CrystalDiskInfo.");
                if (d.Wear >= 80) rec("warn", "Диск " + d.Name + ": износ " + d.Wear + "%", "Ресурс почти выработан — планируйте замену.");
                if (d.Temp >= 70) rec("warn", "Диск " + d.Name + ": " + d.Temp + " °C", "Перегрев NVMe: радиатор или обдув.");
            }
            foreach (var v in i.Volumes) if (v.FreePct < 10 && v.SizeGB > 30) rec("warn", "На диске " + v.Letter + ": свободно только " + v.FreePct + "%", "SSD замедляется при заполнении: освободите хотя бы 15–20%.");
            if (i.ReBar == false) rec("warn", "Resizable BAR выключен", "Включите в BIOS (вкладка «BIOS»): +0–10% FPS в части игр.");
            if (i.HVCI) rec("info", "Включена целостность памяти (HVCI)", "Защита Windows, стоит 0–5% FPS. Отключать или нет — решайте сами: Безопасность Windows → Безопасность устройства → Изоляция ядра. Программа её не трогает.");
            if (i.HAGS != 2) rec("info", "Аппаратное планирование GPU (HAGS) выключено", "Можно включить на вкладке «Windows» (нужно для DLSS Frame Generation).");
            if (i.AppCapture == 1 || i.GameDVR == 1) rec("warn", "Включена фоновая запись Xbox Game Bar", "Отнимает ресурсы GPU и диска. Выключается на вкладке «Windows».");
            if (i.GameMode == 0) rec("info", "Игровой режим выключен", "Включается на вкладке «Windows».");
            var gpu = i.Irq.FirstOrDefault(d => d.Role == "GPU");
            if (gpu != null && (gpu.Cpus.Length == 0 || gpu.Cpus.Contains(0))) rec("info", "Прерывания видеокарты на CPU 0 / не закреплены", "CPU 0 загружен системой. Закрепление на другом ядре — вкладка «Windows».");
            if (i.BiosDate.HasValue && i.BiosDate.Value < DateTime.Now.AddMonths(-18)) rec("info", "BIOS от " + i.BiosDate.Value.ToString("MM.yyyy"), "Есть смысл обновить BIOS с сайта производителя платы (новые AGESA/микрокод, стабильность памяти).");
            if (i.Family.PboCapable && i.Desktop) rec("info", "Процессор Ryzen: есть запас в BIOS", "PBO, Curve Optimizer и тайминги памяти — инструкция на вкладке «BIOS», проверка — вкладки «Тесты» и «Память».");
            if (i.Family.Gen == "Intel" && i.Desktop && i.Family.Model.EndsWith("K")) rec("info", "Процессор Intel с разблокированным множителем", "Undervolt и лимиты мощности — инструкция на вкладке «BIOS».");
            if (R.Count == 0) rec("ok", "Явных проблем не найдено", "");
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
