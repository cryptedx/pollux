using System.Security.Principal;
using Pollux.Core.Operations;

namespace Pollux.App.Services;

/// <summary>
/// File Actions on Windows: the shell's rename, delete and copy (SHFileOperation, which runs on IFileOperation) with its
/// own progress, conflict and error dialogs owned by <paramref name="hwnd"/>, undoable in Explorer too. Undo restores from
/// the current user's Recycle Bin folder of each drive ("X:\$Recycle.Bin\&lt;SID&gt;") directly.
/// </summary>
internal sealed class WindowsFileShell(nint hwnd) : IFileShell
{
    private static readonly string? UserSid = WindowsIdentity.GetCurrent().User?.Value;

    public IUndoTarget Disk { get; } = new DiskUndoTarget(paths => Shell.Delete(hwnd, paths, permanent: false, confirm: false), RecycleBinOf);

    public bool Rename(string path, string newName) => Shell.Rename(hwnd, path, newName);

    public bool Delete(IReadOnlyList<string> paths, bool permanent, bool confirm) => Shell.Delete(hwnd, paths, permanent, confirm);

    public bool Transfer(TransferKind kind, IReadOnlyList<string> sources, string targetDirectory, out IReadOnlyList<(string OldPath, string NewPath)> renamed) =>
        kind == TransferKind.Move
            ? Shell.Move(hwnd, sources, targetDirectory, out renamed)
            : Shell.Copy(hwnd, sources, targetDirectory, out renamed);

    /// <summary>The current user's Recycle Bin folder on the drive of <paramref name="path"/>; null for network paths.</summary>
    private static string? RecycleBinOf(string path)
    {
        if (UserSid is null || path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        var root = Path.GetPathRoot(path);
        return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "$Recycle.Bin", UserSid);
    }
}
