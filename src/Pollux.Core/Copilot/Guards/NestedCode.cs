using System.Text;
using System.Text.RegularExpressions;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// The code a command runs that is a command line itself: nested shells (<c>cmd /c</c>, <c>powershell -Command</c>,
/// <c>bash -c</c>, <c>bash &lt;&lt;&lt; "…"</c>), expression evaluators and commands that start others (SECURITY.md S-33),
/// git among them (<c>git -c alias.x=!…</c>, S-34).
/// </summary>
/// <param name="Code">Command lines to judge like ones written out.</param>
/// <param name="Incomplete">
/// Code or arguments stay unseen: an encoded command that does not decode, arguments <c>xargs</c> adds, a program git
/// starts, or a shell or interpreter that runs its standard input. Naming a script file (<c>bash a.sh</c>) does not count.
/// </param>
internal sealed partial record NestedCode(IReadOnlyList<string> Code, bool Incomplete)
{
    private static readonly NestedCode None = new([], false);

    private static readonly HashSet<string> PosixShells = new(StringComparer.Ordinal) { "bash", "sh", "zsh", "dash", "ksh", "ash", "csh", "tcsh", "fish" };

    /// <summary>Other interpreters that run their standard input when no script is named, with their options that take a value.</summary>
    private static readonly Dictionary<string, string[]> Interpreters = new(StringComparer.Ordinal)
    {
        ["python"] = ["-W", "-X", "--check-hash-based-pycs"], ["pythonw"] = ["-W", "-X"], ["py"] = ["-W", "-X"],
        ["node"] = ["-r", "--require", "--import", "--loader", "--experimental-loader", "-C", "--conditions"],
        ["deno"] = ["-c", "--config", "--import-map"], ["bun"] = ["-r", "--preload", "--cwd"],
        ["perl"] = ["-I"], ["ruby"] = ["-I", "-r", "-C", "-E"], ["php"] = ["-d", "-c", "-z"], ["lua"] = ["-l"], ["osascript"] = ["-l"],
    };

    /// <summary>Options that print something and end, so no input is run.</summary>
    private static readonly HashSet<string> InfoOptions = new(StringComparer.Ordinal) { "--version", "-V", "-v", "--help", "-h" };

    /// <summary>Commands that write their arguments to the pipe.</summary>
    private static readonly HashSet<string> Printers = new(StringComparer.Ordinal) { "echo", "printf", "print", "write-output", "write" };

    /// <summary>Arguments that name the standard input as the script to run.</summary>
    private static readonly HashSet<string> StandardInput = new(StringComparer.Ordinal) { "-", "/dev/stdin", "/dev/fd/0", "/proc/self/fd/0" };

    /// <summary>PowerShell's parameters that take a value which is not the command to run.</summary>
    private static readonly string[] PowerShellValues =
    [
        "-executionpolicy", "-ep", "-windowstyle", "-outputformat", "-of", "-inputformat", "-if", "-configurationname", "-configurationfile",
        "-custompipename", "-psconsolefile", "-settingsfile", "-workingdirectory", "-wd",
    ];

    /// <summary>What <paramref name="command"/> runs; <paramref name="previous"/> is the command before it in the statement, which may feed it.</summary>
    public static NestedCode Of(SimpleCommand command, SimpleCommand? previous)
    {
        var args = command.Arguments;
        var nested = command.Name switch
        {
            "start-process" => Runs(StartedCommand(args)),
            "eval" => Runs(Join(args.SkipWhile(a => a == "--"))),
            "xargs" => args.Count > 0 && args.All(InfoOptions.Contains) ? None : new([Join(args.SkipWhile(a => a.StartsWith('-') || !a.Any(char.IsLetter)))], true),
            "invoke-expression" => Runs(Join(args.Select(ExpressionText).Where(t => t.Length > 0))),
            "source" or "." => args.Count > 0 && StandardInput.Contains(args[0]) ? null : None,
            "cmd" => Cmd(args),
            "wsl" => Wsl(args),
            "git" => GitOptions.Programs(args) is { } programs ? new(programs, true) : None,
            "powershell" or "pwsh" => PowerShell(command.Name, args),
            _ when PosixShells.Contains(command.Name) => Posix(command.Name, args),
            _ when Interpreters.TryGetValue(InterpreterName(command.Name), out var values) => RunsScript(InterpreterName(command.Name), args, values) ? None : new([], true),
            _ => None,
        };

        // bash <<< sudo\ ls: the escaped blank belongs to the text, so the words after it are not arguments.
        var cutText = IsInterpreter(command.Name)
            && command.Redirects.Any(r => r.Operator == "<<<" && r.Target.EndsWith('\\'));
        nested ??= Input(command, previous);
        return cutText ? nested with { Incomplete = true } : nested;
    }

    /// <summary>A POSIX shell or another interpreter, with or without a version (<c>tcsh</c>, <c>python3.12</c>, <c>deno</c>).</summary>
    public static bool IsInterpreter(string name) => PosixShells.Contains(name) || Interpreters.ContainsKey(InterpreterName(name));

    /// <summary>The interpreter's name without its version: <c>python3.12</c> is <c>python</c>.</summary>
    public static string InterpreterName(string name) => VersionSuffix().Replace(name, "");

    [GeneratedRegex(@"(?<=^(python|pythonw|perl|ruby|php|lua|node))[\d.]+$")]
    private static partial Regex VersionSuffix();

    /// <summary>The command runs <paramref name="code"/>; without any, it runs its standard input (null).</summary>
    private static NestedCode? Runs(string code) => code.Length == 0 ? null : new([code], false);

    private static string Join(IEnumerable<string> words) => string.Join(' ', words);

    /// <summary>
    /// A shell that runs its standard input. A here-string is judged, and the lines of a here-document are statements of
    /// their own already; any other input stays unseen, though the text of an <c>echo</c> before a pipe is judged too.
    /// </summary>
    private static NestedCode Input(SimpleCommand command, SimpleCommand? previous)
    {
        var inputs = command.Redirects.Where(r => r.Operator.StartsWith('<')).ToList();
        var texts = inputs.Where(r => r.Operator == "<<<").Select(r => r.Target).ToList();
        var visible = inputs.Count > 0 && inputs.All(r => r.Operator is "<<<" or "<<") && !texts.Any(t => t.Contains('\\', StringComparison.Ordinal));
        if (previous is not null)
        {
            // PowerShell pipes a bare string: "git push" | iex
            texts.Add(Printers.Contains(previous.Name) ? Join(previous.Arguments.SkipWhile(a => a.StartsWith('-'))) : previous.RawName);
        }

        return new(texts, !visible);
    }

    /// <summary>bash and its relatives: the code after <c>-c</c>, alone or in a cluster (<c>-lc</c>, <c>-euxc</c>).</summary>
    private static NestedCode? Posix(string name, IReadOnlyList<string> args)
    {
        var isFish = name == "fish";
        var code = new List<string>();
        var (inline, input) = (false, false);
        var i = 0;
        for (; i < args.Count; i++)
        {
            var a = args[i];
            var value = i + 1 < args.Count ? args[i + 1] : "";
            if (a is "--" or "-")
            {
                i++;
                break;
            }

            if (a is "--version" or "--help" || (isFish && a is "-v" or "-h"))
            {
                return None;
            }

            if (isFish && FishCode().Match(a) is { Success: true } m)
            {
                // -c and -C both run code; fish takes them more than once.
                inline |= !m.Value.Contains('i', StringComparison.Ordinal) && m.Value[^1] != 'C';
                var glued = a[m.Length..].TrimStart('=');
                code.Add(glued.Length > 0 ? glued : value);
                i += glued.Length > 0 ? 0 : 1;
            }
            else if (a is "--rcfile" or "--init-file" or "--emulate" || (isFish && FishValues.Contains(a)))
            {
                i++;
            }
            else if (a.Length > 1 && a[0] is '-' or '+' && a.Skip(1).All(char.IsAsciiLetter))
            {
                inline |= a.Contains('c', StringComparison.Ordinal);
                input |= a.Contains('s', StringComparison.Ordinal);
                i += isFish ? 0 : a.Count(ch => ch is 'o' or 'O'); // -o pipefail, -euo pipefail
            }
            else if (inline || !a.StartsWith('-'))
            {
                break;
            }
        }

        var rest = args.Skip(i).ToList();
        if (inline)
        {
            code.Add(Join(rest));
            return code.All(c => c.Length == 0) ? null : new(code, false);
        }

        var runsInput = input || rest.Count == 0 || StandardInput.Contains(rest[0]);
        return code.Count > 0 ? new(code, runsInput) : runsInput ? null : None;
    }

    /// <summary>fish's <c>-c</c> / <c>-C</c> (also in a cluster such as <c>-lc</c>) and their long forms.</summary>
    [GeneratedRegex("^(--command|--init-command|-[iln]*[cC])")]
    private static partial Regex FishCode();

    private static readonly HashSet<string> FishValues = new(StringComparer.Ordinal)
    {
        "-d", "--debug", "-o", "--debug-output", "-D", "--debug-stack-frames", "-f", "--features", "-p", "--profile", "--profile-startup",
    };

    /// <summary>The code after <c>-Command</c> or at the first plain argument, decoded for <c>-EncodedCommand</c>.</summary>
    private static NestedCode? PowerShell(string name, IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var a = ParameterDash().Replace(args[i], "-"); // /Command, --command and typographic dashes count too
            var rest = args.Skip(i + 1);
            if (a == "-")
            {
                return null;
            }

            if (a == "-?" || ShellParser.IsParameter(a, "-help", 2) || (name == "pwsh" && ShellParser.IsParameter(a, "-version", 2)))
            {
                return None;
            }

            if (!a.StartsWith('-'))
            {
                return name == "pwsh" && a.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? None : Runs(Join(args.Skip(i)));
            }

            if (ShellParser.IsParameter(a, "-command", 2))
            {
                var code = Join(a.Contains(':', StringComparison.Ordinal) ? rest.Prepend(a.Split(':', 2)[1]) : rest);
                return code == "-" ? null : Runs(code);
            }

            if (ShellParser.IsParameter(a, "-file", 2))
            {
                return rest.FirstOrDefault() is null or "-" ? null : None;
            }

            if (ShellParser.IsParameter(a, "-encodedcommand", 2) || a.Equals("-ec", StringComparison.OrdinalIgnoreCase))
            {
                return rest.FirstOrDefault() is { } encoded && DecodePowerShell(encoded) is { } decoded ? new([decoded], false) : new([], true);
            }

            if (PowerShellValues.Any(p => ShellParser.IsParameter(a, p, 2)) || (name == "powershell" && ShellParser.IsParameter(a, "-version", 2)))
            {
                i++;
            }
        }

        return null;
    }

    [GeneratedRegex(@"^(--|[/\u2013\u2014\u2015])(?=[A-Za-z?][^/]*$)", RegexOptions.Singleline)]
    private static partial Regex ParameterDash();

    /// <summary>The code after cmd's <c>/c</c>, <c>/k</c> or <c>/r</c>, also glued to other switches or to the code
    /// (<c>/q/c"dir"</c>) and as Git Bash needs it (<c>//c</c>).</summary>
    private static NestedCode? Cmd(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "/?" or "//?")
            {
                return None;
            }

            if (CodeSwitch().Match(args[i]) is { Success: true } m)
            {
                return Runs(Join(args.Skip(i + 1).Prepend(args[i][m.Length..]).Where(a => a.Length > 0)));
            }
        }

        return null;
    }

    [GeneratedRegex("^(//?[a-z](:[^/]*)?)*?//?[ckr]", RegexOptions.IgnoreCase)]
    private static partial Regex CodeSwitch();

    /// <summary>The command wsl runs, after its own options; without one it starts the default shell, or manages wsl (<c>--list</c>).</summary>
    private static NestedCode? Wsl(IReadOnlyList<string> args)
    {
        var manages = false;
        var i = 0;
        while (i < args.Count && (args[i] == "~" || args[i].StartsWith('-')))
        {
            if (args[i] is "-e" or "--exec" or "--")
            {
                i++;
                break;
            }

            var hasValue = args[i] is "-d" or "--distribution" or "--distribution-id" or "-u" or "--user" or "--cd" or "--shell-type";
            manages |= !hasValue && args[i] is not ("~" or "--system");
            i += hasValue ? 2 : 1;
        }

        var command = Join(args.Skip(i));
        return manages && command.Length == 0 ? None : Runs(command);
    }

    /// <summary>An interpreter names a script, a module or an option that only prints, so it does not run its input.</summary>
    private static bool RunsScript(string name, IReadOnlyList<string> args, string[] valueOptions)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (StandardInput.Contains(a))
            {
                return false;
            }

            var prints = name switch
            {
                "python" or "pythonw" => a != "-v" && (InfoOptions.Contains(a) || a == "-VV"), // -v is verbose here
                "py" => a != "-v" && (InfoOptions.Contains(a) || a is "-l" || a.StartsWith("-0", StringComparison.Ordinal) || a.StartsWith("--list", StringComparison.Ordinal)),
                "php" => InfoOptions.Contains(a) || a is "-i" or "--info" or "--ini",
                _ => InfoOptions.Contains(a),
            };
            if (prints || a == "--test" || a.StartsWith("-m", StringComparison.Ordinal))
            {
                return true; // python -m module, node --test
            }

            if (valueOptions.Contains(a, StringComparer.Ordinal))
            {
                i++;
            }
            else if (a.Length > 0 && a[0] != '-' && a != "run")
            {
                return true; // deno run and bun run name the script next
            }
        }

        return false;
    }

    /// <summary>The text of an <c>Invoke-Expression</c> argument: itself, or the value of <c>-Command:…</c>.</summary>
    private static string ExpressionText(string argument) =>
        !argument.StartsWith('-') ? argument
        : argument.Contains(':', StringComparison.Ordinal) ? argument.Split(':', 2)[1]
        : "";

    /// <summary>The program and arguments of <c>Start-Process</c> / cmd's <c>start</c>.</summary>
    private static string StartedCommand(IReadOnlyList<string> args)
    {
        var parts = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.Length == 0 || IsCmdSwitch(a))
            {
                continue;
            }

            if (!a.StartsWith('-'))
            {
                parts.Add(a);
                continue;
            }

            if (a.Contains(':', StringComparison.Ordinal) || i + 1 >= args.Count)
            {
                continue;
            }

            if (ShellParser.IsParameter(a, "-filepath", 2) || ShellParser.IsParameter(a, "-argumentlist", 2))
            {
                parts.Add(args[++i]);
            }
            else if (ShellParser.IsParameter(a, "-verb", 2) || ShellParser.IsParameter(a, "-windowstyle", 3) || ShellParser.IsParameter(a, "-workingdirectory", 3)
                || ShellParser.IsParameter(a, "-credential", 2) || a.StartsWith("-RedirectStandard", StringComparison.OrdinalIgnoreCase))
            {
                i++;
            }
        }

        return string.Join(' ', parts);
    }

    private static string? DecodePowerShell(string base64)
    {
        try
        {
            return Encoding.Unicode.GetString(Convert.FromBase64String(base64));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool IsCmdSwitch(string a) =>
        a.Length <= 9 && a.StartsWith('/') && a.Skip(1).All(char.IsLetter);
}
