namespace Pollux.Core.Files;

public enum LinkKind { Shortcut, Symlink, Junction }

/// <summary>
/// Everything Pollux knows about links. This part: naming, validation and display text for the Create Link command
/// (.lnk shortcuts, symlinks, junctions), without file system access. <c>Links.Disk.cs</c>: what a Link is on disk,
/// where it points and how folders are walked without entering one.
/// </summary>
public static partial class Links
{
    private const int ErrorPrivilegeNotHeld = 1314;

    /// <summary>"name - Shortcut.lnk", "name - Link.ext"; a number is added until <paramref name="exists"/> is false.</summary>
    public static string SuggestName(LinkKind kind, string sourceName, bool isDirectory, Func<string, bool> exists)
    {
        string stem, suffix, extension;
        if (kind == LinkKind.Shortcut)
        {
            (stem, suffix, extension) = (sourceName, " - Shortcut", ".lnk");
        }
        else
        {
            var dot = isDirectory ? -1 : sourceName.LastIndexOf('.');
            (stem, suffix, extension) = dot > 0 ? (sourceName[..dot], " - Link", sourceName[dot..]) : (sourceName, " - Link", "");
        }

        var name = stem + suffix + extension;
        for (var i = 2; exists(name); i++) name = $"{stem}{suffix} ({i}){extension}";
        return name;
    }

    /// <summary>Null if the name is usable as a file name, otherwise the reason.</summary>
    public static string? ValidateName(string name) => Navigation.WinPath.ValidateFileName(name);

    /// <summary>Null if a link to <paramref name="sourcePath"/> may be created in <paramref name="destFolder"/>, otherwise the reason.</summary>
    public static string? Validate(LinkKind kind, string sourcePath, bool sourceIsDirectory, string destFolder)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return "Nothing selected";
        if (string.IsNullOrWhiteSpace(destFolder)) return "No target folder";
        if (kind == LinkKind.Junction)
        {
            if (!sourceIsDirectory) return "Junctions can only point to folders";
            if (IsUnc(sourcePath) || IsUnc(destFolder)) return "Junctions only work with local folders";
        }

        if (kind != LinkKind.Shortcut && sourceIsDirectory && IsInside(sourcePath, destFolder)) return "Cannot create a link to a folder inside that folder";
        return null;
    }

    /// <summary>Message for a failed link creation; explains the Developer Mode requirement for symlinks.</summary>
    public static string ExplainError(LinkKind kind, int win32Error, string message) =>
        kind == LinkKind.Symlink && win32Error == ErrorPrivilegeNotHeld
            ? "Symlinks need Developer Mode (Windows Settings > System > For developers) or an elevated Pollux"
            : message;

    /// <summary>Tooltip text such as "Symlink → C:\x"; empty if the entry is not a link.</summary>
    public static string Describe(LinkKind? kind, string? target) =>
        kind is null || string.IsNullOrEmpty(target) ? "" : $"{kind} → {CleanTarget(target)}";

    /// <summary>Removes the device prefix link targets may carry: \\?\C:\x and \??\C:\x become C:\x, \\?\UNC\server\share becomes \\server\share.</summary>
    public static string CleanTarget(string target)
    {
        foreach (var unc in (string[])[@"\\?\UNC\", @"\??\UNC\"])
        {
            if (target.StartsWith(unc, StringComparison.OrdinalIgnoreCase)) return @"\\" + target[unc.Length..];
        }

        foreach (var prefix in (string[])[@"\\?\", @"\??\"])
        {
            if (target.StartsWith(prefix, StringComparison.Ordinal)) return target[prefix.Length..];
        }

        return target;
    }

    private static bool IsUnc(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal);

    private static bool IsInside(string folder, string candidate)
    {
        var a = folder.TrimEnd('\\', '/');
        var b = candidate.TrimEnd('\\', '/');
        return b.Equals(a, StringComparison.OrdinalIgnoreCase)
            || b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
