using System.Globalization;
using Pollux.Core.Files;

namespace Pollux.Core.Recycle;

/// <summary>
/// The Recycle Bin's own commands and their confirmations. Which commands run while it is shown is
/// <see cref="Commands.CommandGate"/>'s call: its entries can only be selected, restored or deleted for good.
/// </summary>
public static class RecycleBinCommands
{
    public const string Restore = "recycle.restore";
    public const string DeletePermanent = "recycle.deletePermanent";
    public const string Empty = "recycle.empty";

    /// <summary>The confirmation before deleting the selected entries (by name) permanently.</summary>
    public static string DeleteQuestion(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var what = names.Count == 1 ? $"\"{names[0]}\"" : string.Create(CultureInfo.InvariantCulture, $"these {names.Count} items");
        return $"Permanently delete {what}? This cannot be undone.";
    }

    /// <summary>The confirmation before emptying the Recycle Bin; <paramref name="count"/> is null when Windows could not tell.</summary>
    public static string EmptyQuestion(long? count, long bytes) => count is { } n
        ? $"Permanently delete {Items(n)} ({Format.Size(bytes)}) in the Recycle Bin? This cannot be undone."
        : "Permanently delete everything in the Recycle Bin? This cannot be undone.";

    /// <summary>"1 item", "3 items".</summary>
    public static string Items(long count) => string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "item" : "items")}");
}
