using System.Text.RegularExpressions;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// Environment variables that name a program git starts, or a place it takes its settings from (<c>GIT_PAGER=calc git log</c>,
/// <c>HOME=evil git status</c>; SECURITY.md S-34).
/// </summary>
internal static partial class ProgramVariables
{
    private static readonly string[] Programs =
    [
        "GIT_PAGER", "GIT_EDITOR", "GIT_SEQUENCE_EDITOR", "GIT_EXTERNAL_DIFF", "GIT_DIFFTOOL_EXTCMD", "GIT_SSH", "GIT_SSH_COMMAND", "GIT_ASKPASS",
        "GIT_PROXY_COMMAND", "PAGER", "EDITOR", "VISUAL", "SSH_ASKPASS", "LESSOPEN", "LESSCLOSE",
    ];

    private static readonly string[] Places =
    [
        "GIT_EXEC_PATH", "GIT_TEMPLATE_DIR", "GIT_DIR", "GIT_COMMON_DIR", "GIT_WORK_TREE", "GIT_ALLOW_PROTOCOL", "GIT_CONFIG",
        "HOME", "HOMEDRIVE", "HOMEPATH", "USERPROFILE", "XDG_CONFIG_HOME",
    ];

    /// <summary>Commands that hand a variable on without showing its value (<c>read GIT_PAGER; export GIT_PAGER</c>).</summary>
    private static readonly HashSet<string> Exporters = new(StringComparer.Ordinal) { "export", "declare", "typeset", "readonly" };

    /// <summary>The usual pagers, and values that turn a pager or editor off.</summary>
    public static readonly HashSet<string> NeutralPrograms = new(StringComparer.Ordinal) { "", "cat", "less", "more", "true", "false", ":" };

    /// <summary>One command sets such a variable: before it (<c>X=1 git log</c>), or with <c>export</c>, <c>set</c> or <c>$env:X =</c>.</summary>
    /// <param name="assigned">The assignments before the command.</param>
    /// <param name="words">The command and its arguments.</param>
    public static bool AreSet(IReadOnlyList<string> assigned, IReadOnlyList<string> words)
    {
        if (assigned.Any(a => NamesProgram(a, false)))
        {
            return true;
        }

        if (words.Count == 0)
        {
            return false;
        }

        var command = ShellParser.Canonical(words[0]);
        var arguments = words.Skip(1).Select(w => w.Replace("\\", "", StringComparison.Ordinal)).ToList();
        if (Exporters.Contains(command))
        {
            // The parser cuts export GIT_{PAGER,X}=calc at the brace, so the start of a name counts too.
            return arguments.Any(a => NamesProgram(a, false) || (a.Length > 0 && !a.Contains('=', StringComparison.Ordinal) && Programs.Concat(Places).Any(n => n.StartsWith(a, StringComparison.Ordinal))));
        }

        if (command is "set" or "local" or "cross-env")
        {
            return arguments.Any(a => NamesProgram(a, arguments.Contains("/p", StringComparer.OrdinalIgnoreCase))); // set /p X=<file
        }

        // Every other variable asks in PowerShell already (AlwaysAskRules).
        var home = words.TakeWhile(w => !PowerShellHome().IsMatch(w)).Count();
        return home < words.Count && (PowerShellHome().Match(words[home]).Groups["set"].Success || words.Skip(home + 1).Any(w => w.StartsWith('=') || w.StartsWith("+=", StringComparison.Ordinal)));
    }

    private static bool NamesProgram(string assignment, bool valueUnseen)
    {
        var parts = assignment.Split('=', 2);
        var name = parts[0].TrimEnd('+');
        return parts.Length == 2
            && (Places.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("GIT_CONFIG", StringComparison.OrdinalIgnoreCase)
                || (Programs.Contains(name, StringComparer.OrdinalIgnoreCase) && (valueUnseen || !NeutralPrograms.Contains(parts[1]))));
    }

    /// <summary>The home folder in PowerShell, also in a list or after a cast (<c>[string]$env:HOME</c>).</summary>
    [GeneratedRegex(@"^[\[\]\w.]*\$\{?env:(HOME|HOMEDRIVE|HOMEPATH|USERPROFILE)\}?(?![\w\\/])(?<set>[^\\/=]*=)?", RegexOptions.IgnoreCase)]
    private static partial Regex PowerShellHome();
}
