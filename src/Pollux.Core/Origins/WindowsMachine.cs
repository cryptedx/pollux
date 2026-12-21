using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Pollux.Core.Navigation;

namespace Pollux.Core.Origins;

/// <summary>
/// The real machine for <see cref="Origin"/>. On other systems there are no Known Folders, sync roots, network drives or
/// zone streams (a ':' there would create a real file).
/// <list type="bullet">
/// <item>Known Folders come from the shell, so a redirected Downloads or Desktop is found where it is now.</item>
/// <item>Network drives are judged by their drive type (<see cref="NetworkDrive.IsNetwork(string)"/>, the same check as git trust).</item>
/// <item>Sync roots are the OneDrive client's mount points (<c>HKCU\Software\SyncEngines\Providers\OneDrive</c>) and the
/// Windows sync root registrations of the current user (<c>SyncRootManager</c>, any cloud-files provider).</item>
/// <item>The zone stream is the <c>Zone.Identifier</c> alternate data stream, copied byte for byte.</item>
/// </list>
/// </summary>
/// <param name="environment">Looks up environment variables; null: the process environment.</param>
public sealed class WindowsMachine(Func<string, string?>? environment = null) : IMachine
{
    /// <summary>Sync roots are read again after this long (a newly synced library counts without restarting Pollux).</summary>
    private static readonly TimeSpan SyncRootsLifetime = TimeSpan.FromSeconds(30);

    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    private const string StreamSuffix = ":Zone.Identifier";

    // Latin-1 maps every byte to one char and back, so the stream is copied byte for byte, never rewritten.
    private static readonly Encoding Raw = Encoding.Latin1;

    private static readonly Lock Gate = new();
    private static IReadOnlyList<string> _syncRoots = [];
    private static long _syncRootsRead = long.MinValue;

    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    public string? EnvironmentVariable(string name) => _environment(name);

    public string? KnownFolderPath(KnownFolder folder)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var path = folder switch
        {
            KnownFolder.Downloads => ShellFolder(DownloadsFolderId),
            KnownFolder.Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            KnownFolder.PublicDesktop => Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            _ => null,
        };
        return string.IsNullOrEmpty(path) ? null : path;
    }

    public IReadOnlyList<string> SyncRoots()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (_syncRootsRead == long.MinValue || now - _syncRootsRead > SyncRootsLifetime.TotalMilliseconds)
            {
                _syncRoots = ReadSyncRoots();
                _syncRootsRead = now;
            }

            return _syncRoots;
        }
    }

    public bool IsNetworkDrive(string path) => NetworkDrive.IsNetwork(path);

    public ZoneMark ReadZone(string path)
    {
        if (!OperatingSystem.IsWindows()) return ZoneMark.None;
        try
        {
            return ZoneMark.Of(File.ReadAllText(path + StreamSuffix, Raw));
        }
        catch (Exception ex) when (IsLockedOrDenied(ex))
        {
            return ZoneMark.Locked;
        }
        catch (Exception ex) when (IsUnsupportedOrMissing(ex))
        {
            return ZoneMark.None;
        }
    }

    public bool WriteZone(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            File.WriteAllText(path + StreamSuffix, text, Raw);
            return true;
        }
        catch (Exception ex) when (IsUnsupportedOrMissing(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// The stream is there but can't be opened right now: access denied, or the file is in use (sharing or lock
    /// violation). Any other failure (no stream, a file system without streams such as exFAT, an invalid name) means no mark.
    /// </summary>
    internal static bool IsLockedOrDenied(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException io && (io.HResult & 0xFFFF) is 32 or 33);

    private static bool IsUnsupportedOrMissing(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException;

    [SupportedOSPlatform("windows")]
    private static string? ShellFolder(Guid folderId)
    {
        var hr = SHGetKnownFolderPath(folderId, 0, 0, out var path);
        try { return hr == 0 && path != 0 ? Marshal.PtrToStringUni(path) : null; }
        finally { if (path != 0) Marshal.FreeCoTaskMem(path); }
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, nint token, out nint path);

    [SupportedOSPlatform("windows")]
    private static List<string> ReadSyncRoots()
    {
        var roots = new List<string>();
        try
        {
            using (var providers = Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive"))
            {
                foreach (var name in providers?.GetSubKeyNames() ?? [])
                {
                    using var provider = providers!.OpenSubKey(name);
                    if (provider?.GetValue("MountPoint") is string mount) roots.Add(mount);
                }
            }

            var sid = WindowsIdentity.GetCurrent().User?.Value;
            using var manager = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager");
            foreach (var name in manager?.GetSubKeyNames() ?? [])
            {
                using var user = manager!.OpenSubKey(name + @"\UserSyncRoots");
                if (user is null) continue;
                foreach (var value in user.GetValueNames())
                {
                    if ((sid is null || value.Equals(sid, StringComparison.OrdinalIgnoreCase)) && user.GetValue(value) is string root) roots.Add(root);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // What could be read counts; the OneDrive* environment variables still cover the OneDrive folders.
        }

        return [.. roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(WinPath.Normalize).Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
