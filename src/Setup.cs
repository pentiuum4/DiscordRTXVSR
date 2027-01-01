using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DiscordRtxVsr
{
    /// <summary>Installs the program for the current user and removes it again.</summary>
    static class Setup
    {
        const string AppName = "Discord RTX VSR";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DiscordRTXVSR";
        static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DiscordRTXVSR");
        static readonly string Exe = Path.Combine(Dir, "DiscordRTXVSR.exe");
        static readonly string StartLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
        static readonly string DesktopLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

        static string Self { get { return Assembly.GetExecutingAssembly().Location; } }
        public static bool IsInstalledCopy { get { return string.Equals(Self, Exe, StringComparison.OrdinalIgnoreCase); } }

        public static Window CreateWindow(Func<Window> createMain)
        {
            var window = App.LoadWindow("Setup.xaml");
            var desktop = (CheckBox)window.FindName("Desktop");
            var install = (Button)window.FindName("Install");
            var runOnce = (Button)window.FindName("RunOnce");
            var error = (TextBlock)window.FindName("Error");
            Action localize = () =>
            {
                ((TextBlock)window.FindName("Info")).Text = Text.SetupInfo;
                desktop.Content = Text.DesktopIcon;
                install.Content = Text.Install;
                runOnce.Content = Text.RunOnce;
            };
            localize();
            App.AddLanguageMenu((Button)window.FindName("Language"), localize);

            install.Click += (s, e) =>
            {
                try
                {
                    Install(desktop.IsChecked == true);
                    Process.Start(Exe);
                    window.Close();
                }
                catch (Exception x) { error.Text = Text.Failed + x.Message; error.Visibility = Visibility.Visible; }
            };
            runOnce.Click += (s, e) =>
            {
                var main = createMain();
                Application.Current.MainWindow = main;
                main.Show();
                window.Close();
            };
            return window;
        }

        public static void Install(bool desktop)
        {
            Directory.CreateDirectory(Dir);
            // An update cannot replace the program while it is open.
            foreach (var old in Process.GetProcessesByName("DiscordRTXVSR"))
                try
                {
                    if (!string.Equals(old.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                    old.CloseMainWindow();
                    old.WaitForExit(5000);
                }
                catch (Exception e) { Trace.WriteLine(e); }
            File.Copy(Self, Exe, true);
            CreateLink(StartLink);
            if (desktop) CreateLink(DesktopLink);
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                key.SetValue("DisplayIcon", Exe);
                key.SetValue("InstallLocation", Dir);
                key.SetValue("UninstallString", "\"" + Exe + "\" --remove");
                key.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024));
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }
        }

        /// <summary>Turns the mod off first, so Discord is never left depending on a removed program.</summary>
        public static bool Remove(string baseDir, bool quiet)
        {
            if (!quiet && MessageBox.Show(Text.RemoveAsk, AppName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
            try
            {
                var locked = DiscordInstall.FindAll(baseDir)
                    .Where(i => i.AppDir != null && Patcher.Read(i.AppDir).Any && Patcher.NeedsDiscordClosed(i.AppDir)).ToList();
                while (locked.Any(Diagnostics.IsClassicRunning))
                    if (quiet || MessageBox.Show(Text.RemoveClose, AppName, MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return false;
                App.Apply(baseDir, new Features());
                Framegen.Delete(baseDir);
                File.Delete(StartLink);
                File.Delete(DesktopLink);
                Registry.CurrentUser.DeleteSubKey(UninstallKey, false);
                Registry.CurrentUser.DeleteSubKey(Text.SettingsKey, false);
            }
            catch (Exception e)
            {
                if (!quiet) MessageBox.Show(Text.Failed + e.Message, AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (!quiet) MessageBox.Show(Text.Removed, AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            // A running program cannot delete itself. rmdir without /s only removes the folder if it is empty.
            if (IsInstalledCopy)
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Exe + "\" & rmdir \"" + Dir + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            return true;
        }

        static void CreateLink(string file)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var link = shell.CreateShortcut(file);
            link.TargetPath = Exe;
            link.WorkingDirectory = Dir;
            link.Save();
        }
    }
}
