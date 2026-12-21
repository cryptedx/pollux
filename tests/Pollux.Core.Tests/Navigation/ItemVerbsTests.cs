using Pollux.Core.Commands;
using Pollux.Core.Files;
using Pollux.Core.Navigation;

namespace Pollux.Core.Tests.Navigation;

[TestClass]
public sealed class ItemVerbsTests
{
    private const string Phone = "pollux:shell:uuid:1";
    private const string Photo = @"pollux:shell:uuid:1\DCIM\photo.jpg";
    private const string Applet = @"::{26EE0668-A00A-44D7-9371-BEB064C98683}\0\::{ABC}";

    // C:\x.zip is a folder called "x.zip", the others are archives.
    private static bool IsFile(string path) => path is @"C:\a.zip" or @"C:\work\a.zip";

    private static FileEntry Item(string path, bool dir = false, long size = 10) => new(Path.GetFileName(path), path, dir, size, default, 0);

    // One item of each form in each location that lists it, and the plan each verb makes of it.
    private static readonly (string Location, FileEntry Item, string Open, string Copy, string OpenWith, string Properties, string Menu, string Preview)[] Matrix =
    [
        (@"C:\work", Item(@"C:\work\a.txt"), "Launch", "Files", "Choose", "Sheet", "FileMenu", "Show"),
        (@"C:\work", Item(@"C:\work\d", dir: true), "Navigate", "Files", "Refuse", "Sheet", "FileMenu", "Show"),
        (@"C:\work", Item(@"C:\work\a.zip"), "Navigate", "Files", "Choose", "Sheet", "FileMenu", "Show"),
        (@"C:\x.zip", Item(@"C:\x.zip\f.txt"), "Launch", "Files", "Choose", "Sheet", "FileMenu", "Show"),
        (@"C:\a.zip", Item(@"C:\a.zip\b.txt"), "ExtractAndLaunch", "Extract", "ExtractAndChoose", "Refuse", "Refuse", "ExtractAndShow"),
        (@"C:\a.zip", Item(@"C:\a.zip\d", dir: true), "Navigate", "Extract", "Refuse", "Refuse", "Refuse", "None"),
        (@"C:\a.zip\d", Item(@"C:\a.zip\d\inner.zip"), "ExtractAndLaunch", "Extract", "ExtractAndChoose", "Refuse", "Refuse", "ExtractAndShow"),
        (WinPath.ThisPc, Item(@"C:\", dir: true), "Navigate", "Files", "Refuse", "Sheet", "ShellMenu", "Show"),
        (WinPath.ThisPc, Item(@"C:\Users\me\Documents", dir: true), "Navigate", "Files", "Refuse", "Sheet", "ShellMenu", "Show"),
        (WinPath.ThisPc, Item(Phone, dir: true), "Navigate", "ShellCopy", "Refuse", "ShellVerb", "ShellMenu", "None"),
        (Phone, Item(Photo), "InvokeShell", "ShellCopy", "Refuse", "ShellVerb", "ShellMenu", "None"),
        (WinPath.ControlPanel, Item(Applet), "InvokeShell", "ShellCopy", "Refuse", "ShellVerb", "ShellMenu", "None"),
        (WinPath.Network, Item(@"\\nas", dir: true), "Navigate", "Refuse", "Refuse", "Refuse", "ShellMenu", "None"),
        (@"\\nas", Item(@"\\nas\media", dir: true), "Navigate", "Files", "Refuse", "Sheet", "ShellMenu", "None"),
        (WinPath.RecycleBin, Item(@"C:\$Recycle.Bin\S-1\$Rabc.txt"), "Launch", "Files", "Choose", "Sheet", "Refuse", "Show"),
    ];

    [TestMethod]
    public void EachVerbFollowsTheItemsForm()
    {
        foreach (var (location, item, open, copy, openWith, properties, menu, preview) in Matrix)
        {
            var path = item.FullPath;
            Assert.AreEqual(open, ItemVerbs.Open(item, isFile: IsFile).GetType().Name, $"Open {path}");
            Assert.AreEqual(copy, ItemVerbs.Copy([path], IsFile).GetType().Name, $"Copy {path}");
            Assert.AreEqual(openWith, ItemVerbs.OpenWith(item, IsFile).GetType().Name, $"OpenWith {path}");
            Assert.AreEqual(properties, ItemVerbs.Properties([path], location, IsFile).GetType().Name, $"Properties {path}");
            Assert.AreEqual(menu, ItemVerbs.WindowsMenu([path], location, IsFile).GetType().Name, $"WindowsMenu {path}");
            Assert.AreEqual(preview, ItemVerbs.Preview(item, IsFile).GetType().Name, $"Preview {path}");
        }
    }

    [TestMethod]
    public void OpenActions()
    {
        Assert.AreEqual(new OpenAction.Navigate(@"C:\x"), ItemVerbs.Open(Item(@"C:\x", dir: true), isFile: IsFile));
        Assert.AreEqual(new OpenAction.Launch(@"C:\x.txt"), ItemVerbs.Open(Item(@"C:\x.txt"), isFile: IsFile));
        Assert.AreEqual(new OpenAction.Navigate(@"C:\a.zip"), ItemVerbs.Open(Item(@"C:\a.zip"), isFile: IsFile));
        Assert.AreEqual(new OpenAction.Launch(@"C:\a.zip"), ItemVerbs.Open(Item(@"C:\a.zip"), browseZips: false, isFile: IsFile));
        Assert.AreEqual(new OpenAction.ExtractAndLaunch(@"C:\a.zip\d\b.txt"), ItemVerbs.Open(Item(@"C:\a.zip\d\b.txt"), isFile: IsFile));
        Assert.AreEqual(new OpenAction.ExtractAndLaunch(@"C:\a.zip\inner.zip"), ItemVerbs.Open(Item(@"C:\a.zip\inner.zip"), isFile: IsFile));
        Assert.AreEqual(new OpenAction.Navigate(@"C:\a.zip\d"), ItemVerbs.Open(Item(@"C:\a.zip\d", dir: true), isFile: IsFile));
        Assert.AreEqual(new OpenAction.InvokeShell("uuid:1"), ItemVerbs.Open(Item(Phone), isFile: IsFile));
        Assert.AreEqual(new OpenAction.InvokeShell(Applet), ItemVerbs.Open(Item(Applet), isFile: IsFile));
        Assert.AreEqual(new OpenAction.Navigate(@"\\nas"), ItemVerbs.Open(Item(@"\\nas"), isFile: IsFile));
    }

    [TestMethod]
    public void CopyingASelection()
    {
        Assert.AreEqual(new CopyPlan.Files(), ItemVerbs.Copy([], IsFile));
        Assert.AreEqual(new CopyPlan.Files(), ItemVerbs.Copy([@"C:\work\a.txt", @"C:\work\d"], IsFile));
        Assert.AreEqual(new CopyPlan.Extract(), ItemVerbs.Copy([@"C:\a.zip\b.txt", @"C:\a.zip\d"], IsFile));
        // A shell folder may list files on disk next to shell items: Windows' copy takes both.
        Assert.AreEqual(new CopyPlan.ShellCopy(), ItemVerbs.Copy([@"C:\Users\me\Documents", Phone], IsFile));
        Assert.AreEqual(new CopyPlan.Refuse(ItemVerbs.ServerNotCopied), ItemVerbs.Copy([Phone, @"\\nas"], IsFile));
        Assert.AreEqual(new CopyPlan.Refuse(CommandGate.Unavailable), ItemVerbs.Copy([@"C:\a.zip\b.txt", @"C:\work\a.txt"], IsFile));
    }

    [TestMethod]
    public void CopyAsksWhetherAnArchiveIsAFileOnce()
    {
        var asked = 0;
        bool Counting(string path)
        {
            asked++;
            return IsFile(path);
        }

        Assert.AreEqual(new CopyPlan.Extract(), ItemVerbs.Copy([@"C:\a.zip\1", @"C:\a.zip\2", @"C:\a.zip\d\3"], Counting));
        Assert.AreEqual(1, asked);
    }

    [TestMethod]
    public void CopyingOutSaysWhatItDid()
    {
        Assert.AreEqual("Extracted 3 item(s) to Downloads", new CopyPlan.Extract().Done(3, "Downloads"));
        Assert.AreEqual("Copied 1 item(s) to Downloads", new CopyPlan.ShellCopy().Done(1, "Downloads"));
    }

    [TestMethod]
    public void OpenWithPlans()
    {
        Assert.AreEqual(new OpenWithPlan.Choose(@"C:\work\a.txt"), ItemVerbs.OpenWith(Item(@"C:\work\a.txt"), IsFile));
        Assert.AreEqual(new OpenWithPlan.ExtractAndChoose(@"C:\a.zip\b.txt"), ItemVerbs.OpenWith(Item(@"C:\a.zip\b.txt"), IsFile));
        Assert.AreEqual(new OpenWithPlan.Refuse(CommandGate.Unavailable), ItemVerbs.OpenWith(Item(Photo), IsFile));
        Assert.AreEqual(new OpenWithPlan.Refuse(null), ItemVerbs.OpenWith(Item(@"C:\work\d", dir: true), IsFile));
    }

    [TestMethod]
    public void PropertiesOfTheSelectionOrTheLocation()
    {
        Assert.AreEqual(new PropertiesPlan.Sheet(@"C:\work\a.txt"), ItemVerbs.Properties([@"C:\work\a.txt", @"C:\work\d"], @"C:\work", IsFile));
        Assert.AreEqual(new PropertiesPlan.Sheet(@"C:\work"), ItemVerbs.Properties([], @"C:\work", IsFile));
        Assert.AreEqual(new PropertiesPlan.Refuse(ItemVerbs.NoZipEntryProperties), ItemVerbs.Properties([@"C:\a.zip\b.txt"], @"C:\a.zip", IsFile));
        // A Zip Folder itself, at its root or deeper, shows the archive's sheet.
        Assert.AreEqual(new PropertiesPlan.Sheet(@"C:\a.zip"), ItemVerbs.Properties([], @"C:\a.zip", IsFile));
        Assert.AreEqual(new PropertiesPlan.Sheet(@"C:\a.zip"), ItemVerbs.Properties([], @"C:\a.zip\d", IsFile));
        Assert.AreEqual(new PropertiesPlan.ShellVerb("uuid:1"), ItemVerbs.Properties([Phone], WinPath.ThisPc, IsFile));
        Assert.AreEqual(new PropertiesPlan.ShellVerb(Locations.ThisPcParsingName), ItemVerbs.Properties([], WinPath.ThisPc, IsFile));
        // Windows has no properties for a server: SHObjectProperties shows "Unknown error", the shell item has no such verb.
        Assert.AreEqual(new PropertiesPlan.Refuse(CommandGate.Unavailable), ItemVerbs.Properties([], @"\\nas", IsFile));
        Assert.AreEqual(new PropertiesPlan.Refuse(CommandGate.Unavailable), ItemVerbs.Properties([@"\\nas"], WinPath.Network, IsFile));
        Assert.AreEqual(new PropertiesPlan.Sheet(@"\\nas\media"), ItemVerbs.Properties([@"\\nas\media"], @"\\nas", IsFile));
        Assert.AreEqual(new PropertiesPlan.Refuse(null), ItemVerbs.Properties([], WinPath.Home, IsFile));
        Assert.AreEqual(new PropertiesPlan.Refuse(null), ItemVerbs.Properties([], WinPath.RecycleBin, IsFile));
    }

    [TestMethod]
    public void WindowsMenuOfTheSelectionOrTheLocation()
    {
        static string Show(WindowsMenuPlan plan) => plan switch
        {
            WindowsMenuPlan.FileMenu f => "files: " + string.Join(" | ", f.Paths),
            WindowsMenuPlan.ShellMenu s => "shell: " + string.Join(" | ", s.Items),
            _ => plan.ToString(),
        };

        Assert.AreEqual(@"files: C:\work\a.txt | C:\work\d", Show(ItemVerbs.WindowsMenu([@"C:\work\a.txt", @"C:\work\d"], @"C:\work", IsFile)));
        Assert.AreEqual(@"files: C:\work", Show(ItemVerbs.WindowsMenu([], @"C:\work", IsFile)));
        Assert.AreEqual(@"shell: C:\ | " + Phone, Show(ItemVerbs.WindowsMenu([@"C:\", Phone], WinPath.ThisPc, IsFile)));
        Assert.AreEqual("shell: " + WinPath.ThisPc, Show(ItemVerbs.WindowsMenu([], WinPath.ThisPc, IsFile)));
        Assert.AreEqual(@"shell: \\nas", Show(ItemVerbs.WindowsMenu([], @"\\nas", IsFile)));
        Assert.AreEqual(new WindowsMenuPlan.Refuse(CommandGate.Unavailable), ItemVerbs.WindowsMenu([], @"C:\a.zip", IsFile));
        Assert.AreEqual(new WindowsMenuPlan.Refuse(null), ItemVerbs.WindowsMenu([], WinPath.Home, IsFile));
    }

    [TestMethod]
    public void PreviewsOfLargeFilesInAZipAndOfShares()
    {
        Assert.AreEqual(new PreviewPlan.ExtractAndShow(@"C:\a.zip\b.txt"), ItemVerbs.Preview(Item(@"C:\a.zip\b.txt", size: ItemVerbs.MaxZipPreviewBytes), IsFile));
        Assert.AreEqual(new PreviewPlan.None(), ItemVerbs.Preview(Item(@"C:\a.zip\b.txt", size: ItemVerbs.MaxZipPreviewBytes + 1), IsFile));
        Assert.AreEqual(new PreviewPlan.Show(), ItemVerbs.Preview(Item(@"C:\work\big.iso", size: ItemVerbs.MaxZipPreviewBytes + 1), IsFile));
        // A share is listed only when the user goes there (ADR 0010); a folder on it is previewed like any folder.
        Assert.AreEqual(new PreviewPlan.None(), ItemVerbs.Preview(Item(@"\\nas\media\", dir: true), IsFile));
        Assert.AreEqual(new PreviewPlan.Show(), ItemVerbs.Preview(Item(@"\\nas\media\films", dir: true), IsFile));
    }
}
