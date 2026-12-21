using Microsoft.UI.Xaml.Controls;
using Pollux.App.Interop;
using Pollux.App.Services;
using Pollux.App.ViewModels;
using Pollux.Core.Archives;
using Pollux.Core.Commands;
using Pollux.Core.Files;
using Pollux.Core.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace Pollux.App.Views;

/// <summary>
/// Locations beyond folders in the window (ADR 0010): the This PC and Network sidebar rows, and carrying out what
/// <see cref="ItemVerbs"/> plans for copying out, Open with, Properties and previews of items that have no file of their own.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>This PC and Network under the Recycle Bin. Neither lists anything until it is clicked (ADR 0010).</summary>
    private void AddLocationRows(string current)
    {
        foreach (var (name, location, glyph) in new[] { ("This PC", WinPath.ThisPc, "🖥"), ("Network", WinPath.Network, "🖧") })
        {
            var row = NavRow(name, location, current, glyph, "");
            ToolTipService.SetToolTip(row, name);
            var open = new MenuFlyoutItem { Text = "Open in other pane" };
            open.Click += (_, _) => OpenInOtherPane(location);
            var newTab = new MenuFlyoutItem { Text = "Open in new tab" };
            newTab.Click += (_, _) => Active.NewTab(location);
            var menu = new MenuFlyout();
            menu.Items.Add(open);
            menu.Items.Add(newTab);
            row.ContextFlyout = menu;
            SidebarPanel.Children.Add(row);
        }
    }

    public void CopyOut(IReadOnlyList<string> sources, string targetDirectory) => _ = CopyOutAsync(ItemVerbs.Copy(sources), sources, targetDirectory);

    public bool ConfirmExtractLimit(ExtractLimitBreach breach) => AskExtractLimitAsync(breach).GetAwaiter().GetResult();

    /// <summary>Extracts zip entries, or copies shell items with Windows' own dialog, into a folder; no undo, like an extraction.</summary>
    private async Task CopyOutAsync(CopyPlan plan, IReadOnlyList<string> sources, string targetDirectory)
    {
        if (sources.Count == 0) return;
        if (plan is CopyPlan.Refuse refused)
        {
            ShowToast(refused.Text);
            return;
        }

        if (plan is CopyPlan.Extract) ShowToast("Extracting…", 60);
        var error = await VirtualLocations.CopyOutAsync(Hwnd, plan, sources, targetDirectory, ConfirmExtractLimit);
        if (_closed) return;
        ShowToast(error ?? plan.Done(sources.Count, WinPath.Name(targetDirectory)), error is null ? 3 : 6);
        foreach (var p in _panes)
        {
            if (string.Equals(p.Folder, WinPath.Normalize(targetDirectory), StringComparison.OrdinalIgnoreCase)) p.Refresh();
        }
    }

    /// <summary>Ctrl+C and F5 (<see cref="ItemVerbs.Copy"/>): files on disk go the usual way, entries of a zip and shell items are copied out.</summary>
    private void CopyOrCopyOut(PaneView pane, bool toOther)
    {
        switch (ItemVerbs.Copy(pane.SelectedPaths))
        {
            case CopyPlan.Files when toOther:
                TransferToOther(move: false);
                break;
            case CopyPlan.Files:
                _ = SetClipboardAsync(move: false);
                break;
            case CopyPlan.Refuse refused:
                ShowToast(refused.Text);
                break;
            case var plan when toOther:
                CopyOutToOther(pane, plan);
                break;
            case var plan:
                _ = CopyOutToClipboardAsync(pane, plan);
                break;
        }
    }

    /// <summary>F5 from a zip or a shell folder: extracted or copied into the other Pane's folder.</summary>
    private void CopyOutToOther(PaneView pane, CopyPlan plan)
    {
        var paths = pane.SelectedPaths;
        if (paths.Count > 0 && OtherPaneFolder() is { } target) _ = CopyOutAsync(plan, paths, target);
    }

    /// <summary>Ctrl+C on items without a file of their own: copied to the temp folder first, so any app can paste them.</summary>
    private async Task CopyOutToClipboardAsync(PaneView pane, CopyPlan plan)
    {
        var paths = pane.SelectedPaths;
        if (paths.Count == 0) return;
        ShowToast("Preparing copy…", 60);
        var copies = await VirtualLocations.MaterializeAsync(Hwnd, plan, paths, ConfirmExtractLimit);
        if (_closed) return;
        if (copies.Count == 0)
        {
            ShowToast("Nothing was copied", 5);
            return;
        }

        var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        data.SetStorageItems(await PaneView.StorageItemsFor(copies));
        data.SetText(string.Join(Environment.NewLine, paths));
        Clipboard.SetContent(data);
        Clipboard.Flush();
        ShowToast($"Copied {paths.Count} item(s)");
    }

    /// <summary>Open with (<see cref="ItemVerbs.OpenWith"/>): a file in a zip is extracted first.</summary>
    private async Task OpenWithAsync(PaneView pane)
    {
        var sel = pane.SelectedItems;
        if (sel.Count != 1) return;
        switch (ItemVerbs.OpenWith(sel[0].Entry))
        {
            case OpenWithPlan.Choose choose:
                Shell.OpenWith(choose.Path);
                break;
            case OpenWithPlan.ExtractAndChoose extract:
                try
                {
                    Shell.OpenWith(await Task.Run(() => VirtualLocations.Reader.Zips.ExtractForOpen(extract.EntryLocation, VirtualLocations.TempFolder, ConfirmExtractLimit)));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ExtractLimitExceededException)
                {
                    ShowToast(ex.Message, 6);
                }

                break;
            case OpenWithPlan.Refuse { Text: { } text }:
                ShowToast(text);
                break;
        }
    }

    /// <summary>Properties of the selection or the shown location (<see cref="ItemVerbs.Properties"/>).</summary>
    private void ShowProperties(PaneView pane)
    {
        switch (ItemVerbs.Properties(pane.SelectedPaths, pane.Tab.Location))
        {
            case PropertiesPlan.Sheet sheet:
                Shell.ShowProperties(Hwnd, sheet.Path);
                break;
            case PropertiesPlan.ShellVerb verb:
                _ = InvokeShellVerbAsync(verb.ParsingName, "properties");
                break;
            case PropertiesPlan.Refuse { Text: { } text }:
                ShowToast(text);
                break;
        }
    }

    private async Task InvokeShellVerbAsync(string parsingName, string verb)
    {
        if (!await ShellNamespace.InvokeVerbAsync(Hwnd, parsingName, verb) && !_closed) ShowToast(CommandGate.Unavailable);
    }

    /// <summary>
    /// What a preview shows for an item (<see cref="ItemVerbs.Preview"/>): the item itself, a file in a zip extracted to the
    /// temp folder, or null when there is nothing to read (shell items, servers and shares, folders and large files in a zip).
    /// </summary>
    private static async Task<FileEntry?> PreviewableAsync(FileEntry entry)
    {
        switch (ItemVerbs.Preview(entry))
        {
            case PreviewPlan.Show:
                return entry;
            case PreviewPlan.ExtractAndShow extract:
                try
                {
                    var path = await Task.Run(() => VirtualLocations.Reader.Zips.ExtractForOpen(extract.EntryLocation, VirtualLocations.TempFolder));
                    return entry with { FullPath = path };
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ExtractLimitExceededException)
                {
                    return null;
                }

            default:
                return null;
        }
    }

    /// <summary>Shows <paramref name="item"/> in a preview, extracting it first when it lies in a zip; not when <paramref name="stillWanted"/> says the user moved on.</summary>
    private async Task ShowPreviewAsync(PreviewController preview, FileItem item, Func<bool> stillWanted)
    {
        var entry = await PreviewableAsync(item.Entry);
        if (_closed || !stillWanted()) return;
        if (entry is null) preview.ShowUnavailable(item.Entry, "No preview for this item");
        else preview.Show(entry);
    }
}
