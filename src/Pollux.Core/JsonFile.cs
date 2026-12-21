using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Pollux.Core.Places;
using Pollux.Core.Session;

namespace Pollux.Core;

/// <summary>
/// Load/save for Pollux's own state files (bookmarks.json, recent.json, session.json, workspaces, chats.json).
/// A file with broken JSON is moved aside as *.broken and read as empty. A file that cannot be read right now
/// (locked, access denied, even after retrying) reads as empty too, but its path is then locked for <see cref="Save{T}"/>
/// until a later <see cref="Load{T}"/> succeeds, so a temporary read error never overwrites the stored state.
/// </summary>
public static class JsonFile
{
    private const int ReadAttempts = 3;
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly HashSet<string> LoadFailedPaths = new(StringComparer.OrdinalIgnoreCase);

    public static T Load<T>(string path, JsonTypeInfo<T> type) where T : new()
    {
        var full = Path.GetFullPath(path);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var value = File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), type) ?? new T() : new T();
                SetLoadFailed(full, false);
                return value;
            }
            catch (JsonException)
            {
                TryMoveAside(path);
                SetLoadFailed(full, false);
                return new T();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= ReadAttempts)
                {
                    SetLoadFailed(full, true);
                    return new T();
                }

                Thread.Sleep(ReadRetryDelay);
            }
        }
    }

    /// <summary>True after the last <see cref="Load{T}"/> of this file could not read it.</summary>
    public static bool LoadFailed(string path)
    {
        lock (LoadFailedPaths) return LoadFailedPaths.Contains(Path.GetFullPath(path));
    }

    /// <summary>Writes the file. Returns false, writing nothing, while its <see cref="LoadFailed"/> is set.</summary>
    public static bool Save<T>(string path, T value, JsonTypeInfo<T> type)
    {
        if (LoadFailed(path))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(value, type));
        return true;
    }

    private static void SetLoadFailed(string fullPath, bool failed)
    {
        lock (LoadFailedPaths)
        {
            if (failed) LoadFailedPaths.Add(fullPath); else LoadFailedPaths.Remove(fullPath);
        }
    }

    private static void TryMoveAside(string path)
    {
        try
        {
            File.Move(path, path + ".broken", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Overwritten by the next save then.
        }
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true)]
[JsonSerializable(typeof(BookmarkList))]
[JsonSerializable(typeof(RecentList))]
[JsonSerializable(typeof(SessionState))]
public sealed partial class StateJson : JsonSerializerContext;
