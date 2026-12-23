using System.Text.RegularExpressions;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// How the Guard Rules read a git command: git's own options before the subcommand, and the programs a command makes git
/// start (SECURITY.md S-34).
/// </summary>
internal static partial class GitOptions
{
    /// <summary>Options whose value is the next argument; written with <c>=</c>, the value is part of the option.</summary>
    private static readonly HashSet<string> WithValue = new(StringComparer.Ordinal)
    {
        "-C", "-c", "--git-dir", "--work-tree", "--namespace", "--config-env", "--attr-source", "--super-prefix", "--shallow-file",
    };

    /// <summary>
    /// Settings that start nothing, so <c>git -c</c> and <c>git config</c> may set them without asking. Anything else may
    /// name a program (<c>core.pager</c>, <c>core.fsmonitor</c>, <c>diff.x.command</c>), a file or a host.
    /// </summary>
    private static readonly HashSet<string> HarmlessKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "user.name", "user.email", "core.quotepath", "core.autocrlf", "core.safecrlf", "core.eol", "core.longpaths", "core.abbrev",
        "core.filemode", "core.ignorecase", "init.defaultbranch", "commit.gpgsign", "tag.gpgsign", "diff.algorithm", "diff.renames",
        "fetch.prune", "merge.conflictstyle", "merge.ff", "pull.ff", "pull.rebase", "push.autosetupremote", "push.default",
        "rebase.autosquash", "rebase.autostash", "rerere.enabled", "core.symlinks", "core.whitespace", "gc.auto", "log.date",
        "log.decorate", "log.showsignature", "protocol.version", "remote.pushdefault", "status.showuntrackedfiles",
        "branch.autosetupmerge", "branch.autosetuprebase", "branch.sort",
    };

    private static readonly string[] HarmlessSections = ["advice.", "color.", "column.", "i18n."];

    /// <summary>What git stores for a branch (<c>branch.main.merge</c>).</summary>
    private static readonly string[] HarmlessBranchKeys = [".remote", ".pushremote", ".merge", ".rebase", ".description"];

    /// <summary>Subcommands that start a program they are given or reach a host, and that everyday work does not need.</summary>
    private static readonly HashSet<string> PlumbingRunners = new(StringComparer.Ordinal)
    {
        "fetch-pack", "send-pack", "send-email", "imap-send", "http-fetch", "http-push", "for-each-repo", "merge-index", "instaweb", "daemon", "shell",
    };

    /// <summary>What <c>git config</c> does without setting anything.</summary>
    private static readonly HashSet<string> ConfigReads = new(StringComparer.Ordinal)
    {
        "-l", "--list", "--get", "--get-all", "--get-regexp", "--get-urlmatch", "--get-color", "--get-colorbool", "--unset", "--unset-all", "--remove-section",
    };

    private static readonly HashSet<string> ConfigReadVerbs = new(StringComparer.Ordinal) { "list", "get", "unset", "remove-section" };

    private static readonly HashSet<string> ConfigValueOptions = new(StringComparer.Ordinal) { "--blob", "--type", "--default", "--comment", "--value", "--url" };

    /// <summary>git config's other options. git also takes them shortened, which this reader does not follow: those ask.</summary>
    private static readonly HashSet<string> ConfigFlags = new(StringComparer.Ordinal)
    {
        "--global", "--system", "--local", "--worktree", "--add", "--append", "--all", "--replace-all", "--edit", "--null", "--name-only", "--regexp",
        "--fixed-value", "--includes", "--no-includes", "--show-origin", "--show-scope", "--show-names", "--no-show-names", "--no-type",
        "--bool", "--int", "--bool-or-int", "--bool-or-str", "--path", "--expiry-date",
    };

    /// <summary>git's options in order, each with its value ("" without one), and the arguments from the subcommand on.</summary>
    private static (List<(string Name, string Value)> Options, List<string> Command) Read(IReadOnlyList<string> args)
    {
        var options = new List<(string, string)>();
        var i = 0;
        for (; i < args.Count && args[i].StartsWith('-'); i++)
        {
            var parts = args[i].StartsWith("--", StringComparison.Ordinal) ? args[i].Split('=', 2) : [args[i]];
            if (parts.Length == 2)
            {
                options.Add((parts[0], parts[1]));
            }
            else if (WithValue.Contains(args[i]))
            {
                i++;
                options.Add((args[i - 1], i < args.Count ? args[i] : ""));
            }
            else
            {
                options.Add((args[i], ""));
            }
        }

        return (options, [.. args.Skip(i)]);
    }

    /// <summary>git's subcommand (lower case) and its arguments; null when there is none.</summary>
    public static (string Sub, List<string> Args)? Subcommand(IReadOnlyList<string> args) =>
        Read(args).Command is [var sub, .. var rest] ? (sub.ToLowerInvariant(), rest) : null;

    /// <summary>git works on another folder or repository, or takes its own programs from another folder.</summary>
    public static bool Redirected(IReadOnlyList<string> args) =>
        Read(args).Options.Any(o => o.Name is "-C" or "--git-dir" or "--work-tree" || (o.Name == "--exec-path" && o.Value.Length > 0));

    /// <summary>
    /// The command lines this git command makes git run: settings given with <c>-c</c> or stored with <c>git config</c>
    /// (<c>alias.x=!sudo ls</c>, <c>core.pager=calc</c>) and commands for <c>rebase --exec</c>, <c>submodule foreach</c>,
    /// <c>bisect run</c> and the like. Empty when there is one the command line does not show; null when there is none.
    /// </summary>
    public static IReadOnlyList<string>? Programs(IReadOnlyList<string> args)
    {
        var programs = Read(args).Options.Where(o => o.Name is "-c" or "--config-env").SelectMany(Setting).ToList();
        if (Subcommand(args) is var (sub, rest))
        {
            programs.AddRange(sub switch
            {
                "config" => StoredSetting(ReadConfig(rest)),
                "archive" => OptionValues(rest, null, "--exec", 3).Concat(OptionValues(rest, null, "--remote", 3).Select(_ => "")),
                "init" or "init-db" => OptionValues(rest, null, "--template", 3).Select(_ => ""), // the folder may hold hooks
                "rebase" => OptionValues(rest, 'x', "--exec", 4),
                "difftool" => OptionValues(rest, 'x', "--extcmd", 4),
                "grep" => GrepPager(rest),
                "bisect" when rest.Count > 0 && rest[0] == "run" => [string.Join(' ', rest.Skip(1))],
                "submodule" when rest.SkipWhile(IsOption).FirstOrDefault() == "foreach" => [string.Join(' ', rest.SkipWhile(IsOption).Skip(1).SkipWhile(IsOption))],
                "filter-branch" => rest.Where((_, i) => i > 0 && (rest[i - 1].EndsWith("-filter", StringComparison.Ordinal) || rest[i - 1] == "--setup")).Append(""),
                _ when PlumbingRunners.Contains(sub) || sub.StartsWith("remote-", StringComparison.Ordinal) || sub.Contains("--", StringComparison.Ordinal) => [""],
                _ => [],
            });
        }

        return programs.Count == 0 ? null : [.. programs.Where(p => p.Length > 0)];
    }

    private static bool IsOption(string argument) => argument.StartsWith('-');

    /// <summary>The command line in one <c>-c key=value</c>; "" when the value is not shown, nothing when the setting is harmless.</summary>
    private static IEnumerable<string> Setting((string Name, string Value) option)
    {
        var parts = option.Value.Split('=', 2);
        return IsHarmless(parts[0]) || (parts.Length == 2 && option.Name == "-c" && IsNeutral(parts[0], parts[1])) ? [] : [option.Name == "-c" && parts.Length == 2 ? CommandLine(parts[0], parts[1]) : ""];
    }

    /// <summary>
    /// How git reads <c>git config</c>: options count only before the first word (after it for <c>git config set</c> and the
    /// other verbs, up to the next word), and the last <c>--file</c> wins.
    /// </summary>
    /// <param name="Words">The key and its value, without options and verb.</param>
    /// <param name="File">The file it works on; null for the usual ones.</param>
    /// <param name="Reads">It sets nothing.</param>
    /// <param name="Unclear">
    /// It renames a section, which can turn a harmless setting into an alias or a pager, or has an option this reader does not know.
    /// </param>
    private sealed record ConfigCommand(List<string> Words, string? File, bool Reads, bool Unclear);

    private static ConfigCommand ReadConfig(List<string> args)
    {
        string? file = null;
        var (reads, unclear) = (false, false);
        var i = ReadOptions(0);
        if (i < args.Count && (ConfigReadVerbs.Contains(args[i]) || args[i] is "set" or "rename-section"))
        {
            reads |= ConfigReadVerbs.Contains(args[i]);
            unclear |= args[i] == "rename-section";
            i = ReadOptions(i + 1);
        }

        return new([.. args.Skip(i)], file, reads, unclear);

        int ReadOptions(int at)
        {
            for (; at < args.Count && IsOption(args[at]); at++)
            {
                var name = args[at].Split('=', 2)[0];
                if (name == "--")
                {
                    return at + 1;
                }

                if (name == "--no-file")
                {
                    file = null;
                }
                else if (FileSwitch().Match(args[at]) is { Success: true } m)
                {
                    var glued = args[at][m.Length..];
                    file = glued.Length > 0 || args[at].EndsWith('=') ? glued : at + 1 < args.Count ? args[++at] : "";
                }
                else if (ConfigValueOptions.Contains(args[at]))
                {
                    at++;
                }

                reads |= ConfigReads.Contains(name);
                unclear |= name.StartsWith("--", StringComparison.Ordinal) && name is not ("--file" or "--no-file")
                    && !ConfigFlags.Contains(name) && !ConfigReads.Contains(name) && !ConfigValueOptions.Contains(name);
            }

            return at;
        }
    }

    /// <summary><c>--file</c> or <c>-f</c>, alone or after other letters; a glued value follows.</summary>
    [GeneratedRegex("^(--file(=|$)|-[a-z-[f]]*f)")]
    private static partial Regex FileSwitch();

    /// <summary>
    /// The file <c>git config --file &lt;f&gt;</c> works on; null for any other command. The Guard Rules treat it as a write
    /// target (SECURITY.md S-11): the global config under another name is persistence.
    /// </summary>
    public static string? ConfigFile(IReadOnlyList<string> args) =>
        Subcommand(args) is ("config", var rest) ? ReadConfig(rest).File : null;

    /// <summary>A <c>git config</c> command that shows or removes settings, but stores none.</summary>
    public static bool ReadsConfig(IReadOnlyList<string> args) =>
        Subcommand(args) is ("config", var rest) && ReadConfig(rest) is { Unclear: false } config && (config.Reads || config.Words.Count < 2);

    /// <summary>The command line <c>git config</c> stores. A file git does not read its settings from does not count.</summary>
    private static IEnumerable<string> StoredSetting(ConfigCommand config)
    {
        if (config.Unclear)
        {
            return [""];
        }

        if (config.Reads || (config.File is { } file && !IsGitConfig(file)))
        {
            return [];
        }

        return config.Words is not [var key, var value, ..] || IsHarmless(key) || IsNeutral(key, value) || IsRemoteAddress(key) ? [] : [CommandLine(key, value)];
    }

    private static bool IsGitConfig(string file)
    {
        var parts = file.Split('/', '\\');
        return parts.Any(p => p.Equals(".git", StringComparison.OrdinalIgnoreCase)) || parts[^1].Contains("config", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRemoteAddress(string key) =>
        key.StartsWith("remote.", StringComparison.OrdinalIgnoreCase)
        && (key.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || key.EndsWith(".pushurl", StringComparison.OrdinalIgnoreCase) || key.EndsWith(".fetch", StringComparison.OrdinalIgnoreCase));

    /// <summary>The values of an option in all its spellings: <c>-x v</c>, <c>-xv</c>, <c>-ix v</c>, <c>--exec v</c>, <c>--exec=v</c>, <c>--exe v</c>.</summary>
    private static IEnumerable<string> OptionValues(List<string> args, char? letter, string name, int shortest)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var next = i + 1 < args.Count ? args[i + 1] : "";
            var parts = args[i].Split('=', 2);
            if (parts[0].Length >= shortest && name.StartsWith(parts[0], StringComparison.Ordinal))
            {
                yield return parts.Length == 2 ? parts[1] : next;
            }
            else if (IsOption(args[i]) && !args[i].StartsWith("--", StringComparison.Ordinal) && letter is { } l && args[i].IndexOf(l, StringComparison.Ordinal) is > 0 and var at)
            {
                yield return at + 1 < args[i].Length ? args[i][(at + 1)..] : next;
            }
        }
    }

    /// <summary>The program <c>git grep -O&lt;pager&gt;</c> opens the matches in; "" for the configured one.</summary>
    private static IEnumerable<string> GrepPager(List<string> args)
    {
        foreach (var a in args)
        {
            var parts = a.Split('=', 2);
            if (parts[0].Length >= 4 && "--open-files-in-pager".StartsWith(parts[0], StringComparison.Ordinal))
            {
                yield return parts.Length == 2 ? parts[1] : "";
            }
            else if (PagerSwitch().Match(a) is { Success: true } m)
            {
                yield return a[m.Length..];
            }
        }
    }

    /// <summary><c>-O</c>, alone or after letters that take no value (<c>-nO</c>).</summary>
    [GeneratedRegex("^-[a-zA-Z0-9-[efmABCO]]*O")]
    private static partial Regex PagerSwitch();

    private static bool IsHarmless(string key) =>
        HarmlessKeys.Contains(key) || HarmlessSections.Any(s => key.StartsWith(s, StringComparison.OrdinalIgnoreCase))
        || (key.StartsWith("branch.", StringComparison.OrdinalIgnoreCase) && HarmlessBranchKeys.Any(k => key.EndsWith(k, StringComparison.OrdinalIgnoreCase)));

    /// <summary>A pager, editor or file monitor turned off or set to the usual program (<c>core.pager=cat</c>).</summary>
    private static bool IsNeutral(string key, string value) =>
        ProgramVariables.NeutralPrograms.Contains(value)
        && (key.ToLowerInvariant() is "core.pager" or "core.editor" or "core.fsmonitor" or "sequence.editor" || key.StartsWith("pager.", StringComparison.OrdinalIgnoreCase));

    /// <summary>A leading <c>!</c> marks a shell command; an alias without it is a git command.</summary>
    private static string CommandLine(string key, string value) =>
        value.StartsWith('!') ? value[1..].Trim()
        : key.StartsWith("alias.", StringComparison.OrdinalIgnoreCase) ? $"git {value}"
        : value.Trim();
}
