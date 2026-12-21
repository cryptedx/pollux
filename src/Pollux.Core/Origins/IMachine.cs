namespace Pollux.Core.Origins;

/// <summary>
/// What <see cref="Origin"/> asks of the machine it runs on: environment, Known Folders, cloud-sync roots, drive types
/// and zone streams. <see cref="WindowsMachine"/> is the real one; tests pass a fake.
/// </summary>
public interface IMachine
{
    /// <summary>An environment variable (USERPROFILE, TEMP, OneDrive, ...), or null when it is not set.</summary>
    string? EnvironmentVariable(string name);

    /// <summary>The current path of a Known Folder, following a redirection (Downloads moved to D:\); null when there is none.</summary>
    string? KnownFolderPath(KnownFolder folder);

    /// <summary>The roots (absolute folders) of every cloud-synced folder of the current user (OneDrive, SharePoint libraries).</summary>
    IReadOnlyList<string> SyncRoots();

    /// <summary>
    /// Whether <paramref name="path"/> (absolute, not UNC) lies on a drive mapped to a network share. A drive whose type
    /// is unknown or can't be read counts as one, and so does a path without a drive letter (fail closed).
    /// </summary>
    bool IsNetworkDrive(string path);

    /// <summary>The zone stream (Mark-of-the-Web) of the file at <paramref name="path"/>.</summary>
    ZoneMark ReadZone(string path);

    /// <summary>Writes <paramref name="text"/> as the zone stream of <paramref name="path"/>; false when the file or its volume can't take one.</summary>
    bool WriteZone(string path, string text);
}

/// <summary>The Known Folders an Untrusted Place can be.</summary>
public enum KnownFolder
{
    Downloads,
    Desktop,
    PublicDesktop,
}

/// <summary>
/// A file's Mark-of-the-Web (its zone stream) as read: none, its <see cref="Text"/>, or <see cref="Unreadable"/>: there,
/// but it can't be opened right now (an indexer or a download holds it, or access is denied).
/// </summary>
public readonly record struct ZoneMark(string? Text, bool Unreadable)
{
    public static ZoneMark None => default;

    public static ZoneMark Locked => new(null, true);

    public static ZoneMark Of(string text) => new(text, false);
}
