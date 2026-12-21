using Pollux.Core.Updates;

namespace Pollux.Core.Tests.Updates;

[TestClass]
public sealed class UpgradeLedgerTests
{
    private static WingetPackage Pkg(string id, string available) => new(id, id, "Unknown", available, "winget");

    [TestMethod]
    public void HidesAPackageAlreadyUpgradedToTheListedVersion()
    {
        var ledger = new UpgradeLedger();
        ledger.Record(Pkg("Foo.Bar", "2.0"));

        var left = ledger.Filter([Pkg("foo.bar", "2.0"), Pkg("Baz.Qux", "1.0")]);

        CollectionAssert.AreEqual(new[] { "Baz.Qux" }, left.Select(p => p.Id).ToArray());
    }

    [TestMethod]
    public void ShowsThePackageAgainWhenANewerVersionAppears()
    {
        var ledger = new UpgradeLedger();
        ledger.Record(Pkg("Foo.Bar", "2.0"));

        Assert.AreEqual(1, ledger.Filter([Pkg("Foo.Bar", "2.1")]).Count);
    }
}
