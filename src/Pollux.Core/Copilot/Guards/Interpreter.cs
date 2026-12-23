using System.Text.RegularExpressions;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// A program that runs code: from a script, from an option (<c>python -c</c>) or, when it gets neither, from its standard
/// input. The one table of them besides the POSIX shells, which <see cref="NestedCode"/> reads.
/// </summary>
/// <param name="Values">Options that take the next word as their value.</param>
/// <param name="Code">Words that announce code, wherever they stand.</param>
/// <param name="Glued">An option before the script that holds code, alone, in a cluster or with the code glued to it.</param>
/// <param name="Prints">Options that print something and end; null for the usual ones.</param>
internal sealed partial record Interpreter(string[] Values, string[] Code, Regex? Glued = null, Regex? Prints = null)
{
    private static readonly Interpreter Node = new(
        ["-r", "--require", "--import", "--loader", "--experimental-loader", "-C", "--conditions"], ["-e", "-p", "--eval", "--print"], NodeCode());

    private static readonly Dictionary<string, Interpreter> All = new(StringComparer.Ordinal)
    {
        ["python"] = new(["-W", "-X", "--check-hash-based-pycs"], ["-c"], PythonCode(), PythonInfo()),
        ["py"] = new(["-W", "-X"], ["-c"], PythonCode(), LauncherInfo()),
        ["node"] = Node,
        ["tsx"] = Node with { Values = [.. Node.Values, "--tsconfig"] },
        ["deno"] = new(["-c", "--config", "--import-map"], ["eval"]),
        ["bun"] = new(["-r", "--preload", "--cwd"], ["-e", "--eval"], NodeCode()),
        ["perl"] = new(["-I"], []), // its options are read in GuardRules, -i among them
        ["ruby"] = new(["-I", "-r", "-C", "-E"], ["-e"], RubyCode()),
        ["php"] = new(["-d", "-c", "-z"], ["-r"], PhpCode(), PhpInfo()),
        ["lua"] = new(["-l"], ["-e"], ShortCode()),
        ["tclsh"] = new(["-encoding"], []),
        ["r"] = new(["-g", "--gui"], ["-e"], ShortCode(), RInfo()),
        ["rscript"] = new([], ["-e"], ShortCode()),
        ["osascript"] = new(["-l"], ["-e"], ShortCode()),
    };

    /// <summary>Other names of the same interpreter.</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["pythonw"] = "python", ["pypy"] = "python", ["pypyw"] = "python", ["ipython"] = "python", ["pyw"] = "py",
        ["wperl"] = "perl", ["jruby"] = "ruby", ["luajit"] = "lua", ["rterm"] = "r", ["rbash"] = "bash",
    };

    /// <summary>The interpreter called <paramref name="name"/>, with or without a version; null when it is none.</summary>
    public static Interpreter? Of(string name) => All.GetValueOrDefault(Family(name));

    /// <summary>The usual name: <c>python</c> for <c>python3.12</c>, <c>python3.13t</c> and <c>pypy3</c>, <c>bash</c> for <c>bash-5.2</c>.</summary>
    public static string Family(string name)
    {
        var plain = VersionSuffix().Replace(name, "");
        return Names.GetValueOrDefault(plain, plain);
    }

    [GeneratedRegex(@"(?<=^(i?python|pythonw|pypyw?|w?perl|j?ruby|php|lua|luajit|node|tclsh|bash|zsh|dash|m?ksh|tcsh|fish|r(?=-)))-?\d[\d.]*([a-z]|-(dbg|debug|alpha|beta|rc|x86|i\d86|amd|arm|aarch|\d)[\w.-]*)?$")]
    private static partial Regex VersionSuffix();

    /// <summary>Code stands in the arguments (<c>python -uc "…"</c>, <c>node -pe "…"</c>, <c>lua -eprint(1) a.lua</c>).</summary>
    public bool RunsInlineCode(IReadOnlyList<string> args) =>
        args.Any(a => Code.Contains(a, StringComparer.Ordinal)) || (Glued is not null && Options(args).Any(Glued.IsMatch));

    /// <summary>The options before the script, without their values; a value that looks like an option counts as one.</summary>
    private IEnumerable<string> Options(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count && args[i].StartsWith('-'); i++)
        {
            yield return args[i];
            if (Values.Contains(args[i], StringComparer.Ordinal) && i + 1 < args.Count && !args[i + 1].StartsWith('-'))
            {
                i++;
            }
        }
    }

    /// <summary>The arguments name a script, a module or an option that only prints, so the input is not run.</summary>
    /// <param name="args">Its arguments.</param>
    /// <param name="standardInput">Arguments that name the standard input as the script.</param>
    public bool RunsScript(IReadOnlyList<string> args, HashSet<string> standardInput)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (standardInput.Contains(a))
            {
                return false;
            }

            if ((Prints ?? Info()).IsMatch(a) || a == "--test" || a.StartsWith("-m", StringComparison.Ordinal))
            {
                return true; // python -m module, node --test
            }

            if (Values.Contains(a, StringComparer.Ordinal))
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

    [GeneratedRegex("^(--version|-V|-v|--help|-h)$")]
    private static partial Regex Info();

    /// <summary><c>-v</c> is verbose in Python.</summary>
    [GeneratedRegex("^(--version|-VV?|--help|-h)$")]
    private static partial Regex PythonInfo();

    [GeneratedRegex("^(--version|-V|--help|-h|-l|-0.*|--list.*)$")]
    private static partial Regex LauncherInfo();

    [GeneratedRegex("^(--version|-V|-v|--help|-h|-i|--info|--ini)$")]
    private static partial Regex PhpInfo();

    /// <summary><c>--file=a.R</c> names the script, <c>--file=-</c> the input.</summary>
    [GeneratedRegex("^(--version|--help|-h|--file=(?!-$).+)$")]
    private static partial Regex RInfo();

    [GeneratedRegex("^-[bBdEiIOPqRsSuvx]*c")]
    private static partial Regex PythonCode();

    [GeneratedRegex("^(-(p?e|p)|--(eval|print)(=|$))")]
    private static partial Regex NodeCode();

    [GeneratedRegex("^-[acdlnpsSvwW]*e")]
    private static partial Regex RubyCode();

    [GeneratedRegex("^(-[rBRE]|--(run|process-))")]
    private static partial Regex PhpCode();

    [GeneratedRegex("^-e")]
    private static partial Regex ShortCode();
}
