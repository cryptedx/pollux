using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

/// <summary><see cref="Links.Walk(string, Func{FileEntry, bool}?, Action{string, Exception}?, CancellationToken)"/> and Classify against a tree in memory.</summary>
[TestClass]
public sealed class LinksWalkTests
{
    private static readonly string Work = FakeTree.At("work");

    private static List<string> Walk(FakeTree tree, Func<FileEntry, bool>? skip = null, Action<string, Exception>? unreadable = null) =>
        [.. Links.Walk(Work, skip, unreadable, tree, default).Select(e => e.IsLink ? e.RelativePath + " ->" : e.RelativePath)];

    private static string Rel(params string[] names) => Path.Combine(names);

    [TestMethod]
    public void ACloudPlaceholderIsEnteredLikeAnyFolder()
    {
        var tree = new FakeTree().Placeholder(FakeTree.At("work", "OneDrive")).File(FakeTree.At("work", "OneDrive", "plan.docx"));

        CollectionAssert.AreEqual(new[] { "OneDrive", Rel("OneDrive", "plan.docx") }, Walk(tree));
    }

    [TestMethod]
    public void AJunctionIsListedAsALinkAndNotEntered()
    {
        var tree = new FakeTree()
            .File(FakeTree.At("elsewhere", "secret.key"))
            .FolderLink(FakeTree.At("work", "keys"), FakeTree.At("elsewhere"))
            .File(FakeTree.At("work", "readme.md"));

        CollectionAssert.AreEqual(new[] { "keys ->", "readme.md" }, Walk(tree));
        Assert.IsFalse(tree.Reads.Contains(FakeTree.At("elsewhere")), "the target is never listed");
    }

    [TestMethod]
    public void AFileLinkIsListedAsALinkWithItsTarget()
    {
        var tree = new FakeTree().FileLink(FakeTree.At("work", "notes.txt"), @"\??\C:\Users\me\.ssh\id_rsa");

        var entry = Links.Walk(Work, null, null, tree, default).Single();

        Assert.AreEqual(new Link(@"C:\Users\me\.ssh\id_rsa"), entry.Link);
    }

    [TestMethod]
    public void AReparsePointWhoseTargetCannotBeReadCountsAsALinkAndIsNotEntered()
    {
        var tree = new FakeTree().UnreadableLink(FakeTree.At("work", "odd")).File(FakeTree.At("work", "odd", "inside.txt"));

        var entry = Links.Walk(Work, null, null, tree, default).Single();

        Assert.AreEqual(new Link(null), entry.Link);
    }

    [TestMethod]
    public void AFolderThatCannotBeReadIsReportedAndTheWalkGoesOn()
    {
        var tree = new FakeTree().UnreadableFolder(FakeTree.At("work", "locked")).File(FakeTree.At("work", "open", "a.txt"));
        var reported = new List<string>();

        var entries = Walk(tree, unreadable: (folder, _) => reported.Add(folder));

        CollectionAssert.AreEqual(new[] { "locked", "open", Rel("open", "a.txt") }, entries);
        CollectionAssert.AreEqual(new[] { FakeTree.At("work", "locked") }, reported);
    }

    [TestMethod]
    public void SkippedEntriesAreNeitherListedNorEntered()
    {
        var tree = new FakeTree().File(FakeTree.At("work", ".git", "config")).File(FakeTree.At("work", "src", "a.cs"));

        var entries = Walk(tree, skip: e => e.Name == ".git");

        CollectionAssert.AreEqual(new[] { "src", Rel("src", "a.cs") }, entries);
        Assert.IsFalse(tree.Reads.Contains(FakeTree.At("work", ".git")));
    }

    [TestMethod]
    public void NearerEntriesComeFirst()
    {
        var tree = new FakeTree().File(FakeTree.At("work", "a", "b", "deep.txt")).File(FakeTree.At("work", "z.txt"));

        CollectionAssert.AreEqual(new[] { "a", "z.txt", Rel("a", "b"), Rel("a", "b", "deep.txt") }, Walk(tree));
    }

    [TestMethod]
    public void TheWalkedFolderIsEnteredEvenWhenItIsALink()
    {
        var tree = new FakeTree().FolderLink(Work, FakeTree.At("real")).File(FakeTree.At("work", "a.txt"));

        CollectionAssert.AreEqual(new[] { "a.txt" }, Walk(tree));
    }

    [TestMethod]
    public void AMissingFolderOrAFileHasNothingBelow()
    {
        var tree = new FakeTree().File(FakeTree.At("other.txt"));

        Assert.AreEqual(0, Links.Walk(Work, null, null, tree, default).Count());
        Assert.AreEqual(0, Links.Walk(FakeTree.At("other.txt"), null, null, tree, default).Count());
    }

    [TestMethod]
    public void ACancelledWalkThrows()
    {
        var tree = new FakeTree().File(FakeTree.At("work", "a.txt"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsExactly<OperationCanceledException>(() => Links.Walk(Work, null, null, tree, cts.Token).ToList());
    }

    [TestMethod]
    public void ClassifyReadsOnlyReparsePoints()
    {
        var tree = new FakeTree().File(FakeTree.At("work", "a.txt")).Placeholder(FakeTree.At("work", "cloud"));

        Assert.IsNull(Links.Classify(FakeTree.At("work", "a.txt"), FileAttributes.Archive, tree));
        Assert.IsEmpty(tree.Reads, "an entry without the reparse attribute is never read");
        Assert.IsNull(Links.Classify(FakeTree.At("work", "cloud"), FileAttributes.Directory | FileAttributes.ReparsePoint, tree), "a placeholder is no Link");
    }

    [TestMethod]
    [DataRow(@"\??\C:\x", @"C:\x")]
    [DataRow(@"\\?\C:\x", @"C:\x")]
    [DataRow(@"\??\UNC\server\share", @"\\server\share")]
    [DataRow(@"\\?\UNC\server\share", @"\\server\share")]
    [DataRow(@"..\x", @"..\x")]
    public void LinkTargetsLoseTheirDevicePrefix(string stored, string target) => Assert.AreEqual(target, Links.CleanTarget(stored));
}
