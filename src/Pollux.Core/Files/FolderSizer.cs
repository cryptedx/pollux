namespace Pollux.Core.Files;

/// <summary>Computes the total size of folders: recursive, never entering Links (no loops) and tolerating access denied.</summary>
public static class FolderSizer
{
    /// <summary>
    /// Bytes of all files below <paramref name="folder"/>. Links (junctions, symlinks) count nothing and are not entered;
    /// a folder that cannot be read counts as empty. Throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    public static long Measure(string folder, CancellationToken cancellationToken = default) =>
        Links.Walk(folder, cancellationToken: cancellationToken).Where(e => !e.IsLink && !e.Entry.IsDirectory).Sum(e => e.Entry.Size);

    /// <summary>
    /// Measures each folder (a few at a time) and reports it through <paramref name="onMeasured"/> as soon as it is done.
    /// <paramref name="onMeasured"/> is called from worker threads. Returns when all are done or cancelled (no exception).
    /// </summary>
    public static async Task MeasureAllAsync(
        IEnumerable<string> folders,
        Action<string, long> onMeasured,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await Parallel.ForEachAsync(
                folders,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
                (folder, ct) =>
                {
                    var size = Measure(folder, ct);
                    onMeasured(folder, size);
                    return ValueTask.CompletedTask;
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled on navigation.
        }
    }
}
