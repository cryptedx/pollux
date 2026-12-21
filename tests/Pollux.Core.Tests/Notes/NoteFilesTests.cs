using Pollux.Core.Notes;

namespace Pollux.Core.Tests.Notes;

/// <summary>Which files the Notes list reads (SECURITY.md S-30), on real temporary folders.</summary>
[TestClass]
public sealed class NoteFilesTests
{
    private string _root = null!;
    private string _notes = null!;
    private string _outside = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pollux-notes-" + Guid.NewGuid().ToString("N"))).FullName;
        _notes = Directory.CreateDirectory(Path.Combine(_root, "Notes")).FullName;
        _outside = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private static string Note(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# note\n");
        return path;
    }

    [TestMethod]
    public void MarkdownFilesInTheFolderAndItsSubfoldersAreListed()
    {
        var top = Note(Path.Combine(_notes, "a.md"));
        var nested = Note(Path.Combine(_notes, "work", "b.MD"));
        Note(Path.Combine(_notes, "c.txt"));

        CollectionAssert.AreEquivalent(new[] { top, nested }, NoteFiles.Enumerate(_notes).ToList());
    }

    [TestMethod]
    public void LinksToFoldersAndFilesOutsideTheNotesFolderAreNotFollowed()
    {
        var inside = Note(Path.Combine(_notes, "mine.md"));
        Note(Path.Combine(_outside, "secret.md"));
        Directory.CreateSymbolicLink(Path.Combine(_notes, "linked"), _outside);
        File.CreateSymbolicLink(Path.Combine(_notes, "secret.md"), Path.Combine(_outside, "secret.md"));

        CollectionAssert.AreEquivalent(new[] { inside }, NoteFiles.Enumerate(_notes).ToList());
    }

    [TestMethod]
    public void AMissingFolderHasNoNotes() =>
        Assert.AreEqual(0, NoteFiles.Enumerate(Path.Combine(_root, "missing")).Count());
}
