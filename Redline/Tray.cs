using Microsoft.Win32;
using Forms = System.Windows.Forms;
namespace Redline;

sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon icon = new();
    readonly System.Drawing.Icon running = Brand.TrayIcon(false);
    readonly System.Drawing.Icon paused = Brand.TrayIcon(true);
    void SetStatus(bool enabled)
    {
        icon.Icon = enabled ? running : paused;
        icon.Text = enabled ? "Redline" : "Redline · paused";
    }
    readonly Profile profile;
    readonly Analysis engine = new();
    readonly Surface surface;
    int posted;
    readonly SemaphoreSlim access = new(1);
    readonly Signals signals;
    readonly Overlay overlay;
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(75) };
    readonly DispatcherTimer markerExpiry = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer daily = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly DispatcherTimer forget = new() { Interval = TimeSpan.FromMinutes(2) };
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly ThemeEvents theme;
    readonly Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<(string, string)> once = [];
    CancellationTokenSource? active;
    CancellationTokenSource? checking;
    Preferences prefs;
    Snapshot? source;
    Finding[] suggestions = [];
    string lastApp = "", status = "Ready";
    bool busy, disposed;
    Upgrade? available;
    long elapsed;
    (string App, long Ms) recentCapture, slowestCapture;
    public Tray(Profile? localProfile = null, nint requiredWindow = 0)
    {
        profile = localProfile ?? new(Profile.Home);
        surface = new(requiredWindow, () =>
        {
            if (Interlocked.Exchange(ref posted, 1) == 0)
                ui.InvokeAsync(() => { Volatile.Write(ref posted, 0); Change(false); });
        });
        prefs = profile.Load();
        overlay = new(Open, Quick);
        if (File.Exists(profile.PathFor("compatibility-v2.json")))
        {
            try
            {
                var entries = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllBytes(profile.PathFor("compatibility-v2.json")));
                if (entries != null) foreach (var item in entries.Take(64)) counts[item.Key] = item.Value;
            }
            catch (Exception e) when (e is JsonException or IOException) { status = "Compatibility data unavailable"; }
        }
        signals = new(Change, () => Scan(true));
        theme = new(() => ui.InvokeAsync(() => Change(false)), h => RefreshTheme += h, h => RefreshTheme -= h);
        SystemParameters.StaticPropertyChanged += ChangedTheme;
        SystemEvents.UserPreferenceChanged += WindowsPreference;
        icon.MouseClick += Clicked;
        SetStatus(prefs.General.Enabled);
        icon.Visible = true;
        debounce.Tick += Timed;
        markerExpiry.Tick += (_,_)=> { markerExpiry.Stop(); overlay.Marker.Set(null); };
        daily.Tick += Scheduled;
        forget.Tick += Expired;
        daily.Start();
        if (!signals.Register(prefs.General.Hotkey)) Notify("Review shortcut unavailable. Choose another in Settings.");
        if (!prefs.General.WelcomeShown && !File.Exists(profile.PathFor(Profile.Config)))
        {
            View.Notice("Red for spelling, blue for grammar, purple for punctuation and amber for style. Hover to fix or press Ctrl+Alt+. to review. Use the tray menu to pause or exclude an app.");
            prefs.General.WelcomeShown = true;
            Save(prefs);
        }
        Change(true);
    }
    event EventHandler? RefreshTheme;
    void ChangedTheme(object? o, System.ComponentModel.PropertyChangedEventArgs args) { if (args.PropertyName == "HighContrast") RefreshTheme?.Invoke(this, EventArgs.Empty); }
    void WindowsPreference(object sender, UserPreferenceChangedEventArgs e) => RefreshTheme?.Invoke(this, EventArgs.Empty);
    void Timed(object? o, EventArgs e) => Scan(false);
    void Scheduled(object? o, EventArgs e) { daily.Interval = TimeSpan.FromDays(1); if (prefs.General.CheckForUpdates) _ = Updates(false); }
    void Expired(object? o, EventArgs e) { forget.Stop(); engine.Clear(); }
    void Notify(string message)
    {
        status = message;
        if (!disposed) icon.ShowBalloonTip(3500, "Redline", message, Forms.ToolTipIcon.Info);
    }
    void Clear(bool focus,bool refresh=false)
    {
        debounce.Stop();
        active?.Cancel(); active = null;
        markerExpiry.Stop();
        bool keep=refresh && !focus && prefs.General.Enabled && prefs.General.ParagraphGutter && overlay.Marker.Bounds!=null;
        overlay.Clear(keep); source = null; suggestions = [];
        if(keep)markerExpiry.Start();
        if (focus)
        {
            engine.SetEditorPresent(false);
            engine.Clear();
            if (access.Wait(0)) _ = Detach();
        }
    }
    async Task Detach()
    {
        try { await Task.Run(surface.Forget); }
        catch { status = "Could not detach from editor"; }
        finally { access.Release(); }
    }
    void Change(bool focus)
    {
        if (disposed || busy) return;
        Clear(focus,true);
        if (prefs.General.Enabled) debounce.Start();
    }
    async Task<T> Uia<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await access.WaitAsync(ct);
        try { return await Task.Run(work, ct); }
        finally { access.Release(); }
    }
    async void Scan(bool explicitReview,bool fromMarker=false)
    {
        if (busy || disposed || !prefs.General.Enabled) return;
        Clear(false,!explicitReview);
        using var run = new CancellationTokenSource();
        active = run;
        var ct = run.Token;
        var p = prefs;
        var excluded = p.Applications.Excluded;
        var clock = Stopwatch.StartNew();
        try
        {
            var (frame, app, tooLong, captureMs) = await Uia(() =>
            {
                var start = Stopwatch.GetTimestamp();
                var captured = surface.CaptureFrame(excluded,p.General.ParagraphGutter,ct);
                return Task.FromResult((captured, surface.CaptureApp, surface.TooLong,
                    (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds));
            },ct);
            var snapshot=frame.Data;
            ct.ThrowIfCancellationRequested();
            engine.SetEditorPresent(snapshot != null);
            if (p.General.DiagnosticsMode && app != null)
            {
                recentCapture = (app, captureMs);
                if (slowestCapture.App == null || captureMs > slowestCapture.Ms) slowestCapture = recentCapture;
            }
            if(!frame.Continued || frame.Gutter==null)
            {
                overlay.Marker.Set(null);
                if(fromMarker) { Change(false); return; }
            }
            else if(overlay.Marker.Bounds!=null)overlay.Marker.Set(frame.Gutter);
            if (snapshot == null || string.IsNullOrWhiteSpace(snapshot.Text))
            {
                engine.Clear();
                if (explicitReview) Notify(tooLong ? "This line is too long to check. Try a shorter paragraph." : "No supported editable paragraph in focus.");
                return;
            }
            source = snapshot; lastApp = snapshot.App;
            forget.Stop(); forget.Start();
            if (!counts.ContainsKey(lastApp) && counts.Count >= 64) counts.Remove(counts.Keys.First());
            counts[lastApp] = counts.GetValueOrDefault(lastApp) + 1;
            var session = once.ToHashSet();
            Finding[] final = [];
            string warning = "";
            Task pending = Task.CompletedTask;
            async Task Paint(Finding[] items)
            {
                if (ct.IsCancellationRequested || source != snapshot || busy) return;
                var marks = await Uia(() => Task.FromResult(surface.Layout(snapshot, items, excluded, ct)), ct);
                if (!ct.IsCancellationRequested && !busy && source == snapshot && Surface.GetForegroundWindow() == snapshot.Window)
                {
                    suggestions = items;
                    overlay.Paint(marks, p.General);
                    if(!explicitReview && ParagraphMarker.Eligible(snapshot,items))
                    {
                        markerExpiry.Stop();
                        overlay.Marker.Set(frame.Gutter);
                    }
                }
            }
            await Task.Run(async () =>
            {
                var words = new HashSet<string>(profile.Lines(Profile.Words), StringComparer.OrdinalIgnoreCase);
                var ignored = profile.Lines(Profile.Rules).ToHashSet();
                await engine.Run(snapshot, p, words, ignored, session, (items, issue) =>
                {
                    if (!explicitReview && items.Length > 0 && items.Length != final.Length && pending.IsCompletedSuccessfully)
                        pending = ui.InvokeAsync(() => Paint(items)).Task.Unwrap();
                    final = items; warning = issue;
                }, explicitReview, ct);
            }, ct);
            await pending;
            ct.ThrowIfCancellationRequested();
            elapsed = clock.ElapsedMilliseconds;
            status = warning == "" ? "Ready" : warning;
            markerExpiry.Stop();
            bool eligible=frame.Gutter!=null && ParagraphMarker.Eligible(snapshot,final);
            if (explicitReview)
            {
                if(fromMarker && !eligible){ Change(false); return; }
                suggestions = final;
                if (final.Length > 0)
                {
                    var anchors = await Uia(() => Task.FromResult(surface.Layout(snapshot,final,excluded,ct)),ct);
                    ct.ThrowIfCancellationRequested();
                    if (source==snapshot) Decide(null,fromMarker,null,anchors);
                }
                else Notify(warning == "" ? "No suggestions in the current paragraph." : warning);
            }
            else
            {
                if(!suggestions.SequenceEqual(final))await Paint(final);
                if(!ct.IsCancellationRequested && !busy && source==snapshot)
                    overlay.Marker.Set(eligible && Surface.GetForegroundWindow()==snapshot.Window ? frame.Gutter : null);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                if (source == null) engine.SetEditorPresent(false);
                markerExpiry.Stop(); overlay.Marker.Set(null);
                status = "Check unavailable · " + ex.GetType().Name;
                if (explicitReview) Notify(status);
            }
        }
        finally { if (active == run) active = null; }
    }

    void Quick(Finding item) => Decide(item, false, new("edit", item, item.Start, item.Length, item.Choices[0]));
    void Open(Finding? item, bool paragraph)
    {
        // A visible marker can outlive a superseded analysis pass. Recheck the
        // focused paragraph and eligibility before presenting any proposed edit.
        if (paragraph) Scan(true,true);
        else Decide(item,false,null);
    }
    async void Decide(Finding? item, bool paragraph, Decision? decision, List<Mark>? anchors=null)
    {
        if (busy || source is not { } snapshot || Surface.GetForegroundWindow() != snapshot.Window) return;
        bool quick = decision != null;
        busy = true; var items = suggestions;
        anchors ??= overlay.Marks;
        Clear(false);
        try
        {
            if (decision==null)
            {
                if (items.Length==0) return;
                int index=Array.IndexOf(items,item);
                if(index<0)index=Array.IndexOf(items,items.MinBy(x=>Math.Max(0,Math.Max(x.Start-snapshot.Caret,snapshot.Caret-x.End))));
                var mode=paragraph ? "Paragraph" : snapshot.Selected>0 ? "Selection" : "individual";
                while(!disposed)
                {
                    var issue=items[index];
                    if(mode=="individual")
                    {
                        var pos=Forms.Cursor.Position;
                        var anchor=anchors.FirstOrDefault(m=>m.Item==issue)?.Box ?? new Rect(pos.X,pos.Y,1,1);
                        var popup=CorrectionWindow.Suggestions(anchor,snapshot,items,issue);
                        popup.ShowDialog();
                        decision=popup.Choice;
                    }
                    else decision=new Review(snapshot,items,issue,mode).Show();
                    if(decision==null)return;
                    if(decision.Action is "Sentence" or "Paragraph" or "individual")mode=decision.Action;
                    else if(decision.Action is "previous" or "next")
                        index=(index+items.Length+(decision.Action=="next"?1:-1))%items.Length;
                    else break;
                }
            }
            if(disposed || decision==null)return;
            if (decision.Action == "edit")
            {
                // The non-activating hover pill never needs to reclaim focus.
                if (Surface.GetForegroundWindow() != snapshot.Window && (quick || !Surface.SetForegroundWindow(snapshot.Window))) { Notify("Return to the editor and try again."); return; }
                if (!quick) await Task.Delay(170);
                if (disposed) return;
                status = await Uia(() => surface.Apply(snapshot, decision.Start, decision.Length, decision.Replacement, prefs.Applications.Excluded), default);
                if (status != "Verified") Notify(status);
            }
            else if (decision.Issue is { } f)
            {
                string word = snapshot.Text.Substring(f.Start, f.Length);
                if (decision.Action == "ignore")
                {
                    if (once.Count >= 128) once.Remove(once.First());
                    once.Add((f.Rule, word));
                }
                else
                {
                    string file = decision.Action == "add" ? Profile.Words : Profile.Rules;
                    var entry = file == Profile.Words ? word.Trim() : f.Rule.ReplaceLineEndings(" ");
                    profile.Save(file, string.Join(Environment.NewLine, profile.Lines(file).Append(entry).Distinct()));
                }
            }
        }
        catch { Notify("Could not confirm the change. Inspect the editor before retrying."); }
        finally { busy = false; Change(true); }
    }
    void Save(Preferences next)
    {
        profile.Save(Profile.Config, JsonSerializer.Serialize(next, Profile.Json));
        prefs = next;
        if (!prefs.General.DiagnosticsMode) recentCapture = slowestCapture = default;
        if (!prefs.General.CheckForUpdates) checking?.Cancel();
        engine.Stop();
        if (!signals.Register(next.General.Hotkey)) Notify("Shortcut unavailable. Choose another in Settings.");
        SetStatus(next.General.Enabled);
        Change(true);
    }
    string Report()
    {
        if (!prefs.General.DiagnosticsMode) return status;
        using var self = Process.GetCurrentProcess();
        string capture = recentCapture.App == null ? "No capture timing yet" :
            $"Latest capture {recentCapture.App} {recentCapture.Ms} ms\nSlowest capture this session {slowestCapture.App} {slowestCapture.Ms} ms";
        return $"{status}\n{capture}\nMost recent pass {elapsed} ms including delay" +
            $"\nWorking sets · tray {self.WorkingSet64 >> 20} MiB · {engine.WorkerMemory()}" +
            $"\nTray private memory {self.PrivateMemorySize64 >> 20} MiB · {self.HandleCount} handles";
    }
    void Configure()
    {
        if (busy) return;
        busy = true; Clear(true);
        try { new Settings(profile.Load(), profile, Report(), counts, engine.Stop, () => Updates(true), Save).Show(); }
        catch { Notify("Settings could not be opened. Check the local profile."); }
        finally { busy = false; Change(true); }
    }
    async Task Updates(bool user)
    {
        if (checking != null) return;
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        checking = cancel;
        try
        {
            available = await Upgrade.Check(cancel.Token);
            if (available != null) Notify("Verified update available in the tray menu.");
            else if (user) View.Notice("No newer verified installer available.");
        }
        catch { if (!cancel.IsCancellationRequested) Notify("Update check failed. Try again from Settings."); }
        finally { checking = null; }
    }
    async void Install()
    {
        try { if (available != null) await available.Install(); }
        catch { Notify("Could not verify or launch installer."); }
    }
    void Clicked(object? sender, Forms.MouseEventArgs e)
    {
        if (disposed || busy) return;
        if (e.Button == Forms.MouseButtons.Left) { Configure(); return; }
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        void Add(string caption, Action action)
        {
            var entry = new MenuItem { Header = caption };
            entry.Click += (_, _) => ui.InvokeAsync(() =>
            {
                try { action(); } catch { Notify("Operation failed. Check permissions."); }
            });
            menu.Items.Add(entry);
        }
        menu.Items.Add(new MenuItem { Header = status, IsEnabled = false });
        if (available != null) Add("Install " + available.File, Install);
        Add("Settings", Configure);
        Add(prefs.General.Enabled ? "Pause" : "Resume", () => { var p = profile.Load(); p.General.Enabled = !p.General.Enabled; Save(p); });
        string app = lastApp;
        if (app != "" && !Safety.Block(app, prefs.Applications.Excluded))
            Add("Don't check in " + app, () => { var p = profile.Load(); p.Applications.Excluded = [.. p.Applications.Excluded, app]; Save(p); });
        Add("Exit", () => Application.Current.Shutdown());
        menu.IsOpen = true;
    }
    public void Dispose()
    {
        disposed = true; checking?.Cancel(); Clear(true);
        daily.Stop(); forget.Stop();
        SystemEvents.UserPreferenceChanged -= WindowsPreference;
        SystemParameters.StaticPropertyChanged -= ChangedTheme;
        theme.Dispose(); signals.Dispose(); overlay.Dispose(); engine.Dispose();
        icon.Visible = false; icon.Dispose();
        running.Dispose(); paused.Dispose();
        if (counts.Count > 0)
        {
            try { profile.Save("compatibility-v2.json", JsonSerializer.Serialize(counts)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine("Compatibility counts unavailable"); }
        }
    }
}

