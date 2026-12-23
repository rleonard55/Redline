using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Redline;
using System.IO;

static class DesktopProbe
{
    public static int Run(string mode)
    {
        int result = 1;
        var t = new Thread(() =>
        {
            try
            {
                var app = new Desktop(); app.InitializeComponent();
                if (mode == "editor")
                {
                    var box = new TextBox { Text = "First line.\r\nThe files is ready.\r\nLast line.", AcceptsReturn = true, FontSize = 20 };
                    var w = new Window { Width = 440, Height = 205, Content = box, Title = "Synthetic Redline test" };
                    w.Loaded += (_, _) => { w.Activate(); box.Focus(); box.Select(22, 0); Console.WriteLine(new WindowInteropHelper(w).Handle); };
                    var expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
                    expiry.Tick += (_, _) => app.Shutdown();
                    expiry.Start();
                    app.Run(w); result = 0; return;
                }
                var dir = Directory.CreateTempSubdirectory();
                try
                {
                    if (mode == "idle")
                    {
                        var profile = new Profile(dir.FullName);
                        profile.Save(Profile.Config, """{"general":{"welcomeShown":true,"checkForUpdates":false,"hotkey":"Ctrl+Alt+Shift+F11"}}""");
                        using var host = new Tray(profile, -1);
                        using var process = System.Diagnostics.Process.GetCurrentProcess();
                        var sampleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                        TimeSpan? start = null;
                        sampleTimer.Tick += (_, _) =>
                        {
                            if (start == null)
                            {
                                start = process.TotalProcessorTime;
                                sampleTimer.Interval = TimeSpan.FromSeconds(10);
                                return;
                            }
                            sampleTimer.Stop();
                            process.Refresh();
                            Console.WriteLine($"Idle 10s CPU {(process.TotalProcessorTime - start.Value).TotalMilliseconds} ms WS {process.WorkingSet64 >> 20} MiB private {process.PrivateMemorySize64 >> 20} MiB handles {process.HandleCount}");
                            app.Shutdown();
                        };
                        sampleTimer.Start();
                        app.Run();
                        result = 0;
                        return;
                    }
                    string sample = "The files is ready.";
                    var s = new Snapshot("test", 0, "Synthetic", sample, 9, 0);
                    var f = new Finding(10, 2, Kind.Grammar, "Test", "Synthetic", ["are"]);
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                    int count = 0;
                    timer.Tick += (_, _) =>
                    {
                        var w = app.Windows.OfType<Window>().FirstOrDefault(x => x.IsVisible);
                        if (w == null) return;
                        if (w.Content is DockPanel panel && panel.Children.OfType<TabControl>().FirstOrDefault() is { } tabs && tabs.SelectedIndex < tabs.Items.Count - 1) { tabs.SelectedIndex++; return; }
                        count++; w.Close();
                    };
                    timer.Start();
                    new Settings(new(), new Profile(dir.FullName), "Test", new Dictionary<string, int>(), () => { }, () => Task.CompletedTask, _ => { }).Show();
                    new Review(s, [f], f, "Paragraph").Show();
                    timer.Stop();
                    using var layer = new Overlay((_, _) => { }, _ => { });
                    layer.Paint([new(new Rect(50, 80, 80, 15), f)], new());
                    int nested = 0;
                    app.Windows.OfType<Window>().Single(w => w.IsVisible).Closing += (_, _) =>
                    {
                        nested++;
                        layer.Clear();
                    };
                    layer.Clear();
                    Console.WriteLine($"Nested overlay clear {nested}, remaining windows {app.Windows.Count}");
                    result = count == 2 && nested == 1 && app.Windows.Count == 0 ? 0 : 1;
                    Console.WriteLine($"WPF windows tested {count}");
                }
                finally { dir.Delete(true); app.Shutdown(); }
            }
            catch (Exception ex) { Console.WriteLine(ex.ToString()); }
        });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        return result;
    }
    public static async Task<int> VerifyEditor()
    {
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "editor" }, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            nint h = nint.Parse((await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!);
            Surface.SetForegroundWindow(h);
            await Task.Delay(500);
            if (Surface.GetForegroundWindow() != h) { Console.WriteLine("Test editor not foreground"); return 1; }
            int changes = 0;
            var surface = new Surface(h, () => Interlocked.Increment(ref changes));
            var el = System.Windows.Automation.AutomationElement.FocusedElement;
            if (el.Current.ProcessId != child.Id) return 1;
            var a = el.Current;
            Console.WriteLine($"class {a.ClassName} focus {a.HasKeyboardFocus} enabled {a.IsEnabled} focusable {a.IsKeyboardFocusable} password {el.GetCurrentPropertyValue(System.Windows.Automation.AutomationElement.IsPasswordProperty, true)} type {a.ControlType.ProgrammaticName}");
            var pattern = (System.Windows.Automation.TextPattern)el.GetCurrentPattern(System.Windows.Automation.TextPattern.Pattern);
            var sr = pattern.GetSelection().Single();
            var par = sr.Clone();
            par.ExpandToEnclosingUnit(System.Windows.Automation.Text.TextUnit.Paragraph);
            Console.WriteLine($"raw length {par.GetText(99).Length} readonly {sr.GetAttributeValue(System.Windows.Automation.TextPattern.IsReadOnlyAttribute)}");
            var snap = surface.Capture([]);
            if (snap == null || snap.Window != h || snap.Text != "The files is ready.") { Console.WriteLine("No bounded synthetic paragraph. Available " + (snap != null) + " length " + snap?.Text.Length); return 1; }
            var f = new Finding(10, 2, Kind.Grammar, "Test", "Test", ["are"]);
            var layout = surface.Layout(snap, [f], [], default);
            Console.WriteLine("Mapped " + layout.Count);
            if (surface.Capture(["Tests.exe"]) != null) return 1;
            snap = surface.Capture([])!;
            string stale = await surface.Apply(snap with { Caret = 0 }, 10, 2, "are", []);
            if (!stale.Contains("caret or selection changed")) return 1;
            string edited = await surface.Apply(snap with { Text = "The files be ready." }, 10, 2, "are", []);
            if (!edited.Contains("text changed")) return 1;
            string blocked = await surface.Apply(snap, 10, 2, "are", ["Tests.exe"]);
            if (blocked == "Verified" || surface.Capture([]) != snap) return 1;
            Console.WriteLine("Stale caret, changed text and excluded editor left the fixture unchanged");
            string status = await surface.Apply(snap, 10, 2, "are", []);
            Console.WriteLine("Synthetic apply " + status);
            await Task.Delay(350);
            surface.Forget();
            Console.WriteLine("UIA changes " + changes);
            return layout.Count > 0 && status == "Verified" ? 0 : 1;
        }
        finally { if (!child.HasExited) child.Kill(); }
    }
}
