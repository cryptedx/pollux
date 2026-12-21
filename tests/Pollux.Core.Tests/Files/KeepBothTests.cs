using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

[TestClass]
public sealed class KeepBothTests
{
    private static Func<string, bool> Taken(params string[] names) => new HashSet<string>(names, StringComparer.OrdinalIgnoreCase).Contains;

    [TestMethod]
    public void AFreeNameStaysAsItIs()
    {
        Assert.AreEqual("a.txt", KeepBoth.Name("a.txt", isDirectory: false, Taken()));
    }

    [TestMethod]
    public void ATakenNameIsNumberedFromTwoBeforeTheExtension()
    {
        Assert.AreEqual("a (2).txt", KeepBoth.Name("a.txt", isDirectory: false, Taken("a.txt")));
        Assert.AreEqual("a (3).txt", KeepBoth.Name("a.txt", isDirectory: false, Taken("A.TXT", "a (2).txt")));
    }

    [TestMethod]
    public void AFolderNumbersItsWholeName()
    {
        Assert.AreEqual("v1.2 (2)", KeepBoth.Name("v1.2", isDirectory: true, Taken("v1.2")));
    }

    [TestMethod]
    public void ADotFileNumbersItsWholeName()
    {
        Assert.AreEqual(".gitignore (2)", KeepBoth.Name(".gitignore", isDirectory: false, Taken(".gitignore")));
    }

    [TestMethod]
    public void ACopyIntoItsOwnFolderIsACopy()
    {
        Assert.AreEqual("a - Copy.txt", KeepBoth.CopyName("a.txt", isDirectory: false, Taken("a.txt")));
        Assert.AreEqual("a - Copy (2).txt", KeepBoth.CopyName("a.txt", isDirectory: false, Taken("a.txt", "a - Copy.txt")));
        Assert.AreEqual("v1.2 - Copy", KeepBoth.CopyName("v1.2", isDirectory: true, Taken("v1.2")));
    }

    [TestMethod]
    public void ANameFromPartsIsNumberedTheSameWay()
    {
        Assert.AreEqual("New folder", KeepBoth.Numbered("New folder", "", Taken()));
        Assert.AreEqual("new (2).txt", KeepBoth.Numbered("new", ".txt", Taken("new.txt")));
    }

    [TestMethod]
    public void TakenInAFolderMeansAFileOrFolderOfThatName()
    {
        var dir = Directory.CreateTempSubdirectory("pollux-keepboth-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "a.txt"), "");
            Directory.CreateDirectory(Path.Combine(dir.FullName, "b"));
            var taken = KeepBoth.TakenIn(dir.FullName);

            Assert.IsTrue(taken("a.txt"));
            Assert.IsTrue(taken("b"));
            Assert.IsFalse(taken("c"));
            Assert.AreEqual("b (2)", KeepBoth.Name("b", isDirectory: true, taken));
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
