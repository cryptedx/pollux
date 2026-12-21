namespace Pollux.Core.Files;

/// <summary>Keyboard rules of the Filter box: what follows a text change, and when Backspace closes it.</summary>
public static class FilterKeys
{
    /// <summary>
    /// True if the first visible entry gets selected after the Filter text changed: the text is not empty and
    /// something matches, so Enter opens that entry at once.
    /// </summary>
    public static bool SelectsFirstMatch(string? filter, int visibleCount) => !string.IsNullOrEmpty(filter) && visibleCount > 0;

    /// <summary>True if Backspace closes the Filter: there is nothing left in it to delete.</summary>
    public static bool BackspaceCloses(string? filter) => string.IsNullOrEmpty(filter);
}
