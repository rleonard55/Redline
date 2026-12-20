using System.Diagnostics;
using System.Runtime.InteropServices;
using Redline;

static partial class LiveProbe
{
    [StructLayout(LayoutKind.Sequential)]
    struct RectI { public int Left,Top,Right,Bottom; }
    delegate bool Visitor(nint h,nint arg);
    [DllImport("user32")] static extern bool EnumWindows(Visitor visit,nint arg);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern bool GetWindowRect(nint h,out RectI bounds);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out int pid);
    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h,nint dc);
    [DllImport("gdi32")] static extern uint GetPixel(nint dc,int x,int y);
    const string Sentence = "A mispelled sentnce. She have two copies. ";
    public static int Start(int pid,string mode)
    {
        using var process=Process.GetProcessById(pid);
        if(process.ProcessName != "Redline" && pid!=Environment.ProcessId) return 1;
        int result=1;
        var thread=new Thread(() =>
        {
            var app=new Desktop();
            app.InitializeComponent();
            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    result=await Editors(pid,mode);
                }
                catch(Exception e){Console.Error.WriteLine(e.GetType().Name);}
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        return result;
    }

    static async Task<bool> Check(nint hwnd,int pid,string kind,string phase)
    {
        for(int attempt=0;attempt<3;attempt++)
        {
            await Task.Delay(attempt==0 ? 1300:900);
            if(Surface.GetForegroundWindow()!=hwnd || !GetWindowRect(hwnd,out var area))
            { Console.WriteLine($"{kind} lost focus");return false; }
            List<RectI> overlays=[];
            EnumWindows((h,_)=>{
                GetWindowThreadProcessId(h,out var owner);

                if(owner==pid && IsWindowVisible(h) && GetWindowRect(h,out var r) &&
                    r.Left>=area.Left && r.Top>=area.Top && r.Right<=area.Right && r.Bottom<=area.Bottom &&
                    r.Bottom-r.Top is >=2 and <=8 && r.Right-r.Left>=6) overlays.Add(r);
                return true;
            },0);
            int red=0,blue=0;
            var dc=GetDC(0);
            try
            {
                // Inspect only pixels under the tray's own short overlay windows inside our focused test editor.
                foreach(var r in overlays)
                for(int y=r.Top;y<r.Bottom;y++)
                for(int x=r.Left+2;x<Math.Min(r.Right,r.Left+9);x++)
                {
                    if(Surface.GetForegroundWindow()!=hwnd) return false;
                    var pixel=GetPixel(dc,x,y);
                    int diff=(int)(pixel&255)-(int)((pixel>>16)&255);
                    if(diff>60) red++;
                    if(diff< -60) blue++;
                }
            }
            finally {ReleaseDC(0,dc);}
            Console.WriteLine($"{kind} {phase} overlays={overlays.Count} red={red} blue={blue}");
            if(phase=="clean" ? overlays.Count==0 : red>=4 && (phase=="word" || blue>=4))return true;
        }
        return false;
    }
}

