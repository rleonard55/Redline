namespace Redline;

// Position and clipping use physical pixels. Only the stripe is WPF-sized.
sealed class ParagraphMarker(Action open) : IDisposable
{
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd, out Box bounds);
    [DllImport("user32")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32")] static extern int GetWindowLongW(nint hwnd,int index);
    [DllImport("user32")] static extern int SetWindowLongW(nint hwnd,int index,int value);
    Window? window;
    Border? stripe;
    public Rect? Bounds { get; private set; }
    internal nint Handle => window == null ? 0 : new WindowInteropHelper(window).Handle;

    internal static bool Eligible(Snapshot s,Finding[] findings) =>
        !s.Partial && findings.Where(x=>x.Choices.Length>0).Select(x=>x.Start).Distinct().Take(2).Count()==2;

    internal static Rect? Place(Rect extent,Rect field,Rect viewport,double scale)
    {
        var visible=Rect.Intersect(Rect.Intersect(extent,field),viewport);
        if(visible.IsEmpty || visible.Width<=0 || visible.Height<=0 || scale<=0)return null;
        double right=Math.Floor(visible.Left-2*scale);
        double left=Math.Max(Math.Ceiling(viewport.Left),right-Math.Round(12*scale));
        if(right-left<4*scale)return null;
        return new Rect(left,Math.Floor(visible.Top),right-left,Math.Ceiling(visible.Bottom)-Math.Floor(visible.Top));
    }

    internal static Rect? Measure(nint hwnd,Rect extent,Rect field)
    {
        if(extent.IsEmpty || !GetWindowRect(hwnd,out var box))return null;
        var screen=System.Windows.Forms.Screen.FromPoint(new((int)field.Left,(int)Math.Max(field.Top,extent.Top))).Bounds;
        var viewport=Rect.Intersect(new Rect(box.Left,box.Top,box.Right-box.Left,box.Bottom-box.Top),
            new Rect(screen.Left,screen.Top,screen.Width,screen.Height));
        return Place(extent,field,viewport,Math.Max(96,GetDpiForWindow(hwnd))/96d);
    }

    public void Set(Rect? target)
    {
        if(target is not { } rect)
        {
            var old=window;
            window=null;stripe=null;Bounds=null;
            old?.Close();
            return;
        }
        if(window==null)
        {
            var line=new Border {Width=4,CornerRadius=new(2),Opacity=.85,HorizontalAlignment=HorizontalAlignment.Center};
            // A zero-alpha pixel in a layered window would send clicks to the editor.
            var strip=new Grid {Background=new SolidColorBrush(Color.FromArgb(1,0,0,0)),Cursor=Cursors.Hand,Children={line}};
            var host=new Window
            {
                Title="Redline paragraph marker",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                ShowInTaskbar=false,ShowActivated=false,Focusable=false,AllowsTransparency=true,
                Background=Brushes.Transparent,Topmost=true,Content=strip,Width=rect.Width,Height=rect.Height,
                Left=rect.Left,Top=rect.Top
            };
            System.Windows.Automation.AutomationProperties.SetName(strip,"Review paragraph");
            strip.MouseEnter+=(_,_)=>line.Opacity=1;
            strip.MouseLeave+=(_,_)=>line.Opacity=.85;
            strip.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;strip.CaptureMouse();};
            strip.MouseLeftButtonUp+=(_,e)=>{
                if(!strip.IsMouseCaptured)return;
                var point=e.GetPosition(strip);
                strip.ReleaseMouseCapture();
                e.Handled=true;
                if(window==host && new Rect(strip.RenderSize).Contains(point))open();
            };
            var hwnd=new WindowInteropHelper(host).EnsureHandle();
            SetWindowLongW(hwnd,-20,GetWindowLongW(hwnd,-20)|0x08000080);
            HwndSource.FromHwnd(hwnd)?.AddHook(NoActivate);
            window=host;stripe=line;
            host.Show();
        }
        stripe!.Background=ThemeEvents.ColorOf(Kind.Grammar);
        if(Bounds==rect)return;
        Bounds=rect;
        SetWindowPos(Handle,-1,(int)rect.X,(int)rect.Y,(int)rect.Width,(int)rect.Height,0x10);
    }

    static nint NoActivate(nint hwnd,int msg,nint w,nint l,ref bool handled)
    {
        if(msg!=0x21)return 0;
        handled=true;
        return 3; // WM_MOUSEACTIVATE / MA_NOACTIVATE
    }
    public void Dispose()=>Set(null);
}

