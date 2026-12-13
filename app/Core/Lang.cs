// Языки интерфейса. Русский текст в коде — ключ; перевод берётся из встроенных таблиц Resources\lang\*.json.
// Нет перевода — показывается английский, а если нет и его — русский (и это видно в самопроверке).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace TuneKit
{
    public static class Loc
    {
        public class Language { public string Code, Name; public override string ToString() { return Name; } }

        public static readonly Language[] All = {
            new Language { Code = "en", Name = "English" },
            new Language { Code = "ru", Name = "Русский" },
            new Language { Code = "uk", Name = "Українська" },
            new Language { Code = "pl", Name = "Polski" },
            new Language { Code = "de", Name = "Deutsch" } };

        public const string Default = "en";
        public static string Code = Default;
        static Dictionary<string, string> cur, en;
        static Dictionary<string, string> back;   // перевод → русский ключ
        static readonly Dictionary<string, Dictionary<string, string>> cache = new Dictionary<string, Dictionary<string, string>>();
        public static readonly HashSet<string> Missing = new HashSet<string>();
        public static bool TrackMissing;

        public static CultureInfo Culture
        {
            get
            {
                switch (Code) { case "ru": return CultureInfo.GetCultureInfo("ru-RU"); case "uk": return CultureInfo.GetCultureInfo("uk-UA"); case "pl": return CultureInfo.GetCultureInfo("pl-PL"); case "de": return CultureInfo.GetCultureInfo("de-DE"); default: return CultureInfo.GetCultureInfo("en-US"); }
            }
        }

        public static bool Known(string code) { return All.Any(a => a.Code == code); }

        public static Dictionary<string, string> Table(string code)
        {
            Dictionary<string, string> d;
            if (cache.TryGetValue(code, out d)) return d;
            d = new Dictionary<string, string>();
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("lang." + code + ".json"))
                    if (s != null)
                        using (var r = new StreamReader(s))
                            foreach (var kv in Tools.Json.Deserialize<Dictionary<string, object>>(r.ReadToEnd()))
                                if (kv.Value is string) d[kv.Key] = (string)kv.Value;
            }
            catch { }
            cache[code] = d;
            return d;
        }

        public static void Set(string code)
        {
            Code = Known(code) ? code : Default;
            cur = Code == "ru" ? null : Table(Code);
            en = Table("en");
            back = new Dictionary<string, string>();
            foreach (var a in All)
                if (a.Code != "ru")
                    foreach (var kv in Table(a.Code)) if (!back.ContainsKey(kv.Value)) back[kv.Value] = kv.Key;
        }

        /// <summary>Перевод русского текста на язык интерфейса.</summary>
        public static string T(string ru)
        {
            if (string.IsNullOrEmpty(ru) || cur == null) return ru;
            string v;
            if (cur.TryGetValue(ru, out v)) return v;
            if (TrackMissing && ru.Any(ch => ch >= '\u0400' && ch <= '\u04FF')) lock (Missing) Missing.Add(ru);
            return en != null && en.TryGetValue(ru, out v) ? v : ru;
        }

        /// <summary>string.Format с переводом шаблона и числами в культуре языка.</summary>
        public static string F(string ru, params object[] a) { return string.Format(Culture, T(ru), a); }

        /// <summary>Русский ключ для переведённого текста (для сохранённых настроек, которые не должны зависеть от языка).</summary>
        public static string Back(string text)
        {
            string v; return text != null && back != null && back.TryGetValue(text, out v) ? v : text;
        }

        static List<KeyValuePair<string, string>> pairs;   // (перевод, русский) — длинные первыми
        static List<KeyValuePair<string, string>> Pairs()
        {
            if (pairs != null) return pairs;
            var l = new List<KeyValuePair<string, string>>();
            foreach (var a in All) if (a.Code != "ru") foreach (var kv in Table(a.Code)) if (kv.Value.Trim().Length >= 4 && kv.Value != kv.Key) l.Add(new KeyValuePair<string, string>(kv.Value, kv.Key));
            return pairs = l.OrderByDescending(x => x.Key.Length).ToList();
        }

        /// <summary>Вернуть составной текст (из нескольких переведённых кусков) к русскому — для ключей сохранённых данных.</summary>
        public static string BackDeep(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string b = Back(text); if (b != text) return b;
            foreach (var p in Pairs()) if (text.IndexOf(p.Key, StringComparison.Ordinal) >= 0) text = text.Replace(p.Key, p.Value);
            return text;
        }

        /// <summary>Перевести составной русский текст (сохранённый раньше) на язык интерфейса.</summary>
        public static string TDeep(string text)
        {
            if (string.IsNullOrEmpty(text) || cur == null) return text;
            string ru = BackDeep(text), v;
            if (cur.TryGetValue(ru, out v)) return v;
            foreach (var kv in cur.Where(x => x.Key.Trim().Length >= 4).OrderByDescending(x => x.Key.Length))
                if (ru.IndexOf(kv.Key, StringComparison.Ordinal) >= 0) ru = ru.Replace(kv.Key, kv.Value);
            return ru;
        }

        /// <summary>Перевести тексты из разметки окна (заголовки, кнопки, подсказки).</summary>
        public static void TranslateTree(object o)
        {
            if (Code == "ru" || o == null) return;
            var w = o as Window; if (w != null) w.Title = T(w.Title);
            var tb = o as TextBlock;
            if (tb != null)
            {
                if (tb.Inlines.Count > 1 || (tb.Inlines.Count == 1 && !(tb.Inlines.FirstInline is Run)))
                    foreach (var r in tb.Inlines.OfType<Run>()) r.Text = T(r.Text);
                else if (!string.IsNullOrEmpty(tb.Text)) tb.Text = T(tb.Text);
            }
            var cc = o as ContentControl; if (cc != null && cc.Content is string) cc.Content = T((string)cc.Content);
            var hc = o as HeaderedContentControl; if (hc != null && hc.Header is string) hc.Header = T((string)hc.Header);
            var hi = o as HeaderedItemsControl; if (hi != null && hi.Header is string) hi.Header = T((string)hi.Header);
            var fe = o as FrameworkElement; if (fe != null && fe.ToolTip is string) fe.ToolTip = T((string)fe.ToolTip);
            var dob = o as DependencyObject;
            if (dob != null) foreach (object c in LogicalTreeHelper.GetChildren(dob)) TranslateTree(c);
        }
    }
}
