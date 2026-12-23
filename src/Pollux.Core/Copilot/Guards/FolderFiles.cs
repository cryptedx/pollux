using Pollux.Core.Files;

namespace Pollux.Core.Copilot.Guards;

/// <summary>An entry below a searched folder: its path relative to the folder (backslashes), and whether it is a folder or a link (junction, symbolic link).</summary>
public readonly record struct FolderEntry(string Path, bool IsFolder, bool IsLink)
{
    public static FolderEntry File(string path) => new(path, false, false);

    public static FolderEntry Folder(string path) => new(path, true, false);

    /// <summary>A junction or symbolic link (to a file or folder); it is not entered.</summary>
    public static FolderEntry Link(string path) => new(path, false, true);
}

/// <summary>
/// The Guard Rules' view of the file system (tests pass a fake): the files below a folder, for the check of a recursive
/// search (does it reach protected files?), and where a path really points (links resolved), so a junction such as
/// C:\work\keys -> ~\.ssh does not lead around the protected-path checks.
/// </summary>
public interface IFolderFiles
{
    /// <summary>
    /// Every entry below <paramref name="folder"/> (an absolute path), lazily (the caller stops early). Links are listed
    /// but not entered; .git folders are skipped. Nothing when the folder does not exist or is not a folder.
    /// </summary>
    IEnumerable<FolderEntry> Below(string folder);

    /// <summary>
    /// <paramref name="path"/> (absolute) with every junction and symbolic link in it resolved (<see cref="Links.Resolve(string)"/>);
    /// for a path that does not exist (yet), its nearest existing parent is resolved and the rest appended. Null when the
    /// links cannot be resolved (loop, access denied, I/O error): the caller fails closed.
    /// </summary>
    string? Canonical(string path);

    /// <summary>Whether <paramref name="folder"/> (absolute) holds a <c>.git</c> of its own; with wildcards, whether a folder they match does.</summary>
    bool IsRepository(string folder);
}

/// <summary>
/// The real file system through <see cref="Links"/>: hidden and system files included, inaccessible folders skipped,
/// Links listed but not entered (no loops), cloud placeholders entered.
/// </summary>
public sealed class FileSystemFolderFiles : IFolderFiles
{
    public static FileSystemFolderFiles Instance { get; } = new();

    public IEnumerable<FolderEntry> Below(string folder) =>
        Links.Walk(folder, skip: static e => e.IsDirectory && e.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
            .Select(static e => new FolderEntry(e.RelativePath.Replace('/', '\\'), e.Entry.IsDirectory && !e.IsLink, e.IsLink));

    public string? Canonical(string path) => Links.Resolve(path);

    public bool IsRepository(string folder)
    {
        try
        {
            return Matching(folder).Prepend(folder).Any(f => Path.Exists(Path.Combine(f, ".git")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true; // cannot tell, so the copy asks
        }
    }

    /// <summary>The folders a path with wildcards stands for; only the folders on the way are listed.</summary>
    private static IEnumerable<string> Matching(string path)
    {
        if (!Glob.HasWildcard(path) || Path.GetDirectoryName(path) is not { } parent)
        {
            return [path];
        }

        var name = Path.GetFileName(path);
        var pattern = Glob.SimplifySets(name);
        return Glob.HasWildcard(name)
            ? Matching(parent).Where(Directory.Exists).SelectMany(p => Directory.EnumerateDirectories(p, "*", Listing)).Where(d => Glob.Intersect(pattern, Path.GetFileName(d)))
            : Matching(parent).Select(p => Path.Combine(p, name));
    }

    private static readonly EnumerationOptions Listing = new() { AttributesToSkip = FileAttributes.None, IgnoreInaccessible = true };
}
