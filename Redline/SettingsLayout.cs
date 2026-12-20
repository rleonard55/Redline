using System.Windows.Automation;

namespace Redline;

sealed partial class Settings
{
    StackPanel Tab(string title, string icon)
    {
        var panel = new StackPanel { MaxWidth = 820 };
        panel.SetResourceReference(FrameworkElement.StyleProperty, "SettingsPage");
        panel.Children.Add(Label(title, 28, bold: true));
        var tab = new TabItem
        {
            Header = title, Tag = icon, ToolTip = title,
            Content = new ScrollViewer { Content = panel, FontWeight = FontWeights.Normal, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        AutomationProperties.SetName(tab, title);
        tabs.Items.Add(tab);
        return panel;
    }

    static TextBlock Label(string text, double size = 14, bool bold = false, bool secondary = false)
    {
        var label = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };
        if (secondary) label.SetResourceReference(FrameworkElement.StyleProperty, "SettingsHint");
        else label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        return label;
    }

    static StackPanel Section(Panel page, string title) => Section(page, Label(title, 14, bold: true));

    static StackPanel Section(Panel page, FrameworkElement heading)
    {
        heading.Margin = new(0, 18, 0, 7);
        page.Children.Add(heading);
        var rows = new StackPanel();
        var card = new Border { CornerRadius = new(8), BorderThickness = new(1), Child = rows };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        page.Children.Add(card);
        return rows;
    }

    static Border Row(Panel section, FrameworkElement content, bool padded = true)
    {
        var row = new Border
        {
            Child = content, Padding = padded ? new(16, 12, 16, 12) : new(0),
            BorderThickness = new(0, section.Children.Count == 0 ? 0 : 1, 0, 0)
        };
        row.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        section.Children.Add(row);
        return row;
    }

    static CheckBox Toggle(Panel section, string text, bool value, string? hint = null)
    {
        var box = new CheckBox { Content = Label(text), IsChecked = value, Tag = hint };
        box.SetResourceReference(FrameworkElement.StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(box, text);
        if (hint != null) AutomationProperties.SetHelpText(box, hint);
        Row(section, box, padded: false);
        return box;
    }

    static TextBox Field(Panel section, string title, string text, string hint, out TextBlock error)
    {
        var field = new TextBox { Text = text, MinHeight = 34, Width = 148, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(field, title);
        AutomationProperties.SetHelpText(field, hint);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(Label(title));
        var description = Label("", 13, secondary: true);
        description.Margin = new(0, 2, 0, 0);
        description.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding
        {
            Source = field, Path = new PropertyPath(AutomationProperties.HelpTextProperty)
        });
        labels.Children.Add(description);
        var validation = Label("", 13, bold: true);
        validation.Visibility = Visibility.Collapsed;
        validation.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        AutomationProperties.SetLiveSetting(validation, AutomationLiveSetting.Assertive);
        field.TextChanged += (_, _) => validation.Visibility = Visibility.Collapsed;
        labels.Children.Add(validation);
        error = validation;
        var row = new DockPanel();
        row.Children.Add(field);
        row.Children.Add(labels);
        void ArrangeField(bool stacked)
        {
            DockPanel.SetDock(field, stacked ? Dock.Bottom : Dock.Right);
            field.Width = stacked ? double.NaN : 148;
            field.Margin = stacked ? new(0, 8, 0, 0) : new(16, 0, 0, 0);
        }
        ArrangeField(false);
        row.SizeChanged += (_, e) => ArrangeField(e.NewSize.Width < 360);
        Row(section, row);
        return field;
    }

    static Button ActionButton(string caption)
    {
        var button = new Button { Content = caption, Padding = new(14, 7, 14, 7), HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(ContentControl.ContentTemplateProperty, "ActionLabel");
        return button;
    }

    static void Activity(Panel page, IReadOnlyDictionary<string, int> counts)
    {
        var section = Section(page, "Recent apps");
        if (counts.Count == 0)
        {
            Row(section, Label("App names and check counts will appear here after Redline checks your writing.", 13, secondary: true));
            return;
        }
        void Entry(string app, string checks, bool header = false)
        {
            var row = new DockPanel();
            var count = Label(checks, 14, header);
            count.Margin = new(12, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
            row.Children.Add(Label(app, 14, header));
            Row(section, row);
        }
        Entry("Application", "Checks", true);
        foreach (var pair in counts.OrderByDescending(pair => pair.Value)) Entry(pair.Key, pair.Value.ToString("N0"));
    }

    void Invalid(Panel page, TextBox field, TextBlock message, string explanation)
    {
        tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(tab => ((ScrollViewer)tab.Content).Content == page);
        message.Text = explanation;
        message.Visibility = Visibility.Visible;
        dialog.UpdateLayout();
        field.Focus();
        field.SelectAll();
        ((FrameworkElement)field.Parent).BringIntoView();
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(message)
            ?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }
}
