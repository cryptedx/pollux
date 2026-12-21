namespace Pollux.Core.Updates;

/// <summary>
/// Packages winget reported as upgraded successfully in this session. "winget upgrade --include-unknown" keeps listing a
/// package whose installed version winget cannot read (shown as "Unknown") even after the upgrade worked, so the list
/// hides an entry whose id and available version were already installed, until winget offers a newer version.
/// </summary>
public sealed class UpgradeLedger
{
    private readonly HashSet<(string Id, string Version)> _done = [];

    public void Record(WingetPackage package) => _done.Add((package.Id.ToUpperInvariant(), package.Available));

    public IReadOnlyList<WingetPackage> Filter(IEnumerable<WingetPackage> packages) =>
        packages.Where(p => !_done.Contains((p.Id.ToUpperInvariant(), p.Available))).ToList();
}
