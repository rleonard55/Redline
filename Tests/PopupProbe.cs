using System.IO;
using System.Diagnostics;
using System.Windows.Automation;
using System.Reflection;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Redline;

static class PopupProbe
{
    const string Sample="This is an tset. I saw the the cat.";
    static readonly Snapshot Source=new("synthetic",0,"Sample",Sample,14,0);
    static readonly Finding Typo=new(Sample.IndexOf("tset"),4,Kind.Spelling,"Spelling:Misspelling","Check spelling",["test","set","tent"]);
    static readonly Finding Duplicate=new(Sample.LastIndexOf(" the"),4,Kind.Spelling,"Spelling:RepeatedWord","Repeated word",[""]);
    static readonly string Output=Path.GetFullPath("artifacts/popups");

    public static async Task Render(Desktop app)
    {
        Directory.CreateDirectory(Output);
        var line=new TextBlock{Text=Sample,FontSize=19,FontFamily=new FontFamily("Segoe UI"),
            Foreground=Brushes.Black,Margin=new(13,9,0,0),VerticalAlignment=VerticalAlignment.Top};
        var page=new Grid {Background=Brushes.White};
        page.Children.Add(line);
        var editor=new Window{Content=page,Background=Brushes.White,Title="Synthetic editor",Width=606,Height=255,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=false};
        editor.Show();
        editor.Activate();
        await Task.Delay(480);
        Rect Anchor(Finding issue)
        {
            var first=line.ContentStart.GetPositionAtOffset(issue.Start+1)!.GetCharacterRect(LogicalDirection.Forward);
            var last=line.ContentStart.GetPositionAtOffset(issue.End+1)!.GetCharacterRect(LogicalDirection.Backward);
            return new Rect(line.PointToScreen(first.TopLeft),line.PointToScreen(last.BottomRight));
        }
        foreach(bool dark in new[]{false,true})
        {
#pragma warning disable WPF0001
            app.ThemeMode=dark?ThemeMode.Dark:ThemeMode.Light;
#pragma warning restore WPF0001
            await Task.Delay(260);
            var name=dark?"Dark":"Light";
            foreach(bool quick in new[]{true,false})
            {
                var popup=quick?CorrectionWindow.Quick(new(Anchor(Typo),Typo),()=>{},()=>{}):
                    CorrectionWindow.Suggestions(Anchor(Duplicate),Source,[Duplicate],Duplicate);
                popup.Owner=editor;
                popup.Show();
                await Task.Delay(380);
                if(!popup.IsVisible || popup.Dark!=dark)throw new InvalidOperationException($"Missing {name} popup");
                Capture(editor,line,popup,name+(quick?"-Quick":"-Suggestions"),quick?106:212);
                popup.Close();
            }
        }
        await Exercise(editor,Anchor(Typo));
        editor.Close();
    }

    static void Expect(bool ok,string name)
    {
        if(!ok)throw new InvalidOperationException("Failed "+name);
        Console.WriteLine("PASS "+name);
    }
    internal static void KeyPress(Window window,Key key)
    {
        var ev=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,key)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent};
        window.RaiseEvent(ev);
        if(!ev.Handled)throw new InvalidOperationException("Unhandled "+key);
    }
    static void Invoke(Button action)
    {
        var peer=new ButtonAutomationPeer(action);
        var provider=(IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!;
        if(peer.GetName().Length==0)throw new InvalidOperationException("Missing accessible label");
        var point=action.TranslatePoint(new Point(action.ActualWidth/2,action.ActualHeight/2),Window.GetWindow(action));
        var node=Window.GetWindow(action).InputHitTest(point) as DependencyObject;
        while(node!=null && node!=action)node=VisualTreeHelper.GetParent(node);
        if(node!=action)throw new InvalidOperationException("Action not hit-testable");
        provider.Invoke();
    }
    static async Task Exercise(Window editor,Rect word)
    {
        int apply=0,more=0;
        var before=Surface.GetForegroundWindow();
        editor.Activate();
        var q=CorrectionWindow.Quick(new(word,Typo),()=>apply++,()=>more++);
        q.Show();
        await Task.Delay(200);
        Expect(!q.IsActive && Surface.GetForegroundWindow()==before,"no activation");
        var parts=(StackPanel)((Grid)q.Content).Children[1];
        Invoke((Button)parts.Children[0]);await Task.Delay(130);
        Invoke((Button)parts.Children[2]);await Task.Delay(130);
        Expect(apply==1 && more==1,"quick hit targets");
        q.Close();
        CorrectionWindow Card(Finding? issue=null)
        {
            var card=CorrectionWindow.Suggestions(word,Source,[Typo,Duplicate],issue??Typo);
            card.Owner=editor;
            return card;
        }
        var popup=Card();
        popup.Show();
        await Task.Delay(220);
        Expect(popup.IsActive && popup.IsVisible,"card focus");
        foreach(bool dark in new[]{false,true})
        {
#pragma warning disable WPF0001
            Application.Current.ThemeMode=dark?ThemeMode.Dark:ThemeMode.Light;
#pragma warning restore WPF0001
            await Task.Delay(300);
            var bg=(SolidColorBrush)popup.Resources["PopupSurface"];
            Expect(popup.Dark==dark && (bg.Color.R<128)==dark,"live palette "+dark);
        }
        KeyPress(popup,Key.Down);KeyPress(popup,Key.Enter);
        Expect(popup.Choice?.Replacement=="set","Down and Enter");
        foreach(var (key,expected) in new[]{(Key.D2,"edit"),(Key.D,"add"),(Key.I,"ignore"),(Key.Right,"next"),(Key.P,"Paragraph"),(Key.F,"Paragraph"),(Key.S,"Sentence"),(Key.Escape,(string?)null)})
        {
            popup=Card();
            popup.Show();await Task.Delay(120);
            KeyPress(popup,key);
            Expect(!popup.IsVisible && popup.Choice?.Action==expected,"key "+key);
        }
        popup=Card(Duplicate);
        popup.Show();await Task.Delay(150);
        var rows=(StackPanel)((ScrollViewer)((Grid)popup.Content).Children[1]).Content;
        Invoke((Button)rows.Children[2]);await Task.Delay(150);
        Expect(popup.Choice is {Action:"edit",Replacement:"",Length:4},"remove row and original span");
        popup=Card(Typo with {Rule="Harper:Rule",Kind=Kind.Grammar,Choices=[]});
        popup.Show();await Task.Delay(150);KeyPress(popup,Key.R);
        Expect(popup.Choice?.Action=="rule","rule action");
        popup=Card();
        popup.Show();await Task.Delay(200);editor.Activate();await Task.Delay(150);
        Expect(!popup.IsVisible && popup.Choice==null,"click away");
        var screen=System.Windows.Forms.Screen.FromPoint(new((int)word.X,(int)word.Y)).WorkingArea;
        var huge=Typo with {Message=new string('x',1500),Choices=Enumerable.Repeat(new string('p',500),9).ToArray()};
        popup=CorrectionWindow.Suggestions(new Rect(screen.Right-12,screen.Bottom-20,10,12),Source,[huge],huge);
        popup.Owner=editor;
        popup.Show();await Task.Delay(280);
        var area=new Rect(screen.X,screen.Y,screen.Width,screen.Height);
        Expect(popup.IsVisible && area.Contains(popup.Bounds) && popup.Bounds.Bottom<=screen.Bottom &&
            ((ScrollViewer)((Grid)popup.Content).Children[1]).ScrollableHeight>0,"long content scroll and bottom-right bounds");
        popup.Close();
        using var overlay=new Overlay((_,_)=>more++,_=>apply++);
        overlay.Paint([new(word,Typo)],new());
        overlay.Pointed(word.TopLeft);overlay.Pointed(word.TopLeft);
        var flyout=Application.Current.Windows.OfType<CorrectionWindow>().Single();
        overlay.Pointed(new Point(flyout.Bounds.Left+8,flyout.Bounds.Top+10));
        Expect(flyout.IsVisible,"hover bridge");
        overlay.Pointed(new Point(-10000,-10000));
        Expect(!flyout.IsVisible,"hover exit");
        overlay.Clear();
        Expect(!Application.Current.Windows.OfType<CorrectionWindow>().Any(),"popup teardown");
    }

    static async Task Until(Func<bool> check,string what)
    {
        for(int i=0;i<75;i++)
        {
            if(check())return;
            await Task.Delay(60);
        }
        throw new InvalidOperationException("Timeout "+what);
    }
    public static async Task Live()
    {
        var root=Directory.CreateTempSubdirectory("Redline-Popup-");
        using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList={"soak-editor"},UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardInput=true
        })!;
        try
        {
            var hwnd=nint.Parse((await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)))!);
            if(hwnd==0 || child.MainWindowHandle!=hwnd)throw new InvalidOperationException("Missing child");
            Surface.SetForegroundWindow(hwnd);
            if(Surface.GetForegroundWindow()!=hwnd)
                await Task.Run(()=>AutomationElement.FromHandle(hwnd).SetFocus());
            await Until(()=>Surface.GetForegroundWindow()==hwnd,"child focus");
            await child.StandardInput.WriteLineAsync("0");
            Expect(await child.StandardOutput.ReadLineAsync()=="1","isolated editor focus");
            var profile=new Profile(root.FullName);
            profile.Save(Profile.Config,"""{"general":{"welcomeShown":true,"checkForUpdates":false,"hotkey":"Ctrl+Alt+Shift+F11"},"writing":{"grammar":false,"aiGrammar":false}}""");
            using var tray=new Tray(profile,hwnd);
            var overlay=(Overlay)typeof(Tray).GetField("overlay",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(tray)!;
            async Task<Finding> Click(bool more)
            {
                await Until(()=>overlay.Marks.Any(m=>m.Item.Choices.Length>0),"live marks");
                await Task.Delay(330);
                var m=overlay.Marks.First(x=>x.Item.Choices.Length>0);
                overlay.Pointed(m.Box.TopLeft);overlay.Pointed(m.Box.TopLeft);
                var pill=Application.Current.Windows.OfType<CorrectionWindow>().Single();
                pill.UpdateLayout();
                var parts=(StackPanel)((Grid)pill.Content).Children[1];
                Expect(Surface.GetForegroundWindow()==hwnd,"hover retained editor");
                Invoke((Button)parts.Children[more?2:0]);
                return m.Item;
            }
            var issue=await Click(true);
            await Until(()=>Application.Current.Windows.OfType<CorrectionWindow>().Any(x=>x.IsActive),"active modal");
            var popup=Application.Current.Windows.OfType<CorrectionWindow>().Single();
            Expect(popup.Bounds.Width>=240,"ellipsis opens suggestions");
            KeyPress(popup,Key.Escape);
            await Until(()=>Surface.GetForegroundWindow()==hwnd,"return on Escape");
            var surface=new Surface(hwnd);
            var snapshot=await Task.Run(()=>surface.Capture([]));
            if(snapshot==null || snapshot.Text!="A mispelled sentnce is is ready for review. 0 ")throw new InvalidOperationException("Nonfixture content");
            issue=await Click(false);
            var expected=snapshot.Text.Remove(issue.Start,issue.Length).Insert(issue.Start,issue.Choices[0]);
            await Task.Delay(1250);
            var after=await Task.Run(()=>surface.Capture([]));
            Expect(after?.Text==expected && Surface.GetForegroundWindow()==hwnd,"one-click edit and focus");
            surface.Forget();
        }
        finally
        {
            foreach(var w in Application.Current.Windows.OfType<CorrectionWindow>().ToArray())w.Close();
            if(!child.HasExited)child.Kill();
            root.Delete(true);
        }
    }

    // Both visual trees are real WPF controls, rendered at their actual relative offsets.
    // Restrict previews to our synthetic editor and popup. Never capture the desktop.
    static void Capture(Window editor,TextBlock line,CorrectionWindow w,string name,int height)
    {
        var origin=line.PointToScreen(new Point(-13,-9));
        var relative=w.PointToScreen(new Point(0,0))-origin;
        var dpi=VisualTreeHelper.GetDpi(editor);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,590,height));
            dc.DrawRectangle(new VisualBrush((Visual)editor.Content){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,590,height)},null,new Rect(0,0,590,height));
            dc.DrawRectangle(new VisualBrush(w){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,w.ActualWidth,w.ActualHeight)},
                null,new Rect(relative.X/dpi.DpiScaleX,relative.Y/dpi.DpiScaleY,w.ActualWidth,w.ActualHeight));
        }
        var bitmap=new RenderTargetBitmap(590,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(Path.Combine(Output,name+".png"));
        png.Save(stream);
        Console.WriteLine($"{name} {w.ActualWidth}x{w.ActualHeight} offset {relative.X} {relative.Y}");
    }
}

