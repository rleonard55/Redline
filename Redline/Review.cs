namespace Redline;

static class View
{
    public static TextBlock Label(string text, double size = 14) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new(4, 6, 4, 6) };
    public static Button Button(string name, Action click)
    {
        var button = new Button { Content = name, Margin = new(3, 4, 3, 4), Padding = new(14, 7, 14, 7) };
        button.Click += (_, _) => click();
        return button;
    }
    public static Window Dialog(string title, UIElement content, double width = 580, double height = 520)
    {
        var w = new Window
        {
            Title = title,
            Icon = Brand.WindowIcon,
            Width = width,
            Height = height,
            MinWidth = 380,
            MinHeight = 310,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = content
        };
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
        return w;
    }
    public static void Notice(string text)
    {
        StackPanel panel = new() { Margin = new(24) };
        var w = Dialog("Redline", panel, 480, 320);
        panel.Children.Add(Label("Redline", 26));
        panel.Children.Add(Label(text));
        panel.Children.Add(Button("Close", w.Close));
        w.ShowDialog();
    }
}

record Decision(string Action, Finding? Issue = null, int Start = 0, int Length = 0, string Replacement = "");
sealed class Review
{
    readonly StackPanel pane = new() { Margin = new(20) };
    readonly Window dialog;
    readonly Snapshot s;
    readonly Finding[] all;
    readonly List<Action> actions = [];
    Finding? current;
    Decision? decision;
    Control? first;
    bool returnFocus;
    public Review(Snapshot source, Finding[] issues, Finding? selected, string mode)
    {
        s=source; all=issues; current=selected;
        dialog=View.Dialog("Redline  •  Review changes", new ScrollViewer { Content = pane, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dialog.PreviewKeyDown += (_,e) =>
        {
            if(e.Key==Key.Enter && actions.Count>0 && Keyboard.FocusedElement is not Button)actions[0]();
            else if(e.Key is Key.P or Key.F)Preview("Paragraph");
            else if(e.Key==Key.S)Preview("Sentence");
            else return;
            e.Handled=true;
        };
        Preview(mode);
        dialog.ShowActivated=true;
        dialog.Loaded+=(_,_)=>FocusReview();
        dialog.ContentRendered+=(_,_)=>FocusReview();
        dialog.Closing+=(_,_)=>returnFocus=dialog.IsActive;
    }
    void FocusReview()
    {
        if (!dialog.IsVisible || first==null || dialog.IsKeyboardFocusWithin && Keyboard.FocusedElement is CheckBox) return;
        if(!dialog.IsActive && (s.Window==0 || Surface.GetForegroundWindow()==s.Window))dialog.Activate();
        if(dialog.IsActive)Keyboard.Focus(first);
    }
    public Decision? Show()
    {
        dialog.ShowDialog();
        // Never pull focus back from an unrelated app the user switched to.
        if(returnFocus && s.Window!=0 && Surface.GetForegroundWindow()==0)Surface.SetForegroundWindow(s.Window);
        return decision;
    }
    void Accept(Decision choice) { decision = choice; dialog.Close(); }
    void Preview(string mode)
    {
        pane.Children.Clear(); actions.Clear(); first=null;
        var range = mode switch
        {
            "Selection" => new Slice(s.Caret, s.Text.Substring(s.Caret, s.Selected)),
            "Sentence" => s.Plan().Where(x => x.At <= (current?.Start ?? s.Caret) && x.End >= (current?.End ?? s.Caret)).OrderByDescending(x => x.Text.Length).FirstOrDefault(),
            _ => new Slice(0, s.Text)
        };
        var bar = new WrapPanel();
        foreach (string option in new[] { "Sentence", "Paragraph", "Selection" })
            if (option != "Selection" || s.Selected > 0) bar.Children.Add(View.Button(option, () => Preview(option)));
        bar.Children.Add(View.Button("Individual fixes", () => Accept(new("individual", current))));
        pane.Children.Add(bar); first=(Button)bar.Children[0];
        if (range == null || s.Partial) { pane.Children.Add(View.Label("This range is too large or crosses a paragraph boundary.")); return; }
        var chosen = all.Where(f => f.Start >= range.At && f.End <= range.End && f.Choices.Length > 0).Select(f => f with { Start = f.Start - range.At }).ToList();
        pane.Children.Add(View.Label($"{mode}    ·    {chosen.Count} suggested changes", 21));
        pane.Children.Add(View.Label("Original"));
        pane.Children.Add(View.Label(range.Text, 16));
        var revised = View.Label("", 16);
        var enabled = chosen.ToList();
        void Update()
        {
            revised.Text = Safety.Merge(range.Text, enabled);
            actions.Clear();
            if (revised.Text != range.Text) actions.Add(() => Accept(new("edit", null, range.At, range.Text.Length, revised.Text)));
        }
        foreach (var f in chosen)
        {
            var c = new CheckBox { Content = View.Label(range.Text.Substring(f.Start, f.Length) + "  →  " + (f.Choices[0] == "" ? "Remove" : f.Choices[0])), IsChecked = true };
            if(first is not CheckBox)first=c;
            System.Windows.Automation.AutomationProperties.SetName(c,((TextBlock)c.Content).Text);
            // Automation can toggle a check box without raising the button Click event.
            c.Checked += (_, _) => { enabled.Add(f); Update(); };
            c.Unchecked += (_, _) => { enabled.Remove(f); Update(); };
            pane.Children.Add(c);
        }
        pane.Children.Add(View.Label("Proposed text"));
        pane.Children.Add(revised); Update();
        var apply = View.Button("Apply reviewed changes", () => actions.FirstOrDefault()?.Invoke());
        apply.IsDefault = true; pane.Children.Add(apply);
        if(dialog.IsLoaded)dialog.Dispatcher.InvokeAsync(FocusReview);
    }
}
