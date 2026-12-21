using System.Text.Json;
using Pollux.Core.Files;
using Pollux.Core.Space;

namespace Pollux.Core.Tests.Space;

[TestClass]
public sealed class SpaceScanTests
{
    private string _root = "";

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "pollux-space-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_root, true);

    private void Write(string relative, int bytes)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    private static SpaceNode Child(SpaceNode folder, string name) => folder.Children!.Single(c => c.Name == name);

    [TestMethod]
    public void FoldersSumTheirFilesAndListTheLargestFirst()
    {
        Write("a.bin", 10);
        Write("sub/b.bin", 20);
        Write("sub/deep/c.bin", 30);

        var scan = SpaceScan.Run(_root);

        Assert.AreEqual(60, scan.Root.Size);
        CollectionAssert.AreEqual(new[] { "sub", "a.bin" }, scan.Root.Children!.Select(c => c.Name).ToArray());
        var sub = Child(scan.Root, "sub");
        Assert.AreEqual(50, sub.Size);
        CollectionAssert.AreEqual(new[] { "deep", "b.bin" }, sub.Children!.Select(c => c.Name).ToArray());
        Assert.IsNull(Child(scan.Root, "a.bin").Children);
        Assert.AreEqual(6, scan.Count);
    }

    [TestMethod]
    public void TheSizesAreThoseOfTheFolderSizer()
    {
        Write("x/1.bin", 7);
        Write("x/y/2.bin", 300);
        Write("z.bin", 5);

        Assert.AreEqual(FolderSizer.Measure(_root), SpaceScan.Run(_root).Root.Size);
    }

    [TestMethod]
    public void LinkedFoldersAreNotEntered()
    {
        Write("real/a.bin", 10);
        Directory.CreateSymbolicLink(Path.Combine(_root, "link"), Path.Combine(_root, "real"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "real", "loop"), _root);

        var scan = SpaceScan.Run(_root);

        Assert.AreEqual(10, scan.Root.Size);
        CollectionAssert.AreEqual(new[] { "real" }, scan.Root.Children!.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void NodesAreFoundByIdAndKnowTheirPath()
    {
        Write("sub/deep/c.bin", 3);
        var scan = SpaceScan.Run(_root);
        var file = Child(Child(Child(scan.Root, "sub"), "deep"), "c.bin");

        Assert.AreSame(file, scan.Node(file.Id));
        Assert.AreEqual(Path.Combine(_root, "sub", "deep", "c.bin"), scan.PathOf(file));
        Assert.AreEqual(_root, scan.PathOf(scan.Root));
        Assert.IsNull(scan.Node(-1));
        Assert.IsNull(scan.Node(scan.Count));
    }

    [TestMethod]
    public void ProgressCountsWhatWasRead()
    {
        Write("a.bin", 10);
        Write("sub/b.bin", 20);
        var progress = new SpaceScanProgress();

        SpaceScan.Run(_root, progress);

        Assert.AreEqual(2, progress.Files);
        Assert.AreEqual(1, progress.Folders);
        Assert.AreEqual(30, progress.Bytes);
    }

    [TestMethod]
    public void AMissingFolderIsUnreadableAndEmpty()
    {
        var scan = SpaceScan.Run(Path.Combine(_root, "nope"));

        Assert.AreEqual(0, scan.Root.Size);
        Assert.AreEqual(1, scan.Unreadable);
    }

    [TestMethod]
    public void ACancelledScanThrows()
    {
        Write("a.bin", 1);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsExactly<OperationCanceledException>(() => SpaceScan.Run(_root, cancellationToken: cts.Token));
    }

    [TestMethod]
    public void TheJsonCarriesTheWholeTreeWithinBudget()
    {
        Write("a.bin", 10);
        Write("sub/b.bin", 20);
        Write("empty.bin", 0);
        var scan = SpaceScan.Run(_root);

        using var doc = JsonDocument.Parse(SpaceMapJson.Write(scan, scan.Root));
        var root = doc.RootElement;

        Assert.AreEqual(30, root.GetProperty("s").GetInt64());
        Assert.IsTrue(root.GetProperty("d").GetBoolean());
        Assert.IsFalse(root.TryGetProperty("r", out _));
        var children = root.GetProperty("c").EnumerateArray().ToList();
        CollectionAssert.AreEqual(new[] { "sub", "a.bin" }, children.Select(c => c.GetProperty("n").GetString()).ToArray());
        var b = children[0].GetProperty("c")[0];
        Assert.AreEqual("b.bin", b.GetProperty("n").GetString());
        Assert.AreEqual("b.bin", scan.Node(b.GetProperty("i").GetInt32())!.Name);
        Assert.IsFalse(b.TryGetProperty("d", out _));
    }

    [TestMethod]
    public void OverBudgetTheSmallestNodesBecomeTheirFoldersRest()
    {
        Write("big.bin", 1000);
        Write("sub/s1.bin", 30);
        Write("sub/s2.bin", 20);
        Write("tiny.bin", 1);
        var scan = SpaceScan.Run(_root);

        // Root, big.bin and sub: the next largest would be s1.bin, so tiny.bin and both files of sub stay out.
        using var doc = JsonDocument.Parse(SpaceMapJson.Write(scan, scan.Root, budget: 3));
        var root = doc.RootElement;
        var children = root.GetProperty("c").EnumerateArray().ToList();

        CollectionAssert.AreEqual(new[] { "big.bin", "sub" }, children.Select(c => c.GetProperty("n").GetString()).ToArray());
        Assert.AreEqual(1, root.GetProperty("r").GetInt64());
        Assert.AreEqual(1, root.GetProperty("rc").GetInt32());
        var sub = children[1];
        Assert.IsFalse(sub.TryGetProperty("c", out _));
        Assert.AreEqual(50, sub.GetProperty("r").GetInt64());
        Assert.AreEqual(2, sub.GetProperty("rc").GetInt32());
    }

    [TestMethod]
    public void AZoomedFolderGetsItsOwnBudget()
    {
        Write("sub/s1.bin", 30);
        Write("sub/s2.bin", 20);
        var scan = SpaceScan.Run(_root);
        var sub = Child(scan.Root, "sub");

        using var doc = JsonDocument.Parse(SpaceMapJson.Write(scan, sub, budget: 3));

        Assert.AreEqual(sub.Id, doc.RootElement.GetProperty("i").GetInt32());
        Assert.AreEqual(2, doc.RootElement.GetProperty("c").GetArrayLength());
    }

    [TestMethod]
    public void TheTreeMessageCarriesTheTreeUnescaped()
    {
        Write("sub/ä & 'x' {1}.bin", 4);
        var scan = SpaceScan.Run(_root);
        var sub = Child(scan.Root, "sub");

        using var doc = JsonDocument.Parse(SpaceMapJson.Message("subtree", scan, sub));
        var message = doc.RootElement;

        Assert.AreEqual("subtree", message.GetProperty("type").GetString());
        Assert.AreEqual(Path.Combine(_root, "sub"), message.GetProperty("path").GetString());
        Assert.AreEqual(JsonValueKind.Object, message.GetProperty("tree").ValueKind);
        Assert.AreEqual("ä & 'x' {1}.bin", message.GetProperty("tree").GetProperty("c")[0].GetProperty("n").GetString());
    }

    /// <summary>A volume in memory: folders by path with their entries, file ids included.</summary>
    private sealed class FakeReader(Dictionary<string, SpaceEntry[]> folders) : ISpaceFolderReader
    {
        public IEnumerable<SpaceEntry> Read(string folder) =>
            folders.TryGetValue(folder, out var entries) ? entries : throw new DirectoryNotFoundException(folder);
    }

    private static SpaceEntry Dir(string name) => new(name, true, FileAttributes.Directory, 0);

    private static SpaceEntry Link(string name, long length, ulong id) => new(name, false, FileAttributes.Normal, length, id);

    private static SpaceNode At(SpaceScan scan, params string[] names) => names.Aggregate(scan.Root, Child);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AHardLinkedFileCountsOnceOutsideTheComponentStoreWhateverTheOrder(bool storeFirst)
    {
        string[] order = storeFirst ? ["WinSxS", "System32"] : ["System32", "WinSxS"];
        var reader = new FakeReader(new()
        {
            ["W"] = [.. order.Select(Dir)],
            [Path.Combine("W", "WinSxS")] = [Link("a.dll", 100, 7), Link("only.dll", 5, 8)],
            [Path.Combine("W", "System32")] = [Link("a.dll", 100, 7)],
        });

        var scan = SpaceScan.Run("W", reader: reader);

        Assert.AreEqual(105, scan.Root.Size);
        Assert.AreEqual(100, At(scan, "System32", "a.dll").Size);
        Assert.AreEqual(0, At(scan, "WinSxS", "a.dll").Size);
        Assert.AreEqual(5, At(scan, "WinSxS").Size);
        Assert.AreEqual(1, scan.ExtraHardLinks);
    }

    [TestMethod]
    public void AmongEqualLinksTheFirstByPathCarriesTheBytes()
    {
        var reader = new FakeReader(new()
        {
            ["R"] = [Dir("b"), Dir("a"), Link("c.bin", 10, 1)],
            [Path.Combine("R", "b")] = [Link("x.bin", 10, 1)],
            [Path.Combine("R", "a")] = [Link("x.bin", 10, 1)],
        });

        var scan = SpaceScan.Run("R", reader: reader);

        Assert.AreEqual(10, scan.Root.Size);
        Assert.AreEqual(10, At(scan, "a", "x.bin").Size);
        Assert.AreEqual(0, At(scan, "b", "x.bin").Size);
        Assert.AreEqual(0, At(scan, "c.bin").Size);
        Assert.AreEqual(2, scan.ExtraHardLinks);
    }

    [TestMethod]
    public void ALinkedFolderStaysOutAndAReparsePointThatIsNoLinkIsEntered()
    {
        const FileAttributes reparseFolder = FileAttributes.Directory | FileAttributes.ReparsePoint;
        var reader = new FakeReader(new()
        {
            ["R"] = [new SpaceEntry("junction", true, reparseFolder, 0, IsLink: true), new SpaceEntry("OneDrive", true, reparseFolder, 0)],
            [Path.Combine("R", "junction")] = [new SpaceEntry("elsewhere.bin", false, FileAttributes.Normal, 50)],
            [Path.Combine("R", "OneDrive")] = [new SpaceEntry("plan.docx", false, FileAttributes.Normal, 7)],
        });

        var scan = SpaceScan.Run("R", reader: reader);

        Assert.AreEqual(7, scan.Root.Size);
        CollectionAssert.AreEqual(new[] { "OneDrive" }, scan.Root.Children!.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void FilesWithoutIdsAreNeverMerged()
    {
        var reader = new FakeReader(new()
        {
            ["R"] = [new SpaceEntry("a.bin", false, FileAttributes.Normal, 4), new SpaceEntry("b.bin", false, FileAttributes.Normal, 4)],
        });

        var scan = SpaceScan.Run("R", reader: reader);

        Assert.AreEqual(8, scan.Root.Size);
        Assert.AreEqual(0, scan.ExtraHardLinks);
    }

    [TestMethod]
    public void TheMessageCountsTheExtraLinks()
    {
        var reader = new FakeReader(new() { ["R"] = [Link("a", 3, 9), Link("b", 3, 9)] });
        var scan = SpaceScan.Run("R", reader: reader);

        using var doc = JsonDocument.Parse(SpaceMapJson.Message("tree", scan, scan.Root));

        Assert.AreEqual(1, doc.RootElement.GetProperty("hardLinks").GetInt64());
    }

    [TestMethod]
    public void DeepTreesDoNotOverflowTheStack()
    {
        var path = _root;
        // 400 levels: deep enough for a recursive writer to matter, short enough for macOS's 1024-character paths.
        for (var i = 0; i < 400; i++) path = Path.Combine(path, "d");
        Directory.CreateDirectory(path);
        File.WriteAllBytes(Path.Combine(path, "f.bin"), new byte[5]);
        var scan = SpaceScan.Run(_root);

        using var doc = JsonDocument.Parse(SpaceMapJson.Write(scan, scan.Root), new JsonDocumentOptions { MaxDepth = 2000 });

        Assert.AreEqual(5, doc.RootElement.GetProperty("s").GetInt64());
    }

    [TestMethod]
    [DataRow("""{"type":"zoom","id":3}""", 3)]
    [DataRow("""{"type":"zoom","id":0}""", 0)]
    [DataRow("""{"type":"zoom","id":10}""", null)]
    [DataRow("""{"type":"zoom","id":-1}""", null)]
    [DataRow("""{"type":"zoom","id":1.5}""", null)]
    [DataRow("""{"type":"zoom","id":"3"}""", null)]
    [DataRow("""{"type":"zoom","id":1e40}""", null)]
    [DataRow("""{"type":"zoom"}""", null)]
    public void ThePageNamesNodesOnlyByAValidId(string json, int? expected) =>
        Assert.AreEqual(expected, WebMessage.Read("https://pollux.assets/space.html", json, WebViewKind.SpaceMap)!.Index("id", 10));
}
