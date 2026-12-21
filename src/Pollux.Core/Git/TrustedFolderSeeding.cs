using Pollux.Core.Files;
using Pollux.Core.Origins;
using Pollux.Core.Settings;

namespace Pollux.Core.Git;

/// <summary>
/// Seeds Trusted Folders from the Bookmarks once, on the first start after the update that introduced them
/// (ADR 0006), so git status does not silently disappear. A Bookmark is seeded when it is a repository root or one of
/// its immediate subfolders is. Never seeded: network locations, the Untrusted Places (Downloads, the Inbox, Temp,
/// cloud-synced folders; <see cref="Origin.UntrustedPlaces"/>), anything inside them, and any folder containing them,
/// also when a link (junction, symbolic link) on either side leads there.
/// </summary>
public static class TrustedFolderSeeding
{
    /// <summary>
    /// Adds the qualifying <paramref name="bookmarks"/> to <c>files.trustedFolders</c> and records the run in
    /// <c>files.trustedFoldersSeeded</c>. Returns whether the settings changed (and should be saved); false when
    /// seeding already ran.
    /// </summary>
    public static bool RunOnce(PolluxSettings settings, IEnumerable<string> bookmarks, Origin origin)
    {
        if (settings.Files.TrustedFoldersSeeded) return false;
        Func<string, bool> isNetwork = path => origin.Place(path).Kind == OriginKind.Network;
        var trusted = GitGate.Sanitize(settings.Files.TrustedFolders, isNetwork);

        // Each path is compared as written and with its links resolved (S-30): a junction elsewhere that points into
        // Downloads is Downloads, and a Downloads that is itself a link excludes its target too. Links that cannot be
        // resolved fail closed: such a Bookmark is not seeded, and such an excluded folder leaves nothing seeded.
        if (Excluded(origin.UntrustedPlaces()) is { } excluded)
        {
            foreach (var bookmark in bookmarks)
            {
                if (GitGate.Canonical(bookmark, isNetwork) is not { } folder || WithResolved(folder) is not { } forms) continue;
                if (forms.Any(f => GitGate.Canonical(f, isNetwork) is null)) continue; // a link onto a network location
                if (forms.Any(f => excluded.Exists(x => GitGate.IsSameOrUnder(f, x) || GitGate.IsSameOrUnder(x, f)))) continue;
                if (trusted.Exists(t => GitGate.IsSameOrUnder(folder, t))) continue;
                if (!IsOrContainsRepository(folder)) continue;
                trusted.Add(folder);
            }
        }

        settings.Files.TrustedFolders = trusted;
        settings.Files.TrustedFoldersSeeded = true;
        return true;
    }

    /// <summary>The Untrusted Places as written and with their links resolved; null when one's links cannot be resolved.</summary>
    private static List<string>? Excluded(IEnumerable<string> untrustedPlaces)
    {
        var excluded = new List<string>();
        foreach (var path in untrustedPlaces.Select(p => GitGate.Canonical(p, _ => false)).OfType<string>())
        {
            if (WithResolved(path) is not { } forms) return null;
            excluded.AddRange(forms);
        }

        return excluded;
    }

    /// <summary>
    /// The path and, when one of its folders is a Link, the path with every Link resolved (<see cref="Links.Resolve(string)"/>,
    /// which stops at a network location); null when its Links cannot be resolved.
    /// </summary>
    private static string[]? WithResolved(string path) =>
        Links.Resolve(path) is not { } resolved ? null
        : Path.TrimEndingDirectorySeparator(resolved) is var real && !string.Equals(real, path, StringComparison.OrdinalIgnoreCase) ? [path, real]
        : [path];

    /// <summary>The folder or one of its immediate subfolders has a ".git"; Links are not followed, so nothing remote is touched.</summary>
    private static bool IsOrContainsRepository(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists) return false;
            if (HasDotGit(folder)) return true;
            var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };
            return info.EnumerateDirectories("*", options).Any(child => Links.Classify(child.FullName, child.Attributes) is null && HasDotGit(child.FullName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static bool HasDotGit(string folder)
    {
        var dotGit = Path.Combine(folder, ".git");
        return Directory.Exists(dotGit) || File.Exists(dotGit);
    }
}
