using Pollux.Core.Navigation;

namespace Pollux.Core.Launch;

/// <summary>What Start with Windows does to the per-user Run value "Pollux".</summary>
public enum AutostartChange
{
    None,
    Write,
    Delete,
}

/// <summary>
/// Start with Windows is one Run value named "Pollux", shared by every copy of Pollux.exe on the PC. A copy rewrites or
/// deletes it only when it is its own, missing, or points at an exe that is gone, so a second copy (a portable zip, a
/// dev build) started with Start with Windows on doesn't take autostart from the installed one, and with it off doesn't
/// remove the installed one's. Turning the setting on while Pollux runs takes the value from any copy.
/// </summary>
public static class AutostartEntry
{
    /// <summary>The Run value that starts <paramref name="exePath"/> in the tray.</summary>
    public static string Command(string exePath) => $"\"{exePath}\" --background";

    /// <summary>The exe a Run value starts: the quoted first token, else everything up to ".exe"; null if it names none.</summary>
    public static string? ExePath(string command)
    {
        var c = command.Trim();
        if (c.StartsWith('"'))
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }

        var exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? c[..(exe + 4)] : null;
    }

    /// <param name="enabled">Start with Windows is on and Pollux stays resident.</param>
    /// <param name="current">The Run value now, or null if there is none.</param>
    /// <param name="ownExe">This process's Pollux.exe.</param>
    /// <param name="fileExists">Whether an exe exists (File.Exists).</param>
    /// <param name="claim">The user just turned Start with Windows on in this process: take the value from any copy.</param>
    public static AutostartChange Decide(bool enabled, string? current, string ownExe, Func<string, bool> fileExists, bool claim = false)
    {
        if (current is null) return enabled ? AutostartChange.Write : AutostartChange.None;

        var exe = ExePath(current);
        var ours = exe is null || SamePath(exe, ownExe) || !fileExists(exe);
        if (!enabled) return ours ? AutostartChange.Delete : AutostartChange.None;
        if (!ours && !claim) return AutostartChange.None;
        return current == Command(ownExe) ? AutostartChange.None : AutostartChange.Write;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(WinPath.Normalize(a), WinPath.Normalize(b), StringComparison.OrdinalIgnoreCase);
}
