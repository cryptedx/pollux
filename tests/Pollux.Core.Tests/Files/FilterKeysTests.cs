using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

[TestClass]
public sealed class FilterKeysTests
{
    [TestMethod]
    public void ATypedFilterWithMatchesSelectsTheFirstOne()
    {
        Assert.IsTrue(FilterKeys.SelectsFirstMatch("a", visibleCount: 3));
        Assert.IsTrue(FilterKeys.SelectsFirstMatch("abc", visibleCount: 1));
    }

    [TestMethod]
    public void NoTextOrNoMatchesSelectsNothing()
    {
        Assert.IsFalse(FilterKeys.SelectsFirstMatch("", visibleCount: 3));
        Assert.IsFalse(FilterKeys.SelectsFirstMatch(null, visibleCount: 3));
        Assert.IsFalse(FilterKeys.SelectsFirstMatch("a", visibleCount: 0));
    }

    [TestMethod]
    public void BackspaceClosesOnlyAnEmptyFilter()
    {
        Assert.IsTrue(FilterKeys.BackspaceCloses(""));
        Assert.IsTrue(FilterKeys.BackspaceCloses(null));
        Assert.IsFalse(FilterKeys.BackspaceCloses("a"));
    }
}
