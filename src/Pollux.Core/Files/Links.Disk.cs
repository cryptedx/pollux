using System.IO.Enumeration;
using Pollux.Core.Navigation;

namespace Pollux.Core.Files;

/// <summary>A Link found on disk: a junction or symbolic link, to a folder or a file.</summary>
/// <param name="Target">
/// Where it points as stored in the link, without a device prefix; a relative target stays relative to the link's
/// folder. Null when it cannot be read: such an entry still counts as a Link (fail closed).
/// </param>
public sealed record Link(string? Target);

/// <summary>An entry found by <see cref="Links.Walk(string, Func{FileEntry, bool}?, Action{string, Exception}?, CancellationToken)"/>.</summary>
/// <param name="Entry">The entry as a listing shows it.</param>
/// <param name="RelativePath">Its path below the walked folder, with this platform's separator.</param>
/// <param name="Link">Set when the entry is a Link: it is listed, but a walk never enters it.</param>
public readonly record struct WalkEntry(FileEntry Entry, string RelativePath, Link? Link)
{
    public bool IsLink => Link is not null;
}

/// <summary>The few file system reads the link rules need: the disk, or a tree in memory in tests.</summary>
internal interface IFileTree
{
    /// <summary>The entries of one folder; throws (IOException, UnauthorizedAccessException) when it cannot be read.</summary>
    IEnumerable<FileEntry> List(string folder);

    /// <summary>The attributes of <paramref name="path"/>, or null when nothing is there; throws when they cannot be read.</summary>
    FileAttributes? Attributes(string path);

    /// <summary>
    /// The target stored in the reparse point at <paramref name="path"/>, as written there; null when the reparse point
    /// is no link (a cloud placeholder, a deduplicated file). Throws when it cannot be read.
    /// </summary>
    string? LinkTarget(string path, bool isDirectory);
}

/// <summary>The real file system.</summary>
internal sealed class DiskTree : IFileTree
{
    public static DiskTree Instance { get; } = new();

    // Unreadable folders throw, so a walk can report them.
    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public IEnumerable<FileEntry> List(string folder) => new FileSystemEnumerable<FileEntry>(folder, DirectoryReader.Transform, Options);

    public FileAttributes? Attributes(string path)
    {
        var attributes = new FileInfo(path).Attributes;
        return (int)attributes == -1 ? null : attributes;
    }

    public string? LinkTarget(string path, bool isDirectory) => (isDirectory ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path)).LinkTarget;
}

public static partial class Links
{
    /// <summary>At most this many links are followed while resolving one path (beyond: a loop, fail closed).</summary>
    private const int MaxLinks = 40;

    /// <summary>
    /// Whether the entry at <paramref name="path"/> with <paramref name="attributes"/> is a Link, and where it points;
    /// null when it is none. Only a reparse point is read: a junction or symbolic link is a Link, other reparse points
    /// (cloud placeholders, deduplicated files, app execution aliases) are ordinary entries. A reparse point whose
    /// target cannot be read counts as a Link with an unknown target.
    /// </summary>
    public static Link? Classify(string path, FileAttributes attributes) => Classify(path, attributes, DiskTree.Instance);

    internal static Link? Classify(string path, FileAttributes attributes, IFileTree tree)
    {
        try
        {
            return Target(path, attributes, tree) is { } target ? new Link(target) : null;
        }
        catch (Exception e) when (IsAccessError(e))
        {
            return new Link(null);
        }
    }

    /// <summary>
    /// <paramref name="path"/> (absolute) with every Link in it resolved, from the root down; for a path that does not
    /// exist (yet), its nearest existing parent is resolved and the rest appended. Null when the links cannot be resolved
    /// (more than 40: a loop; access denied; an I/O error): the caller fails closed. A network location (UNC path,
    /// network drive) is never read: when the path is one or a Link leads to one, resolving ends there and the rest
    /// stays as written. A path this machine cannot have (a Windows path on macOS in tests) is returned as it is.
    /// </summary>
    public static string? Resolve(string path) => Resolve(path, DiskTree.Instance, NetworkDrive.IsNetwork);

    internal static string? Resolve(string path, IFileTree tree, Func<string, bool> isNetwork)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            return path;
        }

        try
        {
            // GetFullPath also expands 8.3 short names (C:\Users\me\SSH~1) of existing paths on Windows.
            var current = Path.GetFullPath(path);
            for (var links = 0; links <= MaxLinks; links++)
            {
                if (isNetwork(current) || FirstLink(current, tree) is not { } resolved)
                {
                    return current;
                }

                current = resolved;
            }

            return null;
        }
        catch (Exception e) when (IsAccessError(e) || e is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every entry below <paramref name="folder"/>, lazily and breadth first (nearer entries first; the caller may stop
    /// early). The folder itself is entered even when it is a Link (the caller chose it); Links below it are listed but
    /// never entered, so a walk cannot loop or count a tree twice, and cloud placeholders are entered like any folder.
    /// Entries <paramref name="skip"/> picks are neither listed nor entered. A folder that cannot be read is passed to
    /// <paramref name="unreadable"/> (or quietly left out) and the walk goes on. Nothing when the folder does not exist
    /// or is a file. Throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    public static IEnumerable<WalkEntry> Walk(
        string folder,
        Func<FileEntry, bool>? skip = null,
        Action<string, Exception>? unreadable = null,
        CancellationToken cancellationToken = default) =>
        Walk(folder, skip, unreadable, DiskTree.Instance, cancellationToken);

    internal static IEnumerable<WalkEntry> Walk(
        string folder,
        Func<FileEntry, bool>? skip,
        Action<string, Exception>? unreadable,
        IFileTree tree,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!IsFolder(root, tree, unreadable))
        {
            yield break;
        }

        var prefix = root.Length + (Path.EndsInDirectorySeparator(root) ? 0 : 1);
        var pending = new Queue<string>();
        pending.Enqueue(root);
        while (pending.TryDequeue(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<FileEntry> entries;
            try
            {
                entries = [.. tree.List(current)];
            }
            catch (Exception e) when (IsAccessError(e))
            {
                unreadable?.Invoke(current, e);
                continue;
            }

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (skip?.Invoke(entry) == true)
                {
                    continue;
                }

                var link = Classify(entry.FullPath, entry.Attributes, tree);
                if (entry.IsDirectory && link is null)
                {
                    pending.Enqueue(entry.FullPath);
                }

                yield return new WalkEntry(entry, entry.FullPath[prefix..], link);
            }
        }
    }

    private static bool IsFolder(string path, IFileTree tree, Action<string, Exception>? unreadable)
    {
        try
        {
            return tree.Attributes(path) is { } attributes && attributes.HasFlag(FileAttributes.Directory);
        }
        catch (Exception e) when (IsAccessError(e))
        {
            unreadable?.Invoke(path, e);
            return false;
        }
    }

    /// <summary>The cleaned target of the Link at <paramref name="path"/>; null when it is none. Throws when it cannot be read.</summary>
    private static string? Target(string path, FileAttributes attributes, IFileTree tree) =>
        (int)attributes != -1 && attributes.HasFlag(FileAttributes.ReparsePoint) && tree.LinkTarget(path, attributes.HasFlag(FileAttributes.Directory)) is { } target
            ? CleanTarget(target)
            : null;

    /// <summary>The path with its first Link (from the root down) replaced by the Link's target; null when no existing part is a Link.</summary>
    private static string? FirstLink(string path, IFileTree tree)
    {
        var root = Path.GetPathRoot(path)!;
        var names = path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (var i = 0; i < names.Length; i++)
        {
            var next = Path.Combine(current, names[i]);
            if (tree.Attributes(next) is not { } attributes)
            {
                return null; // Does not exist: the rest cannot contain links.
            }

            if (Target(next, attributes, tree) is { } target)
            {
                return Path.Combine([Path.GetFullPath(target, current), .. names[(i + 1)..]]);
            }

            current = next;
        }

        return null;
    }

    private static bool IsAccessError(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
