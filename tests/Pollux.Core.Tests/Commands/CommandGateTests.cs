using Pollux.Core.Commands;
using Pollux.Core.Navigation;
using Pollux.Core.Recycle;
using Pollux.Core.Settings;
using static Pollux.Core.Commands.CommandGate;

namespace Pollux.Core.Tests.Commands;

[TestClass]
public sealed class CommandGateTests
{
    private static readonly LocationKind[] Kinds =
        [LocationKind.Folder, LocationKind.Home, LocationKind.Zip, LocationKind.Server, LocationKind.Shell, LocationKind.RecycleBin];

    // One command per scope, and what it gets in each of Kinds (null: it runs).
    private static readonly (CommandScope Scope, string Id, string?[] Refusals)[] Matrix =
    [
        (CommandScope.Anywhere, "view.refresh", [null, null, null, null, null, null]),
        (CommandScope.Selection, "file.selectAll", [null, NotOnHome, null, null, null, null]),
        (CommandScope.Entries, "file.copyPath", [null, NotOnHome, null, null, null, NotInRecycleBin]),
        (CommandScope.CopyOut, "file.copy", [null, NotOnHome, null, ReadOnly, null, NotInRecycleBin]),
        (CommandScope.Changes, "file.rename", [null, NotOnHome, ReadOnly, ReadOnly, ReadOnly, NotInRecycleBin]),
        (CommandScope.Folder, "search.inFolder", [null, NotOnHome, Unavailable, Unavailable, Unavailable, NotInRecycleBin]),
        (CommandScope.RecycleBin, RecycleBinCommands.Restore, [OnlyInRecycleBin, OnlyInRecycleBin, OnlyInRecycleBin, OnlyInRecycleBin, OnlyInRecycleBin, null]),
    ];

    private static CommandSituation In(LocationKind kind, bool searchResults = false, string[]? selected = null, bool copilot = true) =>
        new(kind, searchResults, selected ?? [], copilot);

    [TestMethod]
    public void EachScopeRunsWhereItShould()
    {
        foreach (var (scope, id, refusals) in Matrix)
        {
            for (var i = 0; i < Kinds.Length; i++)
            {
                var decision = Decide(id, In(Kinds[i]));
                Assert.AreEqual(refusals[i], decision.Refusal, $"{scope} in {Kinds[i]}");
                Assert.AreEqual(refusals[i] is null, decision.Runs, $"{scope} in {Kinds[i]}");
            }
        }
    }

    [TestMethod]
    public void EveryCommandFollowsItsScopeAlone()
    {
        var representative = Matrix.ToDictionary(m => m.Scope, m => m.Id);
        var copilot = new CopilotSettings();
        foreach (var command in CommandRegistry.Commands(copilot, copilotAvailable: true).Where(c => c.InRecycleBin is null))
        {
            foreach (var kind in Kinds)
            {
                Assert.AreEqual(Decide(representative[command.Scope], In(kind)).Refusal, Decide(command.Id, In(kind)).Refusal, $"{command.Id} in {kind}");
            }
        }
    }

    [TestMethod]
    [DataRow("file.delete")]
    [DataRow("file.deletePermanent")]
    public void DeletingInTheRecycleBinIsForGood(string id)
    {
        Assert.AreEqual(new CommandDecision(RecycleBinCommands.DeletePermanent, null), Decide(id, In(LocationKind.RecycleBin)));
        Assert.AreEqual(new CommandDecision(id, null), Decide(id, In(LocationKind.Folder)));
        Assert.AreEqual(ReadOnly, Decide(id, In(LocationKind.Zip)).Refusal);
    }

    [TestMethod]
    [DataRow("file.open")]
    [DataRow("file.rename")]
    [DataRow("file.copy")]
    [DataRow("file.cut")]
    [DataRow("file.paste")]
    [DataRow("file.copyToOther")]
    [DataRow("file.moveToOther")]
    [DataRow("file.newFolder")]
    [DataRow("file.openWith")]
    [DataRow("file.properties")]
    [DataRow("file.copyPath")]
    [DataRow("file.shellMenu")]
    [DataRow("file.showInExplorer")]
    [DataRow("bookmark.addSelection")]
    [DataRow("integration.vscode")]
    [DataRow("integration.copilot")]
    [DataRow("copilot.action.explain")]
    public void FileCommandsAreRefusedInTheRecycleBin(string id) =>
        Assert.AreEqual(NotInRecycleBin, Decide(id, In(LocationKind.RecycleBin)).Refusal);

    [TestMethod]
    [DataRow("file.preview")]
    [DataRow("file.selectAll")]
    [DataRow("file.selectNone")]
    [DataRow("file.invertSelection")]
    [DataRow("file.selectByPattern")]
    [DataRow("file.deselectByPattern")]
    [DataRow("view.refresh")]
    [DataRow("nav.back")]
    [DataRow("tab.new")]
    [DataRow("tab.moveToNewWindow")]
    [DataRow("filter.show")]
    [DataRow(RecycleBinCommands.Restore)]
    [DataRow(RecycleBinCommands.DeletePermanent)]
    [DataRow(RecycleBinCommands.Empty)]
    public void LookingSelectingAndRecycleCommandsRunInTheRecycleBin(string id) =>
        Assert.AreEqual(new CommandDecision(id, null), Decide(id, In(LocationKind.RecycleBin)));

    [TestMethod]
    public void RestoreAndDeletePermanentlyNeedTheRecycleBinButEmptyDoesNot()
    {
        Assert.AreEqual(OnlyInRecycleBin, Decide(RecycleBinCommands.Restore, In(LocationKind.Folder)).Refusal);
        Assert.AreEqual(OnlyInRecycleBin, Decide(RecycleBinCommands.DeletePermanent, In(LocationKind.Home)).Refusal);
        Assert.IsTrue(Allows(RecycleBinCommands.Empty, In(LocationKind.Folder)));
    }

    [TestMethod]
    [DataRow("file.paste")]
    [DataRow("file.delete")]
    [DataRow("file.deletePermanent")]
    [DataRow("file.rename")]
    [DataRow("file.batchRename")]
    [DataRow("file.cut")]
    [DataRow("file.moveToOther")]
    [DataRow("file.newFolder")]
    [DataRow("file.newFile")]
    [DataRow("file.newFromTemplate")]
    [DataRow("file.createShortcut")]
    [DataRow("file.compress")]
    [DataRow("file.extract")]
    [DataRow("file.extractHere")]
    public void ChangesAreRefusedInEveryVirtualLocation(string id)
    {
        foreach (var kind in new[] { LocationKind.Zip, LocationKind.Server, LocationKind.Shell })
        {
            Assert.AreEqual(ReadOnly, Decide(id, In(kind)).Refusal, $"{id} in {kind}");
        }

        Assert.IsTrue(Allows(id, In(LocationKind.Folder)), id);
    }

    [TestMethod]
    public void CopyingOutFollowsTheLocation()
    {
        Assert.IsTrue(Allows("file.copy", In(LocationKind.Zip)));
        Assert.IsTrue(Allows("file.copyToOther", In(LocationKind.Shell)));
        Assert.AreEqual(ReadOnly, Decide("file.copyToOther", In(LocationKind.Server)).Refusal);
    }

    [TestMethod]
    public void FolderFeaturesAreUnavailableAndLookingAroundIsNot()
    {
        Assert.AreEqual(Unavailable, Decide("view.spaceMap", In(LocationKind.Zip)).Refusal);
        Assert.AreEqual(Unavailable, Decide("file.createSymlink", In(LocationKind.Shell)).Refusal);
        foreach (var id in new[] { "file.open", "file.preview", "file.copyPath", "file.selectAll", "nav.up", "view.refresh", "filter.show", "file.properties" })
        {
            Assert.IsTrue(Allows(id, In(LocationKind.Zip)), id);
        }
    }

    [TestMethod]
    public void HomeRunsOnlyWhatNeedsNoListing()
    {
        Assert.AreEqual(NotOnHome, Decide("view.spaceMap", In(LocationKind.Home)).Refusal);
        Assert.AreEqual(NotOnHome, Decide("file.paste", In(LocationKind.Home)).Refusal);
        foreach (var id in new[] { "nav.downloads", "tab.new", "palette.show", "view.toggleHidden", "snap.area", "terminal.open" })
        {
            Assert.IsTrue(Allows(id, In(LocationKind.Home)), id);
        }
    }

    [TestMethod]
    public void BatchRenameIsRefusedForSearchResultsAndRenameIsNot()
    {
        Assert.AreEqual(NotOnSearchResults, Decide("file.batchRename", In(LocationKind.Folder, searchResults: true)).Refusal);
        Assert.IsTrue(Allows("file.batchRename", In(LocationKind.Folder)));
        Assert.IsTrue(Allows("file.rename", In(LocationKind.Folder, searchResults: true)));
        Assert.IsTrue(Allows("file.delete", In(LocationKind.Folder, searchResults: true)));
    }

    [TestMethod]
    public void DrivesAndSharesAreNeverCopiedOutWhole()
    {
        foreach (var id in new[] { "file.copy", "file.copyToOther" })
        {
            Assert.AreEqual(WholeVolume, Decide(id, In(LocationKind.Shell, selected: [@"C:\"])).Refusal, id);
            Assert.AreEqual(WholeVolume, Decide(id, In(LocationKind.Folder, selected: [@"C:\a.txt", @"\\srv\share"])).Refusal, id);
            Assert.IsTrue(Allows(id, In(LocationKind.Folder, selected: [@"C:\a.txt", @"\\srv\share\x"])), id);
        }

        Assert.AreEqual(ReadOnly, Decide("file.cut", In(LocationKind.Shell, selected: [@"C:\"])).Refusal);
        Assert.IsTrue(Allows("file.createShortcut", In(LocationKind.Folder, selected: [@"C:\"])));
    }

    [TestMethod]
    [DataRow("nope.nothing")]
    [DataRow("workspace.autosave")]
    [DataRow("")]
    public void UnknownCommandsAreRefused(string id) =>
        Assert.AreEqual(new CommandDecision(null, "Unknown command: " + id), Decide(id, In(LocationKind.Folder)));

    [TestMethod]
    public void CopilotCommandsDoNothingWithoutCopilot()
    {
        Assert.AreEqual(new CommandDecision(null, null), Decide("copilot.togglePanel", In(LocationKind.Folder, copilot: false)));
        Assert.AreEqual(new CommandDecision(null, null), Decide("copilot.action.explain", In(LocationKind.Folder, copilot: false)));
        Assert.IsTrue(Allows("copilot.togglePanel", In(LocationKind.Home)));
    }

    [TestMethod]
    public void SelectionActionsNeedAFolder()
    {
        Assert.IsTrue(Allows("copilot.action.explain", In(LocationKind.Folder)));
        Assert.IsTrue(Allows("copilot.template.3", In(LocationKind.Folder)));
        Assert.AreEqual(Unavailable, Decide("copilot.action.explain", In(LocationKind.Zip)).Refusal);
        Assert.AreEqual(NotOnHome, Decide("copilot.template.0", In(LocationKind.Home)).Refusal);
    }

    [TestMethod]
    [DataRow("workspace.open:Work")]
    [DataRow("bookmark.go3")]
    [DataRow("bookmark.go12")]
    public void WorkspacesAndBookmarksOpenFromAnywhere(string id)
    {
        foreach (var kind in Kinds)
        {
            Assert.AreEqual(new CommandDecision(id, null), Decide(id, In(kind)), $"{id} in {kind}");
        }
    }
}
