using Microsoft.UI.Dispatching;
using Pollux.Copilot.Tools;
using Pollux.Core.Navigation;
using Pollux.Core.Operations;

namespace Pollux.App.Views;

/// <summary>
/// The Pollux tools of Copilot (ticket 16) over the Panes of one window. Copilot calls them on SDK threads; every Pane
/// access is marshalled to the UI thread, and slow disk checks stay off it.
/// </summary>
/// <param name="panes">The window's two Panes (left, right).</param>
/// <param name="activePane">Index of the active Pane.</param>
/// <param name="isDual">Whether the right Pane is shown.</param>
/// <param name="files">The window's File Actions, the same the user's own commands run through.</param>
/// <param name="addBookmark">Adds a Bookmark (path, name, group); called on the UI thread.</param>
/// <remarks>
/// File operations (ticket 17) are the window's File Actions: checked the same way, recorded for Ctrl+Z, deleting only
/// into the Recycle Bin (an entry that cannot be recycled gets the shell's warning instead of vanishing). Copies and moves
/// always go through Pollux's queue, whatever files.operationEngine says, so they never follow a link (S-29); a name
/// that is taken keeps both instead of replacing anything, and the result names where each entry really went.
/// </remarks>
internal sealed class WindowPolluxActions(
    DispatcherQueue ui, IReadOnlyList<PaneView> panes, Func<int> activePane, Func<bool> isDual, FileActions files, Action<string, string?, string?> addBookmark)
    : IPolluxFileActions
{
    public Task<IReadOnlyList<PaneSnapshot>> ReadPanesAsync(CancellationToken cancellationToken) =>
        OnUi<IReadOnlyList<PaneSnapshot>>(() =>
        {
            var active = activePane();
            var shown = isDual() ? panes.Count : 1;
            return Task.FromResult<IReadOnlyList<PaneSnapshot>>(
                [.. Enumerable.Range(0, shown).Select(i => Snapshot(i, i == active))]);
        }, cancellationToken);

    public async Task<NavigateResult> NavigateAsync(string pane, string location, bool newTab, CancellationToken cancellationToken)
    {
        var home = location.Equals("home", StringComparison.OrdinalIgnoreCase);
        if (!home && !WinPath.IsAbsoluteLocation(location))
        {
            // Judged by the Guard Rules against the Working Folder, but resolved here against Pollux's own current folder.
            return new(false, null, 0, $"{location} is not an absolute path. Use a full path such as C:\\folder.");
        }

        var target = home ? WinPath.Home : WinPath.Normalize(location);
        if (target != WinPath.Home)
        {
            var kind = await Task.Run(() => Directory.Exists(target) ? 1 : File.Exists(target) ? 2 : 0, cancellationToken).ConfigureAwait(false);
            if (kind == 2) return new(false, null, 0, $"{target} is a file, not a folder.");
            if (kind == 0) return new(false, null, 0, $"The folder {target} does not exist.");
        }

        return await OnUi(async () =>
        {
            var p = Resolve(pane);
            if (p is null) return new NavigateResult(false, null, 0, $"There is no {pane} Pane in this window.");
            if (newTab) p.NewTab(target);
            else p.Navigate(target);
            await p.ListingLoaded;
            return new NavigateResult(true, p.Folder ?? "home", p.VisibleItems.Count, null);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<int> SelectAsync(string pane, IReadOnlyList<string> names, CancellationToken cancellationToken) =>
        OnUi(() =>
        {
            var p = Resolve(pane) ?? throw new InvalidOperationException($"There is no {pane} Pane in this window.");
            return Task.FromResult(p.SelectNames(names));
        }, cancellationToken);

    public async Task<FileOperationResult> RunAsync(FileOperation operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        // On the UI thread like the user's own commands: the shell's dialogs belong to this window.
        var result = await OnUi(() => operation.Kind switch
        {
            FileOperationKind.Copy or FileOperationKind.Move => files.Transfer(
                new TransferRequest(operation.Kind == FileOperationKind.Move ? TransferKind.Move : TransferKind.Copy, operation.Paths, operation.Destination!, ConflictPolicy.Rename),
                TransferEngine.Pollux),
            FileOperationKind.Rename => Task.FromResult(files.Rename(operation.Paths[0], operation.Name!)),
            FileOperationKind.Recycle => Task.FromResult(files.Recycle(operation.Paths, confirm: false)),
            FileOperationKind.NewFolder => Task.FromResult(files.NewFolder(operation.Paths[0], operation.Name!)),
            FileOperationKind.AddBookmark => Task.FromResult(Bookmark(operation)),
            _ => Task.FromResult(new FileActionResult(FileActionOutcome.Refused, [], $"{operation.Kind} is not supported.")),
        }, cancellationToken).ConfigureAwait(false);
        return new(result.Ok, result.Paths, result.Error);
    }

    private FileActionResult Bookmark(FileOperation operation)
    {
        var path = operation.Paths[0];
        if (!File.Exists(path) && !Directory.Exists(path)) return new(FileActionOutcome.Refused, [], $"{path} does not exist.");
        addBookmark(path, operation.Name, operation.Group);
        return new(FileActionOutcome.Done, [path]);
    }

    private PaneSnapshot Snapshot(int index, bool active)
    {
        var p = panes[index];
        return new(
            index == 0 ? PaneTargets.Left : PaneTargets.Right,
            active,
            p.Folder,
            [.. p.Tabs.Select(t => t.IsHome ? "home" : t.Location)],
            p.ActiveTabIndex,
            p.SelectedPaths,
            [.. p.VisibleItems.Select(i => new PaneEntry(i.Entry.Name, i.Entry.IsDirectory))]);
    }

    private PaneView? Resolve(string target) =>
        PaneTargets.ResolveIndex(target, activePane(), isDual()) is { } index ? panes[index] : null;

    private Task<T> OnUi<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        cancellationToken.Register(() => done.TrySetCanceled(cancellationToken));
        if (!ui.TryEnqueue(async () =>
            {
                try
                {
                    done.TrySetResult(await work());
                }
#pragma warning disable CA1031 // Any failure on the UI thread goes back to the caller (Copilot) as the tool's error.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    done.TrySetException(ex);
                }
            }))
        {
            done.TrySetException(new InvalidOperationException("The window is closing."));
        }

        return done.Task;
    }
}
