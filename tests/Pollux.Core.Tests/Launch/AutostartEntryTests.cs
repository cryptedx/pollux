using Pollux.Core.Launch;

namespace Pollux.Core.Tests.Launch;

/// <summary>
/// Which copy of Pollux.exe owns the Run value "Pollux": a dev clone or portable zip started with a copied profile must
/// neither take autostart from the installed Pollux nor delete it, and must not leave it pointing at itself once deleted.
/// </summary>
[TestClass]
public sealed class AutostartEntryTests
{
    private const string Installed = @"C:\Users\me\AppData\Local\Programs\Pollux\Pollux.exe";
    private const string Clone = @"C:\dev\pollux-vm\release-v1.7.0\artifacts\win-arm64\Pollux.exe";
    private const string Gone = @"C:\dev\pollux-vm\deleted-clone\artifacts\win-arm64\Pollux.exe";

    private static readonly string InstalledValue = AutostartEntry.Command(Installed);

    private static bool Exists(string path) => !path.Equals(Gone, StringComparison.OrdinalIgnoreCase);

    private static AutostartChange Decide(bool enabled, string? current, string ownExe, bool claim = false) =>
        AutostartEntry.Decide(enabled, current, ownExe, Exists, claim);

    [TestMethod]
    public void TheValueStartsTheExeInTheTray()
    {
        Assert.AreEqual($"\"{Installed}\" --background", AutostartEntry.Command(Installed));
    }

    [TestMethod]
    public void NoValueIsWrittenWhenOnAndLeftAbsentWhenOff()
    {
        Assert.AreEqual(AutostartChange.Write, Decide(true, null, Installed));
        Assert.AreEqual(AutostartChange.None, Decide(false, null, Installed));
    }

    [TestMethod]
    public void OwnValueIsKeptWhenOnAndDeletedWhenOff()
    {
        Assert.AreEqual(AutostartChange.None, Decide(true, InstalledValue, Installed));
        Assert.AreEqual(AutostartChange.Delete, Decide(false, InstalledValue, Installed));
    }

    [TestMethod]
    public void OwnValueInAnotherSpellingIsRewritten()
    {
        Assert.AreEqual(AutostartChange.Write, Decide(true, Installed, Installed));
        Assert.AreEqual(AutostartChange.Write, Decide(true, AutostartEntry.Command(Installed.ToUpperInvariant()), Installed));
        Assert.AreEqual(AutostartChange.Delete, Decide(false, Installed.ToUpperInvariant().Replace('\\', '/'), Installed));
    }

    [TestMethod]
    public void ACloneLeavesTheInstalledPolluxsValueAlone()
    {
        Assert.AreEqual(AutostartChange.None, Decide(true, InstalledValue, Clone));
        Assert.AreEqual(AutostartChange.None, Decide(false, InstalledValue, Clone));
    }

    [TestMethod]
    public void TurningItOnTakesTheValueFromAnotherCopy()
    {
        Assert.AreEqual(AutostartChange.Write, Decide(true, InstalledValue, Clone, claim: true));
        Assert.AreEqual(AutostartChange.None, Decide(true, AutostartEntry.Command(Clone), Clone, claim: true));
    }

    [TestMethod]
    public void AValueWhoseExeIsGoneIsTakenOverOrRemoved()
    {
        var stale = AutostartEntry.Command(Gone);
        Assert.AreEqual(AutostartChange.Write, Decide(true, stale, Installed));
        Assert.AreEqual(AutostartChange.Delete, Decide(false, stale, Installed));
    }

    [TestMethod]
    public void AValueNamingNoExeIsTakenOverOrRemoved()
    {
        Assert.AreEqual(AutostartChange.Write, Decide(true, "", Installed));
        Assert.AreEqual(AutostartChange.Write, Decide(true, "\"", Installed));
        Assert.AreEqual(AutostartChange.Delete, Decide(false, "notepad", Installed));
    }

    [TestMethod]
    [DataRow(@"""C:\Program Files\Pollux\Pollux.exe"" --background", @"C:\Program Files\Pollux\Pollux.exe")]
    [DataRow(@"  ""C:\x\Pollux.exe""", @"C:\x\Pollux.exe")]
    [DataRow(@"C:\Program Files\Pollux\Pollux.EXE --background", @"C:\Program Files\Pollux\Pollux.EXE")]
    [DataRow(@"C:\x\Pollux.exe", @"C:\x\Pollux.exe")]
    public void ExePathReadsQuotedAndUnquotedValues(string command, string exe)
    {
        Assert.AreEqual(exe, AutostartEntry.ExePath(command));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("\"")]
    [DataRow("\"\" --background")]
    [DataRow("notepad --background")]
    public void ExePathIsNullWithoutAnExe(string command)
    {
        Assert.IsNull(AutostartEntry.ExePath(command));
    }
}
