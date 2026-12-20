using System.Windows.Automation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Redline;

// Anchors from UI Automation and Scintilla are physical desktop pixels.
// WPF measures in DIPs, including the shadow outside the visible border.
sealed class CorrectionWindow : Window
{
    [DllImport("user32")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32")] static extern int GetWindowLongW(nint hwnd,int index);
    [DllImport("user32")] static extern int SetWindowLongW(nint hwnd,int index,int value);
    readonly bool quick;
    readonly Border frame;
    readonly Grid surface = new();
    readonly Rect anchor;
    readonly Rect work;
    readonly Thickness shadow;
    bool active,closing;
    public Rect Bounds { get; private set; }
    public Decision? Choice { get; private set; }
    internal bool Dark => Tag is SolidColorBrush ink && ink.Color.R>128;

    CorrectionWindow(Rect word,bool pill)
    {
        quick=pill;
        anchor=word;
        var screen=System.Windows.Forms.Screen.FromPoint(new((int)word.Left,(int)word.Top)).WorkingArea;
        work=new Rect(screen.Left,screen.Top,screen.Width,screen.Height);
        shadow=pill ? new(5,3,5,6) : new(10,8,10,13);
        Title=pill?"Redline quick fix":"Redline suggestions";
        Icon=Brand.WindowIcon;
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        ShowInTaskbar=false;
        Topmost=true;
        ShowActivated=!pill;
        FontFamily=new FontFamily("Segoe UI");
        FontSize=pill?12:13;
        UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        SizeToContent=SizeToContent.WidthAndHeight;
        Left=word.Left; Top=word.Bottom;
        frame=new Border { CornerRadius=new(pill?10:8), BorderThickness=new(1) };
        frame.SetResourceReference(Border.BackgroundProperty,"PopupSurface");
        frame.SetResourceReference(Border.BorderBrushProperty,"PopupEdge");
        surface.Margin=shadow;
        surface.Children.Add(frame);
        Content=surface;
        SetResourceReference(TagProperty,"TextFillColorPrimaryBrush");
        SetResourceReference(ForegroundProperty,"PopupText");
        Palette();
        SourceInitialized+=(_,_)=>{
            var h=new WindowInteropHelper(this).Handle;
            SetWindowLongW(h,-20,GetWindowLongW(h,-20)|0x80|(quick?0x08000000:0));
            if(quick)HwndSource.FromHwnd(h)?.AddHook(PreventActivation);
            Fit();
            SystemParameters.StaticPropertyChanged+=SystemChanged;
        };
        // Closing the HWND can synchronously send WM_ACTIVATE before Closed.
        Closing+=(_,_)=>closing=true;
        Closed+=(_,_)=>SystemParameters.StaticPropertyChanged-=SystemChanged;
        DpiChanged+=(_,_)=>Dispatcher.InvokeAsync(Fit);
        SizeChanged+=(_,_)=>Place();
        Loaded+=(_,_)=>Place();
        if(!pill)
        {
            Activated+=(_,_)=>active=true;
            Deactivated+=(_,_)=>{
                if(active && !closing)Dispatcher.InvokeAsync(()=>Finish(null));
            };
            PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Finish(null);}};
        }
    }
    static nint PreventActivation(nint h,int message,nint w,nint l,ref bool handled)
    {
        if(message!=0x21)return 0;
        handled=true;
        return 3; // WM_MOUSEACTIVATE, MA_NOACTIVATE
    }
    void SystemChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(SystemParameters.HighContrast)) Dispatcher.InvokeAsync(Palette);
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.Property==TagProperty && frame!=null)Palette();
    }
    static SolidColorBrush Ink(string hex)=>new((Color)ColorConverter.ConvertFromString(hex));
    void Palette()
    {
        if(closing)return;
        bool hc=SystemParameters.HighContrast;
        Brush Tone(string light,string dark,Brush contrast)=>hc?contrast:Ink(Dark?dark:light);
        Resources["PopupSurface"]=Tone("#FFFFFF","#2B2B2B",SystemColors.WindowBrush);
        Resources["PopupEdge"]=Tone("#C8C8C8","#505050",SystemColors.WindowTextBrush);
        Resources["PopupText"]=Tone("#1B1B1B","#F8F8F8",SystemColors.WindowTextBrush);
        Resources["PopupMuted"]=Tone("#606060","#D2D2D2",SystemColors.WindowTextBrush);
        Resources["PopupDivider"]=Tone("#E2E2E2","#454545",SystemColors.WindowTextBrush);
        Resources["PopupSelection"]=Tone("#DFEDF8","#395461",SystemColors.HighlightBrush);
        Resources["PopupPressed"]=Tone("#C7DFEF","#446677",SystemColors.HighlightBrush);
        Resources["PopupSelectedText"]=Tone("#152332","#FFFFFF",SystemColors.HighlightTextBrush);
        Resources["BadgeText"]=hc?SystemColors.HighlightTextBrush:Brushes.White;
        foreach(Kind kind in Enum.GetValues<Kind>())
        {
            string color=kind switch {Kind.Spelling=>"#C42B1C",Kind.Grammar=>"#1F5FBF",Kind.Punctuation=>"#6B3FA0",_=>"#865900"};
            Resources["Badge"+kind]=hc?SystemColors.HighlightBrush:Ink(color);
            Resources["Dot"+kind]=hc?SystemColors.WindowTextBrush:Ink(kind switch {
                Kind.Spelling=>Dark?"#FF7166":"#DC271D",Kind.Grammar=>Dark?"#68BFFF":"#205FC0",
                Kind.Punctuation=>Dark?"#DDA2FF":"#783CAD",_=>Dark?"#FFCA52":"#946300"});
        }
        frame.Effect=hc?null:new DropShadowEffect{BlurRadius=quick?6:16,ShadowDepth=quick?1.5:3,Opacity=.25,Direction=270};
    }
    void Fit()
    {
        if(closing)return;
        var dpi=VisualTreeHelper.GetDpi(this);
        MaxHeight=Math.Max(1,work.Height/dpi.DpiScaleY-2);
        MaxWidth=Math.Max(1,work.Width/dpi.DpiScaleX-2);
        Place();
    }
    internal static Rect Position(Rect word,Rect area,double width,double height,double inset,double top,double bottom)
    {
        double x=word.Left-inset, y=word.Bottom+3-top;
        if(y+height>area.Bottom)y=word.Top-3-height+bottom;
        return new Rect(Math.Clamp(x,area.Left,Math.Max(area.Left,area.Right-width)),
            Math.Clamp(y,area.Top,Math.Max(area.Top,area.Bottom-height)),width,height);
    }
    void Place()
    {
        var h=new WindowInteropHelper(this).Handle;
        if(h==0 || closing || ActualWidth<=0 || ActualHeight<=0)return;
        var dpi=VisualTreeHelper.GetDpi(this);
        Bounds=Position(anchor,work,Math.Ceiling(ActualWidth*dpi.DpiScaleX),Math.Ceiling(ActualHeight*dpi.DpiScaleY),
            shadow.Left*dpi.DpiScaleX,shadow.Top*dpi.DpiScaleY,shadow.Bottom*dpi.DpiScaleY);
        SetWindowPos(h,-1,(int)Bounds.Left,(int)Bounds.Top,0,0,0x15);
    }
    void Finish(Decision? next)
    {
        if(closing)return;
        closing=true;
        Choice=next;
        Close();
    }
    static TextBlock Text(string text,string? tone=null)
    {
        var label=new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center};
        if(tone!=null)label.SetResourceReference(TextBlock.ForegroundProperty,tone);
        return label;
    }
    static Border Divider(bool vertical=false)
    {
        var line=new Border {Margin=vertical?new(0,4,0,4):new Thickness(6,4,6,4)};
        if(vertical)line.Width=1;else line.Height=1;
        line.SetResourceReference(Border.BackgroundProperty,"PopupDivider");
        return line;
    }
    Button ActionButton(string name,UIElement content,Action click)
    {
        var button=new Button {Style=(Style)FindResource("PopupAction"), Content=content,Focusable=!quick};
        AutomationProperties.SetName(button,name);
        button.Click+=(_,_)=>click();
        return button;
    }

    public static CorrectionWindow Quick(Mark mark,Action apply,Action more)
    {
        var w=new CorrectionWindow(mark.Box,true);
        var f=mark.Item;
        string? proposed=f.Choices.FirstOrDefault();
        var label=Text(proposed switch { null=>f.Kind.ToString(),""=>"Remove",_=>proposed });
        label.MaxWidth=210;
        label.TextTrimming=TextTrimming.CharacterEllipsis;
        label.FontWeight=FontWeights.SemiBold;
        if(proposed=="")label.FontStyle=FontStyles.Italic;
        var dot=new Ellipse {Width=8,Height=8,Margin=new(0,0,6,0)};
        dot.SetResourceReference(Shape.FillProperty,"Dot"+f.Kind);
        var group=new StackPanel {Orientation=Orientation.Horizontal};
        group.Children.Add(dot);group.Children.Add(label);
        var main=w.ActionButton(f.Kind+" · "+label.Text,group,proposed==null?more:apply);
        var menu=w.ActionButton("All suggestions",Text("⋯"),more);
        main.ToolTip=proposed==null?"Show suggestions":proposed==""?"Remove":proposed;
        menu.ToolTip="All suggestions";
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(1)};
        foreach(var b in new[]{main,menu}){b.FontSize=12;b.Padding=new(10,3,10,4);}
        row.Children.Add(main);row.Children.Add(Divider(true));row.Children.Add(menu);
        w.surface.Children.Add(row);
        return w;
    }

    internal static CorrectionWindow Suggestions(Rect anchor,Snapshot source,Finding[] all,Finding f)
    {
        var w=new CorrectionWindow(anchor,false);
        var body=new StackPanel{Margin=new(7)};
        var scroll=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MinWidth=240,MaxWidth=420,MaxHeight=540,Focusable=false};
        w.surface.Children.Add(scroll);
        var title=new DockPanel {Margin=new(10,6,10,2)};
        var kind=Text(f.Kind.ToString(),"BadgeText");
        kind.FontSize=11;kind.FontWeight=FontWeights.SemiBold;
        var badge=new Border {Child=kind,CornerRadius=new(3),Padding=new(6,1,6,1),VerticalAlignment=VerticalAlignment.Center};
        badge.SetResourceReference(Border.BackgroundProperty,"Badge"+f.Kind);
        title.Children.Add(badge);
        var original=source.Text.Substring(f.Start,f.Length).Trim();
        var token=Text(original,"PopupMuted");
        token.TextDecorations=TextDecorations.Strikethrough;
        token.TextTrimming=TextTrimming.CharacterEllipsis;
        token.ToolTip=original;
        token.Margin=new(8,0,0,0);
        title.Children.Add(token);
        body.Children.Add(title);
        bool repeated=f.Rule=="Spelling:RepeatedWord";
        bool add=f.Kind==Kind.Spelling && !repeated;
        bool rule=f.Rule.StartsWith("Harper:",StringComparison.Ordinal);
        var reason=Text(repeated?$"Repeated word: '{original}'":f.Message,"PopupMuted");
        reason.TextWrapping=TextWrapping.Wrap;reason.Margin=new(10,2,10,6);
        body.Children.Add(reason);
        var rows=new List<Button>();
        void Pick(int n)=>w.Finish(new("edit",f,f.Start,f.Length,f.Choices[n]));
        foreach(string value in f.Choices.Take(9))
        {
            int n=rows.Count;
            var row=new DockPanel();
            var number=Text((n+1).ToString());
            number.Margin=new(0,0,9,0);
            var answer=Text(value==""?"(remove)":value);
            answer.TextWrapping=TextWrapping.Wrap;
            if(value=="")answer.FontStyle=FontStyles.Italic;
            else answer.FontWeight=FontWeights.SemiBold;
            row.Children.Add(number);row.Children.Add(answer);
            var button=w.ActionButton($"{n+1} {answer.Text}",row,()=>Pick(n));
            rows.Add(button);body.Children.Add(button);
        }
        if(rows.Count==0)
        {
            var empty=Text("No replacement available","PopupMuted");
            empty.Margin=new(10,3,10,4);empty.FontStyle=FontStyles.Italic;
            body.Children.Add(empty);
        }
        body.Children.Add(Divider());
        var strip=new DockPanel();
        var options=new WrapPanel { Visibility=Visibility.Collapsed };
        var extra=w.ActionButton("Sentence, paragraph and other issues",Text("⋯"),()=>
        {
            options.Visibility=options.IsVisible?Visibility.Collapsed:Visibility.Visible;
            if(options.IsVisible)options.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        });
        extra.ToolTip="More actions · S for sentence, P for paragraph";
        DockPanel.SetDock(extra,Dock.Right);
        strip.Children.Add(extra);
        var footer=new WrapPanel();
        strip.Children.Add(footer);body.Children.Add(strip);body.Children.Add(options);
        Button Command(Panel host,string label,string hint,string action)
        {
            var line=new StackPanel{Orientation=Orientation.Horizontal};
            line.Children.Add(Text(label));
            var key=Text(hint);key.Margin=new(10,0,0,0);key.FontSize=11;
            line.Children.Add(key);
            var button=w.ActionButton(label+" ("+hint+")",line,()=>w.Finish(new(action,f)));
            AutomationProperties.SetAcceleratorKey(button,hint);
            host.Children.Add(button);
            return button;
        }
        var ignore=Command(footer,"Ignore","I","ignore");
        if(add)Command(footer,"Add to dictionary","D","add");
        if(rule)Command(footer,"Ignore rule","R","rule");
        Command(options,"Sentence","S","Sentence");
        Command(options,"Paragraph","P","Paragraph");
        if(all.Length>1)
        {
            Command(options,"Previous issue","←","previous");
            Command(options,"Next issue","→","next");
        }
        w.ContentRendered+=(_,_)=>{
            if(w.closing)return;
            if(!w.IsActive)w.Activate();
            if(w.IsActive)(rows.FirstOrDefault()??ignore).Focus();
            else w.Finish(null);
        };
        w.PreviewKeyDown+=(_,e)=>{
            if(e.Handled || Keyboard.Modifiers!=ModifierKeys.None)return;
            int index=e.Key switch {>=Key.D1 and <=Key.D9=>e.Key-Key.D1,>=Key.NumPad1 and <=Key.NumPad9=>e.Key-Key.NumPad1,_=>-1};
            if(index>=0 && index<rows.Count)Pick(index);
            else if(e.Key is Key.Down or Key.Up && rows.Count>0)
            {
                int at=rows.FindIndex(x=>x.IsKeyboardFocused);
                rows[(at+(e.Key==Key.Down?1:rows.Count-1)+rows.Count)%rows.Count].Focus();
            }
            else if(e.Key==Key.Enter && Keyboard.FocusedElement is Button b)b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else if(e.Key==Key.I)w.Finish(new("ignore",f));
            else if(e.Key==Key.D && add)w.Finish(new("add",f));
            else if(e.Key==Key.R && rule)w.Finish(new("rule",f));
            else if(e.Key==Key.S)w.Finish(new("Sentence",f));
            else if(e.Key is Key.P or Key.F)w.Finish(new("Paragraph",f));
            else if(all.Length>1 && e.Key is Key.Left or Key.Right)w.Finish(new(e.Key==Key.Left?"previous":"next",f));
            else return;
            e.Handled=true;
        };
        return w;
    }
}

