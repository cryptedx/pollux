using Pollux.Core.Files;
using Pollux.Core.Git;
using Pollux.Core.Origins;
using Pollux.Core.Settings;
using Pollux.Core.Tests.Origins;

namespace Pollux.Core.Tests.Git;

/// <summary>
/// One-time seeding of Trusted Folders from Bookmarks on the first start after the update (SECURITY.md S-01,
/// ADR 0006), on real temporary folders.
/// </summary>
[TestClass]
public sealed class TrustedFolderSeedingTests
{
    private string _root = null!;
    private string _profile = null!;
    private string _downloads = null!;
    private string _desktop = null!;
    private string _temp = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pollux-seed-" + Guid.NewGuid().ToString("N"))).FullName;
        _profile = Path.Combine(_root, "me");
        _downloads = Path.Combine(_profile, "Downloads");
        _desktop = Path.Combine(_profile, "Desktop");
        _temp = Path.Combine(_profile, "AppData", "Local", "Temp");
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private static string Repo(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        File.WriteAllText(Path.Combine(folder, ".git", "HEAD"), "ref: refs/heads/main\n");
        return folder;
    }

    /// <summary>Seeds on a machine whose profile, Downloads, Desktop and Temp are below <see cref="_root"/>; <paramref name="setUp"/> changes it.</summary>
    private bool Seed(PolluxSettings settings, IEnumerable<string> bookmarks, Action<FakeMachine>? setUp = null)
    {
        var machine = new FakeMachine(new Dictionary<string, string> { ["USERPROFILE"] = _profile, ["TEMP"] = _temp });
        machine.Folders[KnownFolder.Downloads] = _downloads;
        machine.Folders[KnownFolder.Desktop] = _desktop;
        setUp?.Invoke(machine);
        return TrustedFolderSeeding.RunOnce(settings, bookmarks, machine.Origin);
    }

    [TestMethod]
    public void BookmarksThatAreOrContainRepositoriesBecomeTrustedFolders()
    {
        var repoBookmark = Repo(Path.Combine(_root, "work", "pollux"));
        var codeBookmark = Path.Combine(_root, "code");
        Repo(Path.Combine(codeBookmark, "app"));
        var plainBookmark = Directory.CreateDirectory(Path.Combine(_root, "photos")).FullName;
        var settings = new PolluxSettings();

        var changed = Seed(settings, [repoBookmark, codeBookmark, plainBookmark]);

        Assert.IsTrue(changed);
        CollectionAssert.AreEqual(new[] { repoBookmark, codeBookmark }, settings.Files.TrustedFolders);
        Assert.IsTrue(settings.Files.TrustedFoldersSeeded);
    }

    [TestMethod]
    public void DownloadsDesktopTempAndTheirParentsAreNeverSeeded()
    {
        // S-01: an extracted zip in Downloads must not become trusted just because Downloads is a Bookmark.
        Repo(Path.Combine(_downloads, "evil"));
        Repo(_desktop);
        var tempRepo = Repo(Path.Combine(_temp, "x"));
        Repo(Path.Combine(_profile, "source"));
        var settings = new PolluxSettings();

        Seed(settings, [_downloads, _desktop, tempRepo, _profile, Path.Combine(_downloads, "evil")]);

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders, "the profile root would cover Downloads and Desktop");
        Assert.IsTrue(settings.Files.TrustedFoldersSeeded);
    }

    [TestMethod]
    public void ADownloadsFolderMovedElsewhereIsNeverSeeded()
    {
        // The Known Folder counts wherever it was moved, not only ~\Downloads.
        var moved = Path.Combine(_root, "D", "Downloads");
        var evil = Repo(Path.Combine(moved, "evil"));
        var settings = new PolluxSettings();

        Seed(settings, [moved, evil], machine => machine.Folders[KnownFolder.Downloads] = moved);

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void RepositoriesInCloudSyncedFoldersAreNeverSeeded()
    {
        // Others can sync files into OneDrive and SharePoint libraries, as Tainted Chat already says (S-12).
        var oneDrive = Path.Combine(_root, "OneDrive - Contoso");
        var library = Path.Combine(_root, "Contoso", "Team Site - Documents");
        var personal = Repo(Path.Combine(oneDrive, "repos", "app"));
        var shared = Repo(Path.Combine(library, "tooling"));
        var settings = new PolluxSettings();

        Seed(settings, [personal, shared, library], machine =>
        {
            machine.Variables["OneDrive"] = oneDrive;
            machine.Roots.Add(library);
        });

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void BookmarksLinkingIntoAnExcludedFolderAreNeverSeeded()
    {
        // S-30: a symbolic link (or junction) elsewhere that points into Downloads is Downloads.
        var evil = Repo(Path.Combine(_downloads, "evil"));
        var work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        var linkToEvil = Path.Combine(work, "evil-link");
        var linkToDownloads = Path.Combine(work, "dl-link");
        Directory.CreateSymbolicLink(linkToEvil, evil);
        Directory.CreateSymbolicLink(linkToDownloads, _downloads);
        var settings = new PolluxSettings();

        Seed(settings, [linkToEvil, linkToDownloads, Path.Combine(linkToDownloads, "evil")]);

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void AnExcludedFolderThatIsALinkIsComparedByItsTarget()
    {
        // A Downloads folder that is a link to another place excludes that place too.
        var realDownloads = Directory.CreateDirectory(Path.Combine(_root, "elsewhere", "dl")).FullName;
        Directory.CreateDirectory(_profile);
        Directory.CreateSymbolicLink(_downloads, realDownloads);
        var evil = Repo(Path.Combine(realDownloads, "evil"));
        var settings = new PolluxSettings();

        Seed(settings, [evil]);

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void ALinkedBookmarkOutsideTheExcludedFoldersIsSeededUnderItsOwnPath()
    {
        var repo = Repo(Path.Combine(_root, "src", "app"));
        var link = Path.Combine(_root, "app-link");
        Directory.CreateSymbolicLink(link, repo);
        var settings = new PolluxSettings();

        Seed(settings, [link]);

        CollectionAssert.AreEqual(new[] { link }, settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void AnExcludedFolderWhoseLinksCannotBeResolvedLeavesNothingSeeded()
    {
        // Where such a Downloads really is cannot be known, so no Bookmark can be shown to lie outside it.
        var repo = Repo(Path.Combine(_root, "src", "app"));
        Directory.CreateDirectory(_profile);
        Directory.CreateSymbolicLink(_downloads, Path.Combine(_profile, "loop"));
        Directory.CreateSymbolicLink(Path.Combine(_profile, "loop"), _downloads);
        var settings = new PolluxSettings();

        Assert.IsTrue(Seed(settings, [repo]));

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders);
        Assert.IsTrue(settings.Files.TrustedFoldersSeeded);
    }

    [TestMethod]
    public void ABookmarkLinkingToANetworkLocationIsNeverSeeded()
    {
        var share = Repo(Path.Combine(_root, "share", "repo"));
        var link = Path.Combine(_root, "repo-link");
        Directory.CreateSymbolicLink(link, share);
        var settings = new PolluxSettings();

        // The share as the link resolves it: on macOS the temp folder is itself below a link (/var -> /private/var).
        Seed(settings, [link], machine => machine.NetworkDrives.Add(Links.Resolve(Path.Combine(_root, "share"))!));

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void NetworkBookmarksAreNeverSeeded()
    {
        var mapped = Repo(Path.Combine(_root, "mapped", "repo"));
        var settings = new PolluxSettings();

        Seed(settings, [@"\\server\share\repo", "//server/share/repo", mapped], machine => machine.NetworkDrives.Add(Path.Combine(_root, "mapped")));

        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void SeedingRunsOnlyOnce()
    {
        var repo = Repo(Path.Combine(_root, "dev", "app"));
        var settings = new PolluxSettings();
        Seed(settings, []);

        var changed = Seed(settings, [repo]);

        Assert.IsFalse(changed);
        CollectionAssert.AreEqual(Array.Empty<string>(), settings.Files.TrustedFolders, "a Bookmark added later is not trusted silently");
    }

    [TestMethod]
    public void SeedingKeepsExistingTrustedFoldersAndAddsNoDuplicates()
    {
        var dev = Path.Combine(_root, "dev");
        var covered = Repo(Path.Combine(dev, "app"));
        var other = Repo(Path.Combine(_root, "other"));
        var settings = new PolluxSettings();
        settings.Files.TrustedFolders = [dev];

        Seed(settings, [covered, other, other + Path.DirectorySeparatorChar]);

        CollectionAssert.AreEqual(new[] { dev, other }, settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void SeededSettingIsRecordedInSettingsJson()
    {
        var settings = new PolluxSettings();
        Seed(settings, []);

        var reloaded = SettingsStore.Parse(SettingsStore.Serialize(settings)).Settings;

        Assert.IsTrue(reloaded.Files.TrustedFoldersSeeded);
        Assert.IsFalse(SettingsStore.Parse("{}").Settings.Files.TrustedFoldersSeeded, "an existing settings.json without the flag seeds once");
    }
}
