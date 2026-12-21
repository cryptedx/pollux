using Pollux.Core.Archives;
using Pollux.Core.Commands;
using Pollux.Core.Files;
using Pollux.Core.Operations;

namespace Pollux.Core.Navigation;

/// <summary>What opening (Enter, double-click) an entry of any location does.</summary>
public abstract record OpenAction
{
    private OpenAction() { }

    /// <summary>Show this location in the Tab: a folder, a zip or a folder in one, a share, a shell folder.</summary>
    public sealed record Navigate(string Location) : OpenAction;

    /// <summary>Open a file on disk with its app (Shell.Open).</summary>
    public sealed record Launch(string Path) : OpenAction;

    /// <summary>Extract a file from a zip to the session temp folder (<see cref="ZipFolder.ExtractForOpen"/>), then launch it.</summary>
    public sealed record ExtractAndLaunch(string EntryLocation) : OpenAction;

    /// <summary>Run the shell item's default verb (a Control Panel applet, a file on a phone).</summary>
    public sealed record InvokeShell(string ParsingName) : OpenAction;
}

/// <summary>What copying items does: Ctrl+C, Copy to Other Pane, a drag out of a Pane and the drop of such a drag.</summary>
public abstract record CopyPlan
{
    private CopyPlan() { }

    /// <summary>Files and folders on disk: the clipboard, the Transfer queue and drags take them as they are.</summary>
    public sealed record Files : CopyPlan;

    /// <summary>Entries of a zip: Copy Out extracts them (<see cref="ZipFolder.CopyOut"/>).</summary>
    public sealed record Extract : CopyPlan;

    /// <summary>Shell items without a file of their own among them (a phone's photos): Copy Out is Windows' own copy.</summary>
    public sealed record ShellCopy : CopyPlan;

    /// <summary>Not copied; <see cref="Text"/> says why.</summary>
    public sealed record Refuse(string Text) : CopyPlan;

    /// <summary>The toast once an <see cref="Extract"/> or <see cref="ShellCopy"/> into <paramref name="targetName"/> has finished.</summary>
    public string Done(int count, string targetName) => $"{(this is Extract ? "Extracted" : "Copied")} {count} item(s) to {targetName}";
}

/// <summary>What Open With does for one file.</summary>
public abstract record OpenWithPlan
{
    private OpenWithPlan() { }

    /// <summary>Windows' "Open with" dialog for a file on disk.</summary>
    public sealed record Choose(string Path) : OpenWithPlan;

    /// <summary>Extract a file from a zip to the session temp folder (<see cref="ZipFolder.ExtractForOpen"/>), then choose its app.</summary>
    public sealed record ExtractAndChoose(string EntryLocation) : OpenWithPlan;

    /// <summary>Not for this item: the toast <see cref="Text"/>, or none.</summary>
    public sealed record Refuse(string? Text) : OpenWithPlan;
}

/// <summary>What Properties shows.</summary>
public abstract record PropertiesPlan
{
    private PropertiesPlan() { }

    /// <summary>Windows' properties of a path: a file, a folder, a drive, a share, a zip archive.</summary>
    public sealed record Sheet(string Path) : PropertiesPlan;

    /// <summary>The "properties" verb of a shell item, by its parsing name.</summary>
    public sealed record ShellVerb(string ParsingName) : PropertiesPlan;

    /// <summary>Nothing to show: the toast <see cref="Text"/>, or none.</summary>
    public sealed record Refuse(string? Text) : PropertiesPlan;
}

/// <summary>Which Windows context menu "More options" shows.</summary>
public abstract record WindowsMenuPlan
{
    private WindowsMenuPlan() { }

    /// <summary>The menu of files and folders on disk.</summary>
    public sealed record FileMenu(IReadOnlyList<string> Paths) : WindowsMenuPlan;

    /// <summary>The menu of shell items, servers or shares, as locations (the shell parses <see cref="Locations.ParsingName"/>).</summary>
    public sealed record ShellMenu(IReadOnlyList<string> Items) : WindowsMenuPlan;

    /// <summary>No menu: the toast <see cref="Text"/>, or none.</summary>
    public sealed record Refuse(string? Text) : WindowsMenuPlan;
}

/// <summary>What a preview (Quick Look, the Preview Pane) shows for an item.</summary>
public abstract record PreviewPlan
{
    private PreviewPlan() { }

    /// <summary>The item itself.</summary>
    public sealed record Show : PreviewPlan;

    /// <summary>A file in a zip, extracted to the session temp folder first (<see cref="ZipFolder.ExtractForOpen"/>).</summary>
    public sealed record ExtractAndShow(string EntryLocation) : PreviewPlan;

    /// <summary>Nothing to read: "No preview for this item".</summary>
    public sealed record None : PreviewPlan;
}

/// <summary>
/// What each verb does with an item of any location, by the item's form: a file or folder on disk, an entry of a zip, a
/// shell item without a file of its own, or a server. <see cref="CommandGate"/> has already let the command run in the
/// location; these answers say how, and the menus of Virtual Locations offer only what they do not refuse. Items are
/// paths as listed; <c>isFile</c> tells a .zip archive from a folder called "x.zip" and defaults to <see cref="File.Exists"/>.
/// </summary>
public static class ItemVerbs
{
    public const string ServerNotCopied = "A server is not copied; open it and copy from its shares";
    public const string NoZipEntryProperties = "Properties of items inside a zip are not available";

    /// <summary>Files in a zip larger than this are not extracted for a preview.</summary>
    public const long MaxZipPreviewBytes = 64L * 1024 * 1024;

    private enum ItemForm { OnDisk, ZipEntry, ShellItem, Server }

    /// <summary>
    /// What opening <paramref name="entry"/> does. A .zip on disk is entered like a folder when <paramref name="browseZips"/>
    /// (Explorer's default and Pollux's); otherwise, and for a zip inside a zip, it is launched.
    /// </summary>
    public static OpenAction Open(FileEntry entry, bool browseZips = true, Func<string, bool>? isFile = null)
    {
        var path = entry.FullPath;
        if (entry.IsDirectory) return new OpenAction.Navigate(path);
        return FormOf(path, isFile) switch
        {
            ItemForm.ZipEntry => new OpenAction.ExtractAndLaunch(path),
            ItemForm.ShellItem => new OpenAction.InvokeShell(Locations.ParsingName(path)),
            ItemForm.Server => new OpenAction.Navigate(path),
            _ when browseZips && Locations.Classify(path, isFile) == LocationKind.Zip => new OpenAction.Navigate(path),
            _ => new OpenAction.Launch(path),
        };
    }

    /// <summary>
    /// What copying <paramref name="items"/> does. A server is never copied; entries of a zip are extracted, but not
    /// together with anything else; a selection with a shell item goes through Windows' copy, files on disk in it too;
    /// files on disk alone, and an empty selection, go the usual way. Whole drives and shares are refused by the
    /// command gate (<see cref="CommandGate.WholeVolume"/>) and only linked by a drag.
    /// </summary>
    public static CopyPlan Copy(IReadOnlyList<string> items, Func<string, bool>? isFile = null)
    {
        var once = AskedOnce(isFile);
        var forms = items.Select(p => FormOf(p, once)).ToHashSet();
        if (forms.Contains(ItemForm.Server)) return new CopyPlan.Refuse(ServerNotCopied);
        if (forms.Contains(ItemForm.ZipEntry)) return forms.Count == 1 ? new CopyPlan.Extract() : new CopyPlan.Refuse(CommandGate.Unavailable);
        return forms.Contains(ItemForm.ShellItem) ? new CopyPlan.ShellCopy() : new CopyPlan.Files();
    }

    /// <summary>What Open With does for <paramref name="item"/>: a file in a zip is extracted first; a shell item cannot be handed to another app.</summary>
    public static OpenWithPlan OpenWith(FileEntry item, Func<string, bool>? isFile = null)
    {
        if (item.IsDirectory) return new OpenWithPlan.Refuse(null);
        return FormOf(item.FullPath, isFile) switch
        {
            ItemForm.OnDisk => new OpenWithPlan.Choose(item.FullPath),
            ItemForm.ZipEntry => new OpenWithPlan.ExtractAndChoose(item.FullPath),
            _ => new OpenWithPlan.Refuse(CommandGate.Unavailable),
        };
    }

    /// <summary>
    /// What Properties shows for the first of <paramref name="selected"/>, or for <paramref name="location"/> when nothing
    /// is selected: a shell item's own properties, else Windows' properties of the path. A Zip Folder shows its archive's;
    /// entries of a zip, servers (the shell offers no properties for one), Home and the Recycle Bin have none.
    /// </summary>
    public static PropertiesPlan Properties(IReadOnlyList<string> selected, string location, Func<string, bool>? isFile = null)
    {
        if (selected.Count > 0)
        {
            var item = selected[0];
            return FormOf(item, isFile) switch
            {
                ItemForm.ShellItem => new PropertiesPlan.ShellVerb(Locations.ParsingName(item)),
                ItemForm.ZipEntry => new PropertiesPlan.Refuse(NoZipEntryProperties),
                ItemForm.Server => new PropertiesPlan.Refuse(CommandGate.Unavailable),
                _ => new PropertiesPlan.Sheet(item),
            };
        }

        return Locations.Classify(location, isFile) switch
        {
            LocationKind.Home or LocationKind.RecycleBin => new PropertiesPlan.Refuse(null),
            LocationKind.Shell => new PropertiesPlan.ShellVerb(Locations.ParsingName(location)),
            LocationKind.Server => new PropertiesPlan.Refuse(CommandGate.Unavailable),
            LocationKind.Zip when ZipFolder.TryParse(location, out var archive, out _) => new PropertiesPlan.Sheet(archive),
            _ => new PropertiesPlan.Sheet(location),
        };
    }

    /// <summary>
    /// Which Windows menu "More options" shows for <paramref name="selected"/>, or for <paramref name="location"/> when
    /// nothing is selected: the file menu in a folder, the shell's in a shell folder or on a server, none in a zip.
    /// </summary>
    public static WindowsMenuPlan WindowsMenu(IReadOnlyList<string> selected, string location, Func<string, bool>? isFile = null)
    {
        IReadOnlyList<string> items = selected.Count > 0 ? selected : [location];
        return Locations.Classify(location, isFile) switch
        {
            LocationKind.Folder => new WindowsMenuPlan.FileMenu(items),
            LocationKind.Shell or LocationKind.Server => new WindowsMenuPlan.ShellMenu(items),
            LocationKind.Zip => new WindowsMenuPlan.Refuse(CommandGate.Unavailable),
            _ => new WindowsMenuPlan.Refuse(null),
        };
    }

    /// <summary>
    /// What a preview shows for <paramref name="item"/>: a file or folder on disk itself, a file in a zip extracted first.
    /// Nothing for shell items, servers, folders in a zip, files in a zip above <see cref="MaxZipPreviewBytes"/>, and a
    /// share, which a preview would list without the user going there (ADR 0010).
    /// </summary>
    public static PreviewPlan Preview(FileEntry item, Func<string, bool>? isFile = null) => FormOf(item.FullPath, isFile) switch
    {
        ItemForm.OnDisk when !(WinPath.IsUnc(item.FullPath) && DropDecision.IsVolumeRoot(item.FullPath)) => new PreviewPlan.Show(),
        ItemForm.ZipEntry when !item.IsDirectory && item.Size <= MaxZipPreviewBytes => new PreviewPlan.ExtractAndShow(item.FullPath),
        _ => new PreviewPlan.None(),
    };

    private static ItemForm FormOf(string path, Func<string, bool>? isFile)
    {
        if (Locations.ServerOf(path) is not null) return ItemForm.Server;
        if (Locations.IsShell(path)) return ItemForm.ShellItem;
        return ZipFolder.TryParse(path, out var archive, out var inner) && inner.Length > 0 && (isFile ?? File.Exists)(archive)
            ? ItemForm.ZipEntry
            : ItemForm.OnDisk;
    }

    /// <summary><paramref name="isFile"/> asked once per path: the items of a selection in a zip share one archive.</summary>
    private static Func<string, bool> AskedOnce(Func<string, bool>? isFile)
    {
        var ask = isFile ?? File.Exists;
        var known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        return path => known.TryGetValue(path, out var answer) ? answer : known[path] = ask(path);
    }
}
