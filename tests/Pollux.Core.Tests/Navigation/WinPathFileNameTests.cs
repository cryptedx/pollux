using Pollux.Core.Navigation;

namespace Pollux.Core.Tests.Navigation;

[TestClass]
public sealed class WinPathFileNameTests
{
    [TestMethod]
    [DataRow("notes.txt")]
    [DataRow("a b")]
    [DataRow("CONSOLE.txt")]
    [DataRow("COM10")]
    public void ValidNames(string name) => Assert.IsNull(WinPath.ValidateFileName(name));

    [TestMethod]
    [DataRow("")]
    [DataRow("  ")]
    [DataRow("a:b")]
    [DataRow("a\\b")]
    [DataRow("a\tb")]
    [DataRow("a\u0001b")]
    [DataRow("name.")]
    [DataRow("name ")]
    [DataRow("CON")]
    [DataRow("con.txt")]
    [DataRow("CON .txt")]
    [DataRow("lpt1.tar.gz")]
    public void InvalidNames(string name) => Assert.IsNotNull(WinPath.ValidateFileName(name));

    [TestMethod]
    public void LengthLimitIs255()
    {
        Assert.IsNull(WinPath.ValidateFileName(new string('a', 255)));
        Assert.AreEqual("Name is too long", WinPath.ValidateFileName(new string('a', 300)));
    }

    [TestMethod]
    public void LinksAndBatchRenameAgree()
    {
        foreach (var name in new[] { new string('a', 300), "a\u0001b", "CON .txt", "con.txt" })
        {
            Assert.AreEqual(WinPath.ValidateFileName(name), Pollux.Core.Files.Links.ValidateName(name));
            Assert.AreEqual(WinPath.ValidateFileName(name), Pollux.Core.Files.BatchRename.Validate(name));
        }
    }
}
