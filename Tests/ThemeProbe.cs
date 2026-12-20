using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Redline;
using Drawing = System.Drawing;

static class ThemeProbe
{
    [StructLayout(LayoutKind.Sequential)]
    struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32")] static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint window, int attr, out Box value, int size);
    static readonly string Output = Path.GetFullPath("artifacts/themes");

    public static int Run(bool popups=false,string? gutter=null)
    {
        int result = 1;
        var thread = new Thread(() =>
        {
            var app = new Desktop();
            app.InitializeComponent();
            app.Dispatcher.InvokeAsync(async () =>
            {
                try { if(gutter=="gutter-preview") await LiveProbe.RenderGutter(app); else if(gutter!=null) await LiveProbe.Gutter(app,gutter=="gutter-editor"); else if(popups){ await PopupProbe.Render(app); await PopupProbe.Live(); }else await Render(app); result = 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }

    static IEnumerable<T> Children<T>(DependencyObject root) where T : Visual
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var node = VisualTreeHelper.GetChild(root,i);
            if (node is T t && t is UIElement { IsVisible: true }) yield return t;
            foreach (var nested in Children<T>(node)) yield return nested;
        }
    }

    // Print only the synthetic test window's HWND. Never copy the desktop.
    internal static void Preview(Window window, string name,string? folder=null)
    {
        var h = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(h,out var r)) throw new InvalidOperationException();
        using var bitmap = new Drawing.Bitmap(r.Right-r.Left,r.Bottom-r.Top,Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            var dc = graphics.GetHdc();
            try { if(!PrintWindow(h,dc,2)) throw new InvalidOperationException("PrintWindow failed"); }
            finally { graphics.ReleaseHdc(dc); }
        }
        var bounds = new Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height);
        if (DwmGetWindowAttribute(h,9,out var b,16)==0)
            bounds = Drawing.Rectangle.Intersect(bounds,new(b.Left-r.Left,b.Top-r.Top,b.Right-b.Left,b.Bottom-b.Top));
        using var frame = bitmap.Clone(bounds,bitmap.PixelFormat);
        frame.Save(Path.Combine(folder??Output,name+".png"),Drawing.Imaging.ImageFormat.Png);
        if(folder!=null)return;
        if(name.StartsWith("Dark") && frame.GetPixel(12,frame.Height-65).R>128
            || name.StartsWith("Light") && frame.GetPixel(12,frame.Height-65).R<128)
            throw new InvalidOperationException("Theme did not switch");
        if (!name.Contains("Narrow")) Audit(window,name,frame,r.Left+bounds.Left,r.Top+bounds.Top);
        Console.WriteLine($"{name} {frame.Width}x{frame.Height} surface {frame.GetPixel(12,frame.Height-65)}");
    }

    static double Luminance(Drawing.Color c)
    {
        double Linear(double n) => n <= 0.04045 ? n / 12.92 : Math.Pow((n + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(c.R/255d) + 0.7152 * Linear(c.G/255d) + 0.0722 * Linear(c.B/255d);
    }

    static void Audit(Window window, string name, Drawing.Bitmap pixels, int left, int top)
    {
        var ratios = new List<double>();
        double Measure(FrameworkElement element, double x1=0, double y1=0, double? x2=null, double? y2=null)
        {
            var a=element.PointToScreen(new(x1,y1));
            var b=element.PointToScreen(new(x2??element.ActualWidth,y2??element.ActualHeight));
            int x=(int)a.X-left, y=(int)a.Y-top;
            int endX=(int)b.X-left, endY=(int)b.Y-top;
            if (x<0 || y<0 || endX>pixels.Width || endY>pixels.Height || x>=endX || y>=endY)
                throw new InvalidOperationException($"Clipped {element.GetType().Name} {x},{y} {endX},{endY}");
            double min=1,max=0;
            for(int row=y;row<endY;row++)
                for(int col=x;col<endX;col++)
                {
                    var l=Luminance(pixels.GetPixel(col,row));
                    min=Math.Min(min,l);max=Math.Max(max,l);
                }
            return (max+.05)/(min+.05);
        }
        foreach (var text in Children<TextBlock>(window).Where(t=>t.ActualWidth>2 && !string.IsNullOrWhiteSpace(t.Text)))
        {
            if(text.Text.Length==1)continue;
            double contrast=Measure(text);
            if(contrast<4.5)throw new InvalidOperationException($"Low text contrast {contrast:F2} on {name} {text.Text[..Math.Min(12,text.Text.Length)]}");
            ratios.Add(contrast);
        }
        foreach (var t in Children<TextBox>(window).Where(t=>t.Text.Length>0))
        {
            double ratio=Measure(t,8,5,Math.Min(t.ActualWidth-12,150),Math.Min(t.ActualHeight-5,30));
            if(ratio<4.5)throw new InvalidOperationException($"Low input contrast {ratio:F2} on {name}");
            ratios.Add(ratio);
        }
        foreach(var box in Children<CheckBox>(window))
        {
            var track=(Border)box.Template.FindName("Track",box);
            var thumb=(FrameworkElement)box.Template.FindName("Thumb",box);
            if (thumb.HorizontalAlignment != (box.IsChecked == true ? HorizontalAlignment.Right : HorizontalAlignment.Left))
                throw new InvalidOperationException($"Wrong switch position on {name}");
            double ratio=Measure(track,4,4,36,16);
            if(ratio<3)throw new InvalidOperationException($"Weak switch {ratio:F2} on {name}");
        }
        if (ratios.Count<4)throw new InvalidOperationException("Missing text");
        Console.WriteLine($"PASS {name} {ratios.Count} rendered regions, minimum {ratios.Min():F2}");
    }

    static void CheckIcons()
    {
        using var source = typeof(Tray).Assembly.GetManifestResourceStream("Redline.Redline.ico")!;
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source))!="DD514ACA4DB5903C1FC39DE30E6A5711576E7258583B3E74D1AF267F6B79ABE0")
            throw new InvalidOperationException("Original application icon changed");
        using var original=Brand.TrayIcon(false);
        using var paused=Brand.TrayIcon(true);
        using var red=original.ToBitmap();
        using var gray=paused.ToBitmap();
        int colored=0;
        for(int y=0;y<red.Height;y++)
        for(int x=0;x<red.Width;x++)
        {
            var a=red.GetPixel(x,y);
            var b=gray.GetPixel(x,y);
            if(a.R>a.B+50)colored++;
            if(b.R!=b.G || b.G!=b.B || b.A!=a.A)throw new InvalidOperationException("Paused icon");
        }
        if(colored<5)throw new InvalidOperationException("Active icon");
        Console.WriteLine("PASS original ICO and active/paused glyphs");
    }

    static async Task Hover(Window window, string mode, Control control)
    {
        // Test the actual template triggers without moving the desktop pointer.
        // This key is private to WPF and is used only in the isolated .NET 10 probe.
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var key = typeof(UIElement).GetField("IsMouseOverPropertyKey",flags)?.GetValue(null) as DependencyPropertyKey
            ?? throw new InvalidOperationException("WPF hover key unavailable");
        bool previous = (bool)control.GetValue(UIElement.IsMouseOverProperty);
        try
        {
            control.SetValue(key,true);
            await Task.Delay(220);
            if (!(bool)control.GetValue(UIElement.IsMouseOverProperty)) throw new InvalidOperationException("Missing hover state");
            Preview(window,mode+"-Hover-"+control.GetType().Name);
        }
        finally { control.SetValue(key,previous); }
        await Task.Delay(180);
    }

    static async Task ExerciseLists(Window window, TabControl tabs, bool save)
    {
        void Select(int index) { tabs.SelectedIndex = index; window.UpdateLayout(); }
        TextBox Field(string name) => Children<TextBox>(window).Single(t => AutomationProperties.GetName(t) == name);
        bool Has(string text) => Children<TextBlock>(window).Any(t => t.Text == text);
        void Click(string name)
        {
            var button = Children<Button>(window).Single(b => new ButtonAutomationPeer(b).GetName() == name);
            if (!button.IsEnabled) throw new InvalidOperationException("Disabled action " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
        }
        Select(2);
        Click("Exclude Editor.exe");
        Click("Remove Example.exe");
        var app = Field("Executable name");
        app.Text = "EDITOR";
        Click("Add app");
        if (!Has("Already in this list.")) throw new InvalidOperationException("Duplicate executable");
        app.Text = "cmd.exe";
        Click("Add app");
        if (!Has("Redline already skips this app automatically.")) throw new InvalidOperationException("Built-in exclusion");
        app.Text = @"C:\Example\Writer.exe";
        Click("Add app");
        if (!Has("Writer.exe")) throw new InvalidOperationException("App path was not stripped");
        Select(3);
        Click("Restore Harper:Style:Use a shorter phrase.");
        if (Has("Use a shorter phrase.")) throw new InvalidOperationException("Rule still ignored");
        Click("Edit Personal dictionary");
        Field("Personal dictionary list").Text = "First\r\nfirst\r\nSecond\r\nThird\r\nFourth\r\nFifth\r\nSixth";
        Click("Done editing Personal dictionary");
        Click("Next Personal dictionary");
        if (!Has("Sixth")) throw new InvalidOperationException("Missing second page");
        var search = Field("Search Personal dictionary");
        search.Text = "none";
        window.UpdateLayout();
        if (!Has("No matching entries.")) throw new InvalidOperationException("Missing search empty state");
        search.Text = "thiRD";
        window.UpdateLayout();
        Click("Remove Third");
        search.Clear();
        Field("New word").Text = "Seventh";
        Click("Add word");
        if (!Has("Seventh")) throw new InvalidOperationException("Missing new spelling");
        if (!save) return;
        Field("New word").Text = "Eighth";
        Select(2);
        Click("Edit Excluded apps");
        Field("Excluded apps list").AppendText("\r\nOther\r\nEditor");
        Select(0);
        if (Children<CheckBox>(window).First().IsChecked != Settings.Startup) throw new InvalidOperationException("Startup changed externally");
        Click("Save changes");
        await Task.Yield();
        if (window.IsVisible) throw new InvalidOperationException("Save failed");
    }

    static async Task ExerciseSettings(Window window, TabControl tabs)
    {
        var save = Children<Button>(window).Single(b => Equals(b.Content, "Save changes"));
        var cancel = Children<Button>(window).Single(b => Equals(b.Content, "Cancel"));
        void Select(int index)
        {
            tabs.SelectedIndex = index;
            window.UpdateLayout();
        }
        Select(0);
        var box = Children<CheckBox>(window).First();
        var peer = new CheckBoxAutomationPeer(box);
        var toggle = (IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!;
        if (peer.GetName() != "Start with Windows") throw new InvalidOperationException("Missing switch name");
        toggle.Toggle();
        if (box.IsChecked != false) throw new InvalidOperationException("Switch did not toggle");
        box.IsChecked = Settings.Startup;

        async Task Reject(string name, string value, int page, string error)
        {
            Select(page);
            var field = Children<TextBox>(window).Single(t => AutomationProperties.GetName(t) == name);
            string original = field.Text;
            field.Text = value;
            Select(5);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(150);
            if (!window.IsVisible || tabs.SelectedIndex != page || !field.IsFocused || field.SelectedText != value ||
                !Children<TextBlock>(window).Any(t => t.Text.Contains(error)))
                throw new InvalidOperationException($"Missing validation or focus for {name}");
            if (name == "Typing delay") Preview(window, "Light-Invalid");
            field.Text = original;
            window.UpdateLayout();
            if (Children<TextBlock>(window).Any(t => t.Text.Contains(error)))
                throw new InvalidOperationException($"Stale error for {name}");
        }
        await Reject("Typing delay", "99", 0, "whole number");
        await Reject("Review shortcut", "Shift+R", 0, "Use Ctrl");
        await Reject("Spelling language", " ", 1, "language code");
        await ExerciseLists(window, tabs, false);
        Select(1);
        window.Width = 385;
        await Task.Delay(400);
        Preview(window, "Narrow-Writing");
        foreach (TabItem tab in tabs.Items)
        {
            Select(tabs.Items.IndexOf(tab));
            if (tabs.SelectedIndex is 2 or 3)
            {
                await Task.Delay(240);
                Preview(window, "Narrow-" + tab.Header);
            }
            var viewer = (ScrollViewer)tab.Content;
            if (viewer.ScrollableWidth > 0 || string.IsNullOrEmpty(AutomationProperties.GetName(tab)) ||
                tab.ActualWidth > 60 || !tab.IsVisible || !save.IsVisible || !cancel.IsVisible)
                throw new InvalidOperationException($"Narrow layout on {tab.Header}");
        }
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (window.IsVisible) throw new InvalidOperationException("Cancel failed");
        Console.WriteLine("PASS switch automation, field validation, focus, compact navigation and Cancel");
    }

    static async Task Render(Desktop app)
    {
        Directory.CreateDirectory(Output);
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var profile = new Profile(temp.FullName);
            const string originalWords = "Redline\r\nProofreader\r\nWordsmith";
            const string originalRules = "Harper:Style:Use a shorter phrase.\r\nHarper:Punctuation:Consider adding a comma.";
            profile.Save(Profile.Words,originalWords);
            profile.Save(Profile.Rules,originalRules);
            var prefs = new Preferences { Applications = new() { Excluded = ["Example.exe"] } };
            bool saved = false;
            var counts = new Dictionary<string,int>{{"Example.exe",12},{"Editor.exe",5},{"Notebook.exe",3},{"Mail.exe",1}};
            var settings = new Settings(prefs,profile,"Ready",counts,()=>{},()=>Task.CompletedTask,_=>saved=true);
            var window = app.Windows.OfType<Window>().Single();
            window.PreviewMouseDown += (_,e) => e.Handled=true;
            window.PreviewKeyDown += (_,e) => e.Handled=true;
            window.Show();
            var tabs = ((DockPanel)window.Content).Children.OfType<TabControl>().Single();
            if(tabs.Items.Count!=6 || window.Icon==null) throw new InvalidOperationException("Settings structure");
            foreach (string mode in new[] { "Light","Dark","Light" })
            {
#pragma warning disable WPF0001
                app.ThemeMode = mode=="Dark" ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
                await Task.Delay(450);
                Console.WriteLine($"Theme {mode} primary brush {window.TryFindResource("TextFillColorPrimaryBrush")}");
                foreach(TabItem tab in tabs.Items)
                {
                    tabs.SelectedItem=tab;
                    await Task.Delay(225);
                    window.UpdateLayout();
                    if (tabs.SelectedIndex==0)
                        Children<CheckBox>(window).First().IsChecked = true;
                    await Task.Delay(125);
                    tab.Focus();
                    await Task.Delay(125);
                    Preview(window,$"{mode}-{tab.Header}");
                    if(tabs.SelectedIndex==1)
                    {
                        var action=Children<Button>(window).First(c=>c.ContentTemplate!=null && c.Content is string);
                        bool wasEnabled=action.IsEnabled;
                        action.IsEnabled=false;
                        await Task.Delay(200);
                        Preview(window,$"{mode}-Disabled");
                        action.IsEnabled=wasEnabled;
                    }
                    foreach(var box in Children<CheckBox>(window))
                        Console.WriteLine($"  check {box.Foreground} text {((TextBlock)box.Content).Foreground} {box.ActualWidth}x{box.ActualHeight}");
                    foreach(var field in Children<TextBox>(window))
                        Console.WriteLine($"  field {field.Foreground} on {field.Background} selection {field.SelectionBrush}/{field.SelectionOpacity}");
                    if (tabs.SelectedIndex==0)
                    {
                        foreach(var button in Children<Button>(window))Console.WriteLine($"  button {button.Foreground} on {button.Background}");
                        var field=Children<TextBox>(window).First();
                        await Hover(window,mode,Children<CheckBox>(window).First());
                        await Hover(window,mode,Children<Button>(window).Single(b=>Equals(b.Content,"Save changes")));
                        await Hover(window,mode,field);
                        field.Focus();field.SelectAll();await Task.Delay(250);
                        Preview(window,$"{mode}-Selected");
                        field.Select(0,0);
                        System.Windows.Input.Keyboard.ClearFocus();
                    }
                }
            }
            await ExerciseSettings(window,tabs);
            if (saved || !prefs.Applications.Excluded.SequenceEqual(["Example.exe"]) ||
                File.ReadAllText(profile.PathFor(Profile.Words)) != originalWords ||
                File.ReadAllText(profile.PathFor(Profile.Rules)) != originalRules)
                throw new InvalidOperationException("Cancel changed a list");
            _ = new Settings(prefs,profile,"Ready",counts,()=>{},()=>Task.CompletedTask,_=>saved=true);
            var second = app.Windows.OfType<Window>().Single();
            second.PreviewMouseDown += (_,e) => e.Handled=true;
            second.PreviewKeyDown += (_,e) => e.Handled=true;
            second.Show();
            await ExerciseLists(second, ((DockPanel)second.Content).Children.OfType<TabControl>().Single(), true);
            if (!saved || !prefs.Applications.Excluded.SequenceEqual(["Editor.exe","Writer.exe","Other.exe"]) ||
                !profile.Lines(Profile.Words).SequenceEqual(["First","Second","Fourth","Fifth","Sixth","Seventh","Eighth"]) ||
                !profile.Lines(Profile.Rules).SequenceEqual(["Harper:Punctuation:Consider adding a comma."]))
                throw new InvalidOperationException("List edits did not round-trip");
            Console.WriteLine("PASS staged app and word edits, duplicates, search, pagination, rule restore, Cancel and Save");
            CheckIcons();
            await PopupProbe.Render(app);
        }
        finally { temp.Delete(true); }
    }
}
