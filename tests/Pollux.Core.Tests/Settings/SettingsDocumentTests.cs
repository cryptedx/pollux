using System.Text.Json.Nodes;
using Pollux.Core.Settings;

namespace Pollux.Core.Tests.Settings;

[TestClass]
public sealed class SettingsDocumentTests
{
    private const string Broken = """
        {
          // the user's own settings, with a typo below
          "files": { "trustedFolders": [ "C:\\dev" ] },
          "copilot": { "cliPath": "C:\\tools\\copilot.exe" }
          "sidebar": { "visible": false }
        }
        """;

    private DirectoryInfo _dir = null!;
    private string _file = null!;

    [TestInitialize]
    public void Setup()
    {
        _dir = Directory.CreateTempSubdirectory();
        _file = Path.Combine(_dir.FullName, "settings.json");
    }

    [TestCleanup]
    public void Cleanup() => _dir.Delete(true);

    [TestMethod]
    public void OpenWritesTheDefaultsWhenTheFileIsMissing()
    {
        var doc = SettingsDocument.Open(_file);

        Assert.IsNull(doc.Error);
        Assert.AreEqual(SettingsStore.Serialize(new PolluxSettings()), File.ReadAllText(_file));
    }

    [TestMethod]
    public void UpdateChangesCurrentAndWritesTheFile()
    {
        var doc = SettingsDocument.Open(_file);

        Assert.IsTrue(doc.Update(s => s.Files.ShowHidden = true));

        Assert.IsTrue(doc.Current.Files.ShowHidden);
        Assert.IsTrue(SettingsStore.Parse(File.ReadAllText(_file)).Settings.Files.ShowHidden);
    }

    [TestMethod]
    public void ABrokenFileIsNeverOverwritten()
    {
        File.WriteAllText(_file, Broken);

        var doc = SettingsDocument.Open(_file);
        var saved = doc.Update(s => s.Files.ShowHidden = !s.Files.ShowHidden);

        Assert.IsFalse(saved);
        Assert.AreEqual(Broken, File.ReadAllText(_file));
        Assert.IsTrue(doc.Current.Files.ShowHidden, "the change still applies for this run");
        StringAssert.Contains(doc.Error, "settings.json");
        StringAssert.Contains(doc.Error, "not saved");
    }

    [TestMethod]
    public void ABrokenFileOnReloadKeepsTheSettingsLastRead()
    {
        File.WriteAllText(_file, """{ "files": { "trustedFolders": [ "C:\\dev" ] } }""");
        var doc = SettingsDocument.Open(_file);

        File.WriteAllText(_file, Broken);
        doc.Reload();

        Assert.IsNotNull(doc.Error);
        CollectionAssert.AreEqual(new[] { @"C:\dev" }, doc.Current.Files.TrustedFolders);
        Assert.IsFalse(doc.Update(s => s.Files.ShowHidden = true));
        Assert.AreEqual(Broken, File.ReadAllText(_file));
    }

    [TestMethod]
    public void ReloadingTheFixedFileEndsTheLockOut()
    {
        File.WriteAllText(_file, Broken);
        var doc = SettingsDocument.Open(_file);

        File.WriteAllText(_file, """{ "sidebar": { "visible": false } }""");
        doc.Reload();

        Assert.IsNull(doc.Error);
        Assert.IsFalse(doc.Current.Sidebar.Visible);
        Assert.IsTrue(doc.Update(s => s.Files.ShowHidden = true));
        var written = SettingsStore.Parse(File.ReadAllText(_file)).Settings;
        Assert.IsFalse(written.Sidebar.Visible);
        Assert.IsTrue(written.Files.ShowHidden);
    }

    [TestMethod]
    public void AnUpdateAfterTheFileWasFixedSavesBeforeAnyReload()
    {
        File.WriteAllText(_file, Broken);
        var doc = SettingsDocument.Open(_file);
        doc.Update(s => s.Appearance.FontSize = 20);

        File.WriteAllText(_file, """{ "sidebar": { "visible": false } }""");

        Assert.IsTrue(doc.Update(s => s.Files.ShowHidden = true));
        Assert.IsNull(doc.Error);
        var written = SettingsStore.Parse(File.ReadAllText(_file)).Settings;
        Assert.IsFalse(written.Sidebar.Visible);
        Assert.IsTrue(written.Files.ShowHidden);
        Assert.AreEqual(13, written.Appearance.FontSize, "what was changed while the file was broken gives way to the fixed file");
    }

    [TestMethod]
    public void ALockedFileIsNotWrittenAfterOpen()
    {
        File.WriteAllText(_file, """{ "files": { "trustedFolders": [ "C:\\dev" ] } }""");
        var before = File.ReadAllText(_file);

        SettingsDocument doc;
        using (Lock())
        {
            doc = SettingsDocument.Open(_file);

            StringAssert.Contains(doc.Error, "could not be read");
            Assert.AreEqual(0, doc.Current.Files.TrustedFolders.Count);
            Assert.IsFalse(doc.Update(s => s.Files.ShowHidden = true));
        }

        Assert.AreEqual(before, File.ReadAllText(_file));
        doc.Reload();
        Assert.IsNull(doc.Error);
        CollectionAssert.AreEqual(new[] { @"C:\dev" }, doc.Current.Files.TrustedFolders);
    }

    [TestMethod]
    public void ALockedFileOnReloadKeepsTheSettingsAndSavesThemOnceReadable()
    {
        File.WriteAllText(_file, """{ "files": { "trustedFolders": [ "C:\\dev" ] } }""");
        var doc = SettingsDocument.Open(_file);

        using (Lock())
        {
            doc.Reload();

            Assert.IsNotNull(doc.Error);
            CollectionAssert.AreEqual(new[] { @"C:\dev" }, doc.Current.Files.TrustedFolders);
            Assert.IsFalse(doc.Update(s => s.Files.ShowHidden = true));
        }

        Assert.IsTrue(doc.Update(s => s.Sidebar.Visible = false), "the file did not change meanwhile, so nothing in it is lost");
        Assert.IsNull(doc.Error);
        var written = SettingsStore.Parse(File.ReadAllText(_file)).Settings;
        CollectionAssert.AreEqual(new[] { @"C:\dev" }, written.Files.TrustedFolders);
        Assert.IsTrue(written.Files.ShowHidden);
        Assert.IsFalse(written.Sidebar.Visible);
    }

    [TestMethod]
    public void AnEditSavedOutsideIsNotUndoneByTheNextUpdate()
    {
        var doc = SettingsDocument.Open(_file);

        // Saved in the editor; Pollux has not reloaded yet.
        File.WriteAllText(_file, """{ "files": { "trustedFolders": [ "C:\\dev" ] } }""");
        Assert.IsTrue(doc.Update(s => s.Files.ShowHidden = true));

        var written = SettingsStore.Parse(File.ReadAllText(_file)).Settings;
        CollectionAssert.AreEqual(new[] { @"C:\dev" }, written.Files.TrustedFolders);
        Assert.IsTrue(written.Files.ShowHidden);
        CollectionAssert.AreEqual(new[] { @"C:\dev" }, doc.Current.Files.TrustedFolders);
    }

    [TestMethod]
    public void AnEditSavedOutsideWithAnErrorLocksOutTheNextUpdate()
    {
        var doc = SettingsDocument.Open(_file);

        File.WriteAllText(_file, Broken);

        Assert.IsFalse(doc.Update(s => s.Files.ShowHidden = true));
        Assert.AreEqual(Broken, File.ReadAllText(_file));
        Assert.IsNotNull(doc.Error);
    }

    [TestMethod]
    public void AFailedWriteIsReportedAndRetriedByTheNextUpdate()
    {
        var doc = SettingsDocument.Open(_file);
        var blocker = Directory.CreateDirectory(_file + ".tmp");

        Assert.IsFalse(doc.Update(s => s.Files.ShowHidden = true));
        StringAssert.Contains(doc.Error, "could not be saved");

        blocker.Delete();
        Assert.IsTrue(doc.Update(s => s.Sidebar.Visible = false));
        Assert.IsNull(doc.Error);
        var written = SettingsStore.Parse(File.ReadAllText(_file)).Settings;
        Assert.IsTrue(written.Files.ShowHidden);
        Assert.IsFalse(written.Sidebar.Visible);
    }

    [TestMethod]
    public void ReloadingWhatWasJustWrittenKeepsCurrent()
    {
        var doc = SettingsDocument.Open(_file);
        doc.Update(s => s.Files.ShowHidden = true);
        var current = doc.Current;

        doc.Reload();

        Assert.AreSame(current, doc.Current);
    }

    [TestMethod]
    public void ReloadReadsAnOutsideEdit()
    {
        var doc = SettingsDocument.Open(_file);

        File.WriteAllText(_file, """{ "appearance": { "theme": "dark" } }""");
        doc.Reload();

        Assert.AreEqual(ThemeMode.Dark, doc.Current.Appearance.Theme);
    }

    [TestMethod]
    public void ADeletedFileReadsAsTheDefaults()
    {
        var doc = SettingsDocument.Open(_file);
        doc.Update(s => s.Files.ShowHidden = true);

        File.Delete(_file);
        doc.Reload();

        Assert.IsNull(doc.Error);
        Assert.IsFalse(doc.Current.Files.ShowHidden);
        Assert.IsTrue(doc.Update(s => s.Sidebar.Visible = false));
        Assert.IsTrue(File.Exists(_file));
    }

    [TestMethod]
    public void ResetKeepsAnUnreadableFileAsBroken()
    {
        File.WriteAllText(_file, Broken);
        var doc = SettingsDocument.Open(_file);

        Assert.IsTrue(doc.Reset());

        Assert.IsNull(doc.Error);
        Assert.AreEqual(Broken, File.ReadAllText(_file + ".broken"));
        Assert.AreEqual(SettingsStore.Serialize(new PolluxSettings()), File.ReadAllText(_file));
    }

    [TestMethod]
    public void ResetOfAReadableFileWritesTheDefaultsWithoutACopy()
    {
        File.WriteAllText(_file, """{ "files": { "showHidden": true } }""");
        var doc = SettingsDocument.Open(_file);

        Assert.IsTrue(doc.Reset());

        Assert.IsFalse(doc.Current.Files.ShowHidden);
        Assert.IsFalse(File.Exists(_file + ".broken"));
        Assert.AreEqual(SettingsStore.Serialize(new PolluxSettings()), File.ReadAllText(_file));
    }

    // ---------------- null means the default ----------------

    [TestMethod]
    public void EveryNullMeansTheDefault()
    {
        var defaults = SettingsStore.Serialize(new PolluxSettings());
        var paths = ObjectPaths(JsonNode.Parse(defaults)!.AsObject(), []).ToList();
        Assert.IsTrue(paths.Count > 100, "walks the whole model");

        foreach (var path in paths)
        {
            var node = JsonNode.Parse(defaults)!.AsObject();
            var parent = path[..^1].Aggregate(node, (o, key) => o[key]!.AsObject());
            parent[path[^1]] = null;

            var result = SettingsStore.Parse(node.ToJsonString());

            Assert.IsNull(result.Error, string.Join('.', path));
            Assert.AreEqual(defaults, SettingsStore.Serialize(result.Settings), string.Join('.', path));
        }
    }

    [TestMethod]
    public void NullEntriesInListsAndMapsAreDropped()
    {
        var s = SettingsStore.Parse("""
            { "files": { "trustedFolders": [ null, "C:\\dev", null ], "columnWidths": { "name": null, "size": 80 } },
              "copilot": { "promptTemplates": [ null ] } }
            """).Settings;

        CollectionAssert.AreEqual(new[] { @"C:\dev" }, s.Files.TrustedFolders);
        Assert.AreEqual(80, s.Files.ColumnWidths.Single().Value);
        Assert.AreEqual(0, s.Copilot.PromptTemplates.Count);
    }

    private static IEnumerable<string[]> ObjectPaths(JsonObject o, string[] prefix)
    {
        foreach (var (key, value) in o)
        {
            string[] path = [.. prefix, key];
            yield return path;
            if (value is JsonObject child)
            {
                foreach (var p in ObjectPaths(child, path)) yield return p;
            }
        }
    }

    private FileStream Lock() => new(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
}
