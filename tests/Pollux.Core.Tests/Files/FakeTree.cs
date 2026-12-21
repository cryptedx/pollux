using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

/// <summary>
/// A file tree in memory for the link rules: folders, files, Links (with a target, or one that cannot be read),
/// reparse points that are no Links (cloud placeholders) and folders that cannot be listed. Paths are rooted on this
/// platform but never touched on disk. Every path read is recorded in <see cref="Reads"/>.
/// </summary>
internal sealed class FakeTree : IFileTree
{
    private sealed record Node(FileAttributes Attributes, long Size, string? Target, bool UnreadableTarget, bool Unreadable);

    private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal);

    /// <summary>A rooted folder no test creates on disk.</summary>
    public static string Root { get; } = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "pollux-fake-tree"));

    public List<string> Reads { get; } = [];

    public static string At(params string[] names) => Path.Combine([Root, .. names]);

    public FakeTree Folder(string path) => Add(path, new Node(FileAttributes.Directory, 0, null, false, false));

    public FakeTree File(string path, long size = 0) => Add(path, new Node(FileAttributes.Archive, size, null, false, false));

    /// <summary>A folder Link (junction or directory symlink) to <paramref name="target"/>.</summary>
    public FakeTree FolderLink(string path, string target) => Add(path, new Node(FileAttributes.Directory | FileAttributes.ReparsePoint, 0, target, false, false));

    public FakeTree FileLink(string path, string target) => Add(path, new Node(FileAttributes.Archive | FileAttributes.ReparsePoint, 0, target, false, false));

    /// <summary>A folder reparse point whose target cannot be read (access denied).</summary>
    public FakeTree UnreadableLink(string path) => Add(path, new Node(FileAttributes.Directory | FileAttributes.ReparsePoint, 0, null, true, false));

    /// <summary>A cloud placeholder folder as exposed placeholders show it: a reparse point without a link target.</summary>
    public FakeTree Placeholder(string path) => Add(path, new Node(FileAttributes.Directory | FileAttributes.ReparsePoint, 0, null, false, false));

    /// <summary>A folder that exists but cannot be listed.</summary>
    public FakeTree UnreadableFolder(string path) => Add(path, new Node(FileAttributes.Directory, 0, null, false, true));

    public IEnumerable<FileEntry> List(string folder)
    {
        Reads.Add(folder);
        var key = Path.TrimEndingDirectorySeparator(folder);
        if (!_nodes.TryGetValue(key, out var node) || !node.Attributes.HasFlag(FileAttributes.Directory)) throw new DirectoryNotFoundException(folder);
        if (node.Unreadable) throw new UnauthorizedAccessException(folder);
        return _nodes.Where(n => Path.GetDirectoryName(n.Key) == key)
            .OrderBy(n => n.Key, StringComparer.Ordinal)
            .Select(n => new FileEntry(Path.GetFileName(n.Key), n.Key, n.Value.Attributes.HasFlag(FileAttributes.Directory), n.Value.Size, default, n.Value.Attributes))
            .ToList();
    }

    public FileAttributes? Attributes(string path)
    {
        Reads.Add(path);
        return _nodes.TryGetValue(Path.TrimEndingDirectorySeparator(path), out var node) ? node.Attributes : null;
    }

    public string? LinkTarget(string path, bool isDirectory)
    {
        Reads.Add(path);
        var node = _nodes[Path.TrimEndingDirectorySeparator(path)];
        if (node.UnreadableTarget) throw new UnauthorizedAccessException(path);
        return node.Target;
    }

    private FakeTree Add(string path, Node node)
    {
        // Every folder up to the file system root exists, so paths resolve from the root down.
        for (var parent = Path.GetDirectoryName(path); parent is not null; parent = Path.GetDirectoryName(parent))
        {
            _nodes.TryAdd(parent, new Node(FileAttributes.Directory, 0, null, false, false));
        }

        _nodes[path] = node;
        return this;
    }
}
