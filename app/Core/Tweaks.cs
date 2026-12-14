using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TuneKit
{
    public class TweakItem
    {
        public string Kind, Title, Detail, State = "", Current = "";
        public bool Default;
        public bool Ok;            // уже в нужном состоянии — менять не нужно
        public string Now = "";    // текущее состояние коротко: «вкл», «выкл»
        public int RecCpu = -1;    // для прерываний: рекомендуемый логический процессор
        public string Why = "";    // почему рекомендуем именно его
        public string Attached = ""; // для USB: что подключено к контроллеру
        public bool Key;             // для прерываний: важное устройство (своё ядро)
        public Action<ChangeSet, TweakItem> Apply;
        public List<PowerPlan> Plans;
        public string CurGuid, Guid;
        public IrqDevice Device;
        public int Cpu;
    }

    /// <summary>Вкладка «Windows»: план питания, HAGS, игровой режим, Game Bar, MSI и прерывания.</summary>
    public static class Tweaks
    {
        /// <summary>Номер ядра → оценка из «Теста по ядрам» (быстрые ядра — для прерываний).</summary>
        public static Dictionary<int, double> CoreScores = new Dictionary<int, double>();

        const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e",
                     Saver = "a1841308-3541-4fab-bc81-f71556f20b4a", Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

        /// <summary>Ядра-кандидаты для прерываний: первый поток каждого физического ядра, кроме ядра 0
        /// (на нём работает сама Windows), у гибридных Intel — только P-ядра. Порядок: самые быстрые по
        /// «Тесту по ядрам», а без теста — ядра 2, 3, 4… и ядро 1 последним.</summary>
        public static List<int> IrqCandidates(SystemInfo i, out bool byScore)
        {
            var first = i.CoreFirstCpus().ToList();
            int maxEff = i.EffClass.Length > 0 ? i.EffClass.Max() : 0;
            var good = first.Where(c => i.CoreOfCpu(c) != 0 && !IsECore(i, c, maxEff)).ToList();
            if (good.Count == 0) good = first.Where(c => i.CoreOfCpu(c) != 0).ToList();
            if (good.Count == 0) good = first.Count > 0 ? first : new List<int> { 0 };
            byScore = CoreScores.Count(k => k.Key != 0) >= 3;
            if (byScore)
                return good.OrderByDescending(c => { double v; return CoreScores.TryGetValue(i.CoreOfCpu(c), out v) ? v : 0; }).ToList();
            return good.Where(c => i.CoreOfCpu(c) != 1).Concat(good.Where(c => i.CoreOfCpu(c) == 1)).ToList();
        }

        /// <summary>Встроенное видео процессора (Radeon Graphics в Ryzen, Intel UHD/Iris) или базовый адаптер Windows.</summary>
        public static bool IsIntegratedGpu(IrqDevice d)
        {
            return Regex.IsMatch(d.Name ?? "", @"^(AMD )?Radeon\(TM\) Graphics$|^AMD Radeon Graphics$|Radeon\(TM\) Vega|Radeon\(TM\) \d{3}M|Radeon \d{3}M|Intel.*(UHD|Iris|HD Graphics|Arc\(TM\) Graphics)|Microsoft Basic", RegexOptions.IgnoreCase);
        }

        /// <summary>Важное для игры устройство: ему — своё физическое ядро. Остальным своё ядро не нужно.</summary>
        public static bool IsKeyIrq(IrqDevice d)
        {
            int r = IrqRank(d);
            return r == 0 || r == 1 || r == 2 || r == 4;
        }

        public static bool ScoresKnown { get { return CoreScores.Count(k => k.Key != 0) >= 3; } }

        public static bool IsECore(SystemInfo i, int cpu, int maxEff)
        {
            return i.Hybrid && cpu < i.EffClass.Length && i.EffClass[cpu] < maxEff;
        }

        /// <summary>Порядок важности: видеокарта → USB с мышью → USB с клавиатурой → остальные USB → проводная сеть → Wi-Fi.</summary>
        public static int IrqRank(IrqDevice d)
        {
            if (d.Role == "GPU") return 0;
            if (d.Role == "USB") return d.HasKind(Loc.T("мышь")) ? 1 : d.HasKind(Loc.T("клавиатура")) ? 2 : 3;
            return Regex.IsMatch(d.Name, @"Wi-?Fi|Wireless|802\.11", RegexOptions.IgnoreCase) ? 5 : 4;
        }

        public static string AttachedText(IrqDevice d)
        {
            if (d.Attached.Count == 0) return d.Role == "USB" ? Loc.T("сейчас к нему ничего не подключено (или Windows не сообщает)") : "";
            return string.Join(", ", d.Attached.Select(a => a.Name + (a.Kinds.Count > 0 ? " (" + string.Join(", ", a.Kinds) + ")" : "")));
        }

        public static List<TweakItem> For(SystemInfo i)
        {
            var T = new List<TweakItem>();
            string cur = (i.PowerGuid ?? "").ToLowerInvariant();
            var plans = i.PowerPlans.ToList();
            string target, rec; bool ok;
            bool intel = i.CpuVendor == "Intel";
            bool perfName = Regex.IsMatch(i.PowerName ?? "", "Максимальн|Высок|Ultimate|High perf|Performance|Bitsum|ExitLag", RegexOptions.IgnoreCase);
            if (intel)
            {
                rec = Loc.T("Для Intel рекомендуется «Высокая производительность» или «Максимальная производительность».");
                if (!plans.Any(p => p.Guid == HighPerf)) plans.Add(new PowerPlan { Guid = HighPerf, Name = Loc.T("Высокая производительность (будет создан)") });
                target = cur == HighPerf || cur == Ultimate ? cur : HighPerf;
            }
            else
            {
                rec = Loc.T("Для игр подходит любой, кроме «Экономии энергии». На Ryzen «Сбалансированный» с драйвером чипсета AMD работает не хуже.");
                target = cur != Saver ? cur : Balanced;
            }
            if (cur == Saver || Regex.IsMatch(i.PowerName ?? "", "Эконом|Power saver", RegexOptions.IgnoreCase)) ok = false;
            else ok = !intel || cur == HighPerf || cur == Ultimate || perfName;
            if (ok) target = cur;
            T.Add(new TweakItem
            {
                Kind = "power", Title = Loc.T("План питания"), Current = i.PowerName, State = ok ? Loc.T("✔ подходит для игр, менять не нужно") : Loc.T("⚠ стоит сменить"),
                Detail = rec, Default = !ok, Ok = ok, Now = i.PowerName, Plans = plans, CurGuid = cur, Guid = target,
                Apply = (c, t) => c.SetPowerPlan(t.CurGuid, t.Guid)
            });
            T.Add(new TweakItem
            {
                Kind = "tweak", Title = Loc.T("Аппаратное планирование GPU (HAGS)"),
                Detail = Loc.T("Нужно для Frame Generation, снижает задержку. Действует после перезагрузки."), Default = i.HAGS != 2, Ok = i.HAGS == 2, Now = i.HAGS == 2 ? Loc.T("включено") : Loc.T("выключено"), State = Loc.T("включить"),
                Apply = (c, t) => c.SetReg(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)
            });
            T.Add(new TweakItem
            {
                Kind = "tweak", Title = Loc.T("Игровой режим Windows"),
                Detail = Loc.T("Даёт игре приоритет и откладывает обновления во время игры."), Default = i.GameMode == 0, Ok = i.GameMode != 0, Now = i.GameMode == 0 ? Loc.T("выключен") : Loc.T("включён"), State = Loc.T("включить"),
                Apply = (c, t) => { c.SetReg(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1); c.SetReg(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode", 1); }
            });
            bool dvr = i.AppCapture == 1 || i.GameDVR == 1;
            T.Add(new TweakItem
            {
                Kind = "tweak", Title = Loc.T("Фоновая запись Xbox Game Bar"),
                Detail = Loc.T("Фоновая запись игры тратит ресурсы видеокарты и диска."), Default = dvr, Ok = !dvr, Now = dvr ? Loc.T("включена") : Loc.T("выключена"), State = Loc.T("выключить"),
                Apply = (c, t) => { c.SetReg(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", 0); c.SetReg(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0); }
            });
            foreach (var g in i.Irq.Where(d => d.Role == "GPU" && d.Msi != 1))
                T.Add(new TweakItem
                {
                    Kind = "tweak", Title = Loc.T("Режим MSI для видеокарты: ") + g.Name, Detail = Loc.T("Меньше задержка прерываний. Действует после перезагрузки."), Default = true, Ok = false, Now = Loc.T("выключен"), State = Loc.T("включить"), Device = g,
                    Apply = (c, t) => c.SetReg(t.Device.Base + @"\MessageSignaledInterruptProperties", "MSISupported", 1)
                });
            bool byScore;
            var cand = IrqCandidates(i, out byScore);
            int maxEff = i.EffClass.Length > 0 ? i.EffClass.Max() : 0;
            // встроенное видео не трогаем, если есть отдельная видеокарта: монитор подключён к ней, игра идёт через неё
            bool hasDiscrete = i.Irq.Any(d => d.Role == "GPU" && !IsIntegratedGpu(d));
            var devs = i.Irq.Where(d => !(hasDiscrete && d.Role == "GPU" && IsIntegratedGpu(d)))
                            .OrderBy(d => IsKeyIrq(d) ? 0 : 1).ThenBy(IrqRank).ThenBy(d => d.Attached.Count).ToList();   // при равенстве — контроллер, где меньше устройств (мышь там одна)
            var recUsed = new HashSet<int>();   // физические ядра, уже отданные (по рекомендации) более важным устройствам
            var curUsed = new HashSet<int>();
            var keyRecs = new List<KeyValuePair<int, int>>();   // (ранг, CPU) — куда уже рекомендованы важные устройства
            // когда свободных ядер нет: делим ядро с наименее важным из важных (клавиатура, сеть), а не с видеокартой и мышью
            Func<int> shareCpu = () => keyRecs.Count == 0 ? cand.Last() : keyRecs.OrderByDescending(k => k.Key).ThenBy(k => keyRecs.Count(x => i.CoreOfCpu(x.Value) == i.CoreOfCpu(k.Value))).First().Value;   // физические ядра, на которых сейчас стоят более важные устройства
            foreach (var d in devs)
            {
                string roleName = d.Role == "GPU" ? Loc.T("Видеокарта") : d.Role == "USB" ? Loc.T("USB-контроллер") : Loc.T("Сеть");
                bool key = IsKeyIrq(d);
                int curCpu = d.Cpus.Length > 0 ? d.Cpus[0] : -1;
                int curCore = curCpu >= 0 ? i.CoreOfCpu(curCpu) : -1;
                bool curValid = curCpu >= 0 && curCore != 0 && !IsECore(i, curCpu, maxEff) && curCpu < 64;
                // рекомендация: без «Теста по ядрам» ни одно ядро не быстрее другого — правильный текущий выбор оставляем
                int recCpu = -1; string why;
                if (!key)
                {
                    // неважное устройство: своё ядро не забираем; если сейчас стоит на ядре важного — предлагаем свободное
                    bool onKey = curCore >= 0 && recUsed.Contains(curCore);
                    var free = cand.Where(c => !recUsed.Contains(i.CoreOfCpu(c))).ToList();
                    recCpu = curCpu >= 0 && !onKey && curCore != 0 ? curCpu : free.Count > 0 ? free[0] : shareCpu();
                    why = onKey ? Loc.T("Сейчас делит ядро с важным устройством (видеокарта, мышь, сеть) — лучше перенести на свободное.")
                        : Loc.T("На игру почти не влияет — можно не трогать. Своё ядро ему не нужно.");
                }
                else if (curValid && !recUsed.Contains(curCore) && (!byScore || cand.Take(Math.Max(1, devs.Count)).Contains(curCpu)))
                { recCpu = curCpu; why = Loc.T("Сейчас уже правильно: своё ядро, не ядро 0 — менять не нужно."); }
                else
                {
                    var free = cand.Where(c => !recUsed.Contains(i.CoreOfCpu(c))).ToList();
                    recCpu = free.Count > 0 ? free[0] : shareCpu();
                    why = curCpu < 0 ? Loc.T("Сейчас Windows сама выбирает ядро (часто ядро 0, где и так много работы).") :
                          curCore == 0 ? Loc.T("Сейчас стоит на ядре 0 — там работает сама Windows.") :
                          IsECore(i, curCpu, maxEff) ? Loc.T("Сейчас стоит на E-ядре — оно медленнее.") :
                          recUsed.Contains(curCore) ? Loc.T("Сейчас делит физическое ядро с более важным устройством.") :
                          Loc.T("По «Тесту по ядрам» есть ядро быстрее.");
                    if (cand.Count <= recUsed.Count) why += Loc.T(" Свободных ядер меньше, чем устройств — менее важные делят ядро, это нормально.");
                }
                bool bad;
                if (key)
                {
                    recUsed.Add(i.CoreOfCpu(recCpu)); keyRecs.Add(new KeyValuePair<int, int>(IrqRank(d), recCpu));
                    bad = curCpu < 0 || curCore == 0 || curUsed.Contains(curCore) || IsECore(i, curCpu, maxEff);
                    if (curCore >= 0) curUsed.Add(curCore);
                }
                else bad = curCore >= 0 && curUsed.Contains(curCore);   // мешает важному устройству
                string title = roleName;
                if (d.Role == "USB")
                {
                    var names = d.Attached.Where(a => a.Kinds.Count > 0).Select(a => a.Name).Concat(d.Attached.Where(a => a.Kinds.Count == 0).Select(a => a.Name)).Take(3).ToList();
                    title = names.Count > 0 ? "USB: " + string.Join(", ", names) + (d.Attached.Count > 3 ? Loc.T(" и ещё ") + (d.Attached.Count - 3) : "") : Loc.T("USB-контроллер (пусто)");
                }
                T.Add(new TweakItem
                {
                    Kind = "irq", Title = title, Current = d.Name,
                    Now = curCpu >= 0 ? string.Join(", ", d.Cpus.Select(c => i.FormatCpu(c))) : Loc.T("не задано — решает Windows"),
                    Default = bad && recCpu != curCpu, Ok = !bad, Key = key,
                    Device = d, RecCpu = recCpu, Why = why, Attached = AttachedText(d),
                    Cpu = bad || (curCpu < 0 && key) ? recCpu : curCpu < 0 ? recCpu : curCpu,   // плохой текущий выбор — сразу предлагаем рекомендуемый
                    Apply = (c, t) =>
                    {
                        string p = t.Device.Base + @"\Affinity Policy";
                        c.SetReg(p, "DevicePolicy", 4);
                        c.SetReg(p, "AssignmentSetOverride", SystemInfo.CpuToMask(t.Cpu), RegistryValueKind.Binary);
                    }
                });
            }
            return T;
        }

        public static string Apply(IEnumerable<TweakItem> selected)
        {
            var c = new ChangeSet(); var msg = new List<string>();
            msg.Add(c.RestorePoint(Loc.T("настройка Windows")));
            foreach (var t in selected)
            {
                try
                {
                    c.CurrentItem = ChangeSet.ItemKey(t.Kind == "irq" ? "irq|" + t.Title : t.Title);
                    t.Apply(c, t);
                    msg.Add("✔ " + t.Title + (t.Kind == "irq" ? " → CPU " + t.Cpu : t.Kind == "power" ? ": " + (t.Plans.FirstOrDefault(p => p.Guid == t.Guid) ?? new PowerPlan { Name = t.Guid }).Name : ""));
                }
                catch (Exception ex) { msg.Add("✖ " + t.Title + ": " + ex.Message); }
            }
            msg.Add(Loc.T("Резервная копия: ") + c.Save());
            msg.Add(Loc.T("Перезагрузите ПК, чтобы изменения вступили в силу. После перезагрузки нажмите «Сканировать систему» и проверьте раздел ПРЕРЫВАНИЯ."));
            return string.Join("\r\n", msg);
        }
    }
}
