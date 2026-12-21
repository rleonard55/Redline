using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Redline;

// Test-only cross-process editor. Commands carry a cycle number, never document data.
static class ResourceProbe
{
    [DllImport("user32.dll")] static extern uint GetGuiResources(nint process, uint flags);
    static T Get<T>(object instance, string field) =>
        (T)instance.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(instance)!;

    public static int Start(bool editor, bool large=false)
    {
        int status = 1;
        var thread = new Thread(() =>
        {
            var app = new Desktop();
            app.InitializeComponent();
            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    status = large ? await LargeEditor() : editor ? await Editor() : await Measure();
                }
                catch (Exception error) { Console.Error.WriteLine($"Probe failed {error.GetType().Name} {error.HResult}"); }
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return status;
    }

    static async Task<int> LargeEditor()
    {
        string text = string.Concat(Enumerable.Repeat("Sample line for testing.\r\n", 20000));
        var readOnly = new TextBox { IsReadOnly = true, Text = text };
        System.Windows.Automation.AutomationProperties.SetName(readOnly, text);
        var input = new TextBox { AcceptsReturn = true, Text = text };
        var small = new TextBox { Text = "Short editable text." };
        var panel = new DockPanel();
        DockPanel.SetDock(small, Dock.Top);
        panel.Children.Add(small);
        panel.Children.Add(new TextBlock { Text = text });
        var window = new Window { Title = "Redline synthetic capture", Width = 420, Height = 180 };
        window.Show();
        Console.WriteLine(new WindowInteropHelper(window).Handle);
        while (await Task.Run(Console.ReadLine).WaitAsync(TimeSpan.FromSeconds(20)) is string command)
        {
            if (!window.IsActive) return 1;
            FrameworkElement content = command switch
            {
                "static" => new TextBlock { Text = text, Focusable = true },
                "readonly" => readOnly,
                "multiline" => input,
                "beside" => panel,
                "long" => new TextBox { Text = new string('a', 52000) },
                _ => throw new InvalidDataException()
            };
            window.Content = content;
            window.UpdateLayout();
            FrameworkElement target = content == panel ? small : content;
            target.Focus();
            if (target is TextBox box) box.Select(box.Text.Length / 2, 0);
            Console.WriteLine(target.IsKeyboardFocused ? "ready" : "inactive");
        }
        return 0;
    }

    public static async Task<int> Large()
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList = { "large-editor" }, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true
        })!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var guard = deadline.Token.Register(() => { if (!child.HasExited) child.Kill(); });
        try
        {
            var hwnd = nint.Parse((await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!);
            child.Refresh();
            if (hwnd == 0 || child.MainWindowHandle != hwnd) return 1;
            Surface.SetForegroundWindow(hwnd);
            var surface = new Surface(hwnd, () => { });
            try
            {
                foreach (var (command, expected) in new (string, string?)[]
                    { ("beside", "Short editable text."), ("static", null), ("readonly", null),
                      ("multiline", "Sample line for testing."), ("long", null) })
                {
                    await child.StandardInput.WriteLineAsync(command);
                    if (await child.StandardOutput.ReadLineAsync() != "ready" || Surface.GetForegroundWindow() != hwnd) return 1;
                    var timer = Stopwatch.StartNew();
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    var snapshot = surface.CaptureFrame([], true, deadline.Token).Data;
                    long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
                    Console.WriteLine($"{command} capture {timer.ElapsedMilliseconds} ms, {allocated / 1024} KiB allocated");
                    if (Surface.GetForegroundWindow() != hwnd || snapshot?.Text != expected ||
                        surface.TooLong != (command == "long") ||
                        (command is "static" or "readonly" && allocated > 512 * 1024)) return 1;
                }
                return 0;
            }
            finally { surface.Forget(); }
        }
        finally
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(1500)) child.Kill();
        }
    }

    static async Task<int> Editor()
    {
        TextBox[] fields = [new(), new()];
        var panel = new StackPanel { Margin = new(10) };
        panel.Children.Add(new TextBlock { Text = "Redline resource test · synthetic text only" });
        foreach (var field in fields)
        {
            field.FontSize = 16;
            field.Margin = new(0, 7, 0, 0);
            panel.Children.Add(field);
        }
        var window = new Window { Title = "Redline test editor", Width = 465, Height = 175, Content = panel };
        window.Show();
        var hwnd = new WindowInteropHelper(window).Handle;
        Console.WriteLine(hwnd);
        for (int i = 0; i <= 360; i++)
        {
            string? command = await Task.Run(Console.ReadLine).WaitAsync(TimeSpan.FromSeconds(20));
            if (command != i.ToString() || !window.IsVisible) return 1;
            var box = fields[i % 2];
            if (window.IsActive) box.Focus();
            box.Text = i == 360 ? "" : $"A mispelled sentnce is is ready for review. {i} ";
            box.Select(box.Text.Length, 0);
            Console.WriteLine(box.IsKeyboardFocused ? 1 : 0);
        }
        // Keep this HWND reserved until the host is detached.
        await Task.Run(Console.ReadLine).WaitAsync(TimeSpan.FromMinutes(3));
        window.Close();
        return 0;
    }

    static string Stats(Process p)
    {
        p.Refresh();
        if (p.HasExited) return "exit";
        return $"{p.WorkingSet64 / 1048576d:F1}/{p.PrivateMemorySize64 / 1048576d:F1}/{p.HandleCount}/{GetGuiResources(p.Handle,0)}/{GetGuiResources(p.Handle,1)}/{p.TotalProcessorTime.TotalMilliseconds:F0}";
    }

    static async Task<int> Measure()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var ct = deadline.Token;
        var temp = Directory.CreateTempSubdirectory("redline-probe-");
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList = { "soak-editor" }, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true
        })!;
        using var host = Process.GetCurrentProcess();
        using var ai = new Worker("grammar", Path.GetFullPath("artifacts/gector-v1"));
        try
        {
            var hwnd = nint.Parse((await child.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10)))!);
            if (hwnd == 0 || child.MainWindowHandle != hwnd) throw new InvalidOperationException();
            Surface.SetForegroundWindow(hwnd);
            var profile = new Profile(temp.FullName);
            profile.Save(Profile.Config, """{"general":{"welcomeShown":true,"checkForUpdates":false,"hotkey":"Ctrl+Alt+Shift+F11","analysisDelayMs":100},"writing":{"aiGrammar":false}}""");
            using var tray = new Tray(profile, hwnd);
            var rules = Get<Worker>(Get<Analysis>(tray, "engine"), "rules");
            var counts = Get<Dictionary<string, int>>(tray, "counts");
            int focused = 0, painted = 0, transitions = 0;
            string? lastId = null;
            var clock = Stopwatch.StartNew();
            await rules.Ask("This is is a test.", ct);
            await ai.Ask("She have two copies.", ct);
            using var harper = Process.GetProcessById(rules.Pid!.Value);
            using var model = Process.GetProcessById(ai.Pid!.Value);
            Console.WriteLine("seconds stage focus distinctFocus painted scans windows heapMiB | host | editor | Harper | ONNX [WS MiB/private MiB/handles/GDI/USER/CPU ms]");
            void Sample(string stage)
            {
                Console.WriteLine($"{clock.Elapsed.TotalSeconds:F1} {stage} {focused} {transitions} {painted} {counts.Values.Sum()} {Application.Current.Windows.Count} {GC.GetTotalMemory(false)/1048576d:F1} | {Stats(host)} | {Stats(child)} | {Stats(harper)} | {Stats(model)}");
            }
            Sample("warm");
            for (int i=0; i<360; i++)
            {
                long start = clock.ElapsedMilliseconds;
                await child.StandardInput.WriteLineAsync(i.ToString());
                if (await child.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(5)) == "1") focused++;
                var reply = await ai.Ask(i % 2 == 0 ? "The files is ready for review." : "Did you sent the email?", ct);
                if (!reply.Contains(i % 2 == 0 ? "are" : "send")) throw new InvalidDataException();
                await Task.Delay((int)Math.Max(20, start + 335 - clock.ElapsedMilliseconds), ct);
                var source = Get<Snapshot?>(tray, "source");
                if (source != null && source.Id != lastId) { lastId = source.Id; transitions++; }
                if (Application.Current.Windows.OfType<Window>().Any(w=>w.IsVisible && w.AllowsTransparency)) painted++;
                if ((i+1)%30==0) Sample($"edit-{i+1}");
            }
            await child.StandardInput.WriteLineAsync("360");
            await child.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(1300, ct);
            if (harper.HasExited || model.HasExited || rules.Pid!=harper.Id || ai.Pid!=model.Id) throw new InvalidOperationException();
            // End both batches at the same time, then leave the real 120-second timers untouched.
            await rules.Ask("This is is a test.", ct);
            await ai.Ask("She have two copies.", ct);
            Sample("idle-0");
            var idle = Stopwatch.StartNew();
            var endRules = harper.WaitForExitAsync(ct).ContinueWith(_=>idle.Elapsed.TotalSeconds, ct);
            var endAi = model.WaitForExitAsync(ct).ContinueWith(_=>idle.Elapsed.TotalSeconds, ct);
            foreach (int second in new[]{15,30,60,90,115,123})
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(0,second-idle.Elapsed.TotalSeconds)),ct);
                Sample($"idle-{second}");
            }
            if (!endRules.IsCompletedSuccessfully || !endAi.IsCompletedSuccessfully) return 1;
            Console.WriteLine($"Exit seconds Harper {await endRules:F2}, ONNX {await endAi:F2}");
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            await Task.Delay(750,ct);
            Sample("post-GC");
            return transitions>=300 && painted>=300 && rules.Pid==null && ai.Pid==null ? 0 : 1;
        }
        finally
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(1800)) child.Kill();
            temp.Delete(true);
        }
    }
}
