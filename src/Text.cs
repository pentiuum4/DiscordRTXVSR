using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace DiscordRtxVsr
{
    /// <summary>Interface texts. Every field is filled from the key with the same name in lang/*.json.</summary>
    static class Text
    {
        // A test run on another folder (--root) keeps its own settings and leaves the user's alone.
        // Not public: every public text field is filled from the language files.
        internal static readonly string SettingsKey = @"Software\DiscordRTXVSR" +
            (Array.IndexOf(Environment.GetCommandLineArgs(), "--root") >= 0 ? "-Test" : "");
        const string Prefix = "lang.", Suffix = ".json";

        public static string
            Toggle, On, Off, Working, Waiting, Cancel, Checks, Refresh, Copy, Copied, StartDiscord, Failed,
            SetupInfo, Install, RunOnce, DesktopIcon, RemoveAsk, RemoveClose, Removed, NoDiscord,
            NoDiscordDetail, Phoenix, OnlyPhoenix, PhoenixDetail, ClassicRunning, NotRunning, ModOff,
            ModOffDetail, ModActive, ModActiveDetail, ModInstalled, ModInstalledDetail, ModNeedsRestart,
            ModOffRestart, RestartDetail, GpuOk, TwoGpus, VsrOn, VsrOnDetail, VsrOff, VsrUnknown,
            VsrOffDetail, Battery, BatteryDetail, NoAcceleration, NoAccelerationDetail, Screen, ScreenDetail,
            FgToggle, FgHint, FgActive, FgReady, FgReadyDetail, FgSlow, FgSlowDetail, FgError, FgRestart,
            UpToggle, UpGpu, UpReady, UpReadyDetail, UpActive, UpWeak, UpWeakDetail, UpError, UpGames, UpMovies, UpAnime,
            StWorking, StClosed, StRestart, StProblem, TrayOpen, TrayHide, TrayExit, TrayHint, Autostart;

        /// <summary>Language code and its own name, for example "de" and "Deutsch".</summary>
        public static readonly List<KeyValuePair<string, string>> Languages = Assembly.GetExecutingAssembly()
            .GetManifestResourceNames().Where(n => n.StartsWith(Prefix))
            .Select(n => n.Substring(Prefix.Length, n.Length - Prefix.Length - Suffix.Length))
            .Select(code => new KeyValuePair<string, string>(code, Read(code)["LanguageName"]))
            .OrderBy(l => l.Value, StringComparer.InvariantCultureIgnoreCase).ToList();

        public static string Language { get; private set; }

        static Text()
        {
            string saved = null;
            using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
                if (key != null) saved = key.GetValue("Language") as string;
            Load(IsKnown(saved) ? saved : FromWindows(CultureInfo.CurrentUICulture));
        }

        public static void Choose(string code)
        {
            Load(code);
            using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey)) key.SetValue("Language", code);
        }

        public static void Load(string code)
        {
            var english = Read("en");
            var texts = Read(code);
            foreach (var field in typeof(Text).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (field.FieldType == typeof(string) && !field.IsLiteral)
                    field.SetValue(null, texts.ContainsKey(field.Name) ? texts[field.Name] : english[field.Name]);
            Language = code;
        }

        public static string FromWindows(CultureInfo culture)
        {
            if (IsKnown(culture.Name)) return culture.Name;
            var two = culture.TwoLetterISOLanguageName;
            if (two == "pt") return "pt-BR";
            if (two == "zh")
                return culture.Name.Contains("Hant") || culture.Name.EndsWith("HK") || culture.Name.EndsWith("MO") ? "zh-TW" : "zh-CN";
            return IsKnown(two) ? two : "en";
        }

        static bool IsKnown(string code) { return code != null && Languages.Any(l => l.Key == code); }

        static Dictionary<string, string> Read(string code)
        {
            using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + code + Suffix)))
                return new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(r.ReadToEnd());
        }
    }
}
