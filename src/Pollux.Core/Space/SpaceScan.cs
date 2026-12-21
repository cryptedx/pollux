namespace Pollux.Core.Space;

/// <summary>A file or folder of a <see cref="SpaceScan"/>. Folders hold their children sorted by size, largest first.</summary>
public sealed class SpaceNode
{
    internal SpaceNode(int id, string name, SpaceNode? parent, bool isFolder, long size)
    {
        Id = id;
        Name = name;
        Parent = parent;
        Size = size;
        Children = isFolder ? [] : null;
    }

    /// <summary>The node's index in <see cref="SpaceScan.Node"/>; the Space Map page only ever names nodes by it.</summary>
    public int Id { get; }

    public string Name { get; }

    public SpaceNode? Parent { get; }

    /// <summary>Bytes of the file, or of all files below the folder. Online-only cloud files count 0: they take no space.</summary>
    public long Size { get; internal set; }

    /// <summary>The folder's files and subfolders, largest first; null for a file.</summary>
    public List<SpaceNode>? Children { get; }

    public bool IsFolder => Children is not null;
}

/// <summary>Counters of a running scan, read by the UI while <see cref="SpaceScan.Run"/> works on another thread.</summary>
public sealed class SpaceScanProgress
{
    private long _files;
    private long _folders;
    private long _bytes;

    public long Files => Interlocked.Read(ref _files);

    public long Folders => Interlocked.Read(ref _folders);

    public long Bytes => Interlocked.Read(ref _bytes);

    /// <summary>The folder being read; null before the scan starts.</summary>
    public string? Folder { get; internal set; }

    internal void Add(long files, long folders, long bytes)
    {
        Interlocked.Add(ref _files, files);
        Interlocked.Add(ref _folders, folders);
        Interlocked.Add(ref _bytes, bytes);
    }
}

/// <summary>
/// The tree behind a Space Map: every file and folder below a root with its size. Like <see cref="Files.FolderSizer"/>
/// it never enters reparse points (no loops, no double counting), counts folders it cannot read as empty and only reads.
/// Where the reader knows file ids, a file with several hard links in the tree counts once: the link outside a
/// <c>WinSxS</c> folder gets its bytes (else the first by path), the others size 0, so System32 shows real sizes and the
/// component store only what lives there alone.
/// </summary>
public sealed class SpaceScan
{
    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: a cloud file whose content is not on the disk.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;
    private const FileAttributes OnlineOnly = FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;

    private readonly List<SpaceNode> _nodes;

    private SpaceScan(string rootPath, List<SpaceNode> nodes, int unreadable, long onlineOnly, long extraLinks)
    {
        RootPath = rootPath;
        _nodes = nodes;
        Unreadable = unreadable;
        OnlineOnlyFiles = onlineOnly;
        ExtraHardLinks = extraLinks;
    }

    /// <summary>The scanned folder's full path.</summary>
    public string RootPath { get; }

    public SpaceNode Root => _nodes[0];

    /// <summary>Files and folders in the tree, the root included.</summary>
    public int Count => _nodes.Count;

    /// <summary>Folders that could not be read (access denied, gone while scanning); they count as empty.</summary>
    public int Unreadable { get; }

    /// <summary>Cloud files whose content is not on this disk; they are in the tree with size 0.</summary>
    public long OnlineOnlyFiles { get; }

    /// <summary>Hard links of files whose bytes another link in the tree carries; they are in the tree with size 0.</summary>
    public long ExtraHardLinks { get; }

    /// <summary>The node with <paramref name="id"/>; null for an id the scan never gave out.</summary>
    public SpaceNode? Node(int id) => id >= 0 && id < _nodes.Count ? _nodes[id] : null;

    /// <summary>The full path of <paramref name="node"/>, built from the root path and the names up the tree.</summary>
    public string PathOf(SpaceNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var names = new List<string>();
        for (var n = node; n.Parent is not null; n = n.Parent) names.Add(n.Name);
        names.Reverse();
        return names.Count == 0 ? RootPath : Path.Combine([RootPath, .. names]);
    }

    /// <summary>
    /// Reads everything below <paramref name="rootPath"/>. Runs on the calling thread; <paramref name="progress"/> is
    /// updated as folders are read. <paramref name="reader"/> lists each folder (default: <see cref="PlainSpaceFolderReader"/>).
    /// Throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    public static SpaceScan Run(string rootPath, SpaceScanProgress? progress = null, ISpaceFolderReader? reader = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(rootPath);
        reader ??= PlainSpaceFolderReader.Instance;
        var firstLink = new Dictionary<UInt128, SpaceNode>();
        Dictionary<UInt128, List<SpaceNode>>? linked = null;
        var nodes = new List<SpaceNode> { new(0, Path.GetFileName(Path.TrimEndingDirectorySeparator(rootPath)) is { Length: > 0 } name ? name : rootPath, null, true, 0) };
        var pending = new Stack<(SpaceNode Node, string Path)>();
        pending.Push((nodes[0], rootPath));
        var unreadable = 0;
        long onlineOnly = 0;
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (folder, path) = pending.Pop();
            if (progress is not null) progress.Folder = path;
            long files = 0, folders = 0, bytes = 0;
            try
            {
                foreach (var e in reader.Read(path))
                {
                    if (e.IsDirectory)
                    {
                        // A Link stays out: its target is counted where it really lives, or not at all.
                        if (e.IsLink) continue;
                        var child = new SpaceNode(nodes.Count, e.Name, folder, true, 0);
                        nodes.Add(child);
                        folder.Children!.Add(child);
                        pending.Push((child, Path.Combine(path, e.Name)));
                        folders++;
                    }
                    else
                    {
                        var online = (e.Attributes & OnlineOnly) != 0;
                        if (online) onlineOnly++;
                        var size = online ? 0 : e.Length;
                        var child = new SpaceNode(nodes.Count, e.Name, folder, false, size);
                        nodes.Add(child);
                        folder.Children!.Add(child);
                        files++;
                        bytes += size;
                        if (e.FileId is { } fileId && !firstLink.TryAdd(fileId, child))
                        {
                            linked ??= [];
                            if (!linked.TryGetValue(fileId, out var links)) linked[fileId] = links = [firstLink[fileId]];
                            links.Add(child);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                unreadable++;
            }

            progress?.Add(files, folders, bytes);
        }

        long extraLinks = 0;
        foreach (var links in linked?.Values ?? Enumerable.Empty<List<SpaceNode>>())
        {
            var keeper = links.OrderBy(InComponentStore).ThenBy(RelativePath, StringComparer.OrdinalIgnoreCase).First();
            foreach (var link in links)
            {
                if (ReferenceEquals(link, keeper)) continue;
                link.Size = 0;
                extraLinks++;
            }
        }

        // Children always come after their parent in the list, so one backward pass sums every folder.
        for (var i = nodes.Count - 1; i > 0; i--) nodes[i].Parent!.Size += nodes[i].Size;
        foreach (var node in nodes)
        {
            node.Children?.Sort(static (a, b) => b.Size != a.Size ? b.Size.CompareTo(a.Size) : string.CompareOrdinal(a.Name, b.Name));
        }

        return new SpaceScan(rootPath, nodes, unreadable, onlineOnly, extraLinks);
    }

    /// <summary>True when <paramref name="node"/> lies in a folder named WinSxS (the Windows component store).</summary>
    private static bool InComponentStore(SpaceNode node)
    {
        for (var n = node.Parent; n is not null; n = n.Parent)
        {
            if (string.Equals(n.Name, "WinSxS", StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static string RelativePath(SpaceNode node)
    {
        var names = new List<string>();
        for (var n = node; n.Parent is not null; n = n.Parent) names.Add(n.Name);
        names.Reverse();
        return string.Join('\\', names);
    }
}
