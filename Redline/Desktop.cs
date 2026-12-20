global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Input;
global using System.Windows.Interop;
global using System.Windows.Threading;
using Microsoft.Win32;

namespace Redline;

partial class Desktop : Application { }

sealed class ThemeEvents : IDisposable
{
    readonly Action repaint;
    readonly Action<EventHandler> remove;
    public ThemeEvents(Action repaint, Action<EventHandler> subscribe, Action<EventHandler> unsubscribe)
    {
        this.repaint = repaint; remove = unsubscribe; subscribe(Change);
    }
    void Change(object? sender, EventArgs args) => repaint();
    public void Dispose() => remove(Change);
    public static Brush ColorOf(Kind kind)
    {
        bool dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        return Palette(kind, dark, SystemParameters.HighContrast);
    }
    internal static Brush Palette(Kind kind, bool dark, bool contrast)
    {
        if (contrast) return SystemColors.WindowTextBrush;
        return kind switch
        {
            Kind.Spelling => dark ? Brushes.Salmon : Brushes.Crimson,
            Kind.Grammar => dark ? Brushes.DeepSkyBlue : Brushes.RoyalBlue,
            Kind.Punctuation => dark ? Brushes.Violet : Brushes.DarkViolet,
            _ => dark ? Brushes.Gold : Brushes.DarkGoldenrod
        };
    }
}

sealed class Signals : IDisposable
{
    delegate void WinEvent(nint hook, uint evt, nint window, int obj, int child, uint thread, uint time);
    [DllImport("user32")] static extern nint SetWinEventHook(uint start, uint end, nint module, WinEvent callback, uint pid, uint thread, uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] static extern bool RegisterHotKey(nint window, int id, uint mods, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32")] static extern nint GetAncestor(nint window, uint flags);
    readonly HwndSource messages = new(new HwndSourceParameters("Redline") { ParentWindow = -3, WindowStyle = 0 });
    readonly WinEvent changed;
    readonly List<nint> hooks = [];
    readonly Action hotkey;
    bool disposed;
    public Signals(Action<bool> update, Action review)
    {
        hotkey = review;
        messages.AddHook(Receive);
        // Out-of-context WinEvents can arrive inside a native window destruction.
        // Defer until that message unwinds and preserve focus loss across a burst.
        var dispatcher = Dispatcher.CurrentDispatcher;
        bool queued = false, focusChanged = false;
        void Queue(bool focus)
        {
            if (disposed) return;
            focusChanged |= focus;
            if (queued) return;
            queued = true;
            dispatcher.InvokeAsync(() =>
            {
                bool reset = focusChanged;
                queued = focusChanged = false;
                if (!disposed) update(reset);
            });
        }
        changed = (_, ev, h, obj, _, _, _) =>
        {
            if (ev is 3 or 0x8005) { Queue(true); return; }
            if (ev == 0x800B && obj is not (-8 or 0)) return;
            if (h != 0 && GetAncestor(h, 2) == Surface.GetForegroundWindow()) Queue(false);
        };
        foreach (uint e in new uint[] { 3, 0x8005, 0x800B, 0x800E, 0x8014, 0x8015, 0x0012, 0x0013, 0x115, 0x116 })
        {
            nint hook = SetWinEventHook(e, e, 0, changed, 0, 0, 2);
            if (hook == 0) { Dispose(); throw new InvalidOperationException(); }
            hooks.Add(hook);
        }
    }
    internal static (uint Mods, uint Key) Parse(string text)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        uint mods = 0;
        foreach (string item in parts.SkipLast(1))
            mods |= item.ToLowerInvariant() switch { "ctrl" => 2u, "alt" => 1u, "win" => 8u, "shift" => 4u, _ => throw new FormatException() };
        if ((mods & 11) == 0) throw new FormatException();
        var key = parts.Last() switch
        {
            "." => Key.OemPeriod,
            "," => Key.OemComma,
            "/" => Key.OemQuestion,
            var k when Enum.TryParse<Key>(k, true, out var v) => v,
            _ => throw new FormatException()
        };
        int code = KeyInterop.VirtualKeyFromKey(key);
        if (code < 1) throw new FormatException();
        return (mods, (uint)code);
    }
    public bool Register(string text)
    {
        try
        {
            var (mods, key) = Parse(text);
            UnregisterHotKey(messages.Handle, 101);
            return RegisterHotKey(messages.Handle, 101, mods | 0x4000, key);
        }
        catch (FormatException) { return false; }
    }
    nint Receive(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x312) { handled = true; hotkey(); }
        return 0;
    }
    public void Dispose()
    {
        disposed = true;
        foreach (var hook in hooks) UnhookWinEvent(hook);
        UnregisterHotKey(messages.Handle, 101);
        messages.RemoveHook(Receive);
        messages.Dispose();
    }
}

sealed class Overlay : IDisposable
{
    [DllImport("user32")] static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32")] static extern int SetWindowLongW(nint window, int index, int value);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(130) };
    readonly List<Window> windows = [];
    readonly Action<Finding?, bool> choose;
    readonly Action<Finding> fix;
    List<Mark> marks = [];
    CorrectionWindow? pill;
    internal List<Mark> Marks => marks;
    Mark? over;
    internal ParagraphMarker Marker { get; }
    bool hover;
    public Overlay(Action<Finding?, bool> choose, Action<Finding> fix)
    {
        this.choose = choose; this.fix = fix; Marker=new(()=>choose(null,true));
        timer.Tick += Pointed;
    }
    static Window Float(UIElement content, Rect r, bool transparent)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Content = content,
            Width = r.Width,
            Height = r.Height
        };
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowLongW(handle, -20, GetWindowLongW(handle, -20) | 0x08000080 | (transparent ? 32 : 0));
        window.Show();
        SetWindowPos(handle, -1, (int)r.Left, (int)r.Top, (int)Math.Ceiling(r.Width), (int)Math.Ceiling(r.Height), 16);
        return window;
    }
    public void Paint(List<Mark> data, Preferences.GeneralOptions options)
    {
        Clear(true); marks = data; hover = options.HoverSuggestions;
        foreach (var m in marks.Take(32))
        {
            var wave = new System.Windows.Shapes.Polyline { Stroke = ThemeEvents.ColorOf(m.Item.Kind), StrokeThickness = 1.7, Stretch = Stretch.Fill };
            for (int i = 0; i <= Math.Min(m.Box.Width, 4096) + 2; i += 2) wave.Points.Add(new(i, i % 4));
            windows.Add(Float(wave, new(m.Box.X, m.Box.Bottom - 2, Math.Max(4, m.Box.Width), 4), true));
        }
        if (hover && marks.Count > 0) timer.Start();
    }
    void Pointed(object? sender, EventArgs args)
    {
        var pos = System.Windows.Forms.Cursor.Position;
        var point = new Point(pos.X, pos.Y);
        Pointed(point);
    }
    internal void Pointed(Point point)
    {
        if (!hover) return;
        if (Marker.Bounds?.Contains(point)==true) { over=null; var current=pill; pill=null; current?.Close(); return; }
        Mark? near = null;
        double distance = double.PositiveInfinity;
        for (int i = 0; i < Math.Min(marks.Count,32); i++)
        {
            var box = marks[i].Box;
            if (!Rect.Inflate(box,3,3).Contains(point)) continue;
            double offset = Math.Abs(point.X - box.Left - box.Width / 2);
            if (offset < distance) { near = marks[i]; distance = offset; }
        }
        if (pill != null && over != null)
        {
            if (near == over || Rect.Inflate(pill.Bounds,2,2).Contains(point)) return;
            // Keep the pointer path from a long word to its short pill open.
            var bridge=Rect.Union(pill.Bounds,over.Box);
            if (near==null && bridge.Contains(point)) return;
        }
        var previous=pill;
        pill=null;
        previous?.Close();
        if (near!=null && near==over)
        {
            pill=CorrectionWindow.Quick(near,()=>fix(near.Item),()=>choose(near.Item,false));
            pill.Show();
        }
        over=near;
    }
    public void Clear(bool keepMarker=false)
    {
        if(!keepMarker)Marker.Dispose();
        timer.Stop();
        over = null;
        marks = [];
        // Closing a Window can itself invoke Clear. Detach the whole batch first.
        var closing = windows.ToArray();
        windows.Clear();
        var previous = pill;
        pill = null;
        previous?.Close();
        foreach (var window in closing) window.Close();
    }
    public void Dispose() { Clear(); timer.Tick -= Pointed; }
}
