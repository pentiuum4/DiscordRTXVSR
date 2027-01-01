using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

[assembly: AssemblyTitle("Discord RTX VSR")]
[assembly: AssemblyProduct("Discord RTX VSR")]
[assembly: AssemblyVersion("1.3.0.0")]

namespace DiscordRtxVsr
{
    class App
    {
        readonly string baseDir;
        readonly Window window;
        readonly CheckBox toggle, framegen;
        readonly TextBlock state, framegenState;
        readonly StackPanel checks;
        readonly Button cancel, start, copy;
        Snapshot snapshot;
        CancellationTokenSource waiting;
        bool busy, updating;
        int changes;

        [STAThread]
        static int Main(string[] args)
        {
            // Hidden options for tests: --root <folder with Discord folders> --lang <code>
            //                           --install [--framegen] | --framegen | --uninstall | --report <file> | --window setup|main
            var lang = Array.IndexOf(args, "--lang");
            if (lang >= 0) Text.Load(args[lang + 1]);
            var root = Array.IndexOf(args, "--root");
            var baseDir = root >= 0 ? args[root + 1] : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var report = Array.IndexOf(args, "--report");
            if (report >= 0) { File.WriteAllText(args[report + 1], Report(Diagnostics.Take(baseDir))); return 0; }
            if (args.Contains("--install") || args.Contains("--uninstall") || args.Contains("--framegen"))
            {
                try { Apply(baseDir, new Features { Vsr = args.Contains("--install"), Framegen = args.Contains("--framegen") }); return 0; }
                catch (Exception e) { Trace.WriteLine(e); return 1; }
            }
            var app = new Application();
            app.Resources = (ResourceDictionary)LoadXaml("Styles.xaml");
            if (args.Contains("--remove")) return Setup.Remove(baseDir, args.Contains("--quiet")) ? 0 : 1;
            if (args.Contains("--setup")) { Setup.Install(false); return 0; }
            // The downloaded file is the installer, the installed copy is the program itself.
            var view = Array.IndexOf(args, "--window");
            app.Run((view >= 0 ? args[view + 1] == "main" : Setup.IsInstalledCopy) ? new App(baseDir).window : Setup.CreateWindow(() => new App(baseDir).window));
            return 0;
        }

        App(string baseDir)
        {
            this.baseDir = baseDir;
            window = LoadWindow("Window.xaml");
            toggle = Find<CheckBox>("Toggle");
            state = Find<TextBlock>("State");
            framegen = Find<CheckBox>("Framegen");
            framegenState = Find<TextBlock>("FramegenState");
            checks = Find<StackPanel>("Checks");
            cancel = Find<Button>("Cancel");
            start = Find<Button>("Start");
            copy = Find<Button>("Copy");
            var refresh = Find<Button>("Refresh");

            Action localize = () =>
            {
                Find<TextBlock>("ToggleTitle").Text = Text.Toggle;
                Find<TextBlock>("ChecksTitle").Text = Text.Checks;
                System.Windows.Automation.AutomationProperties.SetName(toggle, Text.Toggle);
                Find<TextBlock>("FramegenTitle").Text = Text.FgToggle;
                System.Windows.Automation.AutomationProperties.SetName(framegen, Text.FgToggle);
                cancel.Content = Text.Cancel;
                start.Content = Text.StartDiscord;
                copy.Content = Text.Copy;
                refresh.Content = Text.Refresh;
            };
            localize();
            AddLanguageMenu(Find<Button>("Language"), async () => { localize(); await Update(); });

            // Not Click: screen readers flip the switch without raising it.
            foreach (var box in new[] { toggle, framegen })
            {
                box.Checked += async (s, e) => { if (!updating) await Switch(); };
                box.Unchecked += async (s, e) => { if (!updating) await Switch(); };
            }
            cancel.Click += (s, e) => { if (waiting != null) waiting.Cancel(); };
            refresh.Click += async (s, e) => await Update();
            start.Click += (s, e) => StartDiscord();
            copy.Click += async (s, e) =>
            {
                if (snapshot == null) return;
                try { Clipboard.SetText(Report(snapshot)); } catch (System.Runtime.InteropServices.COMException) { return; }
                copy.Content = Text.Copied;
                await Task.Delay(1500);
                copy.Content = Text.Copy;
            };
            window.Loaded += async (s, e) =>
            {
                await Update();
                // Bring the files of an older version up to date.
                if (snapshot != null && snapshot.On.Framegen)
                    try { await Task.Run(() => Framegen.Write(baseDir)); } catch (IOException x) { Trace.WriteLine(x); }
                // Discord may be started or closed while the window is open.
                while (true) { await Task.Delay(4000); if (!busy) await Update(); }
            };
        }

        static object LoadXaml(string name)
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(xaml);
        }

        public static Window LoadWindow(string name)
        {
            var window = (Window)LoadXaml(name);
            window.SourceInitialized += (s, e) =>
            {
                var dark = 1; // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(window).Handle, 20, ref dark, sizeof(int));
            };
            return window;
        }

        public static void AddLanguageMenu(Button button, Action changed)
        {
            Action show = () => button.Content = Text.Languages.First(l => l.Key == Text.Language).Value + "  ▾";
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var language in Text.Languages)
            {
                var code = language.Key;
                var item = new MenuItem { Header = language.Value };
                item.Click += (s, e) => { Text.Choose(code); show(); changed(); };
                menu.Items.Add(item);
            }
            button.Click += (s, e) => menu.IsOpen = true;
            show();
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        T Find<T>(string name) { return (T)window.FindName(name); }

        async Task Update()
        {
            Snapshot s;
            var before = changes;
            try { s = await Task.Run(() => Diagnostics.Take(baseDir)); }
            catch (Exception e) { state.Text = Text.Failed + e.Message; return; }
            // A switch was flipped while this was being collected, so it is out of date.
            if (before != changes) return;
            snapshot = s;
            checks.Children.Clear();
            foreach (var c in s.Checks) checks.Children.Add(Row(c));
            start.Visibility = s.Installs.Count > 0 && !s.ClassicRunning && !s.PhoenixRunning ? Visibility.Visible : Visibility.Collapsed;
            if (busy) return;
            toggle.IsEnabled = framegen.IsEnabled = s.Installs.Any(i => i.AppDir != null);
            updating = true;
            toggle.IsChecked = s.On.Vsr;
            framegen.IsChecked = s.On.Framegen;
            updating = false;
            state.Text = s.On.Vsr ? Text.On : Text.Off;
            framegenState.Text = Text.FgHint;
        }

        async Task Switch()
        {
            if (busy) return;
            busy = true;
            changes++;
            var on = new Features { Vsr = toggle.IsChecked == true, Framegen = framegen.IsChecked == true };
            var state = on.Framegen != snapshot.On.Framegen ? framegenState : this.state;
            toggle.IsEnabled = framegen.IsEnabled = false;
            string error = null;
            try
            {
                var classic = snapshot.Installs.Where(i => i.AppDir != null).ToList();
                var locked = classic.Where(i => Patcher.NeedsDiscordClosed(i.AppDir)).ToList();
                var wasRunning = false;
                waiting = new CancellationTokenSource();
                while (await Task.Run(() => locked.Any(Diagnostics.IsClassicRunning)))
                {
                    wasRunning = true;
                    state.Text = Text.Waiting;
                    cancel.Visibility = Visibility.Visible;
                    await Task.Delay(700, waiting.Token);
                }
                cancel.Visibility = Visibility.Collapsed;
                state.Text = Text.Working;
                await Task.Run(() => Apply(baseDir, on));
                if (wasRunning) StartDiscord();
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { error = Text.Failed + e.Message; }
            cancel.Visibility = Visibility.Collapsed;
            busy = false;
            changes++;
            await Update();
            if (error != null) state.Text = error;
        }

        public static void Apply(string baseDir, Features on)
        {
            if (on.Framegen) Framegen.Write(baseDir);
            foreach (var install in DiscordInstall.FindAll(baseDir).Where(i => i.AppDir != null))
                Patcher.Apply(install.AppDir, on, Framegen.MainFile(baseDir));
        }

        void StartDiscord()
        {
            foreach (var install in snapshot.Installs)
            {
                var exe = Path.Combine(install.Root, install.Name + ".exe");
                var update = Path.Combine(install.Root, "Update.exe");
                if (!File.Exists(exe) && !File.Exists(update)) continue;
                Process.Start(File.Exists(exe) ? exe : update, "--processStart " + install.Name + ".exe");
                return;
            }
        }

        static UIElement Row(Check c)
        {
            var colors = new[] { "#76B900", "#7C9CF5", "#F0B232", "#F0696B" };
            var signs = new[] { "✓", "i", "!", "✕" };
            var row = new DockPanel { Margin = new Thickness(2, 0, 0, 14) };
            var color = (Color)ColorConverter.ConvertFromString(colors[(int)c.Level]);
            var mark = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 12, 0),
                Child = new TextBlock
                {
                    Text = signs[(int)c.Level], FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.Black,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = c.Title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(c.Detail))
                text.Children.Add(new TextBlock
                {
                    Text = c.Detail, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 2, 0, 0),
                    Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xAD, 0xB7))
                });
            row.Children.Add(text);
            return row;
        }

        static string Report(Snapshot s)
        {
            var signs = new[] { "[OK]", "[i]", "[!]", "[X]" };
            return "Discord RTX VSR " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + "\r\n" +
                string.Join("\r\n", s.Checks.Select(c => signs[(int)c.Level] + " " + c.Title + " | " + c.Detail));
        }
    }
}
