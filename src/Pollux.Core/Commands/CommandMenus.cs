namespace Pollux.Core.Commands;

public enum MenuNodeKind
{
    Command,
    Separator,
    Submenu,

    /// <summary>The user's bookmarks, filled in by the window that shows the menu.</summary>
    Bookmarks,

    /// <summary>The Copilot selection actions; <see cref="CommandMenus.For"/> expands it into commands.</summary>
    SelectionActions,
}

/// <summary>An entry of a menu. <see cref="Text"/> is the label of a command (after <see cref="CommandMenus.For"/>) or a submenu.</summary>
public sealed record MenuNode(MenuNodeKind Kind, string Text = "", string CommandId = "", IReadOnlyList<MenuNode>? Children = null);

public sealed record Menu(string Title, IReadOnlyList<MenuNode> Items);

/// <summary>
/// The one menu structure: the menu bar shows it, and the empty command palette lists the commands under its menu titles.
/// Every command of the catalog is in exactly one menu or in <see cref="Unlisted"/>.
/// </summary>
public static class CommandMenus
{
    private static readonly MenuNode Separator = new(MenuNodeKind.Separator);

    /// <summary>Commands left out on purpose: second keys for the same action, keys that only act inside a Filter or Folder Search, and the bookmark slots (the Bookmarks menu lists the bookmarks themselves).</summary>
    public static readonly IReadOnlySet<string> Unlisted = new HashSet<string>(StringComparer.Ordinal)
    {
        "view.toggleDualAlt", "terminal.toggleAlt", "nav.upBackspace", "view.cycleMode",
        "filter.close", "search.cancel", "search.revealInFolder",
        "bookmark.go1", "bookmark.go2", "bookmark.go3", "bookmark.go4", "bookmark.go5", "bookmark.go6", "bookmark.go7", "bookmark.go8", "bookmark.go9",
    };

    // Menu labels drop the "Category: " prefix of the title; these would lose their meaning without it.
    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["copilot.togglePanel"] = "Toggle Copilot Panel",
        ["recent.clear"] = "Clear Recent Locations",
        ["tab.close"] = "Close Tab",
        ["window.close"] = "Close Window",
        ["app.quit"] = "Quit Pollux (stop background process)",
        ["app.restartAsAdmin"] = "Open Admin Instance Here (elevated)",
        ["notes.show"] = "Notes",
        ["downloads.show"] = "Downloads Stack",
        ["clipboard.show"] = "Clipboard Stack",
        ["transfers.show"] = "Show Copy/Move Progress",
        ["updates.show"] = "App Updates (winget)…",
    };

    public static IReadOnlyList<Menu> All { get; } =
    [
        new("File",
        [
            .. Commands("window.new", "tab.new", "notes.new"), Separator,
            .. Commands("file.newFolder", "file.newFile", "file.newFromTemplate"), Separator,
            .. Commands("file.open", "file.openWith", "file.openExternal", "file.preview", "file.properties"), Separator,
            .. Commands("file.rename", "file.batchRename", "file.delete", "file.deletePermanent"), Separator,
            Submenu("Copy Path", Commands("file.copyPath", "file.copyPathQuoted", "file.copyPathForward", "file.copyName")),
            Submenu("Links", Commands("file.createShortcut", "file.createShortcutInOther", "file.createSymlink", "file.createJunction")),
            Submenu("Zip", Commands("file.compress", "file.extract", "file.extractHere", "file.archiveCancel")),
            Submenu("Recycle Bin", Commands("recycle.restore", "recycle.deletePermanent", "recycle.empty")), Separator,
            .. Commands("file.showInExplorer", "file.shellMenu"), Separator,
            .. Commands("tab.close", "window.close", "app.quit"),
        ]),
        new("Edit",
        [
            .. Commands("edit.undo", "edit.redo"), Separator,
            .. Commands("file.cut", "file.copy", "file.paste"), Separator,
            .. Commands("file.copyToOther", "file.moveToOther"), Separator,
            .. Commands("file.selectAll", "file.selectNone", "file.invertSelection", "file.selectByPattern", "file.deselectByPattern"), Separator,
            .. Commands("filter.show", "search.inFolder"), Separator,
            Submenu("Clipboard History", Commands("clipboard.show", "clipboard.pause", "clipboard.resume", "clipboard.clear")),
        ]),
        new("View",
        [
            .. Commands("view.details", "view.tiles", "view.icons"), Separator,
            Submenu("Sort By",
            [
                .. Commands("view.sortName", "view.sortModified", "view.sortSize", "view.sortType", "view.sortCreated", "view.sortExtension", "view.sortAttributes"), Separator,
                .. Commands("view.sortDimensions", "view.sortDuration", "view.sortAuthors", "view.sortTitle", "view.sortFileVersion", "view.sortCompany", "view.sortDateTaken"),
            ]),
            Command("view.groupBy"), Separator,
            .. Commands("view.toggleDual", "view.toggleSidebar", "view.togglePreviewPane", "view.toggleStatusBar", "terminal.toggle", "copilot.togglePanel"), Separator,
            .. Commands("view.toggleHidden", "view.calculateFolderSizes", "view.spaceMap", "view.refresh"), Separator,
            .. Commands("view.resetFolder", "view.applyToSubfolders"), Separator,
            Command("view.toggleTheme"),
        ]),
        new("Go",
        [
            .. Commands("nav.back", "nav.forward", "nav.up", "nav.home"), Separator,
            .. Commands("search.quickOpen", "nav.editPath"), Separator,
            .. Commands("nav.downloads", "nav.desktop", "nav.thisPc", "nav.network", "nav.libraries", "nav.controlPanel", "nav.recycleBin"), Separator,
            Command("recent.clear"),
        ]),
        new("Panes",
        [
            .. Commands("pane.switch", "pane.focus1", "pane.focus2", "pane.mirror", "pane.swap"), Separator,
            .. Commands("tab.next", "tab.prev", "tab.duplicate", "tab.reopen", "tab.moveToNewWindow"), Separator,
            Submenu("Compare",
            [
                .. Commands("pane.compare", "pane.compareRecursive", "pane.compareContent"), Separator,
                .. Commands("pane.selectDifferences", "pane.syncToOther"),
            ]),
        ]),
        new("Bookmarks",
        [
            .. Commands("bookmark.add", "bookmark.addSelection", "bookmark.remove"), Separator,
            new(MenuNodeKind.Bookmarks), Separator,
            Submenu("Workspaces",
            [
                .. Commands("workspace.switch", "workspace.saveAs", "workspace.save", "workspace.rename", "workspace.delete", "workspace.detach"), Separator,
                .. Commands("workspace.setTerminalFolder", "bookmark.addToWorkspace"),
            ]),
        ]),
        new("Tools",
        [
            .. Commands("terminal.open", "terminal.openPowerShell", "terminal.cdHere"), Separator,
            .. Commands("integration.vscode", "integration.copilot"),
            Submenu("Copilot Actions", [new(MenuNodeKind.SelectionActions)]), Separator,
            .. Commands("notes.show", "downloads.show"),
            Submenu("Snap",
            [
                .. Commands("snap.area", "snap.window", "snap.screen", "snap.repeat", "snap.areaAfterDelay"), Separator,
                .. Commands("snap.copyText", "snap.openClipboardImage", "snap.openHistory", "snap.releaseFloats"),
            ]),
            Submenu("Drives", Commands("drive.mapNetwork", "drive.disconnect", "drive.eject")),
            Submenu("Transfers", Commands("transfers.show", "transfers.pauseAll", "transfers.resumeAll", "transfers.cancelAll")),
            Submenu("Inbox", Commands("inbox.open", "inbox.sort", "inbox.toggleDesktopIcons")), Separator,
            .. Commands("updates.show", "app.restartAsAdmin"), Separator,
            .. Commands("settings.open", "settings.openJson"),
        ]),
        new("Help",
        [
            Command("palette.show"), Separator,
            .. Commands("keybindings.openJson", "app.openConfigFolder"),
        ]),
    ];

    /// <summary>The label of a command in a menu: its title without the "Category: " prefix, unless that would lose its meaning.</summary>
    public static string Label(CommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Labels.TryGetValue(command.Id, out var label)) return label;
        var i = command.Title.IndexOf(": ", StringComparison.Ordinal);
        return i > 0 ? command.Title[(i + 2)..] : command.Title;
    }

    /// <summary>
    /// The menus with only the given <paramref name="commands"/> (from <see cref="CommandRegistry.Commands"/>, so without Copilot while it is unavailable),
    /// labels filled in, the selection actions expanded, and empty submenus and stray separators left out.
    /// </summary>
    public static IReadOnlyList<Menu> For(IReadOnlyList<CommandDefinition> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var byId = commands.ToDictionary(c => c.Id);
        var actions = commands.Where(c => CommandRegistry.Parse(c.Id).Kind == CommandKind.SelectionAction).ToList();
        return All.Select(m => new Menu(m.Title, Resolve(m.Items))).ToList();

        List<MenuNode> Resolve(IEnumerable<MenuNode> items)
        {
            var list = new List<MenuNode>();
            foreach (var node in items)
            {
                switch (node.Kind)
                {
                    case MenuNodeKind.Command:
                        if (byId.TryGetValue(node.CommandId, out var c)) list.Add(node with { Text = Label(c) });
                        break;
                    case MenuNodeKind.SelectionActions:
                        list.AddRange(actions.Select(a => new MenuNode(MenuNodeKind.Command, Label(a), a.Id)));
                        break;
                    case MenuNodeKind.Submenu:
                        var children = Resolve(node.Children ?? []);
                        if (children.Count > 0) list.Add(node with { Children = children });
                        break;
                    default:
                        list.Add(node);
                        break;
                }
            }

            return WithoutStraySeparators(list);
        }
    }

    /// <summary>The command ids of each menu in menu order, submenus included: what the empty command palette lists under each title.</summary>
    public static IEnumerable<(string Title, IReadOnlyList<string> CommandIds)> Groups(IReadOnlyList<Menu> menus)
    {
        ArgumentNullException.ThrowIfNull(menus);
        foreach (var menu in menus)
        {
            var ids = Flatten(menu.Items).ToList();
            if (ids.Count > 0) yield return (menu.Title, ids);
        }
    }

    /// <summary>Every command id the menus name, submenus included, in menu order.</summary>
    public static IEnumerable<string> Flatten(IEnumerable<MenuNode> items) =>
        items.SelectMany(n => n.Kind switch
        {
            MenuNodeKind.Command => [n.CommandId],
            MenuNodeKind.Submenu => Flatten(n.Children ?? []),
            _ => [],
        });

    private static List<MenuNode> WithoutStraySeparators(List<MenuNode> items)
    {
        var list = new List<MenuNode>();
        foreach (var node in items)
        {
            if (node.Kind == MenuNodeKind.Separator && (list.Count == 0 || list[^1].Kind == MenuNodeKind.Separator)) continue;
            list.Add(node);
        }

        if (list.Count > 0 && list[^1].Kind == MenuNodeKind.Separator) list.RemoveAt(list.Count - 1);
        return list;
    }

    private static MenuNode Command(string id) => new(MenuNodeKind.Command, CommandId: id);

    private static MenuNode[] Commands(params string[] ids) => [.. ids.Select(Command)];

    private static MenuNode Submenu(string text, MenuNode[] items) => new(MenuNodeKind.Submenu, text, Children: items);
}
