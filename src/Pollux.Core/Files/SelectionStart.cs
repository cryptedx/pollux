namespace Pollux.Core.Files;

/// <summary>Where Up/Down start the selection in a list with nothing selected: Down at the first entry, Up at the last.</summary>
public static class SelectionStart
{
    /// <summary>The index to select in a list of <paramref name="count"/> entries, or -1 if it is empty.</summary>
    public static int Index(int count, bool down) => count == 0 ? -1 : down ? 0 : count - 1;
}
