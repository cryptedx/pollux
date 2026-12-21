using Pollux.Core.Origins;

namespace Pollux.Core.Tests.Origins;

/// <summary>The real machine's zone streams (S-25): locked is not missing, and nothing happens off Windows.</summary>
[TestClass]
public sealed class WindowsMachineTests
{
    private const string InternetZone = "[ZoneTransfer]\r\nZoneId=3\r\n";

    [TestMethod]
    public void AStreamInUseOrDeniedIsUnreadableNotUnmarked()
    {
        Assert.IsTrue(WindowsMachine.IsLockedOrDenied(new IOException("in use", unchecked((int)0x80070020))));
        Assert.IsTrue(WindowsMachine.IsLockedOrDenied(new IOException("locked", unchecked((int)0x80070021))));
        Assert.IsTrue(WindowsMachine.IsLockedOrDenied(new UnauthorizedAccessException()));
    }

    [TestMethod]
    public void NoStreamOrNoStreamSupportStillMeansNoMark()
    {
        // exFAT sticks and SMB shares without streams: previews must keep working there.
        Assert.IsFalse(WindowsMachine.IsLockedOrDenied(new FileNotFoundException()));
        Assert.IsFalse(WindowsMachine.IsLockedOrDenied(new IOException("invalid name", unchecked((int)0x8007007B))));
        Assert.IsFalse(WindowsMachine.IsLockedOrDenied(new NotSupportedException()));
    }

    [TestMethod]
    public void ZoneStreamsAndKnownFoldersAreNothingOffWindows()
    {
        if (OperatingSystem.IsWindows()) Assert.Inconclusive("Covers non-Windows behaviour only.");
        var folder = Directory.CreateTempSubdirectory("pollux-origin-");
        try
        {
            var file = Path.Combine(folder.FullName, "a.txt");
            File.WriteAllText(file, "a");
            var machine = new WindowsMachine();

            Assert.IsFalse(machine.WriteZone(file, InternetZone));
            Assert.AreEqual(ZoneMark.None, machine.ReadZone(file));
            Assert.AreEqual(1, Directory.GetFiles(folder.FullName).Length, "no stray 'a.txt:Zone.Identifier' file may appear");
            Assert.IsNull(machine.KnownFolderPath(KnownFolder.Downloads));
            Assert.IsEmpty(machine.SyncRoots());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void AZoneStreamIsWrittenAndReadByteForByteOnWindows()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Zone streams exist only on Windows (NTFS).");
        var folder = Directory.CreateTempSubdirectory("pollux-origin-");
        try
        {
            var file = Path.Combine(folder.FullName, "a.txt");
            File.WriteAllText(file, "a");
            var machine = new WindowsMachine();
            if (!machine.WriteZone(file, InternetZone + "HostUrl=https://example.com/\u00e4\r\n")) Assert.Inconclusive("The temp folder does not support alternate data streams.");

            Assert.AreEqual(ZoneMark.Of(InternetZone + "HostUrl=https://example.com/\u00e4\r\n"), machine.ReadZone(file));
            Assert.IsNotNull(machine.KnownFolderPath(KnownFolder.Downloads), "the shell knows Downloads");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // S-25: an indexer or the browser holding Zone.Identifier open must not turn a download into a local file.
    [TestMethod]
    public void AZoneStreamHeldOpenIsUnreadableAndCarriedAsTheInternetZoneOnWindows()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Zone streams exist only on Windows (NTFS).");
        var folder = Directory.CreateTempSubdirectory("pollux-origin-");
        try
        {
            var file = Path.Combine(folder.FullName, "a.txt");
            var copy = Path.Combine(folder.FullName, "b.txt");
            File.WriteAllText(file, "a");
            File.WriteAllText(copy, "a");
            var machine = new WindowsMachine();
            var origin = new Origin(machine);
            if (!machine.WriteZone(file, "[ZoneTransfer]\r\nZoneId=1\r\n")) Assert.Inconclusive("The temp folder does not support alternate data streams.");

            using (new FileStream(file + ":Zone.Identifier", FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.AreEqual(ZoneMark.Locked, machine.ReadZone(file));
                Assert.AreEqual(OriginKind.Unknown, origin.Of(file).Kind);
                Assert.IsTrue(origin.CarryMark(file, copy));
            }

            Assert.AreEqual(OriginKind.Internet, origin.Of(copy).Kind);
            Assert.AreEqual(ZoneMark.Of("[ZoneTransfer]\r\nZoneId=1\r\n"), machine.ReadZone(file), "once released, the mark reads again");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void TheCloudSyncedFoldersOfThisMachineAreUntrustedPlacesOnWindows()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Sync roots exist only on Windows.");
        var roots = new WindowsMachine().SyncRoots().Append(Environment.GetEnvironmentVariable("OneDrive")).OfType<string>().ToList();
        if (roots.Count == 0) Assert.Inconclusive("No OneDrive or other cloud-sync root on this machine.");

        foreach (var root in roots)
        {
            Assert.AreEqual(OriginKind.UntrustedPlace, Origin.System.Place(Path.Combine(root, "x.docx")).Kind, root);
        }
    }

    [TestMethod]
    public void TheEnvironmentIsTheOneItWasGiven() =>
        Assert.AreEqual(@"C:\Users\me", new WindowsMachine(name => name == "USERPROFILE" ? @"C:\Users\me" : null).EnvironmentVariable("USERPROFILE"));
}
