using Pollux.Core.Origins;

namespace Pollux.Core.Tests.Origins;

/// <summary>
/// Where a file comes from (SECURITY.md S-10, S-12, S-25, S-28, S-30), on a machine whose Downloads was moved to D:\,
/// whose Desktop OneDrive took over, with a synced SharePoint library and drive N: mapped to a share.
/// </summary>
[TestClass]
public sealed class OriginTests
{
    private const string InternetZone = "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/a.exe\r\n";
    private const string IntranetZone = "[ZoneTransfer]\r\nZoneId=1\r\n";

    private static FakeMachine Machine()
    {
        var machine = new FakeMachine(new Dictionary<string, string>
        {
            ["USERPROFILE"] = @"C:\Users\marko",
            ["LOCALAPPDATA"] = @"C:\Users\marko\AppData\Local",
            ["TEMP"] = @"C:\Users\marko\AppData\Local\Temp",
            ["TMP"] = @"C:\Temp",
            ["SystemRoot"] = @"C:\Windows",
            ["OneDrive"] = @"C:\Users\marko\OneDrive - Contoso",
            ["OneDriveCommercial"] = @"C:\Users\marko\OneDrive - Contoso",
            ["OneDriveConsumer"] = @"C:\Users\marko\OneDrive",
        });
        machine.Folders[KnownFolder.Downloads] = @"D:\Downloads";
        machine.Folders[KnownFolder.Desktop] = @"C:\Users\marko\OneDrive - Contoso\Desktop";
        machine.Folders[KnownFolder.PublicDesktop] = @"C:\Users\Public\Desktop";
        machine.Roots.Add(@"C:\Users\marko\Contoso\Team Site - Documents");
        machine.NetworkDrives.Add(@"N:\");
        return machine;
    }

    [TestMethod]
    [DataRow(@"C:\repos\app\README.md", OriginKind.Local, null)]
    [DataRow(@"D:\Downloads\setup.exe", OriginKind.UntrustedPlace, "Downloads")]
    [DataRow(@"C:\Users\marko\Downloads\setup.exe", OriginKind.UntrustedPlace, "Downloads")]
    [DataRow(@"c:\users\MARKO\downloads\setup.exe", OriginKind.UntrustedPlace, "Downloads")]
    [DataRow(@"D:\Downloads", OriginKind.UntrustedPlace, "Downloads")]
    [DataRow(@"D:\DownloadsArchive\setup.exe", OriginKind.Local, null)]
    [DataRow(@"C:\Users\marko\Desktop\note.txt", OriginKind.UntrustedPlace, "Desktop")]
    [DataRow(@"C:\Users\marko\OneDrive - Contoso\Desktop\note.txt", OriginKind.UntrustedPlace, "Desktop")]
    [DataRow(@"C:\Users\Public\Desktop\tool.lnk", OriginKind.UntrustedPlace, "Desktop")]
    [DataRow(@"C:\Users\marko\AppData\Local\Temp\x\a.md", OriginKind.UntrustedPlace, "Temp")]
    [DataRow(@"C:\Temp\a.md", OriginKind.UntrustedPlace, "Temp")]
    [DataRow(@"C:\Windows\Temp\a.md", OriginKind.UntrustedPlace, "Temp")]
    [DataRow(@"C:\Users\marko\AppData\Local\Microsoft\Windows\INetCache\Content.Outlook\x\invoice.pdf", OriginKind.UntrustedPlace, "browser cache")]
    [DataRow(@"C:\Users\marko\AppData\Local\Microsoft\Edge\a.txt", OriginKind.Local, null)]
    [DataRow(@"C:\Users\marko\OneDrive - Contoso\Shared with me\spec.docx", OriginKind.UntrustedPlace, "OneDrive")]
    [DataRow(@"C:\Users\marko\OneDrive\notes.txt", OriginKind.UntrustedPlace, "OneDrive")]
    [DataRow(@"C:\Users\marko\Contoso\Team Site - Documents\minutes.docx", OriginKind.UntrustedPlace, @"cloud-synced folder C:\Users\marko\Contoso\Team Site - Documents")]
    [DataRow(@"C:\Users\marko\Contoso\notes.txt", OriginKind.Local, null)]
    [DataRow(@"C:\Users\marko\Documents\plan.txt", OriginKind.Local, null)]
    [DataRow(@"C:\Users\marko", OriginKind.Local, null)]
    [DataRow(@"\\fileserver\team\handover.md", OriginKind.Network, @"network location \\fileserver\team\handover.md")]
    [DataRow(@"N:\team\handover.md", OriginKind.Network, "network drive N:")]
    [DataRow(@"n:\team\handover.md", OriginKind.Network, "network drive n:")]
    public void APathLiesWhereItsFolderIs(string path, OriginKind kind, string? where) =>
        Assert.AreEqual(new FileOrigin(kind, where), Machine().Origin.Place(path), path);

    [TestMethod]
    [DataRow(@"C:\Users\marko\Down*\setup.exe")]
    [DataRow(@"C:\Users\*\Downloads\setup.exe")]
    [DataRow(@"C:\Users\marko\Download?\setup.exe")]
    [DataRow(@"C:\Users\marko\Downloa[a-z]s\setup.exe")]
    [DataRow(@"D:\*\setup.exe")]
    public void APathWithWildcardsLiesInAPlaceWhenSomeNameItStandsForWould(string path) =>
        Assert.AreEqual(OriginKind.UntrustedPlace, Machine().Origin.Place(path).Kind, path);

    [TestMethod]
    public void PlaceReadsNothingOfTheFile()
    {
        var machine = Machine();
        machine.Zones[@"C:\repos\app\setup.exe"] = ZoneMark.Of(InternetZone);

        Assert.AreEqual(FileOrigin.Local, machine.Origin.Place(@"C:\repos\app\setup.exe"));
        Assert.IsEmpty(machine.ZoneReads);
    }

    [TestMethod]
    public void WithoutOneDriveNothingBelowTheProfileIsAnUntrustedPlace()
    {
        var machine = Machine();
        machine.Variables.Remove("OneDrive");
        machine.Variables.Remove("OneDriveCommercial");
        machine.Variables.Remove("OneDriveConsumer");
        machine.Folders.Remove(KnownFolder.Desktop);

        Assert.AreEqual(FileOrigin.Local, machine.Origin.Place(@"C:\Users\marko\OneDrive - Contoso\Shared with me\spec.docx"));
        Assert.AreEqual(FileOrigin.Local, machine.Origin.Place(@"C:\Users\marko\Documents\plan.txt"));
    }

    [TestMethod]
    [DataRow(@"C:\repos\app\setup.exe", null, OriginKind.Local)]
    [DataRow(@"C:\repos\app\setup.exe", IntranetZone, OriginKind.Local)]
    [DataRow(@"C:\repos\app\setup.exe", InternetZone, OriginKind.Internet)]
    [DataRow(@"D:\Downloads\setup.exe", null, OriginKind.UntrustedPlace)]
    [DataRow(@"D:\Downloads\setup.exe", "[ZoneTransfer]\r\nZoneId=2\r\n", OriginKind.UntrustedPlace)]
    [DataRow(@"D:\Downloads\setup.exe", InternetZone, OriginKind.Internet)]
    [DataRow(@"D:\Downloads\setup.exe", "[ZoneTransfer]\r\nZoneId=4\r\n", OriginKind.Internet)]
    public void AFileComesFromTheInternetWhenItsMarkSaysSo(string path, string? zone, OriginKind kind)
    {
        var machine = Machine();
        if (zone is not null) machine.Zones[path] = ZoneMark.Of(zone);

        Assert.AreEqual(kind, machine.Origin.Of(path).Kind);
    }

    [TestMethod]
    [DataRow(@"C:\repos\app\setup.exe")]
    [DataRow(@"D:\Downloads\setup.exe")]
    public void AMarkThatCannotBeReadNowMakesTheOriginUnknown(string path)
    {
        var machine = Machine();
        machine.Zones[path] = ZoneMark.Locked;

        Assert.AreEqual(OriginKind.Unknown, machine.Origin.Of(path).Kind);
    }

    [TestMethod]
    [DataRow(@"\\fileserver\team\handover.docx")]
    [DataRow(@"N:\team\handover.docx")]
    public void ANetworkFileIsNetworkWithoutReadingItsMark(string path)
    {
        var machine = Machine();
        machine.Zones[path] = ZoneMark.Of(IntranetZone);

        Assert.AreEqual(OriginKind.Network, machine.Origin.Of(path).Kind);
        Assert.IsEmpty(machine.ZoneReads, "reading the stream would contact the host");
    }

    // Moved from the preview policy (S-28, S-30): only ZoneId in [ZoneTransfer] counts, and anything unclear there is the Internet.
    [TestMethod]
    [DataRow("[ZoneTransfer]\r\nZoneId=0\r\n", false)]
    [DataRow("[ZoneTransfer]\r\nZoneId=1", false)]
    [DataRow("[ZoneTransfer]\nZoneId=2\nHostUrl=file://server/x", false)]
    [DataRow("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://example.com/\r\nHostUrl=https://example.com/a.docx\r\n", true)]
    [DataRow("[ZoneTransfer]\r\nzoneid = 4\r\n", true)]
    [DataRow("[ZoneTransfer]\r\nZoneId=x\r\n", true)]
    [DataRow("[ZoneTransfer]\r\nZoneId\r\n", true)]
    [DataRow("", true)]
    [DataRow("[ZoneTransfer]\r\n", true)]
    [DataRow("[Other]\r\nZoneId=0\r\n[ZoneTransfer]\r\nZoneId=3\r\n", true)]
    [DataRow("[Other]\r\nZoneId=0\r\n", true)]
    [DataRow("ZoneId=0\r\n", true)]
    [DataRow("[ZoneTransfer]\r\nZoneId=1\r\n[Other]\r\nZoneId=4\r\n", false)]
    [DataRow("  [ zonetransfer ]  \r\n\t ZONEID =  2 \r\n", false)]
    [DataRow("\uFEFF[ZoneTransfer]\r\nZoneId=0\r\n", false)]
    [DataRow("[ZoneTransfer]\r\nZoneIdX=0\r\nZoneId=3\r\n", true)]
    [DataRow("[ZoneTransfer]\r\nZoneIdX=0\r\n", true)]
    [DataRow("[ZoneTransfer]\r\nZoneId=0\r\nZoneId=3\r\n", true)]
    [DataRow("[ZoneTransfer]\r\n;ZoneId=0\r\n", true)]
    [DataRow("[ZoneTransfer\r\nZoneId=0\r\n", true)]
    [DataRow("[ZoneTransfer]\r\nZoneId=-1\r\n", true)]
    public void OnlyAZoneIdBelowInternetInTheZoneTransferSectionKeepsAFileLocal(string zone, bool internet)
    {
        var machine = Machine();
        machine.Zones[@"C:\repos\app\a.docx"] = ZoneMark.Of(zone);

        Assert.AreEqual(internet ? OriginKind.Internet : OriginKind.Local, machine.Origin.Of(@"C:\repos\app\a.docx").Kind);
    }

    [TestMethod]
    public void TheUntrustedPlacesAreEveryRootOfThisMachine()
    {
        CollectionAssert.AreEquivalent(
            new[]
            {
                @"D:\Downloads", Path.Combine(@"C:\Users\marko", "Downloads"),
                @"C:\Users\marko\OneDrive - Contoso\Desktop", Path.Combine(@"C:\Users\marko", "Desktop"), @"C:\Users\Public\Desktop",
                @"C:\Users\marko\AppData\Local\Temp", @"C:\Temp", Path.Combine(@"C:\Users\marko\AppData\Local", "Temp"), Path.Combine(@"C:\Windows", "Temp"),
                Path.Combine(@"C:\Users\marko\AppData\Local", "Microsoft", "Windows", "INetCache"),
                @"C:\Users\marko\OneDrive - Contoso", @"C:\Users\marko\OneDrive - Contoso", @"C:\Users\marko\OneDrive",
                @"C:\Users\marko\Contoso\Team Site - Documents",
            },
            Machine().Origin.UntrustedPlaces().ToArray());
    }

    [TestMethod]
    public void AMachineWithoutTheseFoldersHasNoUntrustedPlaces() =>
        Assert.IsEmpty(new FakeMachine().Origin.UntrustedPlaces());

    [TestMethod]
    public void DownloadsIsTheKnownFolderWhereverItWasMoved() =>
        Assert.AreEqual(@"D:\Downloads", Machine().Origin.Downloads);

    [TestMethod]
    public void WithoutTheKnownFolderDownloadsIsInTheProfile()
    {
        var machine = Machine();
        machine.Folders.Remove(KnownFolder.Downloads);

        Assert.AreEqual(Path.Combine(@"C:\Users\marko", "Downloads"), machine.Origin.Downloads);
        Assert.IsNull(new FakeMachine().Origin.Downloads);
    }

    [TestMethod]
    public void CarryingAMarkCopiesItByteForByte()
    {
        var machine = Machine();
        machine.Zones[@"D:\Downloads\setup.exe"] = ZoneMark.Of(InternetZone);

        Assert.IsTrue(machine.Origin.CarryMark(@"D:\Downloads\setup.exe", @"C:\tools\setup.exe"));
        Assert.AreEqual(ZoneMark.Of(InternetZone), machine.Zones[@"C:\tools\setup.exe"]);
    }

    [TestMethod]
    public void AFileWithoutAMarkHasNothingToCarry()
    {
        var machine = Machine();
        machine.WithoutStreams.Add(@"E:\");

        Assert.IsTrue(machine.Origin.CarryMark(@"C:\repos\app\a.txt", @"C:\tools\a.txt"));
        Assert.IsTrue(machine.Origin.CarryMark(@"C:\repos\app\a.txt", @"E:\a.txt"), "nothing is lost on a volume without streams");
        Assert.IsFalse(machine.Zones.ContainsKey(@"C:\tools\a.txt"));
    }

    // S-25 for copies: a mark held open by an indexer or a download must not be lost silently.
    [TestMethod]
    public void AMarkThatCannotBeReadNowIsCarriedAsTheInternetZone()
    {
        var machine = Machine();
        machine.Zones[@"D:\Downloads\setup.exe"] = ZoneMark.Locked;

        Assert.IsTrue(machine.Origin.CarryMark(@"D:\Downloads\setup.exe", @"C:\tools\setup.exe"));
        Assert.AreEqual(OriginKind.Internet, machine.Origin.Of(@"C:\tools\setup.exe").Kind);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ATargetThatCannotTakeTheMarkLosesIt(bool locked)
    {
        var machine = Machine();
        machine.Zones[@"D:\Downloads\setup.exe"] = locked ? ZoneMark.Locked : ZoneMark.Of(InternetZone);
        machine.WithoutStreams.Add(@"E:\");

        Assert.IsFalse(machine.Origin.CarryMark(@"D:\Downloads\setup.exe", @"E:\setup.exe"));
    }

    [TestMethod]
    public void TheMarkLostMessageSaysWhatItMeans()
    {
        Assert.AreEqual("3 file(s) could not keep the Mark-of-the-Web, Windows will not warn before opening them", Origin.MarkLost(3));
        StringAssert.StartsWith(Origin.MarkLost(@"E:\setup.exe"), @"E:\setup.exe: copied, but its Mark-of-the-Web");
        StringAssert.EndsWith(Origin.MarkLost(@"E:\setup.exe"), "so Windows will not warn before opening it.");
    }
}
