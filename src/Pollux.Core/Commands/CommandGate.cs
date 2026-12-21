using Pollux.Core.Copilot;
using Pollux.Core.Navigation;
using Pollux.Core.Operations;

namespace Pollux.Core.Commands;

/// <summary>Where a command runs; every catalog entry names one (<see cref="CommandDefinition.Scope"/>).</summary>
public enum CommandScope
{
    /// <summary>Everywhere: views, navigation, Tabs, Panes, the app.</summary>
    Anywhere,

    /// <summary>Selects, filters or previews the listed entries: every location with a listing, the Recycle Bin included.</summary>
    Selection,

    /// <summary>Reads the listed entries or hands them on (open, copy path, properties): every listing but the Recycle Bin.</summary>
    Entries,

    /// <summary>Copies the selection out: a folder, or a Virtual Location that can copy out; never a whole drive or share.</summary>
    CopyOut,

    /// <summary>Changes the location or its entries: only a folder on disk.</summary>
    Changes,

    /// <summary>Needs a folder on disk (search, Space Map, links, a terminal or VS Code there), without changing it.</summary>
    Folder,

    /// <summary>Only while the Recycle Bin is shown (restore, delete permanently).</summary>
    RecycleBin,
}

/// <summary>What <see cref="CommandGate"/> sees of the active Pane.</summary>
/// <param name="Kind">The kind of the active Tab's location.</param>
/// <param name="SearchResults">A Folder Search shows its results in place of the listing.</param>
/// <param name="Selected">The selected paths.</param>
/// <param name="CopilotAvailable">Copilot is switched on and may run here (<see cref="CopilotAvailability"/>).</param>
public sealed record CommandSituation(LocationKind Kind, bool SearchResults, IReadOnlyList<string> Selected, bool CopilotAvailable);

/// <summary>The gate's answer: run <see cref="Id"/>, or refuse with the toast <see cref="Refusal"/> (null refuses silently).</summary>
public readonly record struct CommandDecision(string? Id, string? Refusal)
{
    public bool Runs => Id is not null;
}

/// <summary>
/// Whether a command runs in the active Tab, for every way a command id arrives (keys, Command Palette, menus, context
/// menus, --command). In this order: an unknown id is refused; a Copilot command needs Copilot; the Recycle Bin swaps in
/// its own command (Delete deletes permanently); the command's <see cref="CommandScope"/> must allow the location;
/// some commands refuse Folder Search results; copying out never takes a whole drive or share.
/// </summary>
public static class CommandGate
{
    public const string ReadOnly = "Read-only location";
    public const string Unavailable = "Not available in this location";
    public const string NotOnHome = "Not available on Home";
    public const string NotInRecycleBin = "Not available in the Recycle Bin";
    public const string OnlyInRecycleBin = "Only in the Recycle Bin";
    public const string NotOnSearchResults = "Not available for search results";
    public const string WholeVolume = "Drives and shares are not copied or moved whole; create a shortcut instead";

    private static readonly Dictionary<string, CommandDefinition> Catalog = CommandCatalog.All.ToDictionary(c => c.Id, StringComparer.Ordinal);

    public static CommandDecision Decide(string commandId, CommandSituation situation)
    {
        ArgumentNullException.ThrowIfNull(commandId);
        ArgumentNullException.ThrowIfNull(situation);
        if (Definition(commandId) is not { } command) return Refuse("Unknown command: " + commandId);
        if (!CopilotAvailability.AllowsCommand(commandId, situation.CopilotAvailable)) return Refuse(null);

        if (situation.Kind == LocationKind.RecycleBin && command.InRecycleBin is { } swapped)
        {
            commandId = swapped;
            command = Catalog[swapped];
        }

        if (Refusal(command.Scope, situation.Kind) is { } refusal) return Refuse(refusal);
        if (situation.SearchResults && !command.RunsOnSearchResults) return Refuse(NotOnSearchResults);
        if (command.Scope == CommandScope.CopyOut && situation.Selected.Any(DropDecision.IsVolumeRoot)) return Refuse(WholeVolume);
        return new(commandId, null);
    }

    /// <summary>Whether <paramref name="commandId"/> runs: context menus leave out what it refuses.</summary>
    public static bool Allows(string commandId, CommandSituation situation) => Decide(commandId, situation).Runs;

    /// <summary>The catalog entry, or one made up for an id with a parameter (a workspace, a Bookmark number, a selection action).</summary>
    private static CommandDefinition? Definition(string id)
    {
        if (Catalog.TryGetValue(id, out var command)) return command;
        return CommandRegistry.Parse(id).Kind switch
        {
            CommandKind.OpenWorkspace or CommandKind.GoToBookmark => new(id, id, CommandScope.Anywhere),
            CommandKind.SelectionAction => new(id, id, CommandScope.Folder),
            _ => null,
        };
    }

    private static string? Refusal(CommandScope scope, LocationKind kind)
    {
        var access = Locations.Access(kind);
        return scope switch
        {
            CommandScope.Anywhere => null,
            CommandScope.RecycleBin => kind == LocationKind.RecycleBin ? null : OnlyInRecycleBin,
            _ when kind == LocationKind.Home => NotOnHome,
            CommandScope.Selection => null,
            _ when kind == LocationKind.RecycleBin => NotInRecycleBin,
            CommandScope.Entries => null,
            CommandScope.CopyOut => access.CanCopyOut ? null : ReadOnly,
            CommandScope.Changes => access.CanModify ? null : ReadOnly,
            CommandScope.Folder => access.IsFileSystem ? null : Unavailable,
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, null),
        };
    }

    private static CommandDecision Refuse(string? text) => new(null, text);
}
