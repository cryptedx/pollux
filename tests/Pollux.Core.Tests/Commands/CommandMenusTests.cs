using Pollux.Core.Commands;
using Pollux.Core.Copilot;
using Pollux.Core.Settings;

namespace Pollux.Core.Tests.Commands;

[TestClass]
public sealed class CommandMenusTests
{
    private static readonly IReadOnlyList<CommandDefinition> AllCommands = CommandRegistry.Commands(new CopilotSettings(), copilotAvailable: true);

    private static List<string> MenuIds() => CommandMenus.All.SelectMany(m => CommandMenus.Flatten(m.Items)).ToList();

    [TestMethod]
    public void EveryCommandIsInAMenuOrLeftOutOnPurpose()
    {
        var listed = MenuIds().ToHashSet();

        // The selection actions come and go with the prompt templates; the Copilot Actions submenu lists them all.
        var missing = AllCommands.Select(c => c.Id)
            .Where(id => CommandRegistry.Parse(id).Kind != CommandKind.SelectionAction && !listed.Contains(id) && !CommandMenus.Unlisted.Contains(id))
            .ToList();

        Assert.AreEqual("", string.Join(", ", missing), "add new commands to CommandMenus.All or CommandMenus.Unlisted");
    }

    [TestMethod]
    public void MenusNameOnlyKnownCommandsAndEachOnce()
    {
        var known = CommandRegistry.Commands(new CopilotSettings(), copilotAvailable: true).Select(c => c.Id).ToHashSet();
        var ids = MenuIds();

        Assert.AreEqual("", string.Join(", ", ids.Where(id => !known.Contains(id))), "unknown command ids");
        Assert.AreEqual("", string.Join(", ", ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key)), "listed twice");
        Assert.AreEqual("", string.Join(", ", ids.Where(CommandMenus.Unlisted.Contains)), "both listed and unlisted");
    }

    [TestMethod]
    public void LabelsDropTheCategoryUnlessTheyWouldLoseTheirMeaning()
    {
        string Label(string id) => CommandMenus.Label(AllCommands.Single(c => c.Id == id));

        Assert.AreEqual("New Folder", Label("file.newFolder"));
        Assert.AreEqual("Show Command Palette", Label("palette.show"));
        Assert.AreEqual("Toggle Copilot Panel", Label("copilot.togglePanel"));
        Assert.AreEqual("Clear Recent Locations", Label("recent.clear"));
    }

    [TestMethod]
    public void WithoutCopilotItsCommandsAndEmptySubmenusAreLeftOut()
    {
        var menus = CommandMenus.For(CommandRegistry.Commands(new CopilotSettings(), copilotAvailable: false));
        var tools = menus.Single(m => m.Title == "Tools");
        var ids = menus.SelectMany(m => CommandMenus.Flatten(m.Items)).ToList();

        CollectionAssert.DoesNotContain(ids, "copilot.togglePanel");
        Assert.IsFalse(tools.Items.Any(n => n.Text == "Copilot Actions"));
    }

    [TestMethod]
    public void SelectionActionsFillTheCopilotActionsSubmenu()
    {
        var copilot = SettingsStore.Parse("""
            { "copilot": { "enabled": true, "promptTemplates": [ { "name": "Find bugs", "prompt": "Look for bugs." } ] } }
            """).Settings.Copilot;

        var tools = CommandMenus.For(CommandRegistry.Commands(copilot, copilotAvailable: true)).Single(m => m.Title == "Tools");
        var actions = tools.Items.Single(n => n.Text == "Copilot Actions").Children!;

        Assert.IsTrue(actions.Any(n => n.Kind == MenuNodeKind.Command && n.Text == "Find bugs"));
    }

    [TestMethod]
    public void SeparatorsNeverLeadTrailOrDouble()
    {
        // Only "file.open" is available: the File menu would otherwise start and end with separators.
        var menus = CommandMenus.For([AllCommands.Single(c => c.Id == "file.open"), AllCommands.Single(c => c.Id == "file.rename")]);

        var file = menus.Single(m => m.Title == "File");
        Assert.AreEqual(3, file.Items.Count);
        Assert.AreEqual(MenuNodeKind.Separator, file.Items[1].Kind);
        Assert.IsTrue(menus.Single(m => m.Title == "Help").Items.Count == 0);
    }

    [TestMethod]
    public void GroupsFollowTheMenusAndSkipEmptyOnes()
    {
        var menus = CommandMenus.For([AllCommands.Single(c => c.Id == "nav.back"), AllCommands.Single(c => c.Id == "view.sortSize"), AllCommands.Single(c => c.Id == "view.details")]);

        var groups = CommandMenus.Groups(menus).Select(g => $"{g.Title}: {string.Join(" ", g.CommandIds)}").ToList();

        CollectionAssert.AreEqual(new[] { "View: view.details view.sortSize", "Go: nav.back" }, groups);
    }
}
