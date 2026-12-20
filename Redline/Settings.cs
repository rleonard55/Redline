using Microsoft.Win32;
using System.Security.Cryptography;
namespace Redline;

sealed record Upgrade(string File, string Hash)
{
    public static Upgrade? Parse(string json, Version current)
    {
        var data = JsonSerializer.Deserialize<JsonElement>(json);
        if (data.GetProperty("draft").GetBoolean() || data.GetProperty("prerelease").GetBoolean()) return null;
        var tag = data.GetProperty("tag_name").GetString()!;
        if (!Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+$") || !Version.TryParse(tag[1..], out var v) || v <= current) return null;
        string name = $"Redline-{v}-x64.msi";
        foreach (var asset in data.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name || !asset.TryGetProperty("digest", out var d)) continue;
            var digest = d.GetString() ?? "";
            if (Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z")) return new(name, digest[7..]);
        }
        return null;
    }
    public string Target => Path.Combine(Profile.Home, "updates", File);
    public static async Task<Upgrade?> Check(CancellationToken ct)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 500000 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Redline/2.0");
        var update = Parse(await client.GetStringAsync("https://api.github.com/repos/rleonard55/Redline/releases/latest", ct), typeof(Upgrade).Assembly.GetName().Version!);
        if (update == null) return null;
        Directory.CreateDirectory(Path.GetDirectoryName(update.Target)!);
        string version = update.File.Split('-')[1];
        await Bundles.Fetch(new Uri($"https://github.com/rleonard55/Redline/releases/download/v{version}/{update.File}"), update.Target, update.Hash, 400000000, ct);
        return update;
    }
    public async Task Install()
    {
        using var stream = System.IO.File.OpenRead(Target);
        if (!Convert.ToHexString(await SHA256.HashDataAsync(stream)).Equals(Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe")) { ArgumentList = { "/i", Target } })?.Dispose();
    }
}

sealed partial class Settings
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Startup => Registry.GetValue(@"HKEY_CURRENT_USER\" + Run, "Redline", null) is string;
    public static void StartupSet(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Run);
        if (on) key.SetValue("Redline", "\"" + Environment.ProcessPath + "\"");
        else key.DeleteValue("Redline", false);
    }
    readonly Window dialog;
    readonly TabControl tabs = new();
    readonly CancellationTokenSource cancel = new();
    public Settings(Preferences p, Profile profile, string report, IReadOnlyDictionary<string, int> counts,
        Action stop, Func<Task> check, Action<Preferences> save)
    {
        var layout = new DockPanel { UseLayoutRounding = true };
        dialog = View.Dialog("Redline Settings", layout, 858, 690);
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Redline;component/SettingsStyles.xaml", UriKind.Relative)
        });
        tabs.SetResourceReference(FrameworkElement.StyleProperty, "SettingsNavigation");
        tabs.SizeChanged += (_, e) => tabs.Tag = e.NewSize.Width < 680 ? "Compact" : null;
        var general = Tab("General", "\uE713");
        var writing = Tab("Writing", "\uE70F");
        var apps = Tab("Apps", "\uE71D");
        var lists = Tab("Dictionary", "\uE82D");
        var stats = Tab("Compatibility", "\uE9D9");
        var about = Tab("About", "\uE946");
        var g = p.General;
        var w = p.Writing;

        var behavior = Section(general, "Startup and typing");
        var start = Toggle(behavior, "Start with Windows", Startup, "Open Redline in the system tray when you sign in.");
        var enabled = Toggle(behavior, "Check while I type", g.Enabled, "Underline writing issues in supported apps.");
        var suggestions = Section(general, "Suggestions");
        var hover = Toggle(suggestions, "Show a quick fix on hover", g.HoverSuggestions, "Point to an underline to see a suggested correction.");
        var gutter = Toggle(suggestions, "Show the paragraph review bar", g.ParagraphGutter, "Review multiple corrections together in the margin.");
        var controls = Section(general, "Timing and shortcuts");
        var delay = Field(controls, "Typing delay", g.AnalysisDelayMs.ToString(), "100–2000 milliseconds", out var delayError);
        var shortcut = Field(controls, "Review shortcut", g.Hotkey, "Open suggestions at the cursor.", out var shortcutError);

        var spelling = Section(writing, "Spelling");
        var spell = Toggle(spelling, "Windows spelling", w.Spelling);
        var language = Field(spelling, "Spelling language", g.Language, "Checking installed languages…", out var languageError);
        dialog.Loaded += async (_, _) =>
        {
            string hint;
            try
            {
                var languages = await Task.Run(Spelling.Languages);
                hint = languages.Length > 0 ? "Installed · " + string.Join(", ", languages) : "No spelling languages installed.";
            }
            catch { hint = "Windows language list unavailable."; }
            System.Windows.Automation.AutomationProperties.SetHelpText(language, hint);
        };
        var english = Section(writing, "English grammar");
        var grammar = Toggle(english, "Grammar and punctuation", w.Grammar, "Check for common mistakes with Harper.");
        var style = Toggle(english, "Include style suggestions", w.StyleSuggestions, "Flag wording and readability issues.");
        var ai = Toggle(english, "Local AI grammar", w.AiGrammar, "Run the GECToR model on this PC.");
        var modelPanel = new StackPanel();
        var status = Label("", 13, secondary: true);
        var model = ActionButton("");
        model.Margin = new(0, 9, 0, 0);
        void RefreshModel()
        {
            bool bundled = Bundles.Active() != Bundles.Folder();
            bool present = Bundles.Available();
            model.IsEnabled = !bundled;
            model.Content = present ? "Remove downloaded model" : "Download grammar model";
            status.Text = bundled ? "The offline installer manages this model. Turn off local AI grammar to stop using it."
                : present ? "Model installed. Removing it deletes the downloaded files immediately."
                : "Local AI grammar requires a one-time 115 MB download from Hugging Face.";
        }
        RefreshModel();
        model.Click += async (_, _) =>
        {
            model.IsEnabled = false;
            var token = cancel.Token;
            try
            {
                stop();
                if (Bundles.Available()) { Bundles.Remove(); ai.IsChecked = false; }
                else
                {
                    status.Text = "Downloading and verifying… Close settings to cancel.";
                    await Task.Run(() => Bundles.Download(token));
                    ai.IsChecked = true;
                }
                RefreshModel();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch
            {
                RefreshModel();
                status.Text = "Could not update the model. Check your connection, permissions and disk space.";
            }
        };
        modelPanel.Children.Add(status);
        modelPanel.Children.Add(model);
        Row(english, modelPanel);

        var excluded = AppLists(apps, p.Applications.Excluded, counts);
        lists.Children.Add(Label("Save spellings you use often and restore writing rules you’ve turned off.", 14, secondary: true));
        var words = new EntryList(this, lists, ListKind.Words, "Personal dictionary", profile.Lines(Profile.Words));
        var rules = new EntryList(this, lists, ListKind.Rules, "Ignored rules", profile.Lines(Profile.Rules));

        var diagnostics = Section(stats, "Checking status");
        Row(diagnostics, Label(report));
        var diag = Toggle(diagnostics, "Show diagnostics", g.DiagnosticsMode, "Include timing, memory use and handle counts when you reopen Settings.");
        Activity(stats, counts);

        var version = typeof(Settings).Assembly.GetName().Version!.ToString(3);
        var product = Section(about, "Redline  " + version);
        Row(product, Label("Windows spelling, Harper and the optional GECToR model check your writing on this PC."));
        var updates = Section(about, "Updates");
        var update = Toggle(updates, "Check for updates daily", g.CheckForUpdates, "Download new releases from GitHub and install them from the tray menu.");
        var updateButton = ActionButton("Check now");
        updateButton.Click += async (_, _) =>
        {
            updateButton.IsEnabled = false;
            updateButton.Content = "Checking…";
            try { await check(); }
            finally { updateButton.IsEnabled = true; updateButton.Content = "Check now"; }
        };
        Row(updates, updateButton);
        var privacy = Section(about, "Privacy and licenses");
        Row(privacy, Label("Update checks contact GitHub. Optional model downloads contact Hugging Face. Neither request includes document text."));
        var notices = ActionButton("Third-party notices");
        notices.Click += (_, _) =>
        {
            string file = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
            if (File.Exists(file)) Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
            else View.Notice("Notices are included in the installer.");
        };
        Row(privacy, notices);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var dismiss = View.Button("Cancel", dialog.Close);
        dismiss.MinWidth = 92;
        actions.Children.Add(dismiss);
        var commit = View.Button("Save changes", () =>
        {
            if (!int.TryParse(delay.Text, out int ms) || ms is < 100 or > 2000)
            {
                Invalid(general, delay, delayError, "Enter a whole number from 100 to 2000.");
                return;
            }
            try { Signals.Parse(shortcut.Text); }
            catch (FormatException)
            {
                Invalid(general, shortcut, shortcutError, "Use Ctrl, Alt or Win with a key, such as Ctrl+Alt+R.");
                return;
            }
            if (string.IsNullOrWhiteSpace(language.Text))
            {
                Invalid(writing, language, languageError, "Enter a language code, such as en-US.");
                return;
            }
            if (!excluded.ApplyPending() || !words.ApplyPending() || !rules.ApplyPending()) return;
            try
            {
                g.Enabled = enabled.IsChecked == true; g.Language = language.Text.Trim(); g.AnalysisDelayMs = ms; g.Hotkey = shortcut.Text;
                g.HoverSuggestions = hover.IsChecked == true; g.ParagraphGutter = gutter.IsChecked == true; g.StartWithWindows = start.IsChecked == true;
                g.CheckForUpdates = update.IsChecked == true; g.DiagnosticsMode = diag.IsChecked == true;
                w.Spelling = spell.IsChecked == true; w.Grammar = grammar.IsChecked == true; w.StyleSuggestions = style.IsChecked == true; w.AiGrammar = ai.IsChecked == true;
                p.Applications.Excluded = excluded.Values;
                if (words.Changed) profile.Save(Profile.Words, string.Join(Environment.NewLine, words.Values));
                if (rules.Changed) profile.Save(Profile.Rules, string.Join(Environment.NewLine, rules.Values));
                if (g.StartWithWindows != Startup) StartupSet(g.StartWithWindows);
                save(p); dialog.Close();
            }
            catch { View.Notice("Could not save all preferences. Check file and startup permissions."); }
        });
        commit.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        commit.MinWidth = 132;
        commit.Margin = new(8, 4, 0, 4);
        actions.Children.Add(commit);
        var footer = new Border { BorderThickness = new(0, 1, 0, 0), Child = actions, Padding = new(16, 10, 24, 10) };
        footer.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(tabs);
        dialog.Closed += (_, _) => { cancel.Cancel(); cancel.Dispose(); };
    }

    public void Show() => dialog.ShowDialog();
}
