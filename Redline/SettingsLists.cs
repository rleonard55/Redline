using Microsoft.Win32;
using System.Windows.Automation;

namespace Redline;

sealed partial class Settings
{
    enum ListKind { Apps, Words, Rules }

    static TextBlock Symbol(string glyph)
    {
        var symbol = Label(glyph, 16);
        symbol.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        symbol.VerticalAlignment = VerticalAlignment.Center;
        symbol.Margin = new(0, 0, 12, 0);
        symbol.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        return symbol;
    }

    static Button ListAction(string text, string name, Action click)
    {
        var button = ActionButton(text);
        button.Padding = new(10, 4, 10, 4);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.SetResourceReference(FrameworkElement.StyleProperty, "ListAction");
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    static void EntryRow(Panel rows, string icon, string title, string? detail, Button action)
    {
        var row = new DockPanel { Margin = new(16, 7, 10, 7) };
        row.Children.Add(Symbol(icon));
        DockPanel.SetDock(action, Dock.Right);
        action.Margin = new(8, 0, 0, 0);
        row.Children.Add(action);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(Label(title));
        if (!string.IsNullOrEmpty(detail)) labels.Children.Add(Label(detail, 13, secondary: true));
        row.Children.Add(labels);
        Row(rows, row, padded: false);
    }

    static Grid Input(TextBox field, string name, string placeholder)
    {
        AutomationProperties.SetName(field, name);
        field.MinHeight = 36;
        field.VerticalContentAlignment = VerticalAlignment.Center;
        var hint = Label(placeholder, 13, secondary: true);
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new(12, 0, 8, 0);
        hint.TextWrapping = TextWrapping.NoWrap;
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        field.TextChanged += (_, _) => hint.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var panel = new Grid();
        panel.Children.Add(field);
        panel.Children.Add(hint);
        return panel;
    }

    EntryList AppLists(Panel page, string[] current, IReadOnlyDictionary<string, int> counts)
    {
        page.Children.Add(Label("Redline skips all apps with a matching executable name, regardless of folder.", 14, secondary: true));
        var excluded = new EntryList(this, page, ListKind.Apps, "Excluded apps", current);
        var recent = Section(page, "Recently checked");
        bool expanded = false;
        void RefreshRecent()
        {
            recent.Children.Clear();
            if (excluded.Editing)
            {
                Row(recent, Label("Finish editing the list to choose a recently checked app.", 13, secondary: true));
                return;
            }
            var available = counts.OrderByDescending(p => p.Value).Select(p => p.Key)
                .Where(name => !Safety.Block(name, excluded.Values)).ToArray();
            foreach (var name in available.Take(expanded ? available.Length : 4))
            {
                EntryRow(recent, "\uE737", name, null, ListAction("Exclude", "Exclude " + name, () => excluded.Add(name)));
            }
            if (available.Length > 4)
            {
                var show = ListAction(expanded ? "Show fewer" : $"Show all {available.Length} apps", "Toggle recent apps", () =>
                {
                    expanded = !expanded;
                    RefreshRecent();
                });
                show.Margin = new(6, 4, 0, 4);
                Row(recent, show, padded: false);
            }
            if (recent.Children.Count == 0)
                Row(recent, Label("No other recently checked apps. You can add an app above by name or browse for its executable.", 13, secondary: true));
        }
        excluded.Updated += RefreshRecent;
        RefreshRecent();

        var note = new DockPanel { Margin = new(0, 16, 0, 0) };
        note.Children.Add(Symbol("\uE72E"));
        note.Children.Add(Label("Redline always skips recognized password fields, credential tools and terminals.", 13, secondary: true));
        page.Children.Add(note);
        return excluded;
    }

    sealed class EntryList
    {
        const int PageSize = 5;
        readonly Settings owner;
        readonly Panel page;
        readonly ListKind kind;
        readonly string[] original;
        readonly StackPanel rows;
        readonly Border toolbarRow;
        readonly StackPanel tools = new();
        readonly TextBox input = new();
        readonly TextBox search = new();
        readonly TextBox bulk = new() { AcceptsReturn = true, Height = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        readonly TextBlock count = Label("", 12, bold: true);
        readonly TextBlock error = Label("", 13, bold: true);
        readonly TextBlock bulkHint;
        readonly Grid filter;
        readonly Button edit;
        readonly string title;
        int offset;
        public bool Editing { get; private set; }
        public string[] Values { get; private set; }
        public bool Changed => !Values.SequenceEqual(original);
        public event Action? Updated;

        public EntryList(Settings owner, Panel page, ListKind kind, string title, string[] initial)
        {
            this.owner = owner;
            this.page = page;
            this.kind = kind;
            this.title = title;
            original = Values = initial;
            var header = new DockPanel { LastChildFill = false };
            edit = ListAction("Edit list", "Edit " + title, ToggleEditor);
            DockPanel.SetDock(edit, Dock.Right);
            header.Children.Add(edit);
            var heading = Label(title, 14, bold: true);
            heading.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(heading);
            var badge = new Border { CornerRadius = new(10), Padding = new(7, 2, 7, 2),
                Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = count };
            badge.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorTertiaryBrush");
            header.Children.Add(badge);
            var card = Section(page, header);
            var toolbar = new StackPanel();
            if (kind != ListKind.Rules) tools.Children.Add(AddBar());
            filter = Input(search, "Search " + title, "Search " + title.ToLowerInvariant());
            if (kind != ListKind.Rules) filter.Margin = new(0, 8, 0, 0);
            search.TextChanged += (_, _) => { offset = 0; Render(); };
            tools.Children.Add(filter);
            toolbar.Children.Add(tools);
            AutomationProperties.SetName(bulk, title + " list");
            bulkHint = Label(kind switch
            {
                ListKind.Apps => "Enter one executable name per line. Only filenames are saved.",
                ListKind.Words => "Enter one word per line. Duplicate spellings are combined.",
                _ => "Keep one rule per line. Delete a line to restore that rule."
            }, 13, secondary: true);
            bulkHint.Margin = new(0, 0, 0, 8);
            bulkHint.Visibility = Visibility.Collapsed;
            toolbar.Children.Add(bulkHint);
            bulk.Visibility = Visibility.Collapsed;
            toolbar.Children.Add(bulk);
            error.Visibility = Visibility.Collapsed;
            error.Margin = new(0, 6, 0, 0);
            error.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
            AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
            toolbar.Children.Add(error);
            input.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
            bulk.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
            toolbarRow = Row(card, toolbar);
            rows = new StackPanel();
            Row(card, rows, padded: false);
            Render();
        }

        DockPanel AddBar()
        {
            bool apps = kind == ListKind.Apps;
            var bar = new DockPanel();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var add = ActionButton(apps ? "Add app" : "Add word");
            add.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
            add.Click += (_, _) => Add(input.Text);
            input.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                Add(input.Text);
            };
            if (apps)
            {
                var browse = ActionButton("Browse…");
                browse.Margin = new(0, 0, 8, 0);
                browse.Click += (_, _) =>
                {
                    var picker = new OpenFileDialog { Title = "Choose an app to exclude", Filter = "Applications (*.exe)|*.exe",
                        CheckFileExists = true, AddToRecent = false };
                    if (picker.ShowDialog(owner.dialog) == true) Add(picker.SafeFileName);
                };
                buttons.Children.Add(browse);
            }
            buttons.Children.Add(add);
            bar.Children.Add(buttons);
            bar.Children.Add(Input(input, apps ? "Executable name" : "New word", apps ? "Executable name, e.g. notepad.exe" : "Enter a word to accept"));
            void Arrange(bool stacked)
            {
                DockPanel.SetDock(buttons, stacked ? Dock.Bottom : Dock.Right);
                buttons.Margin = stacked ? new(0, 8, 0, 0) : new(8, 0, 0, 0);
            }
            Arrange(false);
            bar.SizeChanged += (_, e) => Arrange(e.NewSize.Width < (apps ? 410 : 280));
            return bar;
        }

        string KeyFor(string value) => kind == ListKind.Apps ? Safety.ProcessKey(value) : value;

        bool TryEntries(string text, bool append, out string[] entries)
        {
            entries = Values;
            var next = append ? Values.ToList() : new List<string>();
            var comparer = kind == ListKind.Rules ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            var seen = new HashSet<string>(next.Select(KeyFor), comparer);
            foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                string value = kind == ListKind.Rules ? line : line.Trim();
                if (string.IsNullOrWhiteSpace(value)) continue;
                if (kind == ListKind.Apps)
                {
                    value = Path.GetFileName(value.Trim('"'));
                    if (Safety.ProcessKey(value).Length == 0 || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        return Reject("Enter an executable name, such as notepad.exe.");
                    if (!value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) value += ".exe";
                    if (append && Safety.Block(value, [])) return Reject("Redline already skips this app automatically.");
                }
                if (seen.Add(KeyFor(value))) next.Add(value);
            }
            if (append && next.Count == Values.Length)
                return Reject(!string.IsNullOrWhiteSpace(text) ? "Already in this list." :
                    kind == ListKind.Apps ? "Enter an executable name or choose Browse." : "Enter a word first.");
            entries = next.ToArray();
            return true;
        }

        bool Reject(string reason)
        {
            owner.Invalid(page, Editing ? bulk : input, error, reason);
            return false;
        }

        public bool Add(string text)
        {
            if (!TryEntries(text, true, out var entries)) return false;
            if (text == input.Text) input.Clear();
            error.Visibility = Visibility.Collapsed;
            search.Clear();
            offset = Values.Length / PageSize * PageSize;
            Update(entries);
            input.Focus();
            return true;
        }

        void ToggleEditor()
        {
            if (Editing) { ApplyPending(); return; }
            if (!ApplyPending()) return;
            search.Clear();
            bulk.Text = string.Join(Environment.NewLine, Values);
            ShowEditor(true);
        }

        void ShowEditor(bool visible)
        {
            Editing = visible;
            toolbarRow.Visibility = Visibility.Visible;
            edit.Content = visible ? "Done" : "Edit list";
            AutomationProperties.SetName(edit, (visible ? "Done editing " : "Edit ") + title);
            tools.Visibility = rows.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            bulkHint.Visibility = bulk.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
            {
                bulk.Focus();
                Updated?.Invoke();
            }
        }

        public bool ApplyPending()
        {
            if (!Editing) return string.IsNullOrWhiteSpace(input.Text) || Add(input.Text);
            var entries = Values;
            if (bulk.Text != string.Join(Environment.NewLine, Values) && !TryEntries(bulk.Text, false, out entries)) return false;
            ShowEditor(false);
            offset = 0;
            Update(entries);
            return true;
        }

        void Update(string[] values)
        {
            Values = values;
            Render();
            Updated?.Invoke();
        }

        void Render()
        {
            count.Text = Values.Length.ToString();
            filter.Visibility = Values.Length > PageSize || search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (kind == ListKind.Rules && !Editing)
                toolbarRow.Visibility = filter.Visibility;
            ((Border)rows.Parent).BorderThickness = new(0, toolbarRow.Visibility == Visibility.Visible ? 1 : 0, 0, 0);
            rows.Children.Clear();
            string query = search.Text.Trim();
            var matches = query.Length == 0 ? Values : Values.Where(x => x.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            offset = Math.Min(offset, Math.Max(0, matches.Length - 1) / PageSize * PageSize);
            if (matches.Length == 0)
            {
                Row(rows, Label(query.Length > 0 ? "No matching entries." : kind switch
                {
                    ListKind.Apps => "No apps excluded. Choose a recently checked app below or add one above.",
                    ListKind.Words => "No saved words. Add a word here or from a spelling suggestion.",
                    _ => "No ignored rules. Rules you disable in suggestions will appear here."
                }, 13, secondary: true));
            }
            foreach (var value in matches.Skip(offset).Take(PageSize))
            {
                string caption = kind == ListKind.Rules ? "Restore" : "Remove";
                var action = ListAction(caption, caption + " " + value, () =>
                {
                    Update(Values.Where(x => x != value).ToArray());
                    edit.Focus();
                });
                if (kind == ListKind.Rules && value.Split(':', 3) is ["Harper", var category, var message])
                    EntryRow(rows, "\uE8F7", message, "Harper · " + category, action);
                else EntryRow(rows, kind == ListKind.Apps ? "\uE737" : "\uE82D", value, null, action);
            }
            if (matches.Length <= PageSize) return;
            var pager = new DockPanel { Margin = new(12, 4, 10, 4) };
            void PageButton(string caption, int target)
            {
                var button = ListAction(caption, caption + " " + title, () => { offset = target; Render(); });
                button.IsEnabled = target >= 0 && target < matches.Length;
                DockPanel.SetDock(button, Dock.Right);
                pager.Children.Add(button);
            }
            PageButton("Next", offset + PageSize);
            PageButton("Previous", offset - PageSize);
            string position = offset + 1 == matches.Length ? matches.Length.ToString() : $"{offset + 1}–{Math.Min(matches.Length, offset + PageSize)}";
            var range = Label($"{position} of {matches.Length}", 13, secondary: true);
            range.VerticalAlignment = VerticalAlignment.Center;
            pager.Children.Add(range);
            Row(rows, pager, padded: false);
        }
    }
}
