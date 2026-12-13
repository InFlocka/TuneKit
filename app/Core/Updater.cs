using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TuneKit
{
    public class Settings
    {
        public bool AutoUpdate { get; set; }
        public string Language { get; set; }
        public Dictionary<string, bool> Choices { get; set; }
        public Settings() { AutoUpdate = true; Language = Loc.Default; Choices = new Dictionary<string, bool>(); }

        static string FileName { get { return Path.Combine(Util.LocalDir, "settings.json"); } }
        static string ChoicesFile { get { return Path.Combine(Util.DataDir, "choices.json"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(FileName))
                {
                    var d = Tools.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(FileName).TrimStart('﻿'));
                    object v; if (d.TryGetValue("AutoUpdate", out v) && v is bool) s.AutoUpdate = (bool)v;
                    if (d.TryGetValue("Language", out v) && v is string && Loc.Known((string)v)) s.Language = (string)v;
                }
            }
            catch { }
            try
            {
                if (File.Exists(ChoicesFile))
                    foreach (var kv in Tools.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(ChoicesFile).TrimStart('﻿')))
                        if (kv.Value is bool) s.Choices[kv.Key] = (bool)kv.Value;
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try { File.WriteAllText(FileName, Tools.Json.Serialize(new Dictionary<string, object> { { "AutoUpdate", AutoUpdate }, { "Language", Language } }), new UTF8Encoding(false)); } catch { }
            try { File.WriteAllText(ChoicesFile, Tools.Json.Serialize(Choices), new UTF8Encoding(true)); } catch { }
        }

        public static string ChoiceKey(string prefix, string title) { return prefix + "|" + Regex.Replace(Loc.BackDeep(title), @"\s*\(\d+ шт\.\)", "").Trim(); }
        public bool Initial(string key, bool def) { bool v; return Choices.TryGetValue(key, out v) ? v : def; }
    }

    public class UpdateInfo { public string State, Version, Path, Error; }   // ready / latest / noasset / error

    /// <summary>
    /// Автообновление: при запуске TuneKit спрашивает GitHub (последний выпуск). Есть версия новее —
    /// скачивает TuneKit-Setup.exe, сверяет SHA256 и ставит тихо при закрытии или по кнопке.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "unp1uggedd/TuneKit";
        public const string AppId = "{8C4D2B0E-6F1A-4E57-9B3C-2A7D5E9F1C40}";
        public static UpdateInfo Current;
        static bool applied;

        static string Dir { get { string d = Path.Combine(Util.LocalDir, "update"); Directory.CreateDirectory(d); return d; } }

        public static string InstallDir()
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var k = r.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId + "_is1"))
                    {
                        string p = k == null ? null : k.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(p)) return p.TrimEnd('\\');
                    }
                }
                catch { }
            }
            return null;
        }

        public static Task<UpdateInfo> CheckAsync()
        {
            string test = Environment.GetEnvironmentVariable("TUNEKIT_UPDATE_TEST");
            if (!string.IsNullOrEmpty(test) && File.Exists(test))
                return Task.FromResult(Current = new UpdateInfo { State = "ready", Version = Loc.T("проверочное"), Path = test });
            return Task.Run(() => Current = Check());
        }

        static UpdateInfo Check()
        {
            try
            {
                Dictionary<string, object> rel;
                using (var w = Tools.Web()) rel = Tools.Json.Deserialize<Dictionary<string, object>>(w.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest"));
                string ver = rel["tag_name"].ToString().TrimStart('v', 'V');
                Version nv, cv;
                if (!System.Version.TryParse(ver, out nv) || !System.Version.TryParse(App.Version, out cv)) return new UpdateInfo { State = "error", Error = Loc.T("непонятный номер версии: ") + ver };
                if (nv <= cv) return new UpdateInfo { State = "latest", Version = ver };
                var assets = ((ArrayList)rel["assets"]).Cast<Dictionary<string, object>>().ToList();
                var a = assets.FirstOrDefault(x => (string)x["name"] == "TuneKit-Setup.exe");
                var s = assets.FirstOrDefault(x => (string)x["name"] == "TuneKit-Setup.exe.sha256");
                if (a == null || s == null) return new UpdateInfo { State = "noasset", Version = ver };
                string outp = Path.Combine(Dir, "TuneKit-Setup-" + ver + ".exe");
                string want;
                using (var w = Tools.Web()) want = Regex.Match(Encoding.UTF8.GetString(w.DownloadData((string)s["browser_download_url"])), @"\b[0-9a-fA-F]{64}\b").Value.ToLowerInvariant();
                if (want.Length == 0) return new UpdateInfo { State = "error", Version = ver, Error = Loc.T("в выпуске нет контрольной суммы") };
                if (!(File.Exists(outp) && Tools.Sha256(outp) == want))
                {
                    using (var w = Tools.Web()) w.DownloadFile((string)a["browser_download_url"], outp + ".part");
                    if (Tools.Sha256(outp + ".part") != want) { File.Delete(outp + ".part"); return new UpdateInfo { State = "error", Version = ver, Error = Loc.T("контрольная сумма не совпала — файл удалён") }; }
                    if (File.Exists(outp)) File.Delete(outp);
                    File.Move(outp + ".part", outp);
                }
                foreach (var f in new DirectoryInfo(Dir).GetFiles("TuneKit-Setup-*")) if (f.FullName != outp) try { f.Delete(); } catch { }
                return new UpdateInfo { State = "ready", Version = ver, Path = outp };
            }
            catch (Exception ex) { return new UpdateInfo { State = "error", Error = ex.Message }; }
        }

        /// <summary>Тихая установка скачанного обновления; relaunch — открыть TuneKit после установки.</summary>
        public static bool Install(bool relaunch)
        {
            var u = Current;
            if (applied || u == null || u.State != "ready" || !File.Exists(u.Path)) return false;
            string args = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /LOG=\"" + Path.Combine(Dir, "install.log") + "\"" + (relaunch ? " /RELAUNCH=1" : "");
            try { Process.Start(new ProcessStartInfo(u.Path, args) { UseShellExecute = true }); applied = true; return true; }
            catch { return false; }
        }

        /// <summary>Драйвер датчиков PawnIO через winget (официальный подписанный пакет namazso.PawnIO).</summary>
        public static Task<string> InstallDriverAsync()
        {
            return Task.Run(() =>
            {
                string w = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
                if (!File.Exists(w)) w = "winget.exe";
                int code;
                string o = Util.Run(w, "install --id namazso.PawnIO -e --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", 600000, out code);
                return Loc.T("код ") + code + "\n" + o;
            });
        }
    }
}
