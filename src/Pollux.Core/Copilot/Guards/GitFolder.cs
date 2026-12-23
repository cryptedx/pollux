using Pollux.Core.Navigation;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// git's own folder in a repository. Whoever writes there can make git start programs (<c>.git\config</c>, <c>.git\hooks</c>),
/// so the Guard Rules ask, whichever command or tool writes (SECURITY.md S-35).
/// </summary>
internal static class GitFolder
{
    /// <summary>Files directly in the folder that git only reads as text: messages, and locks left behind.</summary>
    private static readonly string[] Harmless = ["*_EDITMSG", "*_MSG", "*.lock"];

    /// <summary>A write to <paramref name="path"/> (resolved, absolute) may change how git works.</summary>
    /// <param name="path">The path.</param>
    /// <param name="links">The write creates a link, so a harmless name does not make it harmless.</param>
    public static bool Controls(string path, bool links)
    {
        var parts = WinPath.Normalize(path).Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.FindIndex(parts, IsGitFolder);
        return at >= 0 && (links || !IsHarmless(parts[(at + 1)..]));
    }

    /// <summary>
    /// The folder's name, or one that may stand for it: with wildcards (<c>.gi?</c>, <c>.g[i]t</c>) or as its short name on
    /// Windows (<c>GIT~1</c>). A leading <c>*</c> does not stand for the dot, as in POSIX shells.
    /// </summary>
    public static bool IsGitFolder(string name)
    {
        var plain = Glob.SimplifySets(name);
        return !plain.StartsWith('*') && (Glob.Intersect(".git", plain) || Glob.Intersect("git~?", plain));
    }

    private static bool IsHarmless(string[] below) => below switch
    {
        [var file] => !Glob.HasWildcard(file) && Harmless.Any(h => Glob.Intersect(h, file)),
        [var folder, var file] => folder.Equals("info", StringComparison.OrdinalIgnoreCase) && file.Equals("exclude", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };
}
