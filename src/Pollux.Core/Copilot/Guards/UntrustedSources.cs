namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// What the Guard Rules count as untrusted besides the Untrusted Places and network locations of
/// <see cref="Origins.Origin"/> (spec "Tainted Chat"): archives, whose content comes from elsewhere wherever they lie,
/// and the user's <c>copilot.guardRules.untrustedPaths</c>. Patterns as in <see cref="PathPatterns"/>.
/// </summary>
public sealed class UntrustedSources
{
    /// <summary>Archives, and every path inside an archive-named folder.</summary>
    public static IReadOnlyList<string> Defaults { get; } =
    [
        "*.zip",
        "*.7z",
        "*.rar",
        "*.tar",
        "*.tgz",
        "*.gz",
        "*.bz2",
        "*.xz",
        "*.cab",
        "*.iso",
    ];

    private readonly PathPatterns _patterns;

    public UntrustedSources(IEnumerable<string>? extra = null)
    {
        _patterns = new([.. Defaults, .. extra ?? []]);
    }

    /// <summary>The pattern that makes <paramref name="path"/> (already resolved to an absolute path) untrusted, or null.</summary>
    public string? Match(string path, GuardContext context) => _patterns.Match(path, context);
}
