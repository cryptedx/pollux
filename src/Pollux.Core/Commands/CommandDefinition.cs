namespace Pollux.Core.Commands;

/// <summary>
/// A named action. <paramref name="Scope"/> says in which locations it runs (<see cref="CommandGate"/>).
/// <paramref name="When"/> is a context key, optionally negated with "!". <paramref name="InRecycleBin"/> is the command
/// that runs instead while the Recycle Bin is shown; <paramref name="RunsOnSearchResults"/> false refuses it while a
/// Folder Search shows its results (they come from many folders).
/// </summary>
public sealed record CommandDefinition(
    string Id,
    string Title,
    CommandScope Scope,
    string? DefaultKey = null,
    string? When = null,
    bool ShowInPalette = true,
    string? InRecycleBin = null,
    bool RunsOnSearchResults = true);

public sealed record KeybindingEntry(string Key, string Command, string? When = null);

/// <summary>The set of context keys that are currently true, e.g. "filterFocused".</summary>
public sealed class Context
{
    private readonly HashSet<string> _keys;

    private Context(IEnumerable<string> keys) => _keys = new HashSet<string>(keys, StringComparer.Ordinal);

    public static Context Empty { get; } = new([]);

    public static Context Of(params string[] keys) => new(keys);

    public bool Matches(string? when)
    {
        if (string.IsNullOrEmpty(when))
        {
            return true;
        }

        return when.StartsWith('!') ? !_keys.Contains(when[1..]) : _keys.Contains(when);
    }
}
