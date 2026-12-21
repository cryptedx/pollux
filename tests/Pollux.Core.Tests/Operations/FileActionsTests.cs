using System.Text;
using Pollux.Core.Files;
using Pollux.Core.Operations;

namespace Pollux.Core.Tests.Operations;

/// <summary>File Actions over the fake shell: each checks, runs and records what undoes it (or why nothing can).</summary>
[TestClass]
public sealed class FileActionsTests
{
    private DirectoryInfo _root = null!;
    private FakeRecycleBin _bin = null!;
    private FakeFileShell _shell = null!;
    private UndoHistory _history = null!;
    private Transfers _transfers = null!;
    private FileActions _files = null!;

    private string Src => Path.Combine(_root.FullName, "src");
    private string Dst => Path.Combine(_root.FullName, "dst");

    [TestInitialize]
    public void Setup()
    {
        _root = Directory.CreateTempSubdirectory("pollux-file-actions-");
        _bin = new FakeRecycleBin(Path.Combine(_root.FullName, "$bin"));
        _shell = new FakeFileShell(_bin);
        _history = new UndoHistory();
        _transfers = new Transfers();
        _files = new FileActions(_shell, _history, _transfers);
        Directory.CreateDirectory(Path.Combine(Src, "folder"));
        Directory.CreateDirectory(Dst);
        File.WriteAllText(S("a.txt"), "aaa");
        File.WriteAllText(S("folder", "b.txt"), "bbbb");
    }

    [TestCleanup]
    public void Cleanup() => _root.Delete(true);

    private string S(params string[] parts) => Path.Combine([Src, .. parts]);
    private string D(params string[] parts) => Path.Combine([Dst, .. parts]);

    private void AssertUndoes(string label, Action undone, Action redone)
    {
        Assert.AreEqual(label, _history.UndoLabel);
        var undo = _files.Undo();
        Assert.IsTrue(undo.Ok, undo.Message);
        undone();
        var redo = _files.Redo();
        Assert.IsTrue(redo.Ok, redo.Message);
        redone();
    }

    private void AssertRefused(FileActionResult result, string error)
    {
        Assert.AreEqual(FileActionOutcome.Refused, result.Outcome);
        Assert.AreEqual(error, result.Error);
        Assert.IsEmpty(_shell.Calls, "a refusal never reaches the shell");
        Assert.IsFalse(_history.CanUndo, "a refusal records nothing");
    }

    // ---------------- rename ----------------

    [TestMethod]
    public void RenameRenamesAndIsUndone()
    {
        var result = _files.Rename(S("a.txt"), "c.txt");

        Assert.IsTrue(result.Ok);
        Assert.AreEqual(S("c.txt"), result.Paths.Single());
        AssertUndoes("Rename a.txt → c.txt", () => Assert.IsTrue(File.Exists(S("a.txt"))), () => Assert.IsTrue(File.Exists(S("c.txt"))));
    }

    [TestMethod]
    public void RenameRefusesAnInvalidOrTakenNameAndAMissingEntry()
    {
        AssertRefused(_files.Rename(S("a.txt"), @"sub\c.txt"), "Name contains invalid characters");
        AssertRefused(_files.Rename(S("a.txt"), "CON"), "Name is reserved by Windows");
        AssertRefused(_files.Rename(S("a.txt"), "folder"), $"{S("folder")} exists already.");
        AssertRefused(_files.Rename(S("gone.txt"), "c.txt"), $"{S("gone.txt")} does not exist.");
    }

    [TestMethod]
    public void RenameToTheSameNameDoesNothing()
    {
        var result = _files.Rename(S("a.txt"), "a.txt");

        Assert.IsTrue(result.Ok);
        Assert.IsEmpty(_shell.Calls);
        Assert.IsFalse(_history.CanUndo);
    }

    [TestMethod]
    public void RenameMayChangeOnlyTheCase()
    {
        _shell.Abort = true; // only whether the check lets it through to the shell is of interest here

        var result = _files.Rename(S("a.txt"), "A.txt");

        Assert.AreEqual(FileActionOutcome.Aborted, result.Outcome, result.Error);
        Assert.HasCount(1, _shell.Calls);
    }

    [TestMethod]
    public void ARenameWindowsAbortedRecordsNothing()
    {
        _shell.Abort = true;

        var result = _files.Rename(S("a.txt"), "c.txt");

        Assert.AreEqual(FileActionOutcome.Aborted, result.Outcome);
        Assert.AreEqual(FileActionResult.WindowsAborted, result.Error);
        Assert.IsFalse(_history.CanUndo);
    }

    [TestMethod]
    public void RenameAllRenamesTheBatchAsOneUndo()
    {
        File.WriteAllText(S("b.txt"), "b");
        var plan = BatchRename.Plan(
            [new RenameSource("a.txt", false), new RenameSource("b.txt", false)],
            new BatchRenameOptions(Template: "{name}-x{ext}"),
            KeepBoth.TakenIn(Src));

        var result = _files.RenameAll(Src, plan);

        Assert.IsTrue(result.Ok, result.Error);
        CollectionAssert.AreEquivalent(new[] { S("a-x.txt"), S("b-x.txt") }, result.Paths.ToArray());
        AssertUndoes("Rename 2 items", () => Assert.IsTrue(File.Exists(S("a.txt")) && File.Exists(S("b.txt"))), () => Assert.IsTrue(File.Exists(S("a-x.txt"))));
    }

    [TestMethod]
    public void RenameAllThatFailsMidwayRollsBackAndRecordsNothing()
    {
        File.WriteAllText(S("b.txt"), "b");
        var plan = BatchRename.Plan(
            [new RenameSource("a.txt", false), new RenameSource("b.txt", false)],
            new BatchRenameOptions(Template: "{name}-x{ext}"),
            KeepBoth.TakenIn(Src));
        File.Delete(S("b.txt"));

        var result = _files.RenameAll(Src, plan);

        Assert.AreEqual(FileActionOutcome.Failed, result.Outcome);
        StringAssert.StartsWith(result.Error, "Rename failed: ");
        StringAssert.EndsWith(result.Error, "(changes were rolled back)");
        Assert.IsTrue(File.Exists(S("a.txt")), "a.txt got its old name back");
        Assert.IsFalse(_history.CanUndo);
    }

    // ---------------- delete ----------------

    [TestMethod]
    public void RecycleIsUndoneFromTheRecycleBin()
    {
        var result = _files.Recycle([S("a.txt"), S("folder")], confirm: false);

        Assert.IsTrue(result.Ok);
        Assert.IsFalse(File.Exists(S("a.txt")));
        AssertUndoes("Delete 2 items", () => Assert.IsTrue(File.Exists(S("folder", "b.txt"))), () => Assert.IsFalse(Directory.Exists(S("folder"))));
    }

    [TestMethod]
    public void APartialRecycleRecordsWhatReachedTheRecycleBin()
    {
        _shell.Refuses.Add(S("folder"));

        var result = _files.Recycle([S("a.txt"), S("folder")], confirm: false);

        Assert.AreEqual(FileActionOutcome.Aborted, result.Outcome);
        CollectionAssert.AreEqual(new[] { S("a.txt") }, result.Paths.ToArray());
        Assert.AreEqual("Delete a.txt", _history.UndoLabel);
    }

    [TestMethod]
    public void RecycleRefusesWhenAnEntryIsGone()
    {
        AssertRefused(_files.Recycle([S("a.txt"), S("gone.txt")], confirm: false), $"{S("gone.txt")} does not exist.");
        AssertRefused(_files.Recycle([], confirm: false), "Nothing selected.");
    }

    [TestMethod]
    public void APermanentDeleteIsNeverRecorded()
    {
        var result = _files.DeletePermanently([S("a.txt")], confirm: false);

        Assert.IsTrue(result.Ok);
        Assert.IsFalse(File.Exists(S("a.txt")));
        Assert.IsFalse(_history.CanUndo);
        Assert.AreEqual(0, Directory.Exists(_bin.Folder) ? Directory.GetFiles(_bin.Folder).Length : 0);
    }

    // ---------------- new ----------------

    [TestMethod]
    public void ANewFolderIsRemovedOnUndo()
    {
        var result = _files.NewFolder(Src, "Invoices");

        Assert.IsTrue(result.Ok);
        Assert.AreEqual(S("Invoices"), result.Paths.Single());
        AssertUndoes("New folder Invoices", () => Assert.IsFalse(Directory.Exists(S("Invoices"))), () => Assert.IsTrue(Directory.Exists(S("Invoices"))));
    }

    [TestMethod]
    public void NewRefusesAnInvalidOrTakenNameAndAMissingParent()
    {
        AssertRefused(_files.NewFolder(Src, @"..\x"), "Name contains invalid characters");
        AssertRefused(_files.NewFolder(Src, "folder"), $"{S("folder")} exists already.");
        AssertRefused(_files.NewFolder(S("gone"), "x"), $"The folder {S("gone")} does not exist.");
    }

    [TestMethod]
    public async Task ANewFileIsWrittenAndRecycledOnUndo()
    {
        var result = await _files.NewFileAsync(Src, "notes.txt", s => s.Write("hi"u8));

        Assert.IsTrue(result.Ok, result.Error);
        Assert.AreEqual("hi", File.ReadAllText(S("notes.txt")));
        AssertUndoes("New file notes.txt", () => Assert.IsFalse(File.Exists(S("notes.txt"))), () => Assert.IsTrue(File.Exists(S("notes.txt"))));
    }

    [TestMethod]
    public async Task ANewFileWithATakenNameIsRefused()
    {
        var result = await _files.NewFileAsync(Src, "a.txt");

        AssertRefused(result, $"{S("a.txt")} exists already.");
        Assert.AreEqual("aaa", File.ReadAllText(S("a.txt")));
    }

    [TestMethod]
    public async Task ANewFileThatPicksItsNameKeepsBoth()
    {
        var result = await _files.NewFileAsync(Src, taken => KeepBoth.Numbered("a", ".txt", taken), s => s.Write(Encoding.UTF8.GetBytes("new")));

        Assert.IsTrue(result.Ok, result.Error);
        Assert.AreEqual(S("a (2).txt"), result.Paths.Single());
        Assert.AreEqual("aaa", File.ReadAllText(S("a.txt")));
        Assert.AreEqual("New file a (2).txt", _history.UndoLabel);
    }

    [TestMethod]
    public async Task ANewFileWhoseWritingFailsLeavesNothingAndRecordsNothing()
    {
        var result = await _files.NewFileAsync(Src, "x.bin", _ => throw new FileNotFoundException("The template is gone."));

        Assert.AreEqual(FileActionOutcome.Failed, result.Outcome);
        Assert.AreEqual("The template is gone.", result.Error);
        Assert.IsFalse(File.Exists(S("x.bin")));
        Assert.IsFalse(_history.CanUndo);
    }

    // ---------------- copy and move ----------------

    private static Task<ConflictDecision> NeverAsked(TransferConflict c) => throw new AssertFailedException("asked about " + c.TargetPath);

    [TestMethod]
    public async Task AQueuedCopyIsRecordedWhenItEnds()
    {
        var result = await _files.Transfer(new TransferRequest(TransferKind.Copy, [S("a.txt"), S("folder")], Dst), TransferEngine.Pollux, NeverAsked);

        Assert.IsTrue(result.Ok, result.Error);
        CollectionAssert.AreEqual(new[] { D("a.txt"), D("folder") }, result.Paths.ToArray());
        AssertUndoes("Copy 2 items → dst", () => Assert.IsFalse(File.Exists(D("a.txt"))), () => Assert.IsTrue(File.Exists(D("folder", "b.txt"))));
    }

    [TestMethod]
    public async Task AQueuedCopyThatKeepsBothReportsTheNewName()
    {
        File.WriteAllText(D("a.txt"), "old");

        var result = await _files.Transfer(new TransferRequest(TransferKind.Copy, [S("a.txt")], Dst, ConflictPolicy.Rename), TransferEngine.Pollux);

        Assert.IsTrue(result.Ok, result.Error);
        Assert.AreEqual(D("a (2).txt"), result.Paths.Single());
        Assert.AreEqual("old", File.ReadAllText(D("a.txt")));
    }

    [TestMethod]
    public async Task AQueuedCopySkipsALinkAndSaysSo()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_root.FullName, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "s");
        try
        {
            Directory.CreateSymbolicLink(S("folder", "linked"), outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive("Symbolic links need Developer Mode or admin rights here: " + ex.Message);
        }

        var result = await _files.Transfer(new TransferRequest(TransferKind.Copy, [S("folder")], Dst, ConflictPolicy.Rename), TransferEngine.Pollux);

        Assert.AreEqual(FileActionOutcome.Failed, result.Outcome);
        StringAssert.Contains(result.Error, "it is a link");
        CollectionAssert.AreEqual(new[] { D("folder") }, result.Paths.ToArray());
        Assert.IsFalse(Directory.Exists(D("folder", "linked")));
        Assert.IsTrue(File.Exists(D("folder", "b.txt")));
    }

    [TestMethod]
    public async Task ACopyOfTheWindowsEngineIsRecordedAfterwards()
    {
        File.WriteAllText(D("a.txt"), "old");

        var result = await _files.Transfer(new TransferRequest(TransferKind.Copy, [S("a.txt")], Dst), TransferEngine.Windows);

        Assert.IsTrue(result.Ok, result.Error);
        Assert.AreEqual(D("a (2).txt"), result.Paths.Single());
        AssertUndoes("Copy a.txt → dst", () => Assert.IsFalse(File.Exists(D("a (2).txt"))), () => Assert.IsTrue(File.Exists(D("a (2).txt"))));
        Assert.AreEqual("old", File.ReadAllText(D("a.txt")));
    }

    [TestMethod]
    public async Task ATransferRefusesAMissingSourceOrTarget()
    {
        AssertRefused(await _files.Transfer(new TransferRequest(TransferKind.Copy, [S("gone.txt")], Dst), TransferEngine.Pollux), $"{S("gone.txt")} does not exist.");
        AssertRefused(await _files.Transfer(new TransferRequest(TransferKind.Move, [S("folder")], S("a.txt")), TransferEngine.Windows), $"{S("a.txt")} is a file, not a folder.");
        AssertRefused(await _files.Transfer(new TransferRequest(TransferKind.Move, [S("a.txt")], D("gone")), TransferEngine.Pollux), $"The folder {D("gone")} does not exist.");
    }

    [TestMethod]
    public async Task TransferAllIsOneUndoThatAlsoRemovesTheFoldersItCreated()
    {
        File.WriteAllText(S("c.png"), "png");
        var sorted = Path.Combine(Dst, "Inbox");
        var requests = new[]
        {
            new TransferRequest(TransferKind.Move, [S("a.txt")], Path.Combine(sorted, "Documents"), ConflictPolicy.Rename),
            new TransferRequest(TransferKind.Move, [S("c.png")], Path.Combine(sorted, "Images"), ConflictPolicy.Rename),
        };

        var result = await _files.TransferAll(requests, "Sort Inbox");

        Assert.IsTrue(result.Ok, result.Error);
        CollectionAssert.AreEqual(new[] { Path.Combine(sorted, "Documents", "a.txt"), Path.Combine(sorted, "Images", "c.png") }, result.Paths.ToArray());
        Assert.AreEqual("Sort Inbox", _history.UndoLabel);
        var undo = _files.Undo();
        Assert.IsTrue(undo.Ok, undo.Message);
        Assert.IsTrue(File.Exists(S("a.txt")) && File.Exists(S("c.png")));
        Assert.IsFalse(Directory.Exists(sorted), "the folders the sort created are gone again");
        Assert.IsFalse(_history.CanUndo);
    }

    [TestMethod]
    public async Task TransferAllWhoseJobsWereCancelledLeavesNoFoldersBehind()
    {
        File.WriteAllText(D("a.txt"), "old");
        var answer = new TaskCompletionSource<ConflictDecision>();
        var blocker = _files.Transfer(new TransferRequest(TransferKind.Copy, [S("a.txt")], Dst), TransferEngine.Pollux, _ => answer.Task);
        await WaitUntilPaused();
        var sorted = Path.Combine(Dst, "Inbox");

        var sort = _files.TransferAll([new TransferRequest(TransferKind.Move, [S("a.txt")], Path.Combine(sorted, "Documents"), ConflictPolicy.Rename)], "Sort Inbox");
        Assert.IsTrue(Directory.Exists(Path.Combine(sorted, "Documents")), "the targets are made before the jobs are queued");
        _transfers.Jobs[^1].Cancel();
        answer.SetResult(new ConflictDecision(ConflictChoice.Skip, false));
        await blocker;
        var result = await sort;

        Assert.AreEqual(FileActionOutcome.Failed, result.Outcome);
        Assert.AreEqual("Cancelled.", result.Error);
        Assert.IsFalse(Directory.Exists(sorted));
        Assert.IsFalse(_history.CanUndo);
    }

    private async Task WaitUntilPaused()
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while ((_transfers.Jobs is not [var first, ..] || first.State != TransferState.Paused) && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.AreEqual(TransferState.Paused, _transfers.Jobs[0].State, "the first job waits for its conflict answer");
    }

    [TestMethod]
    public async Task UndoWaitsUntilTheQueueIsIdle()
    {
        File.WriteAllText(D("a.txt"), "old");
        var answer = new TaskCompletionSource<ConflictDecision>();
        _history.Record(UndoEntry.NewFolder(S("folder")));

        var running = _files.Transfer(new TransferRequest(TransferKind.Copy, [S("a.txt")], Dst), TransferEngine.Pollux, _ => answer.Task);
        await WaitUntilPaused();

        Assert.AreEqual(new UndoResult(false, FileActions.QueueBusy), _files.Undo());
        answer.SetResult(new ConflictDecision(ConflictChoice.Skip, false));
        await running;
        Assert.AreEqual("New folder folder", _history.UndoLabel, "a copy that skipped everything did nothing to undo");
    }
}
