using System.Text.RegularExpressions;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// Environment variables that name a program git starts, a place it takes its settings from, or where
/// programs are looked up (<c>GIT_PAGER=calc git log</c>, <c>HOME=evil git status</c>, <c>PATH=evil git status</c>; SECURITY.md S-34, S-37).
/// </summary>
internal static partial class ProgramVariables
{
    private static readonly string[] Programs =
    [
        "GIT_PAGER", "GIT_EDITOR", "GIT_SEQUENCE_EDITOR", "GIT_EXTERNAL_DIFF", "GIT_DIFFTOOL_EXTCMD", "GIT_SSH", "GIT_SSH_COMMAND", "GIT_ASKPASS",
        "GIT_PROXY_COMMAND", "PAGER", "EDITOR", "VISUAL", "SSH_ASKPASS", "LESSOPEN", "LESSCLOSE", "COMSPEC",
    ];

    private static readonly string[] Places =
    [
        "GIT_EXEC_PATH", "GIT_TEMPLATE_DIR", "GIT_DIR", "GIT_COMMON_DIR", "GIT_WORK_TREE", "GIT_ALLOW_PROTOCOL", "GIT_CONFIG",
        "HOME", "HOMEDRIVE", "HOMEPATH", "USERPROFILE", "XDG_CONFIG_HOME", "PATH", "PATHEXT",
        "LD_PRELOAD", "LD_AUDIT", "DYLD_INSERT_LIBRARIES", "DYLD_FRAMEWORK_PATH",
        "BASH_ENV", "PROMPT_COMMAND", "PYTHONSTARTUP", "PYTHONHOME", "PERL5OPT", "RUBYOPT",
        "JAVA_TOOL_OPTIONS", "JDK_JAVA_OPTIONS", "_JAVA_OPTIONS", "DOTNET_STARTUP_HOOKS",
    ];

    /// <summary>Where programs look for modules and libraries. A folder below the current one is no news: what lies there can be run anyway.</summary>
    private static readonly string[] ModulePlaces = ["PYTHONPATH", "NODE_PATH", "PERL5LIB", "RUBYLIB", "LD_LIBRARY_PATH", "DYLD_LIBRARY_PATH"];

    private static readonly HashSet<string> All = new([.. Programs, .. Places, .. ModulePlaces, "NODE_OPTIONS"], StringComparer.Ordinal);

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
        var arguments = words.Skip(1).ToList();
        if (Exporters.Contains(command))
        {
            // The parser cuts export GIT_{PAGER,X}=calc at the brace, so the start of a name counts too.
            return arguments.Any(a => NamesProgram(a, false) || (a.Replace("\\", "", StringComparison.Ordinal) is var start && start.Length > 0 && !start.Contains('=', StringComparison.Ordinal) && Programs.Concat(Places).Any(n => n.StartsWith(start, StringComparison.Ordinal))));
        }

        if (command == "read" || (command == "printf" && arguments.Any(a => a.StartsWith("-v", StringComparison.Ordinal))))
        {
            return arguments.Any(a => All.Contains(NameOf(a.StartsWith("-v", StringComparison.Ordinal) ? a[2..] : a)));
        }

        if (command == "setenv")
        {
            return arguments.Count > 0 && NamesProgram($"{arguments[0]}={string.Join(' ', arguments.Skip(1))}", false);
        }

        if (command is "set" or "local" or "cross-env")
        {
            return arguments.Any(a => NamesProgram(a, arguments.Contains("/p", StringComparer.OrdinalIgnoreCase))); // set /p X=<file
        }

        if (words[0].Equals("path", StringComparison.OrdinalIgnoreCase))
        {
            return arguments.Count > 0; // cmd's own command for PATH
        }

        // Every other variable asks in PowerShell already (AlwaysAskRules).
        var home = words.TakeWhile(w => !PowerShellHome().IsMatch(w)).Count();
        return home < words.Count && (PowerShellHome().Match(words[home]).Groups["set"].Success || words.Skip(home + 1).Any(w => w.StartsWith('=') || w.StartsWith("+=", StringComparison.Ordinal)));
    }

    private static bool NamesProgram(string assignment, bool valueUnseen)
    {
        var parts = assignment.Split('=', 2);
        var name = NameOf(parts[0]);
        var added = parts.Length == 2 ? OldValue().Replace(parts[1], m => m.Groups["name"].Value == "PWD" || m.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase) ? "." : m.Value) : "";
        return parts.Length == 2
            && (Places.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("GIT_CONFIG", StringComparison.OrdinalIgnoreCase)
                || (ModulePlaces.Contains(name, StringComparer.OrdinalIgnoreCase) && (valueUnseen || !BelowHere().IsMatch(added)))
                || (name.Equals("NODE_OPTIONS", StringComparison.OrdinalIgnoreCase) && (valueUnseen || !HarmlessNodeOptions().IsMatch(added)))
                || (Programs.Contains(name, StringComparer.OrdinalIgnoreCase) && (valueUnseen || !NeutralPrograms.Contains(parts[1]))));
    }

    /// <summary>The variable an assignment sets, also for bash's <c>PATH[0]=x</c> and <c>PATH+=x</c>.</summary>
    private static string NameOf(string target) => target.Replace("\\", "", StringComparison.Ordinal).Split('[')[0].TrimEnd('+');

    /// <summary>A variable in a value; the old value (<c>src:$PYTHONPATH</c>) and <c>$PWD</c> bring nothing new.</summary>
    [GeneratedRegex(@"\$\{(?<name>\w+)\}|\$(?<name>\w+)|%(?<name>\w+)%")]
    private static partial Regex OldValue();

    /// <summary>A list of relative folders without <c>..</c>, or nothing.</summary>
    [GeneratedRegex(@"^(?!.*\.\.)([\w.-][\w./\\-]*([:;](?![/\\])|$))*$")]
    private static partial Regex BelowHere();

    /// <summary>Options that load no code: memory, warnings, source maps.</summary>
    [GeneratedRegex(@"^\s*((\.|--(max[-_]old[-_]space[-_]size=\d+|max[-_]http[-_]header[-_]size=\d+|no-warnings|no-deprecation|trace-(warnings|deprecation|uncaught)|enable-source-maps|experimental-vm-modules|openssl-legacy-provider|dns-result-order=\w+|unhandled-rejections=[\w-]+))(\s+|$))*$")]
    private static partial Regex HarmlessNodeOptions();

    /// <summary>The home folder in PowerShell, also in a list or after a cast (<c>[string]$env:HOME</c>).</summary>
    [GeneratedRegex(@"^[\[\]\w.]*\$\{?env:(HOME|HOMEDRIVE|HOMEPATH|USERPROFILE)\}?(?![\w\\/])(?<set>[^\\/=]*=)?", RegexOptions.IgnoreCase)]
    private static partial Regex PowerShellHome();
}
