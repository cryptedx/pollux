using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pollux.App.Services;
using Pollux.Core.Commands;
using Pollux.Core.Settings;

namespace Pollux.App.Views;

/// <summary>
/// Settings page rendered from the <see cref="SettingCatalog"/>. Edits settings.json directly;
/// the JSON file stays the source of truth (comments in it are not preserved when saving from here).
/// </summary>
internal sealed partial class SettingsWindow : Window
{
    private readonly App _app;
    private readonly Grid _root = new();
    private readonly StackPanel _content = new() { Spacing = 4, Padding = new Thickness(28, 16, 28, 40), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ListView _nav = new() { SelectionMode = ListViewSelectionMode.Single, Width = 200, Padding = new Thickness(6, 8, 6, 8) };
    private readonly TextBox _search = new() { PlaceholderText = "Search settings", Margin = new Thickness(12, 8, 12, 4) };
    private readonly InfoBar _error = new() { Severity = InfoBarSeverity.Error, IsClosable = false, Margin = new Thickness(28, 12, 28, 0), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };

    public SettingsWindow(App app)
    {
        _app = app;
        Title = "Pollux Settings";
        ExtendsContentIntoTitleBar = true;
        SystemBackdrop = new MicaBackdrop();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "pollux.ico"));
        var scale = Interop.Native.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1040 * scale), (int)(760 * scale)));

        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var title = new TextBlock { Text = "pollux_ settings", FontFamily = Mono, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        Grid.SetColumnSpan(title, 2);
        _root.Children.Add(title);
        SetTitleBar(title);

        var left = new StackPanel();
        left.Children.Add(_search);
        left.Children.Add(_nav);
        Grid.SetRow(left, 1);
        _root.Children.Add(left);

        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _error.ActionButton = LinkButton("Open settings.json", () => Shell.Open(_app.Services.SettingsFile));
        right.Children.Add(_error);
        var scroll = new ScrollViewer { Content = _content };
        Grid.SetRow(scroll, 1);
        right.Children.Add(scroll);
        Grid.SetRow(right, 1);
        Grid.SetColumn(right, 1);
        _root.Children.Add(right);
        Content = _root;

        _search.TextChanged += (_, _) => Render();
        _nav.SelectionChanged += (_, _) => Render();
        _root.RequestedTheme = Theme.Current;
        app.Services.SettingsChanged += OnExternalChange;
        Closed += (_, _) => app.Services.SettingsChanged -= OnExternalChange;

        ShowError();
        _nav.ItemsSource = ShownSettings().Select(s => s.Section).Distinct().Append("Keyboard").ToList();
        _nav.SelectedIndex = 0;
    }

    private bool _saving;

    private void OnExternalChange()
    {
        _root.RequestedTheme = Theme.Current;
        ShowError();
        if (!_saving) Render();
    }

    /// <summary>While settings.json cannot be read or saved, says so above the settings: changes then hold for this run only.</summary>
    private void ShowError()
    {
        _error.Message = _app.Services.SettingsError ?? "";
        _error.IsOpen = _app.Services.SettingsError is not null;
    }

    private PolluxSettings S => _app.Services.Settings;

    private static FontFamily Mono => Ui.Mono;

    private void Render()
    {
        _content.Children.Clear();
        var q = _search.Text.Trim();
        var section = _nav.SelectedItem as string ?? "Appearance";
        if (q.Length == 0 && section == "Keyboard")
        {
            RenderKeyboard();
            return;
        }

        var items = q.Length > 0
            ? ShownSettings().Where(s => s.Label.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Key.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Help.Contains(q, StringComparison.OrdinalIgnoreCase))
            : ShownSettings().Where(s => s.Section == section);

        _content.Children.Add(new TextBlock { Text = q.Length > 0 ? $"Results for \"{q}\"" : section, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        var effective = _app.Effective;
        foreach (var s in items) _content.Children.Add(Row(s, effective.Ignores(s.Key)));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 24, 0, 0) };
        buttons.Children.Add(LinkButton("Open settings.json", () => Shell.Open(_app.Services.SettingsFile)));
        buttons.Children.Add(LinkButton("Open config folder", () => Shell.Open(_app.Services.Paths.ConfigDirectory)));
        buttons.Children.Add(LinkButton("Reset all settings", async () =>
        {
            var dialog = new ContentDialog { Title = "Reset all settings to defaults?", PrimaryButtonText = "Reset", CloseButtonText = "Cancel", XamlRoot = _root.XamlRoot, RequestedTheme = Theme.Current };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                _app.Services.ResetSettings();
                Render();
            }
        }));
        _content.Children.Add(buttons);
    }

    private static Button LinkButton(string text, Action click)
    {
        var b = new Button { Content = text };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>The settings shown now: no Copilot UI outside its own section while Copilot is off (the status bar's quota).</summary>
    private IEnumerable<ShownSetting> ShownSettings() => SettingCatalog.Shown(_app.CopilotAvailable);

    /// <summary>A setting's row; <paramref name="ignoredHere"/> marks one the Admin Instance ignores (SECURITY.md).</summary>
    private FrameworkElement Row(ShownSetting s, bool ignoredHere)
    {
        var grid = new Grid { ColumnSpacing = 24, Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(6), Background = Theme.Brush("PolluxSurfaceBrush"), Margin = new Thickness(0, 0, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = s.Label, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        if (s.Help.Length > 0) text.Children.Add(new TextBlock { Text = s.Help, FontSize = 12, Foreground = Theme.Brush("PolluxMutedBrush"), TextWrapping = TextWrapping.Wrap });
        if (ignoredHere) text.Children.Add(new TextBlock { Text = "Ignored in the Admin Instance", FontSize = 12, Foreground = Theme.Brush("PolluxAccentBrush") });
        text.Children.Add(new TextBlock { Text = s.Key, FontFamily = Mono, FontSize = 10.5, Foreground = Theme.Brush("PolluxMutedBrush"), IsTextSelectionEnabled = true });
        grid.Children.Add(text);
        var editor = Editor(s);
        editor.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }

    // ---------------- editors ----------------

    /// <summary>The editor that fits <paramref name="setting"/>; every edit goes through <see cref="Change"/>.</summary>
    private FrameworkElement Editor(ShownSetting setting) => setting switch
    {
        ToggleSetting t => Toggle(t),
        NumberSetting n => Number(n),
        ChoiceSetting c => Choice(c),
        TextSetting t => Text(t),
        LinesSetting l => Lines(l),
        _ => throw new InvalidOperationException("No editor for " + setting.Key),
    };

    /// <summary>Applies one edit to the settings and saves them; <paramref name="change"/> works on the settings it is given.</summary>
    private void Change(Action<PolluxSettings> change)
    {
        _saving = true;
        try { _app.Services.UpdateSettings(change); }
        finally { _saving = false; }
    }

    private ToggleSwitch Toggle(ToggleSetting setting)
    {
        var t = new ToggleSwitch { IsOn = setting.Get(S), OnContent = "On", OffContent = "Off", MinWidth = 0 };
        t.Toggled += (_, _) => { if (t.IsOn != setting.Get(S)) Change(s => setting.Set(s, t.IsOn)); };
        return t;
    }

    private ComboBox Choice(ChoiceSetting setting)
    {
        var c = new ComboBox { ItemsSource = setting.Options.ToArray(), SelectedItem = setting.Get(S), MinWidth = 160 };
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is string v && v != setting.Get(S)) Change(s => setting.Set(s, v)); };
        return c;
    }

    private NumberBox Number(NumberSetting setting)
    {
        var n = new NumberBox { Value = setting.Get(S), Minimum = setting.Minimum, Maximum = setting.Maximum, SmallChange = setting.Step, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MinWidth = 140 };
        n.ValueChanged += (_, e) => { if (!double.IsNaN(e.NewValue) && e.NewValue != setting.Get(S)) Change(s => setting.Set(s, e.NewValue)); };
        return n;
    }

    private TextBox Text(TextSetting setting)
    {
        var t = new TextBox { Text = setting.Get(S), PlaceholderText = setting.Placeholder, MinWidth = 260, FontFamily = Mono, FontSize = 12 };
        void Commit()
        {
            if (t.Text != setting.Get(S)) Change(s => setting.Set(s, t.Text));
        }

        t.LostFocus += (_, _) => Commit();
        t.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Commit(); };
        return t;
    }

    private TextBox Lines(LinesSetting setting)
    {
        var t = new TextBox { Text = string.Join(Environment.NewLine, setting.Get(S)), PlaceholderText = setting.Placeholder, AcceptsReturn = true, MinWidth = 320, MinHeight = 70, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.NoWrap };
        t.LostFocus += (_, _) =>
        {
            // WinUI's TextBox separates lines with a bare CR, so split on both line endings.
            var lines = t.Text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (!lines.SequenceEqual(setting.Get(S))) Change(s => setting.Set(s, lines));
        };
        return t;
    }

    // ---------------- keyboard ----------------

    private void RenderKeyboard()
    {
        _content.Children.Add(new TextBlock { Text = "Keyboard", FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        _content.Children.Add(new TextBlock { Text = "Click a shortcut field and press the new keys. Backspace clears. Stored in keybindings.json (VS Code format).", Foreground = Theme.Brush("PolluxMutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var open = LinkButton("Open keybindings.json", () => Shell.Open(_app.Services.KeybindingsFile));
        open.Margin = new Thickness(0, 0, 0, 12);
        _content.Children.Add(open);

        var keys = _app.Services.Keys;
        foreach (var c in CommandRegistry.Commands(S.Copilot, _app.CopilotAvailable))
        {
            var grid = new Grid { ColumnSpacing = 16, Padding = new Thickness(12, 6, 12, 6), Background = Theme.Brush("PolluxSurfaceBrush"), CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 1) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.Children.Add(new TextBlock { Text = c.Title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var id = new TextBlock { Text = c.Id, FontFamily = Mono, FontSize = 11, Foreground = Theme.Brush("PolluxMutedBrush"), VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true };
            Grid.SetColumn(id, 1);
            grid.Children.Add(id);
            var box = new TextBox { Text = keys.KeyFor(c.Id)?.ToString() ?? "", FontFamily = Mono, FontSize = 12, IsReadOnly = true, PlaceholderText = "press keys…" };
            var command = c;
            box.PreviewKeyDown += (_, e) => RecordShortcut(box, command, e);
            Grid.SetColumn(box, 2);
            grid.Children.Add(box);
            _content.Children.Add(grid);
        }
    }

    private void RecordShortcut(TextBox box, CommandDefinition command, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Tab) return;
        e.Handled = true;
        // Backspace clears the shortcut; any other key (with modifiers) replaces it.
        var clear = e.Key == Windows.System.VirtualKey.Back;
        var chord = clear ? null : KeyInput.ToChord(e.Key);
        if (!clear && chord is null) return;
        var current = _app.Services.Keys.KeyFor(command.Id);
        var user = CommandRegistry.Rebind(_app.Services.ReadUserKeybindings(), command, current, chord);
        box.Text = chord?.ToString() ?? "";
        _app.Services.SaveKeybindings(user);
    }
}
