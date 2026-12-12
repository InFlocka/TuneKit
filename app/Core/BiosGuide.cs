using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TuneKit
{
    /// <summary>Пошаговая инструкция по BIOS под конкретные плату, процессор и память.</summary>
    public static class BiosGuide
    {
        public static string Build(SystemInfo i)
        {
            var L = new List<string>();
            Action<string> add = s => L.Add(s ?? "");
            string b = i.BoardBrand; bool amd = i.IsAmd; var f = i.Family; bool ddr5 = i.RamType == "DDR5";
            string xmpName = amd && ddr5 ? "EXPO" : amd && b == "ASUS" ? "D.O.C.P." : amd && b == "MSI" ? "A-XMP / XMP" : "XMP";
            string xmpPath, pboPath, memPath, rebarPath;
            switch (b)
            {
                case "MSI":
                    xmpPath = "Advanced Mode (F7) → OC → Extreme Memory Profile (XMP/EXPO) → Profile 1. В режиме EZ Mode то же самое — кнопка XMP/A-XMP вверху.";
                    pboPath = "OC → Advanced CPU Configuration → AMD Overclocking (принять предупреждение) → Precision Boost Overdrive";
                    memPath = "OC → Advanced DRAM Configuration";
                    rebarPath = "Settings → Advanced → PCI Subsystem Settings → Above 4G memory = Enabled, Re-Size BAR Support = Enabled";
                    break;
                case "ASUS":
                    xmpPath = "Ai Tweaker → Ai Overclock Tuner → " + xmpName + " I";
                    pboPath = "Ai Tweaker → Precision Boost Overdrive";
                    memPath = "Ai Tweaker → DRAM Timing Control";
                    rebarPath = "Advanced → PCI Subsystem Settings → Above 4G Decoding = Enabled, Re-Size BAR Support = Auto";
                    break;
                case "Gigabyte":
                    xmpPath = "Tweaker → Extreme Memory Profile (X.M.P.) / EXPO → Profile1";
                    pboPath = "Tweaker → Advanced CPU Settings → Precision Boost Overdrive";
                    memPath = "Tweaker → Advanced Memory Settings → Memory Subtimings";
                    rebarPath = "Settings → IO Ports → Above 4G Decoding = Enabled, Re-Size BAR Support = Auto/Enabled";
                    break;
                case "ASRock":
                    xmpPath = "OC Tweaker → DRAM Configuration → Load XMP/EXPO Setting → Profile 1";
                    pboPath = "Advanced → AMD Overclocking → Precision Boost Overdrive";
                    memPath = "OC Tweaker → DRAM Configuration";
                    rebarPath = "Advanced → PCI Configuration → Above 4G Decoding = Enabled, C.A.M. (Re-Size BAR) = Enabled";
                    break;
                default:
                    xmpPath = "раздел разгона (OC/Tweaker) → профиль памяти XMP/EXPO → Profile 1";
                    pboPath = "Advanced → AMD Overclocking → Precision Boost Overdrive";
                    memPath = "раздел таймингов памяти";
                    rebarPath = "PCI Subsystem → Above 4G Decoding = Enabled, Re-Size BAR = Enabled";
                    break;
            }
            string cmos = b == "MSI" ? "перемычка JBAT1 на плате (замкнуть на 5–10 с при выключенном блоке питания) или вынуть батарейку на минуту"
                                     : "перемычка/кнопка Clear CMOS на плате или батарейка на минуту при выключенном блоке питания";
            bool ryzenTune = amd && i.Desktop && f.PboCapable;

            add("ИНСТРУКЦИЯ ПО BIOS — " + i.BoardVendor + " " + i.BoardModel + ", BIOS " + i.BiosVersion);
            add("Процессор: " + i.CpuName + ". Память: " + i.RamGB + " ГБ " + i.RamType + ", " + i.RamNow + " МТ/с.");
            add("");
            add("ПРАВИЛА");
            add("• Меняйте по одному пункту за раз. После каждого — тест на вкладке «Тесты» и замер на вкладке «Замеры».");
            add("• Вход в BIOS: " + (i.Laptop ? "F2 (у некоторых ноутбуков Del, Esc или F10)" : "Del") + " при включении. Сохранить и выйти: F10.");
            if (i.Laptop) add("• Это ноутбук: в BIOS большинства ноутбуков нет XMP, PBO, Curve Optimizer и таймингов памяти. Если нужного пункта нет — просто пропустите шаг; обходить ограничения сторонними утилитами не стоит.");
            add("• Если ПК не стартует после изменения: подождите — плата сама откатится после 2–3 неудачных попыток. Не помогло — сброс CMOS: " + cmos + ".");
            add("• Перед первым изменением сфотографируйте экраны BIOS" + (b == "MSI" ? " или сохраните профиль (OC Profile → Save)" : b != "Other" ? " или сохраните профиль настроек BIOS" : "") + ".");
            if (i.BiosDate.HasValue && i.BiosDate.Value < DateTime.Now.AddMonths(-18))
                add("• BIOS старый (" + i.BiosDate.Value.ToString("MM.yyyy") + "). Сначала обновите его с сайта " + i.BoardVendor + " для " + i.BoardModel + " — обновление сбросит настройки.");
            add("");
            add("ШАГ 1. Профиль памяти " + xmpName);
            if (i.XmpOn == true) add("✔ Уже включён: память работает на " + i.RamNow + " МТ/с.");
            else
            {
                add("Путь: " + xmpPath);
                if (i.RamRated.HasValue) add("После включения память должна работать на " + i.RamRated + " МТ/с (сейчас " + i.RamNow + ").");
            }
            add("");
            add("ШАГ 2. Resizable BAR");
            if (i.ReBar == true) add("✔ Уже включён.");
            else
            {
                add("Путь: " + rebarPath);
                add("Условие: Windows установлена в режиме UEFI, CSM = Disabled (Boot → CSM). Если CSM был включён и Windows установлена в старом режиме Legacy — сначала MBR2GPT, иначе не загрузится.");
            }
            add("");
            if (amd && (i.Laptop || f.Mobile))
            {
                add("ШАГ 3–4. PBO и Curve Optimizer");
                add("На ноутбуках AMD эти настройки в BIOS обычно недоступны — пропустите. Режим производительности выбирается в фирменной утилите ноутбука (Armoury Crate, Lenovo Vantage и т.п.).");
            }
            else if (amd && f.PboCapable)
            {
                add("ШАГ 3. Precision Boost Overdrive (PBO) — лимиты мощности");
                add("Путь: " + pboPath + " → Precision Boost Overdrive = Advanced → PBO Limits = Manual");
                if (f.X3D)
                    add(f.Gen == "Zen5" ? "У Ryzen 9000X3D лимиты разблокированы, но выигрыш в играх маленький: оставьте Auto, переходите к шагу 4."
                                        : "У X3D-процессоров этого поколения лимиты PBO заблокированы. Пропустите, переходите к шагу 4.");
                else if (f.Tdp65 && (f.Gen == "Zen2" || f.Gen == "Zen3"))
                {
                    add("Процессор 65 Вт — по умолчанию PPT 76 Вт / TDC 60 А / EDC 90 А, в играх он упирается в эти лимиты.");
                    add("  PPT Limit = 120 (Вт)    TDC Limit = 80 (А)    EDC Limit = 120 (А)");
                    add("  Precision Boost Overdrive Scalar = Auto,  Max CPU Boost Clock Override = 0 (позже можно +50…+200, с тестом)");
                    add("Проверка: на вкладке «Датчики» во время теста лимит PPT больше не должен стоять на 100%.");
                }
                else if (f.Tdp65 && f.Model.EndsWith("G"))
                    add("Процессор со встроенной графикой (серия G): PBO = Enabled, лимиты оставьте Auto — режима 105 Вт у этих моделей нет, основной выигрыш от шага 4 и памяти.");
                else if (f.Tdp65)
                {
                    add("Процессор 65 Вт. Включите режим 105 Вт — официальные лимиты AMD для этой платформы:");
                    add("  PPT Limit = 142 (Вт)    TDC Limit = 110 (А)    EDC Limit = 170 (А)");
                    add("  (у многих плат то же самое называется «Eco Mode / cTDP = 105W»)");
                }
                else add("Процессор 105+ Вт: запас по лимитам небольшой. PBO = Enabled (или Motherboard), лимиты не трогайте — основной выигрыш от шага 4.");
                add("");
                add("ШАГ 4. Curve Optimizer (CO) — понижение напряжения ядер");
                add("Путь: " + pboPath + " → Curve Optimizer → All Cores");
                add("  All Core Curve Optimizer Sign = Negative");
                add("  All Core Curve Optimizer Magnitude = 10");
                add("  (Sign = Negative + Magnitude = 10 — это и есть «−10». Просто «10» без Negative поднимет напряжение.)");
                string max = f.Gen == "Zen4" || f.Gen == "Zen5" || f.X3D ? "−20…−30" : "−15…−25";
                add("Дальше шагами по 5 (−15, −20 …). Типичный предел для этого поколения: " + max + ".");
                add("После каждого шага: вкладка «Тесты» → «Тест по ядрам» (60–180 с на ядро) → без ошибок → CoreCycler на ночь.");
                add("Если ошибка на одном ядре — переключите Curve Optimizer на Per Core и для этого ядра уменьшите значение на 3–5 (например −20 → −15). Номер ядра TuneKit пишет в результате теста.");
                add("Признак нестабильного CO: ошибки WHEA в журнале, вылеты на рабочем столе/в простое, перезагрузки при лёгкой нагрузке.");
            }
            else if (!amd)
            {
                add("ШАГ 3. Лимиты питания Intel");
                if ((f.IntelGen == 13 || f.IntelGen == 14) && i.Desktop)
                    add("• Ваш процессор — Core 13/14 поколения: обязательно обновите BIOS (микрокод 0x12B и новее) и выберите профиль «Intel Default Settings» — это защищает процессор от деградации.");
                if (i.Laptop) add("• На ноутбуке лимиты задаёт производитель — режим выбирается в фирменной утилите (вентиляторы/производительность). В BIOS обычно менять нечего.");
                else
                {
                    add("• Лимиты мощности (PL1/PL2) оставьте как задаёт профиль Intel или плата; поднимать их имеет смысл только при хорошем охлаждении.");
                    add("• Андервольт" + (b == "MSI" ? " (CPU Lite Load)" : b == "ASUS" ? " (AC/DC Load Line)" : "") + " — по желанию, маленькими шагами, с тестом на вкладке «Тесты». На многих платах для новых Intel он заблокирован — тогда пропустите.");
                }
            }
            add("");
            add("ШАГ 5. Тайминги памяти (необязательно, самый долгий шаг)");
            add("Путь: " + memPath);
            add("Перед началом сделайте снимок текущих таймингов (вкладка «Память» → «Считать тайминги» для Ryzen) — это ваша точка отката.");
            add("После КАЖДОГО изменения: TestMem5 с конфигом «Extreme @ anta777» (3 цикла, ~1,5 ч) — 0 ошибок.");
            int mclk = Math.Max(1, i.RamNow / 2);
            if (!ddr5)
            {
                if (amd) add("• Infinity Fabric: FCLK = " + mclk + " МГц (половина от " + i.RamNow + "), UCLK = MCLK (режим 1:1). Выше 1800–1900 обычно нестабильно.");
                add("• tRFC — самый большой выигрыш. Снижайте шагами ~50 тактов. Ориентиры по времени:");
                add("    " + string.Join(";  ", new[] { 350, 320, 300, 280, 260 }.Select(ns => ns + " нс = " + Math.Round(ns * mclk / 1000.0) + " тактов")));
                add("    Ориентиры (зависят от ревизии чипов, проверяются только тестом): Hynix и Micron 16 Гбит — примерно 260–320 нс, Samsung B-die — 160–200 нс.");
                add("• Вторичные (держат почти все комплекты при 1.35–1.40 В): tRRDS 4, tRRDL 6, tFAW 16, tWTRS 4, tWTRL 12, tRTP 8, tWR 16.");
                add("• Первичные: tRCD/tRP −1…−2 от XMP; tRAS ≥ tCL + tRCD; tRC = tRP + tRAS. С Gear Down Mode = Enabled tCL должен быть чётным.");
                add("• Напряжение памяти (DRAM Voltage) — не выше 1.40 В." + (amd ? " tRFC2/tRFC4 на Ryzen не используются — не трогайте." : ""));
            }
            else
            {
                if (amd) add("• Infinity Fabric: FCLK = 2000 МГц, UCLK = MCLK (1:1) при EXPO 6000.");
                add("• tRFC: снижайте шагами ~50 тактов (Hynix держат ~160–200 нс).");
                add("• tREFI: можно поднять до 50000–65535 — заметный прирост, но только если модули не греются выше 50 °C.");
                add("• VDD/VDDQ — не выше 1.40 В" + (amd ? ", VSOC — не выше 1.25 В." : "."));
                if (amd) add("• Memory Context Restore = Enabled — быстрая загрузка без долгой тренировки памяти.");
            }
            add("");
            add("ШАГ 6. Прочее");
            if (amd && (f.Gen == "Zen2" || f.Gen == "Zen3")) add("• Power Supply Idle Control = Typical Current Idle — от редких перезагрузок в простое после разгона.");
            add(amd ? "• Global C-State Control — оставьте Auto/Enabled (без него процессор хуже бустит)."
                    : "• C-States оставьте включёнными (Auto) — без них процессор хуже бустит и сильнее греется в простое.");
            add("• Вентиляторы: тихая кривая до 60 °C, полные обороты к 80–85 °C.");
            add("");
            add("ПОРЯДОК И ПРОВЕРКА");
            add("1) XMP/EXPO → вкладка «Память»: " + (amd ? "«Считать тайминги» и " : "") + "TestMem5 Extreme @ anta777.");
            add("2) ReBAR → игра.");
            if (ryzenTune)
            {
                add("3) PBO-лимиты → тест всех ядер 10 мин, без ошибок и WHEA.");
                add("4) CO −10 → тест по ядрам → CoreCycler на ночь → −15 … пока стабильно.");
            }
            else add("3) Настройки процессора (если меняли) → тест всех ядер 10 мин и тест по ядрам, без ошибок и WHEA.");
            add("5) Тайминги памяти по одному → TestMem5 после каждого.");
            add("6) В конце — 30–60 минут игры: «Датчики» → «Записать игровую сессию», анализ покажется сам.");
            return string.Join("\r\n", L);
        }
    }
}
