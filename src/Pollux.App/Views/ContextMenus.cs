using Microsoft.UI.Xaml.Controls;
using Pollux.App.Services;
using Pollux.App.ViewModels;
using Pollux.Core.Copilot;
using Pollux.Core.Files;
using Pollux.Core.Navigation;
using Pollux.Core.ShellNew;

namespace Pollux.App.Views;

/// <summary>
/// Pollux's compact context menus. "More options" falls back to the shell for everything else. The builders lay the
/// menus out; an entry the command gate refuses in the active Pane is left out (<see cref="IPaneHost.Allows"/>).
/// </summary>
internal static class ContextMenus
{
    public static MenuFlyout ForSelection(IPaneHost host, IReadOnlyList<FileItem> selection, string? folder)
    {
        var menu = new MenuFlyout();
        void Add(string text, string command)
        {
            if (!host.Allows(command)) return;
            var item = new MenuFlyoutItem { Text = text };
            var chord = host.Services.Keys.KeyFor(command);
            if (chord is not null) item.KeyboardAcceleratorTextOverride = chord.Value.ToString();
            item.Click += (_, _) => host.Execute(command);
            menu.Items.Add(item);
        }

        void Sep() => Separator(menu);

        if (selection.Count > 0)
        {
            Add("Open", "file.open");
            if (selection.Count == 1 && !selection[0].IsDirectory) Add("Open with…", "file.openWith");
            Add("Open in VS Code", "integration.vscode");
            if (selection.Count == 1 && selection[0].IsDirectory) Add("Terminal here", "terminal.open");
            Sep();
            Add("Cut", "file.cut");
            Add("Copy", "file.copy");
            Add("Copy to other pane", "file.copyToOther");
            Add("Move to other pane", "file.moveToOther");
            Sep();
            Add("Create shortcut", "file.createShortcut");
            Add("Create symbolic link in other pane", "file.createSymlink");
            if (selection.All(i => i.IsDirectory)) Add("Create junction in other pane", "file.createJunction");
            Sep();
            Add("Copy path", "file.copyPath");
            Add("Copy path (quoted)", "file.copyPathQuoted");
            Add("Copy path (forward slashes)", "file.copyPathForward");
            Add("Copy name", "file.copyName");
            Sep();
            if (selection.Count == 1) Add("Rename", "file.rename");
            else if (selection.Count > 1) Add("Batch rename…", "file.batchRename");
            Add("Delete", "file.delete");
            Add("Add bookmark", "bookmark.addSelection");
            var sub = new MenuFlyoutSubItem { Text = "Copilot" };
            foreach (var a in SelectionActions.For(host.Services.Settings.Copilot).Where(a => host.Allows(a.CommandId)))
            {
                var item = new MenuFlyoutItem { Text = a.Title };
                var id = a.CommandId;
                item.Click += (_, _) => host.Execute(id);
                sub.Items.Add(item);
            }

            if (sub.Items.Count > 0) menu.Items.Add(sub);

            Sep();
            Add("Properties", "file.properties");
            Add("More options (Windows menu)", "file.shellMenu");
            Add("Reveal in Explorer", "file.showInExplorer");
        }
        else if (folder is not null)
        {
            Add("Paste", "file.paste");
            if (host.Allows("file.newFolder")) menu.Items.Add(NewMenu(host, folder));
            Sep();
            Add("Terminal here", "terminal.open");
            Add("Open in VS Code", "integration.vscode");
            Add("Add bookmark", "bookmark.add");
            Add("Copy path", "file.copyPath");
            Sep();
            Add("Refresh", "view.refresh");
            Add("Properties", "file.properties");
        }

        return Trimmed(menu);
    }

    /// <summary>"New >": Folder, Text file, then the registered templates (not yet read at the first right-click: then only the first two).</summary>
    private static MenuFlyoutSubItem NewMenu(IPaneHost host, string folder)
    {
        var sub = new MenuFlyoutSubItem { Text = "New" };
        void AddCommand(string text, string command)
        {
            var item = new MenuFlyoutItem { Text = text };
            var chord = host.Services.Keys.KeyFor(command);
            if (chord is not null) item.KeyboardAcceleratorTextOverride = chord.Value.ToString();
            item.Click += (_, _) => host.Execute(command);
            sub.Items.Add(item);
        }

        AddCommand("Folder", "file.newFolder");
        AddCommand("Text file", "file.newFile");
        var shellNew = host.Services.ShellNew;
        if (shellNew.Loaded is not { } entries)
        {
            _ = shellNew.EntriesAsync();
            return sub;
        }

        var templates = entries.Where(e => !e.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)).ToList();
        if (templates.Count == 0) return sub;
        sub.Items.Add(new MenuFlyoutSeparator());
        var icons = new List<(MenuFlyoutItem Item, ShellNewEntry Entry)>();
        foreach (var entry in templates)
        {
            var item = new MenuFlyoutItem { Text = entry.DisplayName };
            var e = entry;
            item.Click += (_, _) => host.NewFromTemplate(e);
            sub.Items.Add(item);
            icons.Add((item, entry));
        }

        // The icons need the display scale, known once the menu is shown.
        sub.Loaded += (_, _) =>
        {
            var scale = sub.XamlRoot?.RasterizationScale ?? 1;
            foreach (var (item, entry) in icons)
            {
                var file = "New" + entry.Extension;
                var key = Icons.KeyFor(new FileEntry(file, Path.Combine(folder, file), false, 0, default, FileAttributes.Normal), 16, scale);
                var image = Icons.Get(key, sub.DispatcherQueue, loaded => item.Icon = new ImageIcon { Source = loaded });
                if (image is not null) item.Icon = new ImageIcon { Source = image };
            }
        };
        return sub;
    }

    /// <summary>
    /// The menu of a read-only location (a zip, a server's shares, a shell folder): open, copy out and paths, nothing that
    /// would change it. Open with, copying, Properties and the Windows menu appear only where <see cref="ItemVerbs"/> does
    /// not refuse them for the selection, or for the shown <paramref name="location"/>.
    /// </summary>
    public static MenuFlyout ForReadOnly(IPaneHost host, IReadOnlyList<FileItem> selection, string location)
    {
        var menu = new MenuFlyout();
        void Add(string text, string command, bool offered = true)
        {
            if (!offered || !host.Allows(command)) return;
            var item = new MenuFlyoutItem { Text = text };
            var chord = host.Services.Keys.KeyFor(command);
            if (chord is not null) item.KeyboardAcceleratorTextOverride = chord.Value.ToString();
            item.Click += (_, _) => host.Execute(command);
            menu.Items.Add(item);
        }

        void Sep() => Separator(menu);

        var paths = selection.Select(i => i.Path).ToList();
        var properties = ItemVerbs.Properties(paths, location) is not PropertiesPlan.Refuse;
        if (selection.Count > 0)
        {
            Add("Open", "file.open");
            if (selection.Count == 1) Add("Open with…", "file.openWith", ItemVerbs.OpenWith(selection[0].Entry) is not OpenWithPlan.Refuse);
            Sep();
            var copy = ItemVerbs.Copy(paths);
            Add("Copy", "file.copy", copy is not CopyPlan.Refuse);
            Add(copy is CopyPlan.Extract ? "Extract to other pane" : "Copy to other pane", "file.copyToOther", copy is not CopyPlan.Refuse);

            Sep();
            Add("Copy path", "file.copyPath");
            Add("Copy name", "file.copyName");
            Sep();
            Add("Properties", "file.properties", properties);
            Add("More options (Windows menu)", "file.shellMenu", ItemVerbs.WindowsMenu(paths, location) is not WindowsMenuPlan.Refuse);
        }
        else
        {
            Add("Copy path", "file.copyPath");
            Add("Refresh", "view.refresh");
            Add("Properties", "file.properties", properties);
        }

        return Trimmed(menu);
    }

    /// <summary>The Recycle Bin's menu: its entries can only be restored or deleted for good.</summary>
    public static MenuFlyout ForRecycleBin(IPaneHost host, IReadOnlyList<FileItem> selection)
    {
        var menu = new MenuFlyout();
        // keyOf: the command whose shortcut reaches this one there (Delete runs "delete permanently" in the bin).
        void Add(string text, string command, string? keyOf = null)
        {
            if (!host.Allows(command)) return;
            var item = new MenuFlyoutItem { Text = text };
            var chord = host.Services.Keys.KeyFor(keyOf ?? command);
            if (chord is not null) item.KeyboardAcceleratorTextOverride = chord.Value.ToString();
            item.Click += (_, _) => host.Execute(command);
            menu.Items.Add(item);
        }

        if (selection.Count > 0)
        {
            Add("Restore", "recycle.restore");
            Add("Delete permanently…", "recycle.deletePermanent", "file.delete");
            Separator(menu);
        }

        Add("Empty Recycle Bin…", "recycle.empty");
        Add("Refresh", "view.refresh");
        return Trimmed(menu);
    }

    /// <summary>A separator, unless the menu is empty or already ends in one (the entries before it may all be left out).</summary>
    private static void Separator(MenuFlyout menu)
    {
        if (menu.Items.Count > 0 && menu.Items[^1] is not MenuFlyoutSeparator) menu.Items.Add(new MenuFlyoutSeparator());
    }

    /// <summary><paramref name="menu"/> without a trailing separator.</summary>
    private static MenuFlyout Trimmed(MenuFlyout menu)
    {
        if (menu.Items.Count > 0 && menu.Items[^1] is MenuFlyoutSeparator) menu.Items.RemoveAt(menu.Items.Count - 1);
        return menu;
    }
}
