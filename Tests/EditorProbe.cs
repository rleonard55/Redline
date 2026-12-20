using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using Redline;

static partial class LiveProbe
{
    [DllImport("user32")] static extern bool PostMessageW(nint h,uint msg,nint w,nint l);
    [DllImport("user32")] static extern nint SendMessageW(nint h,uint msg,nint w,nint l);
    [DllImport("user32")] static extern bool IsWindow(nint h);
    [DllImport("user32")] static extern nint GetAncestor(nint h,int flag);
    [DllImport("user32",CharSet=CharSet.Unicode,EntryPoint="SendMessageW")] static extern nint TextValue(nint h,uint msg,nint w,System.Text.StringBuilder l);

    // Each launch must produce a separate new top-level window, even when Windows
    // Notepad reuses a process. No clipboard, global keystrokes or existing tabs.
    static async Task<int> Editors(int pid,string mode)
    {
        var tmp=Directory.CreateTempSubdirectory("RedlineSynthetic-");
        string file=Path.Combine(tmp.FullName,"RedlineSynthetic.txt");
        File.WriteAllText(file,"");
        bool npp=mode=="npp";
        var before=new HashSet<nint>();
        EnumWindows((h,_)=>{before.Add(h);return true;},0);
        string exe=npp ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Notepad++","notepad++.exe") :
            Path.Combine(Environment.SystemDirectory,"notepad.exe");
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        if(npp)foreach(string s in new[]{"-multiInst","-nosession","-noPlugin","-settingsDir="+tmp.FullName,file})start.ArgumentList.Add(s);
        using var child=Process.Start(start)!;
        await Task.Delay(1800);
        child.Refresh();
        nint window=npp ? child.MainWindowHandle : 0;
        if(!npp)
        {
            List<nint> created=[];
            EnumWindows((h,_)=>{
                if(IsWindowVisible(h) && !before.Contains(h))
                {
                    GetWindowThreadProcessId(h,out var p);
                    using var named=Process.GetProcessById(p);
                    if(named.ProcessName.Equals("notepad",StringComparison.OrdinalIgnoreCase)) created.Add(h);
                }
                return true;
            },0);
            if(created.Count==1)window=created[0];
        }
        if(window==0 || before.Contains(window)) {Console.WriteLine("No isolated editor window");return 1;}
        GetWindowThreadProcessId(window,out var owner);
        if(owner==0 || npp && owner!=child.Id)return 1;
        Console.WriteLine($"Disposable {mode} HWND {window}");
        Surface.SetForegroundWindow(window);
        await Task.Delay(320);
        if(Surface.GetForegroundWindow()!=window)
        {
            await Task.Run(()=>AutomationElement.FromHandle(window).SetFocus());
            await Task.Delay(400);
        }
        if(Surface.GetForegroundWindow()!=window)return 1;
        var current=AutomationElement.FocusedElement.Current;
        nint edit=current.NativeWindowHandle;
        if(current.ProcessId!=owner || edit==0 || GetAncestor(edit,2)!=window || !current.HasKeyboardFocus ||
            current.IsPassword || current.ClassName!=(npp?"Scintilla":"RichEditD2DPT"))return 1;
        Console.WriteLine($"Class {current.ClassName} type {current.ControlType.ProgrammaticName}");
        bool Active()=>Surface.GetForegroundWindow()==window && GetAncestor(edit,2)==window &&
            AutomationElement.FocusedElement.Current.NativeWindowHandle==edit;
        bool Exact(string expected)
        {
            if(!Active())return false;
            if(npp)
            {
                if(SendMessageW(edit,2006,0,0)!=expected.Length)return false;
                for(int k=0;k<expected.Length;k++)if(SendMessageW(edit,2007,k,0)!=expected[k])return false;
                return true;
            }
            var data=new System.Text.StringBuilder(100);
            TextValue(edit,13,100,data);
            return data.ToString()==expected;
        }
        if(!Exact("") || npp && (!child.MainWindowTitle.Contains("RedlineSynthetic.txt") || SendMessageW(edit,2159,0,0)!=0))return 1;
        string generated="";
        async Task Type(string text)
        {
            if(!Exact(generated))throw new InvalidOperationException("Test editor changed");
            SendMessageW(edit,npp?2160u:0xb1u,0,generated.Length);
            generated="";
            foreach(char c in text)
            {
                if(Surface.GetForegroundWindow()!=window || GetAncestor(edit,2)!=window)throw new InvalidOperationException("Focus changed");
                SendMessageW(edit,0x102,c,1);
                generated+=c;
                await Task.Delay(40);
            }
            if(!Exact(generated))throw new InvalidOperationException("Unexpected synthetic input");
        }
        try
        {
            var profile=new Profile(tmp.FullName);
            profile.Save(Profile.Config,"""{"general":{"welcomeShown":true,"checkForUpdates":false,"hotkey":"Ctrl+Shift+Alt+F11"},"writing":{"aiGrammar":true}}""");
            using var tray=pid==Environment.ProcessId ? new Tray(profile,window) : null;
            await Task.Delay(800);
            if(npp)SendMessageW(edit,2078,0,0);
            await Type("mispelled");
            bool pass=await Check(window,pid,mode,"word");
            var surface=new Surface(window);
            var old=await Task.Run(()=>surface.Capture([]));
            await Type("misspelled");
            pass &= await Check(window,pid,mode,"clean");
            await Type(Sentence);
            pass &= await Check(window,pid,mode,"sentence");
            if(npp)SendMessageW(edit,2079,0,0);
            if(tray!=null)
            {
                var overlay=(Overlay)typeof(Tray).GetField("overlay",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(tray)!;
                var marker=overlay.Marker;
                var frame=await Task.Run(()=>surface.CaptureFrame([],true,default));
                var initialCharacter=new Finding(0,1,Kind.Spelling,"fixture","",["a"]);
                var location=frame.Data==null ? null : (await Task.Run(()=>surface.Layout(frame.Data,[initialCharacter],[],default))).FirstOrDefault();
                bool gutter=location!=null && marker.Bounds is { } b && b.Right<=location.Box.Left && b.IntersectsWith(new Rect(b.Left,location.Box.Y,b.Width,location.Box.Height))
                    && IsWindowVisible(marker.Handle) && GetWindowRect(marker.Handle,out var bounds) && bounds.Left==b.Left && bounds.Top==b.Top;
                Console.WriteLine($"Visible gutter left of first letter={gutter} marker={marker.Bounds} first={location?.Box}");
                pass &= gutter;
            }
            if(tray!=null && old?.Text=="mispelled" && Exact(Sentence))
            {
                var stale=await Task.Run(()=>surface.Apply(old,0,9,"misspelled",[]));
                var excluded=await Task.Run(()=>surface.Capture([npp?"notepad++.exe":"Notepad.exe"]));
                var baseline=await Task.Run(()=>surface.Capture([]));
                Console.WriteLine($"Capture matches={baseline?.Text==Sentence} excluded={excluded==null} stale rejected={stale.Contains("changed")}");
                pass &= baseline?.Text==Sentence && excluded==null && stale.Contains("changed");
                if(npp && pass && Exact(Sentence))
                {
                    // Group only this synthetic input to make cleanup deterministic
                    // across Scintilla configurations that split Unicode undo units.
                    SendMessageW(edit,2078,0,0);
                    string status;
                    try { status=await Task.Run(()=>surface.Apply(baseline!,2,9,"misspelled",[])); }
                    finally { SendMessageW(edit,2079,0,0); }
                    Console.WriteLine("Synthetic correction "+status);
                    pass &= status=="Verified";
                    if(Exact(Sentence.Replace("mispelled","misspelled")))
                    {
                        SendMessageW(edit,2176,0,0);
                        if(Exact(Sentence.Replace("mispelled","")))SendMessageW(edit,2176,0,0);
                        pass &= Exact(Sentence);
                    }
                }
            }
            else if(tray!=null)pass=false;
            return pass ? 0 : 1;
        }
        finally
        {
            if(npp && !child.HasExited && child.MainWindowHandle==window && Exact(generated))
            {
                SendMessageW(edit,2176,0,0);
                await Task.Delay(250);
                if(Exact("") && SendMessageW(edit,2159,0,0)==0)child.CloseMainWindow();
            }
            if(!npp && Exact(generated))
            {
                SendMessageW(edit,12,0,0);
                if(Exact("")){SendMessageW(edit,0xB9,0,0);PostMessageW(window,0x10,0,0);}
            }
            await Task.Delay(750);
            if(!IsWindow(window))tmp.Delete(true);
            else Console.WriteLine("Test window remains open");
        }
    }
}

