using Pollux.Core.Snap;

namespace Pollux.Core.Tests.Snap;

[TestClass]
public sealed class ScreenLayoutTests
{
    // A 150 % laptop (2880×1800) left of a 100 % primary monitor (2560×1440): the virtual screen starts at x = -2880.
    private static readonly SnapMonitor Laptop = new(new PixelRect(-2880, 200, 2880, 1800), 1.5);
    private static readonly SnapMonitor Primary = new(new PixelRect(0, 0, 2560, 1440), 1.0);
    private static readonly ScreenLayout Layout = new([Primary, Laptop]);

    [TestMethod]
    public void VirtualScreenSpansAllMonitors()
    {
        Assert.AreEqual(new PixelRect(-2880, 0, 5440, 2000), Layout.VirtualBounds);
    }

    [TestMethod]
    public void OverlayPointOnAScaledMonitorMapsToPhysicalPixels()
    {
        Assert.AreEqual(new PixelPoint(-2880 + 150, 200 + 75), Laptop.ToPhysical(100, 50));
        Assert.AreEqual(new PixelPoint(100, 50), Primary.ToPhysical(100, 50));
    }

    [TestMethod]
    public void PhysicalRectMapsIntoTheFrozenImage()
    {
        // The frozen image's pixel (0,0) is the top-left of the virtual screen.
        Assert.AreEqual(new PixelRect(150, 275, 300, 200), Layout.ToImage(new PixelRect(-2730, 275, 300, 200)));
        Assert.AreEqual(new PixelRect(2880, 0, 2560, 1440), Layout.ToImage(Primary.Bounds));
    }

    [TestMethod]
    public void EachMonitorsOverlayCoversExactlyItsOwnPartOfTheFrozenImage()
    {
        // The overlay on the 150 % laptop is 1920×1200 units; its far corner is the laptop's far corner in pixels.
        Assert.AreEqual(new PixelPoint(Laptop.Bounds.Right, Laptop.Bounds.Bottom), Laptop.ToPhysical(1920, 1200));
        Assert.AreEqual(new PixelPoint(Primary.Bounds.Right, Primary.Bounds.Bottom), Primary.ToPhysical(2560, 1440));

        // Side by side in the frozen image, without overlap, and both inside it.
        var laptop = Layout.ToImage(Laptop.Bounds);
        var primary = Layout.ToImage(Primary.Bounds);
        Assert.AreEqual(new PixelRect(0, 200, 2880, 1800), laptop);
        Assert.AreEqual(laptop.Right, primary.X);
        Assert.IsTrue(laptop.Bottom <= Layout.VirtualBounds.Height && primary.Bottom <= Layout.VirtualBounds.Height);
    }

    [TestMethod]
    public void AMonitorAboveThePrimaryOneShiftsTheFrozenImageUp()
    {
        // A 125 % monitor (2400×1350) above the primary one, offset to the right.
        var above = new SnapMonitor(new PixelRect(400, -1350, 2400, 1350), 1.25);
        var layout = new ScreenLayout([Primary, above]);

        Assert.AreEqual(new PixelRect(0, -1350, 2800, 2790), layout.VirtualBounds);
        Assert.AreEqual(new PixelRect(400, 0, 2400, 1350), layout.ToImage(above.Bounds));
        Assert.AreEqual(new PixelRect(0, 1350, 2560, 1440), layout.ToImage(Primary.Bounds));
        Assert.AreEqual(new PixelPoint(400 + 125, -1350 + 250), above.ToPhysical(100, 200));
    }
}
