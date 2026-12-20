using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using static System.Windows.Automation.Text.TextPatternRangeEndpoint;
namespace Redline;

record Mark(Rect Box, Finding Item);
sealed class Surface(nint requiredWindow = 0, Action? changed = null)
{
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] static extern nint GetAncestor(nint h, uint flag);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern uint SendInput(uint count, Input[] values, int size);
    [DllImport("user32", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    static extern nint Send(nint hwnd, uint code, nint w, string? text, uint flags, uint timeout, out nint result);
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Character;
        [FieldOffset(12)] public uint Flags;
    }
    record Field(Snapshot Data, TextPatternRange? Paragraph, TextPatternRange? Selection, nint Edit, Rect Bounds, Scintilla? Native=null);
    TextPatternRange? anchor;
    Scintilla? nativeAnchor;
    string? anchorId;
    AutomationElement? watching;
    int queued;
    public void Forget()
    {
        anchor = null; nativeAnchor = null; anchorId = null;
        if (watching == null) return;
        foreach (var ev in new[] { TextPattern.TextChangedEvent, TextPattern.TextSelectionChangedEvent })
        {
            try { Automation.RemoveAutomationEventHandler(ev, watching, TextChanged); }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                // A provider can exit between a foreground change and detachment.
                Automation.RemoveAllEventHandlers();
                break;
            }
        }
        try { Automation.RemoveAutomationPropertyChangedEventHandler(watching,Scrolled); }
        catch (Exception e) when(e is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            Automation.RemoveAllEventHandlers();
        }
        watching = null;
    }
    void Scrolled(object sender, AutomationPropertyChangedEventArgs args)=>TextChanged(sender,args);
    void TextChanged(object sender, AutomationEventArgs args)
    {
        if (Interlocked.Exchange(ref queued, 1) != 0) return;
        try { changed?.Invoke(); }
        finally { Volatile.Write(ref queued, 0); }
    }
    void Watch(AutomationElement target)
    {
        if (changed == null || (watching != null && Automation.Compare(watching, target))) return;
        Forget();
        watching = target;
        try
        {
            Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent, target, TreeScope.Element, TextChanged);
            Automation.AddAutomationEventHandler(TextPattern.TextSelectionChangedEvent, target, TreeScope.Element, TextChanged);
            Automation.AddAutomationPropertyChangedEventHandler(target,TreeScope.Element,Scrolled,
                ScrollPattern.HorizontalScrollPercentProperty,ScrollPattern.VerticalScrollPercentProperty);
        }
        catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            // WinEvents remain active for controls without UIA text notifications.
            Automation.RemoveAllEventHandlers(); watching = null;
        }
    }
    static string NameOf(int pid)
    {
        using var p = Process.GetProcessById(pid);
        return p.ProcessName + ".exe";
    }
    Field? Read(string[] excluded, bool observe = false, CancellationToken ct=default)
    {
        nint h = GetForegroundWindow();
        if (h == 0 || (requiredWindow != 0 && h != requiredWindow) || GetWindowThreadProcessId(h, out int pid) == 0 || pid == Environment.ProcessId) return null;
        string name = NameOf(pid);
        if (Safety.Block(name, excluded)) return null;
        var target = AutomationElement.FocusedElement;
        if (target == null) return null;
        var info = target.Current;
        if (info.ProcessId != pid || !info.HasKeyboardFocus || !info.IsEnabled || !info.IsKeyboardFocusable || info.IsPassword) return null;
        string cls = info.ClassName ?? "";
        if (Safety.Sensitive(info.AutomationId ?? "", info.Name ?? "", cls)) return null;
        var password=target.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true);
        if (target.TryGetCurrentPattern(ValuePattern.Pattern, out object value) && ((ValuePattern)value).Current.IsReadOnly) return null;
        var type = info.ControlType;
        // Scintilla has no UIA password property or TextPattern. Only the known native
        // Notepad++ document control can take this path. All other fields fail closed.
        if (type==ControlType.Pane && cls=="Scintilla" && (password is false || password==AutomationElement.NotSupported) &&
            name.Equals("notepad++.exe",StringComparison.OrdinalIgnoreCase))
        {
            if(observe && watching!=null)Forget();
            var captured=Scintilla.Capture(h,info.NativeWindowHandle,pid,name,ct);
            if(captured is not { } data || !target.Current.HasKeyboardFocus)return null;
            return new(data.Item1,null,null,0,info.BoundingRectangle,data.Item2);
        }
        if(password is not false || type != ControlType.Edit && type != ControlType.Document && !(type == ControlType.Group && info.FrameworkId == "Chrome")) return null;
        if (!target.TryGetCurrentPattern(TextPattern.Pattern, out object obj)) return null;
        if (observe) Watch(target);
        var selections = ((TextPattern)obj).GetSelection();
        if (selections.Length != 1) return null;
        var sel = selections[0];
        if (sel.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true) return null;
        var paragraph = sel.Clone();
        paragraph.MoveEndpointByRange(End, sel, Start);
        paragraph.ExpandToEnclosingUnit(TextUnit.Paragraph);
        var raw = paragraph.GetText(Snapshot.Limit + 2);
        bool partial = raw.TrimEnd('\r', '\n').Length > Snapshot.Limit;
        if (partial)
        {
            var bounded = sel.Clone();
            bounded.MoveEndpointByRange(End, sel, Start);
            bounded.MoveEndpointByUnit(Start, TextUnit.Character, -1700);
            bounded.MoveEndpointByUnit(End, TextUnit.Character, 1200);
            if (bounded.CompareEndpoints(Start, paragraph, Start) < 0) bounded.MoveEndpointByRange(Start, paragraph, Start);
            if (bounded.CompareEndpoints(End, paragraph, End) > 0) bounded.MoveEndpointByRange(End, paragraph, End);
            paragraph = bounded;
            raw = paragraph.GetText(Snapshot.Limit + 1);
        }
        // Some providers promote Paragraph to Document. Re-anchor at the selection
        // and require an exact range match before treating a line as a paragraph.
        if (raw.TrimEnd('\r', '\n').IndexOfAny(['\r', '\n']) >= 0)
        {
            var head = paragraph.Clone();
            head.MoveEndpointByRange(End, sel, Start);
            string prefixText = head.GetText(Snapshot.Limit + 1);
            if (!raw.StartsWith(prefixText, StringComparison.Ordinal)) return null;
            int left = prefixText.LastIndexOfAny(['\r', '\n']) + 1;
            int right = raw.IndexOfAny(['\r', '\n'], prefixText.Length);
            if (right < 0) right = raw.Length;
            if (partial && left > 0 && right < raw.Length) partial = false;
            paragraph = sel.Clone();
            paragraph.MoveEndpointByRange(End, sel, Start);
            paragraph.MoveEndpointByUnit(Start, TextUnit.Character, left - prefixText.Length);
            paragraph.MoveEndpointByUnit(End, TextUnit.Character, right - prefixText.Length);
            raw = raw[left..right];
            if (paragraph.GetText(Snapshot.Limit + 1) != raw) return null;
        }
        var text = raw.TrimEnd('\r', '\n');
        if (text.Length > Snapshot.Limit || text.IndexOfAny(['\r', '\n', '\0']) >= 0 ||
           sel.CompareEndpoints(Start, paragraph, Start) < 0 || sel.CompareEndpoints(End, paragraph, End) > 0) return null;
        var prefix = paragraph.Clone();
        prefix.MoveEndpointByRange(End, sel, Start);
        string before = prefix.GetText(Snapshot.Limit + 1), selected = sel.GetText(Snapshot.Limit + 1);
        if (!text.StartsWith(before + selected, StringComparison.Ordinal) || GetForegroundWindow() != h || !target.Current.HasKeyboardFocus) return null;
        string id = pid + "/" + string.Join(".", target.GetRuntimeId());
        nint edit = info.NativeWindowHandle;
        if (edit == 0 || GetAncestor(edit, 2) != h || !Regex.IsMatch(cls, @"^(Edit|RichEdit\w*)$", RegexOptions.IgnoreCase)) edit = 0;
        return new(new(id, h, name, text, before.Length, selected.Length, partial), paragraph, sel, edit, info.BoundingRectangle);
    }

    public Snapshot? Capture(string[] excluded,CancellationToken ct=default) =>
        CaptureFrame(excluded,false,ct).Data;

    public (Snapshot? Data, bool Continued, Rect? Gutter) CaptureFrame(string[] excluded,bool gutter,CancellationToken ct)
    {
        var previous=anchor;
        var native=nativeAnchor;
        var id=anchorId;
        // A cancelled pass must not lose the last confirmed paragraph identity.
        ct.ThrowIfCancellationRequested();
        var field=Read(excluded,true,ct);
        if(field==null){Forget();return default;}
        ct.ThrowIfCancellationRequested();
        anchor=field.Paragraph?.Clone(); nativeAnchor=field.Native;anchorId=field.Data.Id;
        if(!gutter || field.Data.Partial || string.IsNullOrWhiteSpace(field.Data.Text))return (field.Data,false,null);
        bool continued=false;
        if(id==anchorId)
        {
            try
            {
                continued=native!=null ? native==nativeAnchor :
                    previous!=null && anchor!=null && previous.CompareEndpoints(Start,anchor,Start)==0;
            }
            catch(Exception e) when(e is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException)
            { /* A provider may invalidate its old ranges on edit. Drop the previous marker. */ }
        }
        try
        {
            var extent=field.Native?.Extent(field.Data.Text)??Rect.Empty;
            if(field.Paragraph!=null)
            {
                foreach(var box in field.Paragraph.GetBoundingRectangles())
                {
                    if(box.Width>0 && box.Height>0 && box.IntersectsWith(field.Bounds))extent.Union(box);
                }
            }
            return (field.Data,continued,ParagraphMarker.Measure(field.Data.Window,extent,field.Bounds));
        }
        catch(Exception e) when(e is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException or NotSupportedException)
        {
            // Missing paragraph geometry should not disable word-level checks.
            return (field.Data,false,null);
        }
    }
    bool Matches(Field? f, Snapshot s) => f?.Data.Id == s.Id && f.Data.Window == s.Window &&
        (f.Native!=null ? f.Native == nativeAnchor : anchor != null && f.Paragraph!=null && anchor.CompareEndpoints(Start, f.Paragraph, Start) == 0);

    static TextPatternRange? Range(Field f, int at, int length)
    {
        var r = f.Paragraph!.Clone();
        r.MoveEndpointByRange(End, r, Start);
        if (r.MoveEndpointByUnit(End, TextUnit.Character, at) != at && at != 0) return null;
        if (r.GetText(Snapshot.Limit + 1) != f.Data.Text[..at]) return null;
        r.MoveEndpointByRange(Start, r, End);
        r.MoveEndpointByUnit(End, TextUnit.Character, length);
        return r.GetText(Snapshot.Limit + 1) == f.Data.Text.Substring(at, length) ? r : null;
    }

    public List<Mark> Layout(Snapshot s, Finding[] items, string[] excluded, CancellationToken token)
    {
        var f = Read(excluded,ct:token);
        List<Mark> marks = [];
        if (!Matches(f, s) || f!.Data != s) return marks;
        if(f.Native is { } native)return native.Layout(s,items,f.Bounds,token);
        foreach (var item in items.Take(40))
        {
            token.ThrowIfCancellationRequested();
            if (Range(f, item.Start, item.Length) is not { } range) continue;
            foreach (var box in range.GetBoundingRectangles().Take(4))
            {
                var visible = Rect.Intersect(box, f.Bounds);
                if (!visible.IsEmpty && visible.Width > 0 && visible.Height > 0) marks.Add(new(visible, item));
            }
        }
        return marks;
    }
    static bool Insert(nint edit, string replacement, bool undo)
    {
        if (edit != 0) return Send(edit, undo ? 0x304u : 0xC2u, undo ? 0 : 1, undo ? null : replacement, 2, 600, out _) != 0;
        List<Input> packet = [];
        void Key(ushort key, bool up = false) => packet.Add(new() { Type = 1, Key = key, Flags = up ? 2u : 0 });
        if (undo) { Key(17); Key(90); Key(90, true); Key(17, true); }
        else if (replacement == "") { Key(8); Key(8, true); }
        else foreach (char c in replacement)
        {
            packet.Add(new() { Type = 1, Character = c, Flags = 4 });
            packet.Add(new() { Type = 1, Character = c, Flags = 6 });
        }
        return SendInput((uint)packet.Count, packet.ToArray(), 40) == packet.Count;
    }
    public async Task<string> Apply(Snapshot s, int at, int count, string replacement, string[] excluded)
    {
        const string stale = "Text, selection or focus changed. Check again.";
        if (count <= 0 || at < 0 || count > s.Text.Length - at || !Safety.Plain(replacement) || s.Partial ||
           s.Text.Length - count + replacement.Length > Snapshot.Limit || s.Text.AsSpan(at, count).Contains('\uFFFC')) return "Unsupported edit";
        var f = Read(excluded);
        if (!Matches(f, s) || f!.Data != s) return stale;
        var expected = s.Text[..at] + replacement + s.Text[(at + count)..];
        TextPatternRange? range=null;
        if(f.Native is { } native)
        {
            if(!native.Select(s.Text,at,count))return stale;
        }
        else
        {
            range=Range(f,at,count);
            if(range==null)return stale;
            range.Select();
        }
        for (int poll = 0; poll < 10; poll++)
        {
            await Task.Delay(35).ConfigureAwait(false);
            var check = Read(excluded);
            if (!Matches(check, s) || check!.Data.Text != s.Text || check.Edit != f.Edit) return stale;
            if (check.Data.Caret != at || check.Data.Selected != count || check.Native!=f.Native || range!=null && check.Selection!.CompareEndpoints(Start, range, Start) != 0) continue;
            if (new[] { 16, 17, 18, 91, 92 }.Any(k => GetAsyncKeyState(k) < 0) || GetForegroundWindow() != s.Window) return stale;
            if (check.Native is { } current && !current.Active()) return stale;
            bool sent = Insert(f.Edit, replacement, false);
            for (int retry = 0; retry < 9; retry++)
            {
                await Task.Delay(65).ConfigureAwait(false);
                var after = Read(excluded);
                if (!Matches(after, s)) return "Edit unverified. Inspect document.";
                if (after!.Data.Text == expected) return "Verified";
                if (retry < 8) continue;
                if (after.Data.Text == s.Text) return "No change";
                if (Safety.OwnedPartial(s.Text, at, count, replacement, after.Data.Text) && after.Edit == f.Edit &&
                    after.Data.Selected == 0 && after.Data.Caret == at + after.Data.Text.Length - s.Text.Length + count &&
                    Read(excluded)?.Data == after.Data && GetForegroundWindow() == s.Window && Insert(f.Edit, "", true))
                {
                    await Task.Delay(140).ConfigureAwait(false);
                    var restored = Read(excluded);
                    if (Matches(restored, s) && restored!.Data.Text == s.Text) return "Partial edit undone";
                }
            }
            return sent ? "Unexpected edit. Inspect document." : "Input interrupted. Inspect document.";
        }
        return stale;
    }
}
