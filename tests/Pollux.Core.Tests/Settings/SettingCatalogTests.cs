using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Pollux.Core.Files;
using Pollux.Core.Launch;
using Pollux.Core.Operations;
using Pollux.Core.Settings;

namespace Pollux.Core.Tests.Settings;

/// <summary>
/// The Setting catalog: every key is a path settings.json really has, every setting is shown or listed as not shown,
/// and each editor reads and writes exactly its own value.
/// </summary>
[TestClass]
public sealed class SettingCatalogTests
{
    private static JsonNode? At(JsonNode root, string key)
    {
        JsonNode? node = root;
        foreach (var name in key.Split('.'))
        {
            if (node is not JsonObject o || !o.TryGetPropertyValue(name, out node)) throw new KeyNotFoundException(key);
        }

        return node;
    }

    private static JsonNode Json(PolluxSettings settings) => JsonNode.Parse(SettingsStore.Serialize(settings))!;

    /// <summary>Every leaf of the settings model: a property whose type is not itself a section.</summary>
    private static IEnumerable<string> Leaves(JsonTypeInfo type, string prefix)
    {
        foreach (var property in type.Properties.Where(Setting.IsStored))
        {
            var key = prefix + property.Name;
            if (SettingsJsonContext.Default.GetTypeInfo(property.PropertyType) is { Kind: JsonTypeInfoKind.Object } section)
            {
                foreach (var leaf in Leaves(section, key + ".")) yield return leaf;
            }
            else
            {
                yield return key;
            }
        }
    }

    /// <summary>A value different from the one in <paramref name="settings"/>, set through the setting's own editor.</summary>
    private static void Change(ShownSetting setting, PolluxSettings settings)
    {
        switch (setting)
        {
            case ToggleSetting t:
                t.Set(settings, !t.Get(settings));
                break;
            case NumberSetting n:
                n.Set(settings, n.Get(settings) == n.Minimum ? n.Maximum : n.Minimum);
                break;
            case ChoiceSetting c:
                c.Set(settings, c.Options.First(o => o != c.Get(settings)));
                break;
            case TextSetting t:
                t.Set(settings, "pollux-test");
                break;
            case LinesSetting l when l.Key == "files.columnWidths":
                l.Set(settings, ["name=123"]);
                break;
            case LinesSetting l:
                l.Set(settings, [Path.Combine(Path.GetTempPath(), "pollux-test")]);
                break;
            default:
                Assert.Fail("No editor for " + setting.GetType().Name);
                break;
        }
    }

    [TestMethod]
    public void EveryKeyIsAPathSettingsJsonHas()
    {
        var json = Json(new PolluxSettings());

        // At throws for a path the file does not have; a null value (the accent color) is still a path.
        foreach (var setting in SettingCatalog.Every) _ = At(json, setting.Key);
    }

    [TestMethod]
    public void EverySettingIsShownOrListedAsNotShown()
    {
        var leaves = Leaves(SettingsJsonContext.Default.PolluxSettings, "").Order().ToList();
        var catalog = SettingCatalog.Every.Select(s => s.Key).Order().ToList();

        CollectionAssert.AreEqual(leaves, catalog, "missing: " + string.Join(", ", leaves.Except(catalog)) + "; extra: " + string.Join(", ", catalog.Except(leaves)));
    }

    [TestMethod]
    public void NoKeyAppearsTwice()
    {
        var keys = SettingCatalog.All.Select(s => s.Key).Concat(SettingCatalog.NotShown.Select(s => s.Key)).ToList();

        CollectionAssert.AllItemsAreUnique(keys);
    }

    [TestMethod]
    public void EachEditorChangesExactlyItsOwnPathInSettingsJson()
    {
        var before = Json(new PolluxSettings());
        var keys = SettingCatalog.Every.Select(s => s.Key).ToList();

        foreach (var setting in SettingCatalog.All)
        {
            var settings = new PolluxSettings();
            Change(setting, settings);
            var after = Json(settings);

            var changed = keys.Where(k => !JsonNode.DeepEquals(At(before, k), At(after, k))).ToList();
            CollectionAssert.AreEqual(new[] { setting.Key }, changed, setting.Key);
        }
    }

    [TestMethod]
    public void EachEditorFitsItsPropertyType()
    {
        foreach (var setting in SettingCatalog.All)
        {
            var type = setting.ValueType;
            var fits = setting switch
            {
                ToggleSetting => type == typeof(bool),
                NumberSetting => type == typeof(int) || type == typeof(double),
                ChoiceSetting => type.IsEnum || type == typeof(string),
                TextSetting => type == typeof(string),
                LinesSetting => type == typeof(List<string>) || type == typeof(Dictionary<string, double>),
                _ => false,
            };
            Assert.IsTrue(fits, $"{setting.Key}: {setting.GetType().Name} on a {type.Name}");
        }
    }

    [TestMethod]
    public void AKeySettingsJsonDoesNotHaveIsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => SettingCatalog.Find("files.showHiddn"));
        Assert.ThrowsExactly<ArgumentException>(() => SettingCatalog.Find("files"));
        Assert.AreEqual("files.showHidden", SettingCatalog.Find("files.showHidden").Key);
    }

    [TestMethod]
    public void EverySettingTheWindowDoesNotShowSaysWhy()
    {
        foreach (var setting in SettingCatalog.NotShown)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(setting.Reason), setting.Key);
        }
    }

    [TestMethod]
    [DataRow("appearance.accentColor")]
    [DataRow("copilot.proxy")]
    [DataRow("copilot.caCertificates")]
    [DataRow("copilot.cliPath")]
    public void AnEmptyTextIsStoredAsNullWhereTheDefaultIsNull(string key)
    {
        var setting = (TextSetting)SettingCatalog.Find(key);
        var settings = new PolluxSettings();
        setting.Set(settings, "x");

        setting.Set(settings, "  ");

        Assert.IsNull(At(Json(settings), key));
        Assert.AreEqual("", setting.Get(settings));
    }

    [TestMethod]
    public void AnEmptyTextStaysEmptyWhereTheDefaultIsText()
    {
        var setting = (TextSetting)SettingCatalog.Find("files.dateFormat");
        var settings = new PolluxSettings();

        setting.Set(settings, "");

        Assert.AreEqual("", settings.Files.DateFormat);
    }

    [TestMethod]
    public void TextIsStoredTrimmed()
    {
        var settings = new PolluxSettings();

        ((TextSetting)SettingCatalog.Find("snap.ocrLanguage")).Set(settings, "  de-DE ");

        Assert.AreEqual("de-DE", settings.Snap.OcrLanguage);
    }

    [TestMethod]
    public void AWholeNumberSettingDropsTheFraction()
    {
        var settings = new PolluxSettings();

        ((NumberSetting)SettingCatalog.Find("sidebar.recentCount")).Set(settings, 7.8);
        ((NumberSetting)SettingCatalog.Find("appearance.fontSize")).Set(settings, 13.5);

        Assert.AreEqual(7, settings.Sidebar.RecentCount);
        Assert.AreEqual(13.5, settings.Appearance.FontSize);
    }

    [TestMethod]
    public void AnEnumChoiceOffersItsValuesByName()
    {
        var setting = (ChoiceSetting)SettingCatalog.Find("files.sortBy");
        var settings = new PolluxSettings();

        setting.Set(settings, "Modified");

        CollectionAssert.AreEqual(Enum.GetNames<SortColumn>(), setting.Options.ToArray());
        Assert.AreEqual(SortColumn.Modified, settings.Files.SortBy);
        Assert.AreEqual("Modified", setting.Get(settings));
    }

    [TestMethod]
    public void TheFloatSnapIsOfferedAsFloat()
    {
        var setting = (ChoiceSetting)SettingCatalog.Find("snap.afterCapture");
        var settings = new PolluxSettings();

        setting.Set(settings, "Float");

        CollectionAssert.AreEqual(new[] { "Board", "Clipboard", "Save", "Float" }, setting.Options.ToArray());
        Assert.AreEqual(SnapAfterCapture.AsFloat, settings.Snap.AfterCapture);
        Assert.AreEqual("Float", setting.Get(settings));
    }

    [TestMethod]
    public void AStringChoiceMatchesIgnoringCaseAndShowsAnUnknownValueAsTheFirstOption()
    {
        var setting = (ChoiceSetting)SettingCatalog.Find("terminal.app");
        var settings = new PolluxSettings();

        settings.Terminal.App = "CMD";
        Assert.AreEqual("cmd", setting.Get(settings));
        settings.Terminal.App = "evil.exe";
        Assert.AreEqual("wt", setting.Get(settings));
    }

    [TestMethod]
    public void AChoiceRefusesAValueItDoesNotOffer()
    {
        var setting = (ChoiceSetting)SettingCatalog.Find("terminal.app");

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => setting.Set(new PolluxSettings(), "evil.exe"));
    }

    [TestMethod]
    public void TrustedFoldersAreSanitizedWhenSet()
    {
        var setting = (LinesSetting)SettingCatalog.Find("files.trustedFolders");
        var settings = new PolluxSettings();
        var dev = Path.Combine(Path.GetTempPath(), "dev");

        setting.Set(settings, [dev, "relative", @"\\server\share", dev]);

        CollectionAssert.AreEqual(new[] { dev }, settings.Files.TrustedFolders);
    }

    [TestMethod]
    public void ColumnWidthsAreEditedAsIdEqualsWidthLines()
    {
        var setting = (LinesSetting)SettingCatalog.Find("files.columnWidths");
        var settings = new PolluxSettings();

        setting.Set(settings, ["name=320", "size=80"]);

        Assert.AreEqual(320, settings.Files.ColumnWidths["name"]);
        CollectionAssert.AreEqual(ColumnLayout.FormatWidths(settings.Files.ColumnWidths), setting.Get(settings).ToList());
    }

    [TestMethod]
    public void AListIsEditedAsACopy()
    {
        var setting = (LinesSetting)SettingCatalog.Find("search.excludeNames");
        var settings = new PolluxSettings();

        var lines = setting.Get(settings);
        setting.Set(settings, ["bin"]);

        Assert.AreNotEqual(lines.Count, settings.Search.ExcludeNames.Count);
        CollectionAssert.AreEqual(new[] { "bin" }, settings.Search.ExcludeNames);
    }

    [TestMethod]
    public void TheTerminalOptionsAreWhatTheLaunchPlannerUnderstands()
    {
        var app = (ChoiceSetting)SettingCatalog.Find("terminal.app");

        foreach (var key in new[] { "terminal.fallbackShell", "terminal.embeddedShell" })
        {
            foreach (var option in ((ChoiceSetting)SettingCatalog.Find(key)).Options)
            {
                Assert.IsNotNull(ShellKinds.Parse(option), key + ": " + option);
            }
        }

        CollectionAssert.AreEqual(new[] { "wt" }, app.Options.Where(o => ShellKinds.Parse(o) is null).ToArray());
        CollectionAssert.AreEquivalent(Enum.GetValues<ShellKind>(), ShellKinds.Names.Select(n => ShellKinds.Parse(n)!.Value).ToArray());
    }

    [TestMethod]
    public void TheStringChoicesOfferTheirCoreConstants()
    {
        CollectionAssert.AreEqual(new[] { TypeToFilter.TypeAhead, TypeToFilter.Filter }, ((ChoiceSetting)SettingCatalog.Find("files.typeToFilter")).Options.ToArray());
        CollectionAssert.AreEqual(new[] { OperationEngine.Pollux, OperationEngine.Windows }, ((ChoiceSetting)SettingCatalog.Find("files.operationEngine")).Options.ToArray());
        Assert.AreEqual(OperationEngine.Pollux, new PolluxSettings().Files.OperationEngine);
    }

    [TestMethod]
    [DataRow("statusBar.copilotQuota", false, false)]
    [DataRow("statusBar.copilotQuota", true, true)]
    [DataRow("statusBar.cpu", false, true)]
    [DataRow("copilot.enabled", false, true)]
    public void TheQuotaSettingIsShownOnlyWhileCopilotIsAvailable(string key, bool available, bool shown)
    {
        Assert.AreEqual(shown, SettingCatalog.Shown(available).Any(s => s.Key == key));
    }
}
