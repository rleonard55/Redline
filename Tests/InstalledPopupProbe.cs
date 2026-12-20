using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Redline;
using Pointer=System.Windows.Forms.Cursor;
using Point=System.Drawing.Point;

static partial class LiveProbe
{
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint hwnd,StringBuilder title,int count);

    [DllImport("user32")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] static extern uint SendInput(uint count,MouseInput[] inputs,int size);
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct MouseInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(20)] public uint Flags;
    }

    // Target only the named Redline popup anchored inside our own synthetic editor.
    // Verify both the focused editor and exact target at the pointer immediately before the click.
    public static async Task<int> InstalledPopups(int pid)
    {
        bool isolated=pid==0;
        using var tray=isolated?Process.GetCurrentProcess():Process.GetProcessById(pid);
        if(!isolated && tray.ProcessName!="Redline")return 1;
        pid=tray.Id;
        using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList={"soak-editor"},UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardInput=true
        })!;
        const string Quick="Redline quick fix", Card="Redline suggestions";
        var old=Pointer.Position;
        Point? placed=null;
        var surfaceId=nint.Parse((await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)))!);
        var surface=new Surface(surfaceId);
        var stop=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if(surfaceId==0 || child.MainWindowHandle!=surfaceId) return 1;
            Surface.SetForegroundWindow(surfaceId);
            if(Surface.GetForegroundWindow()!=surfaceId)AutomationElement.FromHandle(surfaceId).SetFocus();
            await Task.Delay(250);
            if(Surface.GetForegroundWindow()!=surfaceId)return 1;
            await child.StandardInput.WriteLineAsync("0");
            if(await child.StandardOutput.ReadLineAsync()!="1")return 1;
            if(isolated)
            {
                var thread=new Thread(()=>
                {
                    var folder=System.IO.Directory.CreateTempSubdirectory("Redline-UI-");
                    try
                    {
                        var app=new Desktop();
                        app.InitializeComponent();
                        var profile=new Profile(folder.FullName);
                        profile.Save(Profile.Config,"""{"general":{"welcomeShown":true,"checkForUpdates":false,"hotkey":"Ctrl+Alt+Shift+F11"},"writing":{"grammar":true,"aiGrammar":true}}""");
                        using var scoped=new Tray(profile,surfaceId);
                        app.Dispatcher.InvokeAsync(async ()=>{await stop.Task;app.Shutdown();});
                        app.Run();
                    }
                    finally {folder.Delete(true);done.TrySetResult();}
                });
                thread.SetApartmentState(ApartmentState.STA);thread.Start();
            }
            await Task.Delay(3400);
            Console.WriteLine("Tray process alive="+!tray.HasExited);
            var s=surface.Capture([]);
            if(s?.Text!="A mispelled sentnce is is ready for review. 0 ")return 1;
            using var spell=new Spelling();
            var items=spell.Check(s.Text,"en-US").Where(f=>f.Choices.Length>0 && f.Start is 2 or 12).ToArray();
            if(items.Length!=2)return 1;
            var area=surface.Layout(s,items,[],default);
            if(area.Count!=2 || !GetWindowRect(surfaceId,out var rect))return 1;

            void Move(Point p)
            {
                if(Surface.GetForegroundWindow()!=surfaceId || (placed.HasValue && Pointer.Position!=placed.Value) ||
                    p.X<rect.Left || p.X>=rect.Right || p.Y<rect.Top || p.Y>=rect.Bottom)
                    throw new InvalidOperationException("Focus or pointer changed");
                Pointer.Position=p;
                placed=p;
            }
            void State()
            {
                EnumWindows((h,_)=>{
                    GetWindowThreadProcessId(h,out int id);
                    if(id==pid && IsWindowVisible(h) && GetWindowRect(h,out var r))
                    {
                        var text=new StringBuilder(60);
                        GetWindowText(h,text,text.Capacity);
                        Console.WriteLine($"Window size {r.Right-r.Left}x{r.Bottom-r.Top} rel {r.Left-rect.Left},{r.Top-rect.Top} card={text.ToString()==Card} quick={text.ToString()==Quick}");
                    }
                    return true;
                },0);
            }
            State();
            nint Find(string title)
            {
                nint found=0;
                EnumWindows((h,_)=>{
                    GetWindowThreadProcessId(h,out int id);
                    if(id!=pid || !IsWindowVisible(h) || !GetWindowRect(h,out var r) || r.Left<rect.Left ||
                        r.Top<rect.Top || r.Left>rect.Right || r.Top>rect.Bottom)return true;
                    var text=new StringBuilder(80);
                    GetWindowText(h,text,text.Capacity);
                    if(text.ToString()==title)found=h;
                    return true;
                },0);
                return found;
            }
            async Task<nint> WaitFor(string title)
            {
                for(int i=0;i<22;i++)
                {
                    await Task.Delay(90);
                    nint popup=Find(title);
                    if(popup!=0)return popup;
                }
                State();
                Console.WriteLine($"Timeout {title} focusEditor={Surface.GetForegroundWindow()==surfaceId} quick={Find(Quick)!=0} card={Find(Card)!=0}");
                throw new InvalidOperationException("No "+title);
            }
            async Task Hover(Mark mark,bool more)
            {
                Move(new Point((int)(mark.Box.X+mark.Box.Width/2),(int)(mark.Box.Y+mark.Box.Height/2)));
                Console.WriteLine($"Pointer rel {placed!.Value.X-rect.Left},{placed.Value.Y-rect.Top}");
                var pill=await WaitFor(Quick);
                if(Surface.GetForegroundWindow()!=surfaceId)return;
                var action=AutomationElement.FromHandle(pill).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty,more?"All suggestions":"Spelling · "+mark.Item.Choices[0]));
                if(action==null)throw new InvalidOperationException("Missing quick action");
                var bounds=action.Current.BoundingRectangle;
                Move(new Point((int)(bounds.Left+bounds.Width/2),(int)(bounds.Top+bounds.Height/2)));
                if(Find(Quick)!=pill || Surface.GetForegroundWindow()!=surfaceId)throw new InvalidOperationException("Pill lost focus");
                Console.WriteLine("PASS anchored hover and retained focus");
                await Task.Delay(70);
                if(Pointer.Position!=placed || WindowFromPoint(Pointer.Position)!=pill ||
                    Surface.GetForegroundWindow()!=surfaceId || Find(Quick)!=pill || !bounds.Contains(new System.Windows.Point(Pointer.Position.X,Pointer.Position.Y)))
                    throw new InvalidOperationException("Pointer not on the expected button");
                if(SendInput(2,[new MouseInput {Flags=2},new MouseInput {Flags=4}],40)!=2)
                    throw new InvalidOperationException("Test click failed");
                Console.WriteLine("Clicked quick button");
                await Task.Delay(80);
                State();
            }
            await Hover(area[0],true);
            var card=await WaitFor(Card);
            await Task.Delay(170);
            if(Surface.GetForegroundWindow()!=card || Find(Card)!=card)return 1;
            Console.WriteLine("PASS focused ellipsis card");
            PostMessageW(card,0x100,27,1);
            PostMessageW(card,0x101,27,1);
            await Task.Delay(800);
            if(Find(Card)!=0 || surface.Capture([])!=s)return 1;
            Console.WriteLine("PASS Escape, unchanged content and editor focus");

            // Work right to left so the original offsets of the first word remain valid.
            await Hover(area[1],true);
            card=await WaitFor(Card);
            await Task.Delay(170);
            if(Surface.GetForegroundWindow()!=card || Find(Card)!=card)return 1;
            var row=AutomationElement.FromHandle(card).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty,"1 "+items[1].Choices[0]));
            if(row==null)return 1;
            ((InvokePattern)row.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            await Task.Delay(1500);
            string expected=s.Text.Remove(items[1].Start,items[1].Length).Insert(items[1].Start,items[1].Choices[0]);
            if(surface.Capture([])?.Text!=expected)return 1;
            Console.WriteLine("PASS installed suggestion row edit and editor focus");
            await Hover(area[0],false);
            await Task.Delay(1500);
            expected=expected.Remove(items[0].Start,items[0].Length).Insert(items[0].Start,items[0].Choices[0]);
            if(surface.Capture([])?.Text!=expected || Find(Card)!=0)return 1;
            Console.WriteLine("PASS installed one-click edit and editor focus");
            return 0;
        }
        catch(Exception ex){Console.WriteLine($"Probe stopped {ex.GetType().Name} {ex.TargetSite?.Name}");return 1;}
        finally
        {
            surface.Forget();
            if(placed.HasValue && Pointer.Position==placed.Value)Pointer.Position=old;
            if(isolated){stop.TrySetResult();await Task.WhenAny(done.Task,Task.Delay(1200));}
            if(!child.HasExited)child.Kill();
        }
    }
}

