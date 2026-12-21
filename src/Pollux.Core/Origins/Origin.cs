using Pollux.Core.Copilot.Guards;
using Pollux.Core.Navigation;

namespace Pollux.Core.Origins;

/// <summary>Where a file comes from (see GLOSSARY: Origin).</summary>
public enum OriginKind
{
    /// <summary>A local folder that is no Untrusted Place, and no Mark-of-the-Web from the Internet.</summary>
    Local,

    /// <summary>In an Untrusted Place: Downloads, the Inbox (Desktop), Temp, the browser cache, a cloud-synced folder.</summary>
    UntrustedPlace,

    /// <summary>On a network location: a UNC path, or a drive mapped to a share (an unknown drive counts).</summary>
    Network,

    /// <summary>Its Mark-of-the-Web names the Internet or Restricted zone, or no zone that can be read (malformed).</summary>
    Internet,

    /// <summary>It has a Mark-of-the-Web that can't be read right now; counts as <see cref="Internet"/>.</summary>
    Unknown,
}

/// <summary>Where a file comes from, and that place in words for reasons shown to the user (null for <see cref="OriginKind.Local"/>).</summary>
public readonly record struct FileOrigin(OriginKind Kind, string? Where)
{
    public static FileOrigin Local => new(OriginKind.Local, null);
}

/// <summary>
/// Says where a file comes from, the one place for it: which folders are Untrusted Places, what is a network location,
/// what a file's Mark-of-the-Web says, and how the mark is carried onto a copy (SECURITY.md S-10, S-12, S-25, S-28,
/// S-30). Paths are judged as written; callers that must see through junctions and symbolic links resolve them first.
/// A path with wildcards (*, ?, [set]) lies in a place when some name it could stand for would (fail closed).
/// </summary>
public sealed class Origin(IMachine machine)
{
    /// <summary>What a copy gets when its source's mark can't be read: the Internet zone (fail closed).</summary>
    internal const string InternetMark = "[ZoneTransfer]\r\nZoneId=3\r\n";

    /// <summary>The real machine with the process environment.</summary>
    public static Origin System { get; } = new(new WindowsMachine());

    /// <summary>
    /// Where <paramref name="path"/> (absolute) lies: <see cref="OriginKind.Network"/>, <see cref="OriginKind.UntrustedPlace"/>
    /// or <see cref="OriginKind.Local"/>. Reads nothing of the file itself.
    /// </summary>
    public FileOrigin Place(string path)
    {
        if (WinPath.IsUnc(path))
        {
            return new(OriginKind.Network, $"network location {path}");
        }

        if (machine.IsNetworkDrive(path))
        {
            return new(OriginKind.Network, WinPath.IsDriveRooted(path) ? $"network drive {path[..2]}" : $"network location {path}");
        }

        foreach (var (name, root) in Places())
        {
            if (Lies(path, root))
            {
                return new(OriginKind.UntrustedPlace, name);
            }
        }

        return FileOrigin.Local;
    }

    /// <summary>
    /// Where the file at <paramref name="path"/> (absolute) comes from, its Mark-of-the-Web included. In this order:
    /// <see cref="OriginKind.Network"/> (the zone stream is then never read: that would contact the host),
    /// <see cref="OriginKind.Unknown"/> (a mark that can't be read now), <see cref="OriginKind.Internet"/>, and then
    /// <see cref="Place"/>.
    /// </summary>
    public FileOrigin Of(string path)
    {
        var place = Place(path);
        if (place.Kind == OriginKind.Network)
        {
            return place;
        }

        var zone = machine.ReadZone(path);
        if (zone.Unreadable)
        {
            return new(OriginKind.Unknown, "Mark-of-the-Web that cannot be read");
        }

        return zone.Text is { } text && IsInternet(text) ? new(OriginKind.Internet, "Mark-of-the-Web from the Internet") : place;
    }

    /// <summary>
    /// The roots of the Untrusted Places of this machine, for decisions about folders (one that contains a place is as
    /// untrusted as one inside it): Downloads (the Known Folder and ~\Downloads), the Desktop (Known Folder, ~\Desktop,
    /// the public one), the Temp folders, the browser and Outlook download cache, the OneDrive folders and every
    /// cloud-sync root.
    /// </summary>
    public IReadOnlyList<string> UntrustedPlaces() => [.. Places().Select(p => p.Root)];

    /// <summary>The folder downloads land in: the Downloads Known Folder (wherever it was moved), else ~\Downloads; null when neither is known.</summary>
    public string? Downloads =>
        machine.KnownFolderPath(KnownFolder.Downloads) is { Length: > 0 } known ? known
        : machine.EnvironmentVariable("USERPROFILE") is { Length: > 0 } profile ? Path.Combine(profile, "Downloads")
        : null;

    /// <summary>
    /// Carries the Mark-of-the-Web of <paramref name="source"/> onto its copy <paramref name="target"/>. A mark that is
    /// there but can't be read now becomes the Internet zone on the copy (fail closed). False only when the source has a
    /// mark and the target could not take one (exFAT, a share without streams): the copy lost it, say so with <see cref="MarkLost(string)"/>.
    /// </summary>
    public bool CarryMark(string source, string target)
    {
        var zone = machine.ReadZone(source);
        var mark = zone.Unreadable ? InternetMark : zone.Text;
        return mark is null || machine.WriteZone(target, mark);
    }

    /// <summary>What to tell the user when <paramref name="files"/> extracted or copied files lost their Mark-of-the-Web (S-30).</summary>
    public static string MarkLost(int files) =>
        $"{files} file(s) could not keep the Mark-of-the-Web, Windows will not warn before opening them";

    /// <summary>What to tell the user when the copy <paramref name="file"/> lost its Mark-of-the-Web (S-30).</summary>
    public static string MarkLost(string file) =>
        $"{file}: copied, but its Mark-of-the-Web (the \"downloaded from the internet\" flag) could not be kept here, so Windows will not warn before opening it.";

    /// <summary>
    /// Whether a zone stream sends its file to the Internet: only <c>ZoneId</c> in the <c>[ZoneTransfer]</c> section counts,
    /// and a stream without one there, or with any unreadable or Internet/Restricted (3, 4) <c>ZoneId</c> there, does (S-30).
    /// </summary>
    private static bool IsInternet(string zoneStream)
    {
        var inZoneTransfer = false;
        var found = false;
        foreach (var raw in zoneStream.Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿').Trim();
            if (line.StartsWith('['))
            {
                inZoneTransfer = line.EndsWith(']') && line[1..^1].Trim().Equals("ZoneTransfer", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inZoneTransfer) continue;
            var eq = line.IndexOf('=', StringComparison.Ordinal);
            var key = (eq < 0 ? line : line[..eq]).Trim();
            if (!key.Equals("ZoneId", StringComparison.OrdinalIgnoreCase)) continue;
            if (eq < 0) return true;
            if (!int.TryParse(line[(eq + 1)..].Trim(), global::System.Globalization.NumberStyles.None, global::System.Globalization.CultureInfo.InvariantCulture, out var zone) || zone >= 3) return true;
            found = true;
        }

        return !found;
    }

    /// <summary>Every Untrusted Place with its name, in the order a path is matched against them.</summary>
    private IEnumerable<(string Name, string Root)> Places()
    {
        var profile = Variable("USERPROFILE");
        var localAppData = Variable("LOCALAPPDATA");
        var systemRoot = Variable("SystemRoot");
        (string Name, string? Root)[] places =
        [
            ("Downloads", machine.KnownFolderPath(KnownFolder.Downloads)),
            ("Downloads", Below(profile, "Downloads")),
            ("Desktop", machine.KnownFolderPath(KnownFolder.Desktop)),
            ("Desktop", Below(profile, "Desktop")),
            ("Desktop", machine.KnownFolderPath(KnownFolder.PublicDesktop)),
            ("Temp", Variable("TEMP")),
            ("Temp", Variable("TMP")),
            ("Temp", Below(localAppData, "Temp")),
            ("Temp", Below(systemRoot, "Temp")),
            ("browser cache", Below(localAppData, Path.Combine("Microsoft", "Windows", "INetCache"))),
            ("OneDrive", Variable("OneDrive")),
            ("OneDrive", Variable("OneDriveCommercial")),
            ("OneDrive", Variable("OneDriveConsumer")),
        ];
        foreach (var (name, root) in places)
        {
            if (!string.IsNullOrWhiteSpace(root)) yield return (name, root);
        }

        foreach (var root in machine.SyncRoots().Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            yield return ($"cloud-synced folder {root}", root);
        }
    }

    private string? Variable(string name) => machine.EnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string? Below(string? folder, string name) => folder is null ? null : Path.Combine(folder, name);

    /// <summary>Whether <paramref name="path"/> is <paramref name="root"/> or lies below it, name by name; wildcards in either match as in <see cref="Glob"/>.</summary>
    private static bool Lies(string path, string root)
    {
        var p = Names(path);
        var r = Names(root);
        return r.Length > 0 && p.Length >= r.Length && r.Select((name, i) => Glob.Intersect(name, p[i])).All(hit => hit);
    }

    /// <summary>The names of a path; a [set] wildcard becomes ? (it stands for one character).</summary>
    private static string[] Names(string path) =>
        [.. WinPath.Normalize(path).Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(Glob.SimplifySets)];
}
