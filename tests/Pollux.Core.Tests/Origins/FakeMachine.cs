using Pollux.Core.Navigation;
using Pollux.Core.Origins;

namespace Pollux.Core.Tests.Origins;

/// <summary>A machine for <see cref="Origin"/> in memory: environment, Known Folders, sync roots, network drives and zone streams.</summary>
internal sealed class FakeMachine : IMachine
{
    /// <summary>A machine whose environment is <paramref name="environment"/> and that has nothing else.</summary>
    public FakeMachine(IReadOnlyDictionary<string, string>? environment = null)
    {
        Variables = new(environment ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
    }

    public Dictionary<string, string> Variables { get; }

    public Dictionary<KnownFolder, string> Folders { get; } = [];

    public List<string> Roots { get; } = [];

    /// <summary>Drives mapped to a network share or of unknown type (<c>N:\</c>), or folders standing in for one.</summary>
    public List<string> NetworkDrives { get; } = [];

    public Dictionary<string, ZoneMark> Zones { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folders on volumes without zone streams (exFAT, a share without streams): writes below them fail.</summary>
    public List<string> WithoutStreams { get; } = [];

    /// <summary>Every path whose zone stream was read, in order.</summary>
    public List<string> ZoneReads { get; } = [];

    public Origin Origin => new(this);

    public string? EnvironmentVariable(string name) => Variables.GetValueOrDefault(name);

    public string? KnownFolderPath(KnownFolder folder) => Folders.GetValueOrDefault(folder);

    public IReadOnlyList<string> SyncRoots() => Roots;

    public bool IsNetworkDrive(string path) => NetworkDrives.Exists(drive => WinPath.IsSameOrUnder(path, drive));

    public ZoneMark ReadZone(string path)
    {
        ZoneReads.Add(path);
        return Zones.GetValueOrDefault(path);
    }

    public bool WriteZone(string path, string text)
    {
        if (WithoutStreams.Exists(folder => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))) return false;
        Zones[path] = ZoneMark.Of(text);
        return true;
    }
}
