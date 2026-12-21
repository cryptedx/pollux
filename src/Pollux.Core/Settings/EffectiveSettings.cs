using System.Text.Json;

namespace Pollux.Core.Settings;

/// <summary>
/// The Effective Settings of one running Pollux: settings.json as it is, except in the Admin Instance, where every
/// setting the <see cref="SettingCatalog"/> marks as ignored has its Admin value (off, the built-in default or a fixed
/// value; ADR 0008, the table in SECURITY.md). The App asks this instead of checking for the Admin Instance itself.
/// <see cref="Copilot.CopilotAvailability"/> and the launch plan apply the same rules on their own; tests hold them to
/// this table.
/// </summary>
public sealed class EffectiveSettings
{
    private readonly bool _adminInstance;

    private EffectiveSettings(PolluxSettings values, bool adminInstance)
    {
        Values = values;
        _adminInstance = adminInstance;
    }

    /// <summary>What applies: a copy of the settings with the Admin values in place. Writing to it changes nothing.</summary>
    public PolluxSettings Values { get; }

    public static EffectiveSettings For(PolluxSettings settings, bool adminInstance)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var type = SettingsJsonContext.Default.PolluxSettings;
        var values = JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(settings, type), type)!;
        if (adminInstance)
        {
            var defaults = new PolluxSettings();
            foreach (var setting in SettingCatalog.Every.Where(s => s.Admin.Ignored)) setting.Write(values, setting.AdminValueFor(defaults));
        }

        return new EffectiveSettings(values, adminInstance);
    }

    /// <summary>
    /// True if this instance ignores what settings.json says for <paramref name="key"/>, e.g. "snap.enabled" in the Admin
    /// Instance; turning such a setting on here would change nothing. Throws for a key settings.json does not have.
    /// </summary>
    public bool Ignores(string key) => SettingCatalog.Find(key).Admin.Ignored && _adminInstance;
}
