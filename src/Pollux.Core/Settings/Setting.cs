using System.Globalization;
using System.Text.Json.Serialization.Metadata;

namespace Pollux.Core.Settings;

/// <summary>What the Admin Instance does with a setting from settings.json (ADR 0008; the table in SECURITY.md).</summary>
public enum AdminRuleKind
{
    /// <summary>Applies as in every instance.</summary>
    Applies,

    /// <summary>Ignored: the built-in default applies (command and terminal settings, S-09).</summary>
    Default,

    /// <summary>Ignored: off (false, empty, 0), for what the Admin Instance runs without.</summary>
    Off,

    /// <summary>Ignored: a fixed value applies.</summary>
    Fixed,
}

/// <summary>A setting's rule for the Admin Instance; <see cref="Value"/> is the value of a <see cref="AdminRuleKind.Fixed"/> rule.</summary>
public sealed record AdminRule(AdminRuleKind Kind, object? Value = null)
{
    public static AdminRule Applies { get; } = new(AdminRuleKind.Applies);

    public static AdminRule Default { get; } = new(AdminRuleKind.Default);

    public static AdminRule Off { get; } = new(AdminRuleKind.Off);

    public static AdminRule Fixed(object value) => new(AdminRuleKind.Fixed, value);

    /// <summary>The Admin Instance ignores the value in settings.json.</summary>
    public bool Ignored => Kind != AdminRuleKind.Applies;
}

/// <summary>
/// One leaf of settings.json, found by its key ("files.showHidden") in the source-generated JSON metadata: the key is
/// the path the file uses, and a key without a property throws when the catalog is built.
/// </summary>
public abstract class Setting
{
    private readonly JsonPropertyInfo[] _path;

    private protected Setting(string key, AdminRule admin)
    {
        Key = key;
        Admin = admin;
        _path = Resolve(key);
        if (admin.Ignored && AdminValueFor(new PolluxSettings()) is var value && !Fits(value))
            throw new ArgumentException($"Setting {key}: the Admin Instance value {value ?? "null"} is not a {ValueType.Name}", nameof(admin));
    }

    /// <summary>The path in settings.json, e.g. "files.showHidden".</summary>
    public string Key { get; }

    /// <summary>What the Admin Instance does with the value from settings.json.</summary>
    public AdminRule Admin { get; }

    /// <summary>The property's type: bool, int, double, string, an enum, a list or a dictionary.</summary>
    public Type ValueType => _path[^1].PropertyType;

    /// <summary>The value in <paramref name="settings"/>, boxed.</summary>
    internal object? Read(PolluxSettings settings) => _path[^1].Get!(Owner(settings));

    internal void Write(PolluxSettings settings, object? value) => _path[^1].Set!(Owner(settings), value);

    /// <summary>
    /// The value the Admin Instance uses instead of the one in settings.json: the built-in default (taken from
    /// <paramref name="defaults"/>), off (false, "", 0) or the fixed value. Only for an ignored setting.
    /// </summary>
    internal object? AdminValueFor(PolluxSettings defaults) => Admin.Kind switch
    {
        AdminRuleKind.Default => Read(defaults),
        AdminRuleKind.Off => ValueType == typeof(bool) ? false
            : ValueType == typeof(string) ? ""
            : ValueType == typeof(int) ? 0
            : ValueType == typeof(double) ? 0d
            : null,
        AdminRuleKind.Fixed => Admin.Value,
        _ => Read(defaults),
    };

    private bool Fits(object? value) => value is null
        ? Admin.Kind == AdminRuleKind.Default
        : value.GetType() == ValueType;

    private object Owner(PolluxSettings settings)
    {
        object owner = settings;
        for (var i = 0; i < _path.Length - 1; i++)
            owner = _path[i].Get!(owner) ?? throw new InvalidOperationException($"settings.json has no {string.Join('.', Key.Split('.')[..(i + 1)])}");
        return owner;
    }

    private static JsonPropertyInfo[] Resolve(string key)
    {
        JsonTypeInfo? type = SettingsJsonContext.Default.PolluxSettings;
        var names = key.Split('.');
        var path = new JsonPropertyInfo[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            path[i] = type?.Properties.FirstOrDefault(p => p.Name == names[i] && IsStored(p))
                ?? throw new ArgumentException($"settings.json has no setting {key}", nameof(key));
            type = i < names.Length - 1 ? SettingsJsonContext.Default.GetTypeInfo(path[i].PropertyType) : null;
            if (type is not null && type.Kind != JsonTypeInfoKind.Object) type = null;
        }

        return path;
    }

    /// <summary>A property settings.json stores: read and written, unlike computed ones such as KeepsResident.</summary>
    internal static bool IsStored(JsonPropertyInfo property) => property.Get is not null && property.Set is not null;

    private protected void Require(params Type[] types)
    {
        if (!types.Contains(ValueType))
            throw new ArgumentException($"Setting {Key} is a {ValueType.Name}, not a {string.Join(" or ", types.Select(t => t.Name))}");
    }
}

/// <summary>A setting only settings.json holds: the Settings window does not show it, for <see cref="Reason"/>.</summary>
public sealed class HiddenSetting : Setting
{
    internal HiddenSetting(string key, string reason, AdminRule admin)
        : base(key, admin) => Reason = reason;

    public string Reason { get; }
}

/// <summary>A setting the Settings window shows: a row with label, help, the key and an editor that fits its type.</summary>
public abstract class ShownSetting : Setting
{
    private protected ShownSetting(string section, string key, string label, string help, AdminRule admin)
        : base(key, admin)
    {
        Section = section;
        Label = label;
        Help = help;
    }

    /// <summary>The page of the Settings window it is on.</summary>
    public string Section { get; }

    public string Label { get; }

    public string Help { get; }

    /// <summary>Shown only while Copilot is available: Copilot UI outside the Copilot section (the status bar's quota).</summary>
    public bool RequiresCopilot { get; internal init; }
}

/// <summary>An on/off switch.</summary>
public sealed class ToggleSetting : ShownSetting
{
    internal ToggleSetting(string section, string key, string label, string help, AdminRule admin)
        : base(section, key, label, help, admin) => Require(typeof(bool));

    public bool Get(PolluxSettings settings) => (bool)Read(settings)!;

    public void Set(PolluxSettings settings, bool value) => Write(settings, value);
}

/// <summary>A number between <see cref="Minimum"/> and <see cref="Maximum"/>; whole-number settings drop the fraction.</summary>
public sealed class NumberSetting : ShownSetting
{
    internal NumberSetting(string section, string key, string label, string help, AdminRule admin, double minimum, double maximum, double step)
        : base(section, key, label, help, admin)
    {
        Require(typeof(int), typeof(double));
        Minimum = minimum;
        Maximum = maximum;
        Step = step;
    }

    public double Minimum { get; }

    public double Maximum { get; }

    public double Step { get; }

    public double Get(PolluxSettings settings) => Convert.ToDouble(Read(settings), CultureInfo.InvariantCulture);

    public void Set(PolluxSettings settings, double value) => Write(settings, ValueType == typeof(int) ? (object)(int)value : value);
}

/// <summary>One of <see cref="Options"/>: an enum's values, or the strings a string setting allows.</summary>
public sealed class ChoiceSetting : ShownSetting
{
    private readonly Func<object?, string> _format;
    private readonly Func<string, object> _parse;

    internal ChoiceSetting(string section, string key, string label, string help, AdminRule admin, IReadOnlyList<string> options, Func<object?, string> format, Func<string, object> parse)
        : base(section, key, label, help, admin)
    {
        Options = options;
        _format = format;
        _parse = parse;
    }

    public IReadOnlyList<string> Options { get; }

    /// <summary>The option the value is; a value that is none of them shows as the first option.</summary>
    public string Get(PolluxSettings settings) => _format(Read(settings));

    public void Set(PolluxSettings settings, string option)
    {
        if (!Options.Contains(option)) throw new ArgumentOutOfRangeException(nameof(option), option, $"{Key} offers {string.Join(", ", Options)}");
        Write(settings, _parse(option));
    }

    internal static ChoiceSetting ForEnum<T>(string section, string key, string label, string help, AdminRule admin, IReadOnlyList<string>? labels)
        where T : struct, Enum
    {
        var values = Enum.GetValues<T>();
        var options = labels ?? Enum.GetNames<T>();
        if (options.Count != values.Length) throw new ArgumentException($"Setting {key}: {options.Count} labels for {values.Length} values", nameof(labels));
        var setting = new ChoiceSetting(section, key, label, help, admin, options,
            value => value is T v && Array.IndexOf(values, v) is >= 0 and var i ? options[i] : options[0],
            option => values[options.ToList().IndexOf(option)]);
        setting.Require(typeof(T));
        return setting;
    }

    internal static ChoiceSetting ForStrings(string section, string key, string label, string help, AdminRule admin, IReadOnlyList<string> options)
    {
        var setting = new ChoiceSetting(section, key, label, help, admin, options,
            value => options.FirstOrDefault(o => o.Equals(value as string, StringComparison.OrdinalIgnoreCase)) ?? options[0],
            option => option);
        setting.Require(typeof(string));
        return setting;
    }
}

/// <summary>
/// A line of text, stored trimmed. Where the default is null (e.g. the accent color: null follows Windows), an empty
/// text is stored as null.
/// </summary>
public sealed class TextSetting : ShownSetting
{
    private readonly bool _emptyIsNull;

    internal TextSetting(string section, string key, string label, string help, AdminRule admin, string placeholder)
        : base(section, key, label, help, admin)
    {
        Require(typeof(string));
        Placeholder = placeholder;
        _emptyIsNull = Read(new PolluxSettings()) is null;
    }

    public string Placeholder { get; }

    public string Get(PolluxSettings settings) => Read(settings) as string ?? "";

    public void Set(PolluxSettings settings, string value)
    {
        var text = value.Trim();
        Write(settings, text.Length == 0 && _emptyIsNull ? null : text);
    }
}

/// <summary>A list edited one entry per line: a list of strings, or a value with its own line format.</summary>
public sealed class LinesSetting : ShownSetting
{
    private readonly Func<object?, IReadOnlyList<string>> _format;
    private readonly Func<IReadOnlyList<string>, object> _parse;

    internal LinesSetting(string section, string key, string label, string help, AdminRule admin, string placeholder,
        Func<object?, IReadOnlyList<string>>? format, Func<IReadOnlyList<string>, object>? parse)
        : base(section, key, label, help, admin)
    {
        if (format is null || parse is null) Require(typeof(List<string>));
        Placeholder = placeholder;
        _format = format ?? (value => value is List<string> list ? [.. list] : []);
        _parse = parse ?? (lines => lines.ToList());
    }

    public string Placeholder { get; }

    public IReadOnlyList<string> Get(PolluxSettings settings) => _format(Read(settings));

    public void Set(PolluxSettings settings, IReadOnlyList<string> lines) => Write(settings, _parse(lines));
}
