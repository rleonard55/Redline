using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Redline;
using Pointer=System.Windows.Forms.Cursor;

static partial class LiveProbe
{
    static readonly string GutterOutput=Path.GetFullPath("artifacts/gutter");
    static void SaveVisual(Visual visual,int width,int height,string path)
    {
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(path);
        png.Save(stream);
    }
    static async Task Editor(Desktop app)
    {
        const string sample="Please review this mispelled word in the first sentnce. The next line wraps so we can check the full paragraph.\r\nThis line is fine.";
        var box=new TextBox { AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontSize=18,
            Padding=new Thickness(22,12,8,12),Margin=new Thickness(12),Text=sample };
        var panel=new Grid {Children={box}};
        var editor=new Window {Title="Redline synthetic document",Content=panel,Width=545,Height=250,
            WindowStartupLocation=WindowStartupLocation.CenterScreen};
        editor.Show();editor.Activate();box.Focus();
        Console.WriteLine(new WindowInteropHelper(editor).Handle);
        while(await Task.Run(Console.ReadLine).WaitAsync(TimeSpan.FromSeconds(35)) is string command)
        {
            if(!editor.IsActive)throw new InvalidOperationException("editor inactive");
            box.Focus();
            switch(command)
            {
                case "Light": case "Dark":
#pragma warning disable WPF0001
                    app.ThemeMode=command=="Dark"?ThemeMode.Dark:ThemeMode.Light;
#pragma warning restore WPF0001
                    panel.Background=command=="Dark"?new SolidColorBrush(Color.FromRgb(32,32,32)):Brushes.White;
                    box.Text=sample;box.Select(6,0);break;
                case "type": box.SelectedText=" also";break;
                case "next": box.Select(box.Text.Length,0);break;
                case "back": box.Select(2,0);break;
                case "clean": box.Text="This sentence is correct.";break;
                case "preview": SaveVisual(panel,(int)panel.ActualWidth,(int)panel.ActualHeight,Path.Combine(GutterOutput,"editor.png"));break;
                default: throw new InvalidOperationException();
            }
            await Task.Delay(45);
            var origin=panel.PointToScreen(new());
            var first=box.PointToScreen(box.GetRectFromCharacterIndex(0).TopLeft);
            Console.WriteLine($"{(int)origin.X},{(int)origin.Y},{(int)first.X},{(int)first.Y}");
        }
    }

    // Compose only our two synthetic processes' rendered visuals at live screen offsets.
    static void GutterImage(int[] coords,string name)
    {
        var photo=new BitmapImage();
        photo.BeginInit();photo.CacheOption=BitmapCacheOption.OnLoad;
        photo.CreateOptions=BitmapCreateOptions.IgnoreImageCache;
        photo.UriSource=new Uri(Path.Combine(GutterOutput,"editor.png"));photo.EndInit();
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            dc.DrawImage(photo,new Rect(0,0,photo.Width,photo.Height));
            foreach(Window w in Application.Current.Windows.OfType<Window>().Where(w=>w.IsVisible && w.AllowsTransparency))
            {
                var offset=w.PointToScreen(new())-new Point(coords[0],coords[1]);
                var dpi=VisualTreeHelper.GetDpi(w);
                dc.DrawRectangle(new VisualBrush(w){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,w.ActualWidth,w.ActualHeight)},
                    null,new Rect(offset.X/dpi.DpiScaleX,offset.Y/dpi.DpiScaleY,w.ActualWidth,w.ActualHeight));
            }
        }
        SaveVisual(drawing,photo.PixelWidth,photo.PixelHeight,Path.Combine(GutterOutput,name+"-Paragraph.png"));
    }

    // Exercise the real visuals even on a machine with no available input desktop.
    public static async Task RenderGutter(Desktop app)
    {
        Directory.CreateDirectory(GutterOutput);
        const string sample="Please review this mispelled word in the first sentnce. The next line wraps so we can check the full paragraph.";
        Finding[] issues=[new(sample.IndexOf("mispelled"),9,Kind.Spelling,"fixture","",["misspelled"]),
            new(sample.IndexOf("sentnce"),7,Kind.Spelling,"fixture","",["sentence"])];
        var box=new TextBox { TextWrapping=TextWrapping.Wrap,FontSize=18,Padding=new Thickness(22,12,8,12),
            Margin=new Thickness(12),Text=sample+"\r\nThis line is fine." };
        var panel=new Grid {Children={box}};
        var editor=new Window {Title="Redline synthetic preview",Content=panel,Width=545,Height=230,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowActivated=false,ShowInTaskbar=false};
        editor.Show();
        var hwnd=new WindowInteropHelper(editor).Handle;
        using var overlay=new Overlay((_,_)=>throw new InvalidOperationException("Unexpected review"),_=>throw new InvalidOperationException());
        foreach(var theme in new[]{"Light","Dark"})
        {
#pragma warning disable WPF0001
            app.ThemeMode=theme=="Dark"?ThemeMode.Dark:ThemeMode.Light;
#pragma warning restore WPF0001
            panel.Background=theme=="Dark"?new SolidColorBrush(Color.FromRgb(32,32,32)):Brushes.White;
            await Task.Delay(300);
            Rect Range(int offset,int length)=>new(box.PointToScreen(box.GetRectFromCharacterIndex(offset).TopLeft),
                box.PointToScreen(box.GetRectFromCharacterIndex(offset+length-1,true).BottomRight));
            var extent=Range(0,sample.Length);
            var field=new Rect(box.PointToScreen(new()),box.PointToScreen(new(box.ActualWidth,box.ActualHeight)));
            var target=ParagraphMarker.Measure(hwnd,extent,field)??throw new InvalidOperationException("no geometry");
            var marks=issues.Select(i=>new Mark(Range(i.Start,i.Length),i)).ToList();
            overlay.Marker.Set(target);
            var handle=overlay.Marker.Handle;
            overlay.Paint(marks,new Preferences.GeneralOptions {HoverSuggestions=false});
            overlay.Clear(true);
            overlay.Marker.Set(target);
            overlay.Paint(marks,new Preferences.GeneralOptions {HoverSuggestions=false});
            await Task.Delay(220);
            if(handle==0 || overlay.Marker.Handle!=handle || !IsWindowVisible(handle) || !GetWindowRect(handle,out var rect) ||
                rect.Left!=target.Left || rect.Top!=target.Top || rect.Right>extent.Left || rect.Bottom<extent.Bottom)
                throw new InvalidOperationException("Invalid marker");
            if(SendMessageW(handle,0x21,hwnd,0x02010001)!=3)throw new InvalidOperationException("marker can activate");
            overlay.Pointed(target.TopLeft);
            SaveVisual(panel,(int)panel.ActualWidth,(int)panel.ActualHeight,Path.Combine(GutterOutput,"editor.png"));
            var origin=panel.PointToScreen(new());
            GutterImage([(int)origin.X,(int)origin.Y],theme);
            overlay.Clear();
            var review=new Review(new("fixture",hwnd,"fixture",sample,1,0),issues,null,"Paragraph");
            var dialog=(Window)typeof(Review).GetField("dialog",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(review)!;
            dialog.ShowActivated=false;
            dialog.Show();
            await Task.Delay(380);
            ThemeProbe.Preview(dialog,theme+"-Review",GutterOutput);
            var first=(CheckBox)typeof(Review).GetField("first",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(review)!;
            var pane=(StackPanel)((ScrollViewer)dialog.Content).Content;
            if(pane.Children.OfType<CheckBox>().First()!=first)throw new InvalidOperationException("wrong initial focus target");
            var toggle=(IToggleProvider)new CheckBoxAutomationPeer(first).GetPattern(PatternInterface.Toggle)!;
            toggle.Toggle();

            if(first.IsChecked!=false || !pane.Children.OfType<TextBlock>().Last().Text.Contains("mispelled word in the first sentence."))
                throw new InvalidOperationException("toggle did not update preview");
            toggle.Toggle();
            if(first.IsChecked!=true || !pane.Children.OfType<TextBlock>().Last().Text.Contains("misspelled word in the first sentence."))
                throw new InvalidOperationException("toggle did not restore change");
            PopupProbe.KeyPress(dialog,Key.Escape);
            if(dialog.IsVisible)throw new InvalidOperationException("Escape did not close");
            Console.WriteLine($"PASS {theme} nonactivation, first change target, toggle and Escape");
            Console.WriteLine($"PASS {theme} gutter {target}, wrapped content {extent}, marker retained across paint and review rendered");
        }
        editor.Close();
    }

    public static async Task Gutter(Desktop app,bool editor)
    {
        if(editor){await Editor(app);return;}
        Directory.CreateDirectory(GutterOutput);
        using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList={"gutter-editor"},UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardInput=true
        })!;
        var old=Pointer.Position;
        System.Drawing.Point? placed=null;
        var root=Directory.CreateTempSubdirectory("Redline-Gutter-");
        Window? Review()=>app.Windows.OfType<Window>().SingleOrDefault(w=>w.Title.EndsWith("Review changes"));
        static void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException(label);
            Console.WriteLine("PASS "+label);
        }
        static async Task Expect(Func<bool> ok,string label)
        {
            for(int i=0;i<100 && !ok();i++)await Task.Delay(50);
            Check(ok(),label);
        }
        try
        {
            var hwnd=nint.Parse((await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)))!);
            Check(hwnd!=0 && child.MainWindowHandle==hwnd,"owned editor");
            Surface.SetForegroundWindow(hwnd);
            await Task.Delay(360);
            if(Surface.GetForegroundWindow()!=hwnd)await Task.Run(()=>AutomationElement.FromHandle(hwnd).SetFocus());
            await Expect(()=>Surface.GetForegroundWindow()==hwnd,"editor foreground");
            async Task<int[]> Command(string command)
            {
                await child.StandardInput.WriteLineAsync(command);
                var result=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
                return result!.Split(',').Select(int.Parse).ToArray();
            }
            var profile=new Profile(root.FullName);
            profile.Save(Profile.Config,"""{"general":{"welcomeShown":true,"checkForUpdates":false,"hotkey":"Ctrl+Alt+Shift+F11"},"writing":{"grammar":false,"aiGrammar":false}}""");
            using var tray=new Tray(profile,hwnd);
            var overlay=(Overlay)typeof(Tray).GetField("overlay",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(tray)!;
            var marker=overlay.Marker;
            foreach(string theme in new[]{"Light","Dark"})
            {
#pragma warning disable WPF0001
                app.ThemeMode=theme=="Dark"?ThemeMode.Dark:ThemeMode.Light;
#pragma warning restore WPF0001
                await Command(theme);
                await Expect(()=>marker.Handle!=0 && overlay.Marks.Count>=2,theme+" visible");
                await Task.Delay(400);
                var coords=await Command("preview");
                var bounds=marker.Bounds!.Value;
                Console.WriteLine($"gutter {bounds} first {coords[2]},{coords[3]}");
                Check(bounds.Right<=coords[2] && coords[2]-bounds.Right<10 && Math.Abs(bounds.Top-coords[3])<6 &&
                    bounds.Height>2*overlay.Marks[0].Box.Height,"left of wrapped paragraph");
                GutterImage(coords,theme);
                var handle=marker.Handle;
                var m=overlay.Marks.First().Box;
                overlay.Pointed(m.TopLeft);overlay.Pointed(m.TopLeft);
                Check(marker.Handle==handle && app.Windows.OfType<CorrectionWindow>().Any(),"independent of quick fix");
                overlay.Pointed(bounds.TopLeft);
                await Command("type");
                await Task.Delay(550);
                Check(marker.Handle==handle && overlay.Marks.Count>=2,"same marker after typing");
                var rect=marker.Bounds!.Value;
                var point=new System.Drawing.Point((int)(rect.Left+rect.Width/2),(int)(rect.Top+rect.Height/2));
                placed=point;
                Pointer.Position=point;
                await Task.Delay(450);
                Check(Review()==null && marker.Handle==handle && Surface.GetForegroundWindow()==hwnd,"hover retains editor");
                if(Pointer.Position!=point || WindowFromPoint(point)!=handle || Surface.GetForegroundWindow()!=hwnd)
                    throw new InvalidOperationException("pointer or focus changed");
                Check(SendInput(2,[new MouseInput{Flags=2},new MouseInput{Flags=4}],40)==2,"click own gutter");
                await Expect(()=>Review()!=null,"review opened");
                var review=Review()!;
                var h=new WindowInteropHelper(review).Handle;
                await Expect(()=>marker.Handle==0 && review.IsActive && Surface.GetForegroundWindow()==h &&
                    Keyboard.FocusedElement is CheckBox,"review foreground and checkbox focused");
                await Task.Delay(350);
                ThemeProbe.Preview(review,theme+"-Review",GutterOutput);
                void Key(int vk)
                {
                    if(!review.IsActive || Surface.GetForegroundWindow()!=h)throw new InvalidOperationException("focus changed");
                    PostMessageW(h,0x100,vk,1);PostMessageW(h,0x101,vk,1);
                }
                var check=(CheckBox)Keyboard.FocusedElement;
                Key(32);
                await Expect(()=>check.IsChecked==false,"Space toggles change");
                Key(27);
                await Expect(()=>Review()==null && Surface.GetForegroundWindow()==hwnd,"Escape returns focus");
                await Expect(()=>marker.Handle!=0,"marker restored");
                await Command("next");
                await Expect(()=>marker.Handle==0,"clean paragraph clears marker");
                await Command("back");
                await Expect(()=>marker.Handle!=0,"return to paragraph restores marker");
                await Command("clean");
                await Expect(()=>marker.Handle==0,"fixes remove marker");
            }
        }
        finally
        {
            Review()?.Close();
            if(placed==Pointer.Position)Pointer.Position=old;
            if(!child.HasExited)child.Kill();
            root.Delete(true);
        }
    }
}
