using Pollux.Core.Files;

namespace Pollux.Core.Tests.Files;

[TestClass]
public sealed class SelectionStartTests
{
    [TestMethod]
    public void DownStartsAtTheFirstEntry() => Assert.AreEqual(0, SelectionStart.Index(5, down: true));

    [TestMethod]
    public void UpStartsAtTheLastEntry() => Assert.AreEqual(4, SelectionStart.Index(5, down: false));

    [TestMethod]
    public void AnEmptyListHasNothingToSelect()
    {
        Assert.AreEqual(-1, SelectionStart.Index(0, down: true));
        Assert.AreEqual(-1, SelectionStart.Index(0, down: false));
    }
}
