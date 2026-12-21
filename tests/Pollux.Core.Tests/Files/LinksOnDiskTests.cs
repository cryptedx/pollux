using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

/// <summary>The link rules on the real disk: symbolic links (macOS; Windows with Developer Mode).</summary>
[TestClass]
public sealed class LinksOnDiskTests
{
    private string _root = "";

    [TestInitialize]
    public void Create()
    {
        _root = Path.Combine(Path.GetTempPath(), "pollux-links-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "certs"));
        File.WriteAllText(Path.Combine(_root, "src", "certs", "prod.key"), "");
    }

    [TestCleanup]
    public void Delete() => Directory.Delete(_root, recursive: true);

    /// <summary>Windows allows symbolic links only with Developer Mode or as admin; without, the link tests cannot run there.</summary>
    private static void CreateLink(Action create)
    {
        try
        {
            create();
        }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is UnauthorizedAccessException or IOException)
        {
            Assert.Inconclusive("Creating symbolic links needs Developer Mode on Windows: " + e.Message);
        }
    }

    [TestMethod]
    public void ALinkInThePathIsResolved()
    {
        CreateLink(() => Directory.CreateSymbolicLink(Path.Combine(_root, "linked"), Path.Combine(_root, "src", "certs")));

        Assert.AreEqual(Links.Resolve(Path.Combine(_root, "src", "certs", "prod.key")), Links.Resolve(Path.Combine(_root, "linked", "prod.key")));
        Assert.AreNotEqual(Path.Combine(_root, "linked", "prod.key"), Links.Resolve(Path.Combine(_root, "linked", "prod.key")));
    }

    [TestMethod]
    public void ANewFileBelowALinkResolvesTheNearestExistingFolder()
    {
        CreateLink(() => Directory.CreateSymbolicLink(Path.Combine(_root, "linked"), Path.Combine(_root, "src", "certs")));

        Assert.AreEqual(
            Path.Combine(Links.Resolve(Path.Combine(_root, "src", "certs"))!, "new", "a.key"),
            Links.Resolve(Path.Combine(_root, "linked", "new", "a.key")));
    }

    [TestMethod]
    public void FileLinksAndChainsOfLinksAreFollowed()
    {
        CreateLink(() => File.CreateSymbolicLink(Path.Combine(_root, "first"), Path.Combine(_root, "second")));
        CreateLink(() => File.CreateSymbolicLink(Path.Combine(_root, "second"), Path.Combine(_root, "src", "certs", "prod.key")));

        Assert.AreEqual(Links.Resolve(Path.Combine(_root, "src", "certs", "prod.key")), Links.Resolve(Path.Combine(_root, "first")));
    }

    [TestMethod]
    public void ALoopFails()
    {
        CreateLink(() => File.CreateSymbolicLink(Path.Combine(_root, "a"), Path.Combine(_root, "b")));
        CreateLink(() => File.CreateSymbolicLink(Path.Combine(_root, "b"), Path.Combine(_root, "a")));

        Assert.IsNull(Links.Resolve(Path.Combine(_root, "a")));
    }

    [TestMethod]
    public void ClassifyAndWalkSeeASymbolicLink()
    {
        var link = Path.Combine(_root, "linked");
        CreateLink(() => Directory.CreateSymbolicLink(link, Path.Combine(_root, "src")));

        Assert.AreEqual(new Link(Path.Combine(_root, "src")), Links.Classify(link, File.GetAttributes(link)));
        Assert.IsNull(Links.Classify(Path.Combine(_root, "src"), File.GetAttributes(Path.Combine(_root, "src"))));
        var walked = Links.Walk(_root).ToList();
        Assert.IsTrue(walked.Single(e => e.RelativePath == "linked").IsLink);
        Assert.IsFalse(walked.Exists(e => e.RelativePath.StartsWith("linked" + Path.DirectorySeparatorChar, StringComparison.Ordinal)));
    }
}
