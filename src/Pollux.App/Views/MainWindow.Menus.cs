using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pollux.App.Services;
using Pollux.App.ViewModels;
using Pollux.Core.Commands;
using Pollux.Core.Settings;

namespace Pollux.App.Views;

/// <summary>The menu bar, its ☰ form for narrow windows, and the command center in the title bar (all from <see cref="CommandMenus"/>).</summary>
internal sealed partial class MainWindow
{
    private IReadOnlyList<Menu> _menus = [];
    private string? _menuSignature;
    private double _menuBarWidth;

    /// <summary>Settings, keybindings, Copilot or bookmarks changed: rebuild the menu bar if what it shows changed.</summary>
    private void OnMenusChanged()
    {
        var menus = CommandMenus.For(CommandRegistry.Commands(Services.Settings.Copilot, _app.CopilotAvailable));
        var visible = Services.Settings.Appearance.MenuBar == MenuBarMode.Visible;
        // PlacesChanged also comes with every navigation (Recent); only the bookmarks and the keys show in the menus.
        var signature = visible + "\n"
            + string.Join("\n", menus.SelectMany(m => CommandMenus.Flatten(m.Items)).Select(id => id + "\t" + Services.Keys.KeyFor(id))) + "\n"
            + string.Join("\n", Services.Bookmarks.Flat.Select(b => b.Name + "\t" + b.Path));
        _menus = menus;
        if (signature != _menuSignature)
        {
            _menuSignature = signature;
            MainMenuBar.Items.Clear();
            if (visible)
            {
                foreach (var menu in _menus)
                {
                    var item = new MenuBarItem { Title = menu.Title };
                    FillMenu(item.Items, menu.Items);
                    MainMenuBar.Items.Add(item);
                }
            }
        }

        CommandCenterKey.Text = Services.Keys.KeyFor("palette.show")?.ToString() ?? "";
        UpdateTitleBarLayout();
    }

    private void FillMenu(IList<MenuFlyoutItemBase> target, IReadOnlyList<MenuNode> items)
    {
        foreach (var node in items)
        {
            switch (node.Kind)
            {
                case MenuNodeKind.Command:
                    target.Add(MenuItem(node.Text, Services.Keys.KeyFor(node.CommandId)?.ToString(), node.CommandId));
                    break;
                case MenuNodeKind.Submenu:
                    var sub = new MenuFlyoutSubItem { Text = node.Text };
                    FillMenu(sub.Items, node.Children ?? []);
                    target.Add(sub);
                    break;
                case MenuNodeKind.Bookmarks:
                    var n = 0;
                    foreach (var b in Services.Bookmarks.Flat)
                    {
                        n++;
                        var path = b.Path;
                        var item = new MenuFlyoutItem { Text = b.Name };
                        ToolTipService.SetToolTip(item, path);
                        if (n <= 9 && Services.Keys.KeyFor("bookmark.go" + n) is { } key) item.KeyboardAcceleratorTextOverride = key.ToString();
                        item.Click += (_, _) => { if (File.Exists(path)) Shell.Open(path); else Active.Navigate(path); };
                        target.Add(item);
                    }

                    break;
                case MenuNodeKind.Separator:
                    // No bookmarks yet: the separators around them would meet.
                    if (target.Count > 0 && target[target.Count - 1] is not MenuFlyoutSeparator) target.Add(new MenuFlyoutSeparator());
                    break;
            }
        }

        if (target.Count > 0 && target[target.Count - 1] is MenuFlyoutSeparator) target.RemoveAt(target.Count - 1);
    }

    private MenuFlyoutItem MenuItem(string text, string? key, string commandId)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (key is not null) item.KeyboardAcceleratorTextOverride = key;
        item.Click += (_, _) => Execute(commandId);
        return item;
    }

    // The ☰ menu is built when it opens, so it never needs rebuilding.
    private void MenuButtonFlyout_Opening(object sender, object e)
    {
        MenuButtonFlyout.Items.Clear();
        foreach (var menu in _menus)
        {
            var sub = new MenuFlyoutSubItem { Text = menu.Title };
            FillMenu(sub.Items, menu.Items);
            if (sub.Items.Count > 0) MenuButtonFlyout.Items.Add(sub);
        }
    }

    private void CommandCenter_Click(object sender, RoutedEventArgs e) => ShowPalette(PaletteMode.Commands);

    private void MainMenuBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0 || Math.Abs(e.NewSize.Width - _menuBarWidth) < 0.5) return;
        _menuBarWidth = e.NewSize.Width;
        UpdateTitleBarLayout();
    }

    private void TitleBar_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTitleBarLayout();

    private void UpdateTitleBarLayout()
    {
        var width = TitleBar.ActualWidth - TitleBar.Padding.Left - TitleBar.Padding.Right;
        if (width <= 0) return;
        var appearance = Services.Settings.Appearance;
        var fixedLeft = TitleLeft.ActualWidth + MenuHost.Margin.Left;
        // No menus until the menu bar is built after the first frame. Before it was measured it is tried at width 0: it fits, or collapses right after.
        var mode = _menuSignature is null ? MenuBarMode.Hidden : appearance.MenuBar;
        var layout = TitleBarLayout.Choose(width, fixedLeft, _menuBarWidth, mode, appearance.CommandCenter);

        MainMenuBar.Visibility = layout.Menu == MenuShape.Bar ? Visibility.Visible : Visibility.Collapsed;
        MenuButton.Visibility = layout.Menu == MenuShape.Button ? Visibility.Visible : Visibility.Collapsed;
        CommandCenterIcon.Visibility = layout.CommandCenter == CommandCenterShape.Icon ? Visibility.Visible : Visibility.Collapsed;
        CommandCenterBox.Visibility = layout.CommandCenter == CommandCenterShape.Box ? Visibility.Visible : Visibility.Collapsed;
        if (layout.CommandCenter == CommandCenterShape.Box)
        {
            CommandCenterBox.Width = layout.BoxWidth;
            CommandCenterBox.Margin = new Thickness(layout.BoxLeft, 0, 0, 0);
        }

        // The path ends before the box; without it, at the title bar's end.
        var menuRight = fixedLeft + layout.Menu switch { MenuShape.Bar => _menuBarWidth, MenuShape.Button => TitleBarLayout.MenuButtonWidth, _ => 0 };
        var pathEnd = layout.CommandCenter == CommandCenterShape.Box ? layout.BoxLeft - TitleBarLayout.Gap : width;
        TitlePath.MaxWidth = Math.Max(0, pathEnd - menuRight - TitlePath.Margin.Left);

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateTitleBarPassthrough);
    }

    // ---------------- command palette groups ----------------

    /// <summary>The empty command palette: recently run commands, then every command under its menu's title.</summary>
    private List<PaletteItem> GroupedCommandItems()
    {
        var commands = CommandRegistry.Commands(Services.Settings.Copilot, _app.CopilotAvailable).Where(c => c.ShowInPalette).ToDictionary(c => c.Id);
        var recent = _app.RecentCommands;
        var items = new List<PaletteItem>();

        void Group(string title, IEnumerable<string> ids)
        {
            var rows = ids.Where(commands.ContainsKey).Select(id => commands[id]).ToList();
            if (rows.Count == 0) return;
            items.Add(PaletteItem.Header(title));
            items.AddRange(rows.Select(c => new PaletteItem(c.Title, "", Services.Keys.KeyFor(c.Id)?.ToString() ?? "", () => { recent.Note(c.Id); Execute(c.Id); })));
        }

        Group("Recently used", recent.Ids);
        foreach (var (title, ids) in CommandMenus.Groups(CommandMenus.For([.. commands.Values]))) Group(title, ids);
        return items;
    }
}
