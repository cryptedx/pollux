namespace Pollux.Core.Copilot.Guards;

/// <summary>What kind of action Copilot wants to take.</summary>
public enum ToolKind
{
    /// <summary>A shell command (PowerShell, cmd or POSIX shell).</summary>
    Shell,
    /// <summary>Reading files or folders.</summary>
    Read,
    /// <summary>Creating, changing, moving or deleting files or folders.</summary>
    Write,
    /// <summary>Fetching a URL (e.g. the CLI's web_fetch tool).</summary>
    Url,
    /// <summary>Anything else (e.g. Pollux tools that only navigate or select).</summary>
    Other,
}

public enum GuardDecision { Allow, Ask, Deny }

/// <summary>The Guard Rules' answer to a tool request, with the reason shown to the user and written to the action log.</summary>
public sealed record GuardVerdict(GuardDecision Decision, string Reason)
{
    public static GuardVerdict Allowed { get; } = new(GuardDecision.Allow, "");

    /// <summary>Every single reason (<see cref="Reason"/> joins them for display).</summary>
    public IReadOnlyList<string> Reasons { get; init; } = Reason.Length == 0 ? [] : [Reason];

    /// <summary>A verdict with several reasons.</summary>
    public static GuardVerdict Of(GuardDecision decision, IReadOnlyList<string> reasons) =>
        new(decision, string.Join("; ", reasons)) { Reasons = [.. reasons] };
}

/// <summary>
/// One tool call as the checkpoints see it: kind, full command text, paths and URLs for the Guard Rules, and whether it
/// can change something for Plan mode.
/// </summary>
public sealed record ToolRequest(ToolKind Kind, string? Command, IReadOnlyList<string> Paths, IReadOnlyList<string> Urls)
{
    /// <summary>
    /// The call can change something (files, Pollux's Panes, whatever an unknown tool touches), so Plan mode refuses it;
    /// the Guard Rules do not read this. Unless set, every kind but <see cref="ToolKind.Read"/> and <see cref="ToolKind.Url"/>
    /// can (fail closed).
    /// </summary>
    public bool Changes { get; init; } = Kind is not (ToolKind.Read or ToolKind.Url);

    /// <summary>The request reads everything below its folders (a recursive search such as the CLI's grep and glob tools).</summary>
    public bool Recursive { get; init; }

    /// <summary>
    /// The request opens its location in a Pollux Pane (pollux_navigate): Pollux itself lists the folder, so a network
    /// location asks (the listing would authenticate to the host, SECURITY.md S-06).
    /// </summary>
    public bool Navigates { get; init; }

    /// <summary>The tool's name, for a request of kind <see cref="ToolKind.Other"/> (no path or URL tells two such tools apart); null otherwise.</summary>
    public string? Tool { get; init; }

    public static ToolRequest Shell(string command) => new(ToolKind.Shell, command, [], []);
    public static ToolRequest Read(params string[] paths) => new(ToolKind.Read, null, paths, []);
    public static ToolRequest Write(params string[] paths) => new(ToolKind.Write, null, paths, []);
    public static ToolRequest Url(params string[] urls) => new(ToolKind.Url, null, [], urls);
    /// <summary>Opening <paramref name="location"/> (a folder path) in a Pollux Pane: a read of it that changes the Pane.</summary>
    public static ToolRequest Navigate(string location) => new(ToolKind.Read, null, [location], []) { Navigates = true, Changes = true };

    public static ToolRequest Other() => new(ToolKind.Other, null, [], []);
}

/// <summary>
/// The Chat state a request is judged in. <paramref name="Environment"/> resolves USERPROFILE, APPDATA and LOCALAPPDATA
/// (and any %VAR% in paths); relative paths are resolved against the Working Folder.
/// </summary>
public sealed record GuardContext(string WorkingFolder, bool Tainted, Func<string, string?> Environment);
