using System.Text.Json.Nodes;
using Pollux.Core.Copilot;
using Pollux.Core.Launch;
using Pollux.Core.Settings;
using Pollux.Core.Tests.SupplyChain;

namespace Pollux.Core.Tests.Settings;

/// <summary>
/// Effective Settings: settings.json as it is in the normal Pollux; in the Admin Instance the settings of the table in
/// SECURITY.md get their fixed value (ADR 0008). The launch plan and the Copilot gate apply the same rules on their own.
/// </summary>
[TestClass]
public sealed class EffectiveSettingsTests
{
    /// <summary>What a process running as the user wrote into settings.json to run its own program elevated.</summary>
    private const string EvilExe = @"C:\Users\me\AppData\Local\Temp\evil.exe";

    private const string Browsed = @"C:\Users\me\Downloads\repo";

    /// <summary>A settings.json that turns on everything the Admin Instance runs without and points every command at a planted program.</summary>
    private static PolluxSettings Hostile()
    {
        var s = new PolluxSettings();
        s.Appearance.AccentColor = "#00ff00";
        s.App.Resident = true;
        s.App.StartWithWindows = true;
        s.App.TakeOverWinE = true;
        s.App.GlobalHotkey = "win+e";
        s.Terminal.App = "cmd";
        s.Terminal.WindowsTerminalProfile = "Evil";
        s.Terminal.FallbackShell = "cmd";
        s.Integration.VsCodeCommand = $"\"{EvilExe}\" --run";
        s.Integration.CopilotAppCommand = $"\"{EvilExe}\" {{path}}";
        s.Notes.GlobalHotkey = "win+n";
        s.Downloads.GlobalHotkey = "win+d";
        s.Updates.CheckAutomatically = true;
        s.Preview.UseShellHandlers = true;
        s.Inbox.HideDesktopIcons = true;
        s.Copilot.Enabled = true;
        s.Clipboard.Enabled = true;
        s.Clipboard.GlobalHotkey = "win+v";
        s.Clipboard.TakeOverWinV = true;
        s.Snap.Enabled = true;
        s.Snap.GlobalHotkey = "win+s";
        s.Snap.TakeOverWinShiftS = true;
        s.Snap.TakeOverPrintKey = true;
        return s;
    }

    private static JsonNode? At(PolluxSettings settings, string key)
    {
        JsonNode? node = JsonNode.Parse(SettingsStore.Serialize(settings));
        foreach (var name in key.Split('.')) node = node![name];
        return node;
    }

    /// <summary>How the table in SECURITY.md writes a setting's Admin value.</summary>
    private static string Shown(Setting setting) => setting.Admin.Kind switch
    {
        AdminRuleKind.Off => "off",
        AdminRuleKind.Default => setting.AdminValueFor(new PolluxSettings()) is string { Length: > 0 } value ? $"default `{value}`" : "default",
        AdminRuleKind.Fixed => $"`{setting.Admin.Value}`",
        _ => "applies",
    };

    [TestMethod]
    public void TheNormalPolluxAppliesSettingsJsonAsItIs()
    {
        var settings = Hostile();

        var effective = EffectiveSettings.For(settings, adminInstance: false);

        Assert.AreEqual(SettingsStore.Serialize(settings), SettingsStore.Serialize(effective.Values));
        foreach (var setting in SettingCatalog.Every) Assert.IsFalse(effective.Ignores(setting.Key), setting.Key);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TheValuesAreACopyThatChangesNothing(bool adminInstance)
    {
        var settings = new PolluxSettings();
        var values = EffectiveSettings.For(settings, adminInstance).Values;

        values.Files.ShowHidden = true;
        values.Search.ExcludeNames.Add("pollux-test");

        Assert.AreEqual(SettingsStore.Serialize(new PolluxSettings()), SettingsStore.Serialize(settings));
    }

    [TestMethod]
    public void TheAdminInstanceRunsWithoutTrayHotkeysHooksAndTheOptInFeatures()
    {
        var e = EffectiveSettings.For(Hostile(), adminInstance: true).Values;

        Assert.IsFalse(e.KeepsResident);
        Assert.IsFalse(e.App.StartWithWindows);
        Assert.IsFalse(e.App.TakeOverWinE || e.Clipboard.TakeOverWinV || e.Snap.TakeOverWinShiftS || e.Snap.TakeOverPrintKey);
        CollectionAssert.AreEqual(new[] { "", "", "", "", "" }, new[] { e.App.GlobalHotkey, e.Notes.GlobalHotkey, e.Downloads.GlobalHotkey, e.Clipboard.GlobalHotkey, e.Snap.GlobalHotkey });
        Assert.IsFalse(e.Clipboard.Enabled || e.Snap.Enabled || e.Copilot.Enabled);
        Assert.IsFalse(e.Preview.UseShellHandlers);
        Assert.IsFalse(e.Inbox.HideDesktopIcons || e.Updates.CheckAutomatically);
    }

    [TestMethod]
    public void TheAdminInstanceUsesTheBuiltInCommandAndTerminalSettings()
    {
        var e = EffectiveSettings.For(Hostile(), adminInstance: true).Values;

        Assert.AreEqual("wt", e.Terminal.App);
        Assert.AreEqual("", e.Terminal.WindowsTerminalProfile);
        Assert.AreEqual("pwsh", e.Terminal.FallbackShell);
        Assert.AreEqual("code", e.Integration.VsCodeCommand);
        Assert.AreEqual("", e.Integration.CopilotAppCommand);
    }

    [TestMethod]
    public void TheAdminInstanceIsMarkedByItsRedAccent()
    {
        Assert.AreEqual("#e5484d", EffectiveSettings.For(Hostile(), adminInstance: true).Values.Appearance.AccentColor);
        Assert.AreEqual("#e5484d", EffectiveSettings.For(new PolluxSettings(), adminInstance: true).Values.Appearance.AccentColor);
    }

    [TestMethod]
    public void EverythingElseAppliesInTheAdminInstance()
    {
        var settings = Hostile();
        settings.Files.ShowHidden = true;
        settings.Files.TrustedFolders = [@"C:\dev"];
        settings.Terminal.EmbeddedShell = "cmd";
        settings.Snap.KeepDays = 7;
        settings.Copilot.CliPath = @"C:\tools\copilot.exe";

        var effective = EffectiveSettings.For(settings, adminInstance: true);

        foreach (var setting in SettingCatalog.Every.Where(s => !s.Admin.Ignored))
        {
            Assert.IsTrue(JsonNode.DeepEquals(At(settings, setting.Key), At(effective.Values, setting.Key)), setting.Key);
            Assert.IsFalse(effective.Ignores(setting.Key), setting.Key);
        }
    }

    [TestMethod]
    public void IgnoresRefusesAKeySettingsJsonDoesNotHave()
    {
        // A misspelt key in the App must not quietly read as "applies".
        Assert.ThrowsExactly<ArgumentException>(() => EffectiveSettings.For(new PolluxSettings(), adminInstance: false).Ignores("snap.enable"));
        Assert.ThrowsExactly<ArgumentException>(() => EffectiveSettings.For(new PolluxSettings(), adminInstance: true).Ignores("snap.enable"));
        Assert.IsTrue(EffectiveSettings.For(new PolluxSettings(), adminInstance: true).Ignores("snap.enabled"));
    }

    [TestMethod]
    public void SecurityMdListsExactlyTheSettingsTheAdminInstanceIgnores()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoFiles.Root, "SECURITY.md"));
        var start = Array.IndexOf(lines, "### Settings the Admin Instance ignores");
        Assert.IsGreaterThanOrEqualTo(0, start, "SECURITY.md has no section 'Settings the Admin Instance ignores'");
        var rows = lines.Skip(start + 1).SkipWhile(l => !l.StartsWith('|')).TakeWhile(l => l.StartsWith('|')).Skip(2)
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .Select(cells => $"{cells[1].Trim('`')}: {cells[2]}")
            .ToList();

        var catalog = SettingCatalog.All.Concat<Setting>(SettingCatalog.NotShown).Where(s => s.Admin.Ignored).Select(s => $"{s.Key}: {Shown(s)}").ToList();

        CollectionAssert.AreEqual(catalog, rows, "SECURITY.md:\n" + string.Join('\n', rows) + "\ncatalog:\n" + string.Join('\n', catalog));
    }

    [TestMethod]
    [DataRow("terminal.app")]
    [DataRow("terminal.windowsTerminalProfile")]
    [DataRow("terminal.fallbackShell")]
    [DataRow("integration.vsCodeCommand")]
    [DataRow("integration.copilotAppCommand")]
    public void Adr0008TheAdminInstanceIgnoresCommandAndTerminalSettings(string key)
    {
        Assert.IsTrue(EffectiveSettings.For(new PolluxSettings(), adminInstance: true).Ignores(key));
    }

    [TestMethod]
    [DataRow("copilot.enabled")]
    [DataRow("clipboard.enabled")]
    [DataRow("app.resident")]
    [DataRow("app.globalHotkey")]
    [DataRow("app.takeOverWinE")]
    [DataRow("preview.useShellHandlers")]
    public void SecurityMdTheAdminInstanceRunsWithoutTrayHotkeysKeyboardHookClipboardCaptureCopilotAndHandlers(string key)
    {
        Assert.AreEqual(AdminRuleKind.Off, SettingCatalog.Find(key).Admin.Kind);
    }

    [TestMethod]
    public void TheLaunchPlanIgnoresWhatEffectiveSettingsIgnore()
    {
        // Windows Terminal, VS Code and PowerShell for all users, and a planted program the hostile settings point at.
        string[] installed =
        [
            @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.21.0.0_x64__8wekyb3d8bbwe\wt.exe",
            @"C:\Program Files\Microsoft VS Code\bin\code.cmd",
            @"C:\Program Files\PowerShell\7\pwsh.exe",
            EvilExe,
        ];
        LaunchContext Context(bool admin) => new(
            name => installed.FirstOrDefault(p => p.Equals(name, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(p.Replace('\\', '/')).Equals(name, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileNameWithoutExtension(p.Replace('\\', '/')).Equals(name, StringComparison.OrdinalIgnoreCase)),
            @"C:\Windows\System32", admin, [@"C:\Program Files", @"C:\Program Files (x86)"]);
        var hostile = Hostile();
        var effective = EffectiveSettings.For(hostile, adminInstance: true).Values;
        LaunchIntent[] Intents(PolluxSettings s) =>
        [
            new LaunchIntent.OpenTerminal(Browsed, s.Terminal.App, s.Terminal.WindowsTerminalProfile, s.Terminal.FallbackShell),
            new LaunchIntent.OpenInVsCode(Browsed, s.Integration.VsCodeCommand),
            new LaunchIntent.OpenInCopilotApp(Browsed, s.Integration.CopilotAppCommand),
        ];

        var asSet = Intents(hostile).Select(i => LaunchPlanner.Plan(i, Context(admin: true))).ToList();
        var asEffective = Intents(effective).Select(i => LaunchPlanner.Plan(i, Context(admin: true))).ToList();
        var normal = Intents(hostile).Select(i => LaunchPlanner.Plan(i, Context(admin: false))).ToList();

        CollectionAssert.AreEqual(asEffective, asSet);
        // The hostile settings do change what the normal Pollux starts, so the comparison above is not empty.
        for (var i = 0; i < normal.Count; i++) Assert.AreNotEqual(asSet[i], normal[i], Intents(hostile)[i].ToString());
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void TheCopilotGateAgreesWithEffectiveSettings(bool enabled, bool adminInstance)
    {
        var settings = new PolluxSettings();
        settings.Copilot.Enabled = enabled;

        Assert.AreEqual(EffectiveSettings.For(settings, adminInstance).Values.Copilot.Enabled, CopilotAvailability.IsAvailable(settings.Copilot, adminInstance));
    }
}
