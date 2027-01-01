using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DiscordRtxVsr
{
    enum Level { Ok, Info, Warning, Error }

    class Check
    {
        public Level Level;
        public string Title;
        public string Detail;
        public Check(Level level, string title, string detail) { Level = level; Title = title; Detail = detail; }
    }

    class Snapshot
    {
        public List<DiscordInstall> Installs;
        public bool Installed;          // every classic client is patched
        public bool ClassicRunning;
        public bool PhoenixRunning;
        public bool? Active;            // feature is on in the running video process, null if it is not running
        public List<Check> Checks = new List<Check>();
    }

    static class Diagnostics
    {
        const string Feature = "NvidiaVpSuperResolution";

        public static bool IsClassicRunning(DiscordInstall install)
        {
            return install.AppDir != null && Processes().Any(p => IsInside(p.Item1, install.AppDir));
        }

        public static Snapshot Take(string baseDir)
        {
            var s = new Snapshot { Installs = DiscordInstall.FindAll(baseDir) };
            var classic = s.Installs.Where(i => i.AppDir != null).ToList();
            s.Installed = classic.Count > 0 && classic.All(i => Patcher.IsInstalled(i.AppDir));

            foreach (var p in Processes())
            {
                var install = s.Installs.FirstOrDefault(i => IsInside(p.Item1, i.Root));
                if (install == null) continue;
                if (p.Item1.IndexOf(@"\phoenix-", StringComparison.OrdinalIgnoreCase) >= 0) s.PhoenixRunning = true;
                if (p.Item1.IndexOf(@"\app-", StringComparison.OrdinalIgnoreCase) < 0) continue;
                s.ClassicRunning = true;
                if (p.Item2.Contains("--type=gpu-process"))
                    s.Active = s.Active != false && p.Item2.Contains(Feature);
            }

            s.Checks.Add(ClientCheck(s, classic));
            if (classic.Count > 0) s.Checks.Add(ModCheck(s));
            s.Checks.Add(GpuCheck());
            s.Checks.Add(DriverCheck());
            if (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline)
                s.Checks.Add(new Check(Level.Error, Text.Battery, Text.BatteryDetail));
            if (HardwareAccelerationOff())
                s.Checks.Add(new Check(Level.Error, Text.NoAcceleration, Text.NoAccelerationDetail));
            s.Checks.Add(new Check(Level.Info, string.Format(Text.Screen, ScreenSizes()), Text.ScreenDetail));
            return s;
        }

        static Check ClientCheck(Snapshot s, List<DiscordInstall> classic)
        {
            if (s.Installs.Count == 0) return new Check(Level.Error, Text.NoDiscord, Text.NoDiscordDetail);
            if (s.PhoenixRunning) return new Check(Level.Error, Text.Phoenix, Text.PhoenixDetail);
            if (classic.Count == 0) return new Check(Level.Error, Text.OnlyPhoenix, Text.PhoenixDetail);
            var names = string.Join(", ", classic.Select(i => i.Name + " " + Path.GetFileName(i.AppDir).Substring(4)));
            return s.ClassicRunning
                ? new Check(Level.Ok, Text.ClassicRunning, names)
                : new Check(Level.Info, Text.NotRunning, names);
        }

        static Check ModCheck(Snapshot s)
        {
            if (!s.Installed)
                return s.Active == true
                    ? new Check(Level.Warning, Text.ModOffRestart, Text.RestartDetail)
                    : new Check(Level.Info, Text.ModOff, Text.ModOffDetail);
            if (s.Active == true) return new Check(Level.Ok, Text.ModActive, Text.ModActiveDetail);
            if (s.Active == false) return new Check(Level.Warning, Text.ModNeedsRestart, Text.RestartDetail);
            return new Check(Level.Ok, Text.ModInstalled, Text.ModInstalledDetail);
        }

        static Check GpuCheck()
        {
            var names = new List<string>();
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    foreach (var o in q.Get()) names.Add(Convert.ToString(o["Name"]));
            }
            catch (ManagementException) { }
            var rtx = names.FirstOrDefault(n => n.Contains("NVIDIA") && n.Contains("RTX"));
            if (rtx == null) return new Check(Level.Error, Text.NoRtx, string.Join(", ", names));
            return names.Count(n => n.Contains("NVIDIA") || n.Contains("AMD") || n.Contains("Intel")) > 1
                ? new Check(Level.Info, rtx, string.Format(Text.TwoGpus, string.Join(", ", names)))
                : new Check(Level.Ok, rtx, Text.GpuOk);
        }

        static Check DriverCheck()
        {
            // The NVIDIA App keeps the global Super Resolution level here, 0 or a missing value means off.
            int? level = null;
            try
            {
                using (var video = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Video"))
                    foreach (var id in video.GetSubKeyNames())
                        using (var key = video.OpenSubKey(id + @"\0000"))
                        {
                            var value = key == null ? null : key.GetValue("_User_Global_VAL_SuperResolution");
                            if (value is int) level = Math.Max(level ?? 0, (int)value);
                        }
            }
            catch (Exception) { return new Check(Level.Info, Text.VsrUnknown, Text.VsrOffDetail); }
            return level > 0
                ? new Check(Level.Ok, Text.VsrOn, Text.VsrOnDetail)
                : new Check(Level.Error, Text.VsrOff, Text.VsrOffDetail);
        }

        static bool HardwareAccelerationOff()
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "settings.json");
            try
            {
                return File.Exists(file) && System.Text.RegularExpressions.Regex.IsMatch(
                    File.ReadAllText(file), "\"enableHardwareAcceleration\"\\s*:\\s*false");
            }
            catch (IOException) { return false; }
        }

        static string ScreenSizes()
        {
            return string.Join(", ", Screen.AllScreens.Select(s => s.Bounds.Width + "x" + s.Bounds.Height));
        }

        static bool IsInside(string file, string dir)
        {
            return file.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Path and command line of every running Discord process.</summary>
        static List<Tuple<string, string>> Processes()
        {
            var result = new List<Tuple<string, string>>();
            using (var q = new ManagementObjectSearcher(
                "SELECT ExecutablePath, CommandLine FROM Win32_Process WHERE Name LIKE 'Discord%.exe'"))
                foreach (var o in q.Get())
                    if (o["ExecutablePath"] != null)
                        result.Add(Tuple.Create((string)o["ExecutablePath"], Convert.ToString(o["CommandLine"])));
            return result;
        }
    }
}
