using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

[TestClass]
public sealed class TypeToFilterTests
{
    [TestMethod]
    public void TypeAheadModeNeverOpensTheFilter()
    {
        Assert.IsFalse(TypeToFilter.OpensFilter(TypeToFilter.TypeAhead, 'a', isHome: false, isSearchActive: false));
        Assert.IsFalse(TypeToFilter.OpensFilter(TypeToFilter.TypeAhead, '7', isHome: false, isSearchActive: false));
    }

    [TestMethod]
    public void FilterModeOpensTheFilterForLettersAndDigits()
    {
        Assert.IsTrue(TypeToFilter.OpensFilter(TypeToFilter.Filter, 'a', isHome: false, isSearchActive: false));
        Assert.IsTrue(TypeToFilter.OpensFilter(TypeToFilter.Filter, 'A', isHome: false, isSearchActive: false));
        Assert.IsTrue(TypeToFilter.OpensFilter(TypeToFilter.Filter, '7', isHome: false, isSearchActive: false));
        Assert.IsTrue(TypeToFilter.OpensFilter(TypeToFilter.Filter, 'ö', isHome: false, isSearchActive: false));
    }

    [TestMethod]
    public void FilterModeLeavesOtherCharactersToTypeAhead()
    {
        Assert.IsFalse(TypeToFilter.OpensFilter(TypeToFilter.Filter, '.', isHome: false, isSearchActive: false));
        Assert.IsFalse(TypeToFilter.OpensFilter(TypeToFilter.Filter, '-', isHome: false, isSearchActive: false));
    }

    [TestMethod]
    public void HomeAndFolderSearchKeepTypeAhead()
    {
        Assert.IsFalse(TypeToFilter.OpensFilter(TypeToFilter.Filter, 'a', isHome: true, isSearchActive: false));
        Assert.IsFalse(TypeToFilter.OpensFilter(TypeToFilter.Filter, 'a', isHome: false, isSearchActive: true));
    }

    [TestMethod]
    public void TheSettingIsReadIgnoringCase() =>
        Assert.IsTrue(TypeToFilter.OpensFilter("Filter", 'a', isHome: false, isSearchActive: false));

    [TestMethod]
    public void AnUnknownOrMissingSettingMeansTypeAhead()
    {
        Assert.IsFalse(TypeToFilter.OpensFilter("bogus", 'a', isHome: false, isSearchActive: false));
        Assert.IsFalse(TypeToFilter.OpensFilter("", 'a', isHome: false, isSearchActive: false));
        Assert.IsFalse(TypeToFilter.OpensFilter(null, 'a', isHome: false, isSearchActive: false));
    }
}
