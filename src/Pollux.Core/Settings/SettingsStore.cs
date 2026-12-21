using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Pollux.Core.Settings;

public sealed record SettingsResult(PolluxSettings Settings, string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// Reads and writes the JSON of settings.json (JSONC: comments and trailing commas allowed). A null anywhere means the
/// default: it is dropped before the settings are read, like a key left out. The file itself is <see cref="SettingsDocument"/>.
/// </summary>
public static class SettingsStore
{
    private static readonly JsonDocumentOptions Jsonc = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static SettingsResult Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, Jsonc);
            if (document.RootElement.ValueKind == JsonValueKind.Null) return new SettingsResult(new PolluxSettings(), null);
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer)) WriteWithoutNulls(writer, document.RootElement);
            var settings = JsonSerializer.Deserialize(buffer.WrittenSpan, SettingsJsonContext.Default.PolluxSettings);
            return new SettingsResult(settings ?? new PolluxSettings(), null);
        }
        catch (JsonException ex)
        {
            return new SettingsResult(new PolluxSettings(), Describe(ex));
        }
    }

    private static void WriteWithoutNulls(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.Null) continue;
                    writer.WritePropertyName(property.Name);
                    WriteWithoutNulls(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Null) WriteWithoutNulls(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    /// <summary>
    /// The reason and where: the line (counted from 1) for broken JSON, the path for a value of the wrong type, which is
    /// found in the JSON without nulls, whose lines are not the file's.
    /// </summary>
    private static string Describe(JsonException ex)
    {
        var reason = ex.Message;
        foreach (var marker in (string[])[" Path: ", " LineNumber: "])
        {
            var at = reason.IndexOf(marker, StringComparison.Ordinal);
            if (at >= 0) reason = reason[..at];
        }

        return ex.Path is { } path ? $"{reason} ({path})"
            : ex.LineNumber is { } line ? $"{reason} (line {line + 1})"
            : reason;
    }

    public static string Serialize(PolluxSettings settings) =>
        JsonSerializer.Serialize(settings, SettingsJsonContext.Default.PolluxSettings);

    /// <summary>
    /// The settings as JSON without the Details column layout (files.columns, columnOrder, columnWidths): the same
    /// before and after a column was shown, hidden, moved or resized, so file lists need not be built again.
    /// </summary>
    public static string WithoutColumns(PolluxSettings settings)
    {
        var node = JsonNode.Parse(Serialize(settings))!;
        if (node["files"] is JsonObject files)
        {
            files.Remove("columns");
            files.Remove("columnOrder");
            files.Remove("columnWidths");
        }

        return node.ToJsonString();
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    UseStringEnumConverter = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(PolluxSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
