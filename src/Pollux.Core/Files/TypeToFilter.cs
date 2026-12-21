namespace Pollux.Core.Files;

/// <summary>
/// What a key typed in a folder's file list does (files.typeToFilter): "typeAhead" selects the next match
/// (<see cref="TypeAheadMatcher"/>), "filter" opens the Filter with the key in it. Any other value means "typeAhead".
/// </summary>
public static class TypeToFilter
{
    public const string TypeAhead = "typeAhead";
    public const string Filter = "filter";

    /// <summary>
    /// True if <paramref name="c"/> opens the Filter: in "filter" mode, for letters and digits, outside Home and
    /// while no Folder Search is active. Otherwise the key stays type-ahead.
    /// </summary>
    public static bool OpensFilter(string? setting, char c, bool isHome, bool isSearchActive) =>
        string.Equals(setting, Filter, StringComparison.OrdinalIgnoreCase) && char.IsLetterOrDigit(c) && !isHome && !isSearchActive;
}
