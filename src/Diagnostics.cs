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
        public Features On;             // what is switched on in every classic client
        public bool Rtx;
        public string Method;           // the chosen upscaler: vsr, or the kind of network
        public bool ClassicRunning;
        public bool Live;               // the running Discord takes new settings without a restart
        public bool PhoenixRunning;
        public bool? Active;            // feature is on in the running video process, null if it is not running
        public List<Check> Checks = new List<Check>();
        public Check Summary;           // all of it in one line, for the window's head and the tray icon
    }

    static class Diagnostics
    {
        const string Feature = "NvidiaVpSuperResolution";

        public static bool IsClassicRunning(DiscordInstall install)
        {
            return install.AppDir != null && Processes().Any(p => IsInside(p.Item1, install.AppDir));
        }

        /// <summary>For tests: act as if this card were installed.</summary>
        public static string FakeGpu;

        public static Snapshot Take(string baseDir)
        {
            var gpus = Gpus();
            var s = new Snapshot { Installs = DiscordInstall.FindAll(baseDir), Rtx = gpus.Any(IsRtx) };
            var classic = s.Installs.Where(i => i.AppDir != null).ToList();
            var states = classic.Select(i => Patcher.Read(i.AppDir, Framegen.MainFile(baseDir))).ToList();
            s.On = new Features { Vsr = states.Count > 0 && states.All(f => f.Vsr), Framegen = states.Count > 0 && states.All(f => f.Framegen),
                Patched = states.Count > 0 && states.All(f => f.Patched),
                Upscale = states.Count > 0 && states.All(f => f.Upscale == states[0].Upscale) ? states[0].Upscale : null };
            s.Method = s.On.Vsr ? "vsr" : s.On.Upscale ?? SavedMethod(s.Rtx);
            var running = new List<int>();

            foreach (var p in Processes())
            {
                var install = s.Installs.FirstOrDefault(i => IsInside(p.Item1, i.Root));
                if (install == null) continue;
                if (p.Item1.IndexOf(@"\phoenix-", StringComparison.OrdinalIgnoreCase) >= 0) s.PhoenixRunning = true;
                if (p.Item1.IndexOf(@"\app-", StringComparison.OrdinalIgnoreCase) < 0) continue;
                s.ClassicRunning = true;
                running.Add(p.Item3);
                if (p.Item2.Contains("--type=gpu-process"))
                    s.Active = s.Active != false && p.Item2.Contains(Feature);
            }

            s.Checks.Add(ClientCheck(s, classic));
            var status = Framegen.Read(baseDir, running);
            s.Live = status != null && status.live;
            if (classic.Count > 0) s.Checks.Add(s.Method == "vsr" ? ModCheck(s) : UpscaleCheck(s, status));
            var framegen = FramegenCheck(s, status);
            if (framegen != null) s.Checks.Add(framegen);
            s.Checks.Add(GpuCheck(gpus));
            if (s.Method == "vsr") s.Checks.Add(DriverCheck());
            if (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline)
                s.Checks.Add(new Check(Level.Error, Text.Battery, Text.BatteryDetail));
            if (HardwareAccelerationOff())
                s.Checks.Add(new Check(Level.Error, Text.NoAcceleration, Text.NoAccelerationDetail));
            s.Checks.Add(new Check(Level.Info, string.Format(Text.Screen, ScreenSizes()), Text.ScreenDetail));
            s.Summary = Summarize(s, classic, status);
            return s;
        }

        static Check Summarize(Snapshot s, List<DiscordInstall> classic, Framegen.Status status)
        {
            if (classic.Count == 0 || (s.PhoenixRunning && !s.ClassicRunning)) return new Check(Level.Error, Text.StProblem, s.Checks[0].Title);
            var first = s.On.Vsr || s.On.Upscale != null;
            var stream = status == null || !status.options.framegen ? null : status.streams.FirstOrDefault(f => f.@in > 0 && !f.slow);
            var detail = (s.Method == "vsr" ? "RTX VSR" : Text.UpToggle) + ": " + (first ? Text.On : Text.Off).ToLower() + " · " +
                Text.FgToggle + ": " + (s.On.Framegen && stream != null ? stream.@in + " → " + stream.@out + " FPS" : (s.On.Framegen ? Text.On : Text.Off).ToLower());
            if (!s.On.Any) return s.Active == true ? new Check(Level.Warning, Text.ModOffRestart, Text.RestartDetail) : new Check(Level.Info, Text.ModOff, detail);
            if (!s.ClassicRunning) return new Check(Level.Info, Text.StClosed, detail);
            if ((s.On.Vsr && s.Active == false) || ((s.On.Framegen || s.On.Upscale != null) && status == null))
                return new Check(Level.Warning, Text.StRestart, detail);
            if (status != null && status.error != null) return new Check(Level.Error, Text.StProblem, status.error);
            return new Check(Level.Ok, Text.StWorking, detail);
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
            if (!s.On.Vsr)
                return s.Active == true
                    ? new Check(Level.Warning, Text.ModOffRestart, Text.RestartDetail)
                    : new Check(Level.Info, Text.ModOff, Text.ModOffDetail);
            if (s.Active == true) return new Check(Level.Ok, Text.ModActive, Text.ModActiveDetail);
            if (s.Active == false) return new Check(Level.Warning, Text.ModNeedsRestart, Text.RestartDetail);
            return new Check(Level.Ok, Text.ModInstalled, Text.ModInstalledDetail);
        }

        static Check UpscaleCheck(Snapshot s, Framegen.Status status)
        {
            if (s.On.Upscale == null) return new Check(Level.Info, Text.ModOff, Text.ModOffDetail);
            if (status == null)
                return s.ClassicRunning
                    ? new Check(Level.Warning, Text.ModNeedsRestart, Text.RestartDetail)
                    : new Check(Level.Ok, Text.UpReady, Text.UpReadyDetail);
            if (status.error != null) return new Check(Level.Error, Text.UpError, status.error);
            var stream = status.streams.FirstOrDefault(f => f.upscale != null);
            if (stream == null) return new Check(Level.Ok, Text.UpReady, Text.UpReadyDetail);
            return stream.upscale == "none"
                ? new Check(Level.Warning, Text.UpWeak, Text.UpWeakDetail)
                : new Check(Level.Ok, string.Format(Text.UpActive, stream.height, stream.height * 2), Text.UpReadyDetail);
        }

        static Check FramegenCheck(Snapshot s, Framegen.Status status)
        {
            if (!s.On.Framegen) return null;
            if (status == null)
                return s.ClassicRunning
                    ? new Check(Level.Warning, Text.FgRestart, Text.RestartDetail)
                    : new Check(Level.Ok, Text.FgReady, Text.FgReadyDetail);
            if (status.error != null) return new Check(Level.Error, Text.FgError, status.error);
            var stream = status.options.framegen ? status.streams.FirstOrDefault(f => f.@in > 0) : null;
            if (stream == null) return new Check(Level.Ok, Text.FgReady, Text.FgReadyDetail);
            return stream.slow
                ? new Check(Level.Warning, Text.FgSlow, Text.FgSlowDetail)
                : new Check(Level.Ok, string.Format(Text.FgActive, stream.@in, stream.@out), Text.FgReadyDetail);
        }

        /// <summary>The upscaler picked last time, or the best one for this card.</summary>
        static string SavedMethod(bool rtx)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Text.SettingsKey))
            {
                var saved = key == null ? null : key.GetValue("Upscaler") as string;
                if (saved == "3d" || saved == "rl" || saved == "an" || (saved == "vsr" && rtx)) return saved;
            }
            return rtx ? "vsr" : "3d";
        }

        static bool IsRtx(string name) { return name.Contains("NVIDIA") && name.Contains("RTX"); }

        static List<string> Gpus()
        {
            var names = new List<string>();
            if (FakeGpu != null) { names.Add(FakeGpu); return names; }
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    foreach (var o in q.Get()) names.Add(Convert.ToString(o["Name"]));
            }
            catch (ManagementException) { }
            return names;
        }

        static Check GpuCheck(List<string> names)
        {
            var rtx = names.FirstOrDefault(IsRtx);
            if (rtx == null) return new Check(Level.Info, string.Join(", ", names), Text.UpGpu);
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

        /// <summary>Path, command line and id of every running Discord process.</summary>
        static List<Tuple<string, string, int>> Processes()
        {
            var result = new List<Tuple<string, string, int>>();
            using (var q = new ManagementObjectSearcher(
                "SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name LIKE 'Discord%.exe'"))
                foreach (var o in q.Get())
                    if (o["ExecutablePath"] != null)
                        result.Add(Tuple.Create((string)o["ExecutablePath"], Convert.ToString(o["CommandLine"]), Convert.ToInt32(o["ProcessId"])));
            return result;
        }
    }
}
