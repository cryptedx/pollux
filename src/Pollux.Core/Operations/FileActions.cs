using Pollux.Core.Files;
using Pollux.Core.Navigation;

namespace Pollux.Core.Operations;

/// <summary>Which engine copies and moves: Pollux's own queue, or the Windows shell with its dialogs (files.operationEngine).</summary>
public enum TransferEngine { Pollux, Windows }

/// <summary>How a File Action ended.</summary>
public enum FileActionOutcome
{
    /// <summary>Done.</summary>
    Done,

    /// <summary>A check stopped it before anything changed.</summary>
    Refused,

    /// <summary>It went wrong while it ran, perhaps after part of its work.</summary>
    Failed,

    /// <summary>Windows failed or was cancelled midway and showed why itself, so the user needs no toast.</summary>
    Aborted,
}

/// <summary>
/// What a File Action did: <see cref="Paths"/> are the entries it produced or changed (when not done, what got done
/// anyway), <see cref="Error"/> says why it is not done.
/// </summary>
public sealed record FileActionResult(FileActionOutcome Outcome, IReadOnlyList<string> Paths, string? Error = null)
{
    public const string WindowsAborted = "Windows did not complete the operation (it failed or was cancelled).";

    public bool Ok => Outcome == FileActionOutcome.Done;

    internal static FileActionResult Done(IReadOnlyList<string> paths) => new(FileActionOutcome.Done, paths);

    internal static FileActionResult Refuse(string error) => new(FileActionOutcome.Refused, [], error);

    internal static FileActionResult Fail(string error, IReadOnlyList<string>? paths = null) => new(FileActionOutcome.Failed, paths ?? [], error);

    internal static FileActionResult Abort(IReadOnlyList<string> paths) => new(FileActionOutcome.Aborted, paths, WindowsAborted);
}

/// <summary>
/// The Windows side of File Actions: the shell's rename, delete and copy (its own progress, conflict and error dialogs);
/// the real disk with a fake Recycle Bin in tests.
/// </summary>
public interface IFileShell
{
    /// <summary>The disk as undo and redo see it.</summary>
    IUndoTarget Disk { get; }

    /// <summary>Renames <paramref name="path"/> in its folder; false when it failed or was cancelled (the shell said why).</summary>
    bool Rename(string path, string newName);

    /// <summary>
    /// Deletes to the Recycle Bin (an entry that cannot be recycled gets a warning instead of vanishing) or permanently,
    /// asking first when <paramref name="confirm"/>; false when anything failed or was cancelled.
    /// </summary>
    bool Delete(IReadOnlyList<string> paths, bool permanent, bool confirm);

    /// <summary>A copy or move of the Windows engine; <paramref name="renamed"/> are the entries it gave a new name.</summary>
    bool Transfer(TransferKind kind, IReadOnlyList<string> sources, string targetDirectory, out IReadOnlyList<(string OldPath, string NewPath)> renamed);
}

/// <summary>
/// The File Actions (GLOSSARY) of a window, for commands, drops, Copilot and the Inbox sort alike: rename, delete, new
/// folder or file, copy and move, and their undo. Each checks first (a valid name, the entries still there, the name
/// free) and refuses before anything changes, runs through <paramref name="shell"/> or the queue, and records in
/// <paramref name="history"/> what undoes it, or nothing when nothing can: a refusal, a run Windows aborted before it
/// changed anything, a permanent delete. Whether a
/// command runs in the active Tab at all is the Command gate's to decide, not checked again here.
/// </summary>
public sealed class FileActions(IFileShell shell, UndoHistory history, Transfers transfers)
{
    public const string QueueBusy = "Wait until the running copy or move has finished";

    private IUndoTarget Disk => shell.Disk;

    /// <summary>Renames <paramref name="path"/> to <paramref name="newName"/> in its folder; a change of case only is a rename too.</summary>
    public FileActionResult Rename(string path, string newName)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(newName);
        if (string.Equals(UndoEntry.Name(path), newName, StringComparison.Ordinal)) return FileActionResult.Done([path]);
        if (WinPath.ValidateFileName(newName) is { } bad) return FileActionResult.Refuse(bad);
        if (!Exists(path)) return Missing(path);
        var target = Path.Combine(Path.GetDirectoryName(path)!, newName);
        if (Exists(target) && !UndoEntry.SamePath(path, target)) return Taken(target);
        if (!shell.Rename(path, newName)) return FileActionResult.Abort([]);
        history.Record(UndoEntry.Rename(path, target));
        return FileActionResult.Done([target]);
    }

    /// <summary>
    /// Runs a Batch Rename in <paramref name="folder"/>. When a step fails, the steps before it are rolled back; what cannot
    /// be rolled back stays undoable, so the original names are never lost.
    /// </summary>
    public FileActionResult RenameAll(string folder, RenamePlan plan)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(plan);
        string PathOf(string name) => Path.Combine(folder, name);
        var done = new List<RenameStep>();
        try
        {
            foreach (var step in plan.Steps(name => Exists(PathOf(name))))
            {
                Disk.Move(PathOf(step.From), PathOf(step.To));
                done.Add(step);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var stuck = BatchRename.RollBack(done, step => Disk.Move(PathOf(step.To), PathOf(step.From)));
            if (stuck.Count == 0) return FileActionResult.Fail($"Rename failed: {ex.Message} (changes were rolled back)");
            history.Record(UndoEntry.BatchRename(folder, stuck, stuck.Count));
            return FileActionResult.Fail($"Rename failed: {ex.Message} ({stuck.Count} {(stuck.Count == 1 ? "step" : "steps")} could not be fully rolled back; Undo restores them)");
        }

        var renamed = plan.Items.Where(i => i.IsChanged).Select(i => PathOf(i.NewName)).ToList();
        history.Record(UndoEntry.BatchRename(folder, done, renamed.Count));
        return FileActionResult.Done(renamed);
    }

    /// <summary>
    /// Deletes to the Recycle Bin. What really reached it is recorded, also when Windows stopped partway; an entry Windows
    /// deleted for good (e.g. on a drive without a Recycle Bin, after its warning) is not.
    /// </summary>
    public FileActionResult Recycle(IReadOnlyList<string> paths, bool confirm)
    {
        if (CheckEntries(paths) is { } problem) return problem;
        var since = Disk.UtcNow;
        var ok = shell.Delete(paths, permanent: false, confirm);
        history.Record(UndoEntry.Recycle(paths, since, Disk));
        return ok ? FileActionResult.Done(paths) : FileActionResult.Abort([.. paths.Where(p => !Exists(p))]);
    }

    /// <summary>Deletes for good; never recorded, since nothing can bring it back.</summary>
    public FileActionResult DeletePermanently(IReadOnlyList<string> paths, bool confirm)
    {
        if (CheckEntries(paths) is { } problem) return problem;
        return shell.Delete(paths, permanent: true, confirm) ? FileActionResult.Done(paths) : FileActionResult.Abort([.. paths.Where(p => !Exists(p))]);
    }

    /// <summary>Creates the folder <paramref name="name"/> in <paramref name="parent"/>; undo removes it while it is empty.</summary>
    public FileActionResult NewFolder(string parent, string name)
    {
        if (CheckNew(parent, name) is { } problem) return problem;
        var path = Path.Combine(parent, name);
        try
        {
            Disk.CreateFolder(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileActionResult.Fail(ex.Message);
        }

        history.Record(UndoEntry.NewFolder(path));
        return FileActionResult.Done([path]);
    }

    /// <summary>
    /// Creates the file <paramref name="name"/> in <paramref name="parent"/> and lets <paramref name="write"/> fill it (empty
    /// without); refused when the name is taken. Undo recycles it while it is unchanged.
    /// </summary>
    public Task<FileActionResult> NewFileAsync(string parent, string name, Action<Stream>? write = null) =>
        CheckNew(parent, name) is { } problem ? Task.FromResult(problem) : CreateFileAsync(parent, _ => name, keepBoth: false, write);

    /// <summary>
    /// A new file named by <paramref name="pickName"/> (given what is taken in <paramref name="parent"/>), such as a
    /// template's or a pasted Clip's: when another program takes that name meanwhile, the next keep-both name is tried.
    /// </summary>
    public Task<FileActionResult> NewFileAsync(string parent, Func<Func<string, bool>, string> pickName, Action<Stream>? write = null)
    {
        ArgumentNullException.ThrowIfNull(pickName);
        return Disk.DirectoryExists(parent) ? CreateFileAsync(parent, pickName, keepBoth: true, write) : Task.FromResult(MissingFolder(parent));
    }

    /// <summary>
    /// Copies or moves. The Pollux engine queues a Transfer (links are never followed, S-29), and the task ends with it;
    /// <paramref name="ask"/> answers its conflicts when the policy asks (keep both without). The Windows engine runs the
    /// shell's copy right here. Either way undo is recorded once it is done.
    /// </summary>
    public Task<FileActionResult> Transfer(TransferRequest request, TransferEngine engine, Func<TransferConflict, Task<ConflictDecision>>? ask = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (CheckTransfer(request) is { } problem) return Task.FromResult(problem);
        if (engine == TransferEngine.Windows) return Task.FromResult(ShellTransfer(request));

        var job = transfers.Enqueue(request, ask ?? KeepBothAlways, ended => history.Record(UndoEntry.Transfer(ended)));
        return WhenEnded([job]);
    }

    /// <summary>
    /// Several Transfers (Pollux engine) as one action, labelled <paramref name="label"/>: missing target folders are made
    /// first, and once every job has ended one undo entry takes all of them back and removes those folders again while
    /// they are empty. When the jobs did nothing, the folders are removed right away.
    /// </summary>
    public Task<FileActionResult> TransferAll(IReadOnlyList<TransferRequest> requests, string label, Func<TransferConflict, Task<ConflictDecision>>? ask = null)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentException.ThrowIfNullOrEmpty(label);
        if (requests.Count == 0) return Task.FromResult(FileActionResult.Refuse("Nothing to copy or move."));
        if (requests.SelectMany(r => r.Sources).FirstOrDefault(s => !Exists(s)) is { } missing) return Task.FromResult(Missing(missing));

        var created = new List<string>();
        try
        {
            foreach (var target in requests.Select(r => r.TargetDirectory).Distinct(StringComparer.OrdinalIgnoreCase)) created.AddRange(MakeFolder(target));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RemoveEmpty(created);
            return Task.FromResult(FileActionResult.Fail(ex.Message));
        }

        var jobs = new TransferJob[requests.Count];
        var queued = new TransferJob[requests.Count];
        var remaining = requests.Count;
        for (var i = 0; i < requests.Count; i++)
        {
            var index = i;
            queued[i] = transfers.Enqueue(requests[i], ask ?? KeepBothAlways, job =>
            {
                // The queue runs one job after another, so the last one to end sees all of them.
                jobs[index] = job;
                if (Interlocked.Decrement(ref remaining) > 0) return;
                var entry = UndoEntry.Combine(label, [.. jobs.Select(UndoEntry.Transfer)], created);
                if (entry is null) RemoveEmpty(created);
                history.Record(entry);
            });
        }

        return WhenEnded(queued);
    }

    /// <summary>
    /// The outcome of <paramref name="jobs"/> once the queue no longer counts them as busy, so an undo right after the
    /// awaited Transfer is not turned away.
    /// </summary>
    private static async Task<FileActionResult> WhenEnded(IReadOnlyList<TransferJob> jobs)
    {
        await Task.WhenAll(jobs.Select(j => j.Ended)).ConfigureAwait(false);
        return Outcome(jobs);
    }

    /// <summary>Undoes the newest File Action of any window; not while the queue still copies or moves.</summary>
    public UndoResult Undo() => transfers.IsBusy ? new(false, QueueBusy) : history.Undo(Disk);

    /// <summary>Redoes what <see cref="Undo"/> took back last; not while the queue still copies or moves.</summary>
    public UndoResult Redo() => transfers.IsBusy ? new(false, QueueBusy) : history.Redo(Disk);

    private static Task<ConflictDecision> KeepBothAlways(TransferConflict _) => Task.FromResult(new ConflictDecision(ConflictChoice.Rename, true));

    private FileActionResult ShellTransfer(TransferRequest request)
    {
        // Names taken before the shell ran: an entry that replaced or merged into one of them is not undoable.
        var before = request.Sources.Select(s => Path.Combine(request.TargetDirectory, UndoEntry.Name(s))).Where(Exists).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ok = shell.Transfer(request.Kind, request.Sources, request.TargetDirectory, out var renamed);
        history.Record(UndoEntry.ShellTransfer(request.Kind, request.Sources, request.TargetDirectory, renamed, before.Contains, Disk));
        var arrived = request.Sources.Select(s => UndoEntry.ShellTarget(s, request.TargetDirectory, renamed)).ToList();
        return ok ? FileActionResult.Done(arrived) : FileActionResult.Abort([.. arrived.Where(Exists)]);
    }

    /// <summary>Where each source of the jobs went (from their journals), and their problems as the error.</summary>
    private static FileActionResult Outcome(IReadOnlyList<TransferJob> jobs)
    {
        var arrived = new List<string>();
        var problems = new List<string>();
        foreach (var job in jobs)
        {
            var journal = job.Journal;
            foreach (var source in job.Request.Sources)
            {
                if (journal.FirstOrDefault(j => UndoEntry.SamePath(j.Source, Path.GetFullPath(source))) is { } step) arrived.Add(step.Target);
            }

            if (job.State == TransferState.Cancelled) problems.Add("Cancelled.");
            if (job.Error is { } error) problems.Add(error);
            problems.AddRange(job.Errors);
        }

        return problems.Count == 0 ? FileActionResult.Done(arrived) : FileActionResult.Fail(string.Join(Environment.NewLine, problems.Distinct()), arrived);
    }

    private async Task<FileActionResult> CreateFileAsync(string parent, Func<Func<string, bool>, string> pickName, bool keepBoth, Action<Stream>? write)
    {
        var lost = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var attempt = 0; ; attempt++)
        {
            var name = pickName(n => lost.Contains(n) || Exists(Path.Combine(parent, n)));
            if (WinPath.ValidateFileName(name) is { } bad) return FileActionResult.Refuse(bad);
            var path = Path.Combine(parent, name);
            try
            {
                await Task.Run(() => WriteNew(path, write)).ConfigureAwait(false);
            }
            catch (IOException) when (Exists(path) && keepBoth && attempt < 20)
            {
                lost.Add(name);
                continue;
            }
            catch (IOException) when (Exists(path) && !keepBoth)
            {
                return Taken(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return FileActionResult.Fail(ex.Message);
            }

            history.Record(UndoEntry.NewFile(path, Disk));
            return FileActionResult.Done([path]);
        }
    }

    /// <summary>Never overwrites (<see cref="FileMode.CreateNew"/>); a half-written file is removed again, a name someone else took is not ours to delete.</summary>
    private static void WriteNew(string path, Action<Stream>? write)
    {
        var created = false;
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created = true;
            write?.Invoke(stream);
        }
        catch
        {
            if (created) TryDelete(path);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Creates <paramref name="folder"/> with its missing parents; returns the folders it made, outermost first.</summary>
    private List<string> MakeFolder(string folder)
    {
        var missing = new List<string>();
        for (var f = folder; !string.IsNullOrEmpty(f) && !Disk.DirectoryExists(f); f = Path.GetDirectoryName(f)) missing.Insert(0, f);
        if (missing.Count > 0) Disk.CreateFolder(folder);
        return missing;
    }

    private void RemoveEmpty(IReadOnlyList<string> folders)
    {
        foreach (var folder in folders.Reverse())
        {
            try
            {
                if (Disk.IsEmptyFolder(folder)) Disk.RemoveFolder(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private FileActionResult? CheckEntries(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) return FileActionResult.Refuse("Nothing selected.");
        return paths.FirstOrDefault(p => !Exists(p)) is { } missing ? Missing(missing) : null;
    }

    private FileActionResult? CheckNew(string parent, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(parent);
        ArgumentNullException.ThrowIfNull(name);
        if (WinPath.ValidateFileName(name) is { } bad) return FileActionResult.Refuse(bad);
        if (!Disk.DirectoryExists(parent)) return MissingFolder(parent);
        var path = Path.Combine(parent, name);
        return Exists(path) ? Taken(path) : null;
    }

    private FileActionResult? CheckTransfer(TransferRequest request)
    {
        if (request.Sources.Count == 0) return FileActionResult.Refuse("Nothing selected.");
        if (request.Sources.FirstOrDefault(s => !Exists(s)) is { } missing) return Missing(missing);
        if (Disk.FileExists(request.TargetDirectory)) return FileActionResult.Refuse($"{request.TargetDirectory} is a file, not a folder.");
        return Disk.DirectoryExists(request.TargetDirectory) ? null : MissingFolder(request.TargetDirectory);
    }

    private bool Exists(string path) => Disk.FileExists(path) || Disk.DirectoryExists(path);

    private static FileActionResult Missing(string path) => FileActionResult.Refuse($"{path} does not exist.");

    private static FileActionResult MissingFolder(string path) => FileActionResult.Refuse($"The folder {path} does not exist.");

    private static FileActionResult Taken(string path) => FileActionResult.Refuse($"{path} exists already.");
}
