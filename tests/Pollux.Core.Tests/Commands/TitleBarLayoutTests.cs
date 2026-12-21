using Pollux.Core.Commands;
using Pollux.Core.Settings;

namespace Pollux.Core.Tests.Commands;

[TestClass]
public sealed class TitleBarLayoutTests
{
    // Logo and version take 150, the menu bar 500.
    private static TitleBarLayout Choose(double width, MenuBarMode mode = MenuBarMode.Visible, bool commandCenter = true) =>
        TitleBarLayout.Choose(width, 150, 500, mode, commandCenter);

    [TestMethod]
    public void WideWindowsShowTheMenuBarAndTheFullBoxInTheMiddle()
    {
        Assert.AreEqual(new TitleBarLayout(MenuShape.Bar, CommandCenterShape.Box, 360, 820), Choose(2000));
    }

    [TestMethod]
    public void TheBoxMovesRightOfTheMenusWhenTheyReachPastTheMiddle()
    {
        // The middle would be (1200 - 360) / 2 = 420, inside the menus that end at 650.
        Assert.AreEqual(new TitleBarLayout(MenuShape.Bar, CommandCenterShape.Box, 360, 666), Choose(1200));
    }

    [TestMethod]
    public void TheBoxShrinksBeforeTheMenuBarCollapses()
    {
        // 1000 - 650 - 16 = 334
        Assert.AreEqual(new TitleBarLayout(MenuShape.Bar, CommandCenterShape.Box, 334, 666), Choose(1000));
    }

    [TestMethod]
    public void TheMenuBarCollapsesToTheButtonWhenTheBoxNoLongerFits()
    {
        var layout = Choose(800);

        Assert.AreEqual(MenuShape.Button, layout.Menu);
        Assert.AreEqual(CommandCenterShape.Box, layout.CommandCenter);
        Assert.AreEqual(TitleBarLayout.MaxBoxWidth, layout.BoxWidth);
    }

    [TestMethod]
    public void VeryNarrowWindowsShowTheButtonAndTheIcon()
    {
        Assert.AreEqual(new TitleBarLayout(MenuShape.Button, CommandCenterShape.Icon), Choose(350));
    }

    [TestMethod]
    public void WithoutTheCommandCenterTheMenuBarStaysAsLongAsItFits()
    {
        Assert.AreEqual(new TitleBarLayout(MenuShape.Bar, CommandCenterShape.None), Choose(700, commandCenter: false));
        Assert.AreEqual(new TitleBarLayout(MenuShape.Button, CommandCenterShape.None), Choose(600, commandCenter: false));
    }

    [TestMethod]
    public void CompactAndHiddenNeverShowTheMenuBar()
    {
        Assert.AreEqual(new TitleBarLayout(MenuShape.Button, CommandCenterShape.Box, 360, 820), Choose(2000, MenuBarMode.Compact));
        Assert.AreEqual(new TitleBarLayout(MenuShape.None, CommandCenterShape.Box, 360, 820), Choose(2000, MenuBarMode.Hidden));
        Assert.AreEqual(new TitleBarLayout(MenuShape.None, CommandCenterShape.None), Choose(2000, MenuBarMode.Hidden, commandCenter: false));
    }
}
