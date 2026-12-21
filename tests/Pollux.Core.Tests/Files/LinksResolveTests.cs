using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

/// <summary><see cref="Links.Resolve(string)"/> against a tree in memory.</summary>
[TestClass]
public sealed class LinksResolveTests
{
    private static string? Resolve(FakeTree tree, string path, Func<string, bool>? isNetwork = null) => Links.Resolve(path, tree, isNetwork ?? (_ => false));

    [TestMethod]
    public void ALinkInThePathIsReplacedByItsTarget()
    {
        var tree = new FakeTree().FolderLink(FakeTree.At("work", "keys"), FakeTree.At("home", ".ssh")).File(FakeTree.At("home", ".ssh", "id_rsa"));

        Assert.AreEqual(FakeTree.At("home", ".ssh", "id_rsa"), Resolve(tree, FakeTree.At("work", "keys", "id_rsa")));
    }

    [TestMethod]
    public void ChainsAndRelativeTargetsAreFollowed()
    {
        var tree = new FakeTree()
            .FileLink(FakeTree.At("work", "first"), "second")
            .FileLink(FakeTree.At("work", "second"), Path.Combine("..", "home", "key"))
            .File(FakeTree.At("home", "key"));

        Assert.AreEqual(FakeTree.At("home", "key"), Resolve(tree, FakeTree.At("work", "first")));
    }

    [TestMethod]
    public void ANewPathBelowALinkResolvesItsNearestExistingFolder()
    {
        var tree = new FakeTree().FolderLink(FakeTree.At("work", "keys"), FakeTree.At("home", ".ssh")).Folder(FakeTree.At("home", ".ssh"));

        Assert.AreEqual(FakeTree.At("home", ".ssh", "new", "a.key"), Resolve(tree, FakeTree.At("work", "keys", "new", "a.key")));
    }

    [TestMethod]
    public void ACloudPlaceholderIsNoLink()
    {
        var tree = new FakeTree().Placeholder(FakeTree.At("OneDrive")).File(FakeTree.At("OneDrive", "a.txt"));

        Assert.AreEqual(FakeTree.At("OneDrive", "a.txt"), Resolve(tree, FakeTree.At("OneDrive", "a.txt")));
    }

    [TestMethod]
    public void ALoopFails()
    {
        var tree = new FakeTree().FolderLink(FakeTree.At("a"), FakeTree.At("b")).FolderLink(FakeTree.At("b"), FakeTree.At("a"));

        Assert.IsNull(Resolve(tree, FakeTree.At("a", "x")));
    }

    [TestMethod]
    public void ALinkWhoseTargetCannotBeReadFails()
    {
        var tree = new FakeTree().UnreadableLink(FakeTree.At("work", "odd"));

        Assert.IsNull(Resolve(tree, FakeTree.At("work", "odd", "x")));
    }

    [TestMethod]
    public void ANetworkLocationIsNeverRead()
    {
        var share = FakeTree.At("net", "server", "share");
        var tree = new FakeTree().FolderLink(FakeTree.At("work", "shared"), share).FolderLink(Path.Combine(share, "deeper"), FakeTree.At("home"));
        bool IsNetwork(string p) => p.StartsWith(share, StringComparison.Ordinal);

        Assert.AreEqual(Path.Combine(share, "deeper", "x"), Resolve(tree, FakeTree.At("work", "shared", "deeper", "x"), IsNetwork));
        Assert.IsFalse(tree.Reads.Exists(IsNetwork), "nothing on the share was read");
        Assert.AreEqual(Path.Combine(share, "deeper"), Resolve(tree, Path.Combine(share, "deeper"), IsNetwork));
    }

    [TestMethod]
    public void APathThisMachineCannotHaveIsLeftAlone()
    {
        var foreign = OperatingSystem.IsWindows() ? "/home/x/.ssh" : @"C:\Users\x\.ssh";

        Assert.AreEqual(foreign, Links.Resolve(foreign));
    }
}
