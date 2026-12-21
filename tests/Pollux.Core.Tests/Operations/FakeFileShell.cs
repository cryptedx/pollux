using Pollux.Core.Files;
using Pollux.Core.Operations;

namespace Pollux.Core.Tests.Operations;

/// <summary>
/// The shell as File Actions see it, on the real disk: renames like Windows, deletes into a <see cref="FakeRecycleBin"/> or
/// for good, and copies or moves like the Windows engine, giving a taken name its keep-both name. <see cref="Abort"/>
/// makes every call stop like a cancelled shell dialog; <see cref="Refuses"/> are entries it leaves where they are.
/// </summary>
internal sealed class FakeFileShell(FakeRecycleBin bin) : IFileShell
{
    public IUndoTarget Disk { get; } = new DiskUndoTarget(bin.Recycle, _ => bin.Folder);

    public bool Abort { get; set; }

    public HashSet<string> Refuses { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every call that reached the shell, as "rename|delete|recycle|copy|move &lt;first path&gt;".</summary>
    public List<string> Calls { get; } = [];

    public bool Rename(string path, string newName)
    {
        Calls.Add($"rename {path}");
        if (Abort) return false;
        Disk.Move(path, Path.Combine(Path.GetDirectoryName(path)!, newName));
        return true;
    }

    public bool Delete(IReadOnlyList<string> paths, bool permanent, bool confirm)
    {
        Calls.Add($"{(permanent ? "delete" : "recycle")} {paths[0]}");
        if (Abort) return false;
        var go = paths.Where(p => !Refuses.Contains(p)).ToList();
        if (!permanent) bin.Recycle(go);
        foreach (var path in go.Where(_ => permanent))
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else File.Delete(path);
        }

        return go.Count == paths.Count;
    }

    public bool Transfer(TransferKind kind, IReadOnlyList<string> sources, string targetDirectory, out IReadOnlyList<(string OldPath, string NewPath)> renamed)
    {
        Calls.Add($"{(kind == TransferKind.Copy ? "copy" : "move")} {sources[0]}");
        var list = new List<(string OldPath, string NewPath)>();
        renamed = list;
        if (Abort) return false;
        foreach (var source in sources)
        {
            var isDir = Directory.Exists(source);
            var name = Path.GetFileName(source);
            var target = Path.Combine(targetDirectory, KeepBoth.Name(name, isDir, KeepBoth.TakenIn(targetDirectory)));
            if (!string.Equals(Path.GetFileName(target), name, StringComparison.OrdinalIgnoreCase)) list.Add((source, target));
            if (kind == TransferKind.Move) Disk.Move(source, target);
            else if (isDir) CopyFolder(source, target);
            else File.Copy(source, target);
        }

        return true;
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source)) CopyFolder(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
