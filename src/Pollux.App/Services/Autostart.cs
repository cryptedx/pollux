using Microsoft.Win32;
using Pollux.Core.Launch;

namespace Pollux.App.Services;

/// <summary>Start with Windows via the per-user Run key (no admin); which copy owns the value: <see cref="AutostartEntry"/>.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Pollux";

    /// <param name="claim">The user just turned Start with Windows on: take the value even from another copy of Pollux.</param>
    public static void Apply(bool enabled, bool claim)
    {
        if (Environment.ProcessPath is not { } exe) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        switch (AutostartEntry.Decide(enabled, key.GetValue(Name) as string, exe, File.Exists, claim))
        {
            case AutostartChange.Write:
                key.SetValue(Name, AutostartEntry.Command(exe));
                break;
            case AutostartChange.Delete:
                key.DeleteValue(Name, throwOnMissingValue: false);
                break;
        }
    }
}
