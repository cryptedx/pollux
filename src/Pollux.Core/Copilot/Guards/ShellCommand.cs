using System.Text;
using System.Text.RegularExpressions;

namespace Pollux.Core.Copilot.Guards;

/// <summary>One simple command inside a command line: the command word (alias-resolved, lower case) and its arguments.</summary>
public sealed record SimpleCommand(string Name, IReadOnlyList<string> Arguments, string RawName)
{
    /// <summary>The files redirects read or write (<c>&gt;x</c>, <c>2&gt;&gt;x</c>, <c>&lt;x</c>); they are not among <see cref="Arguments"/>.</summary>
    public IReadOnlyList<ShellRedirect> Redirects { get; init; } = [];

    /// <summary>
    /// A redirect sign was escaped (<c>rg a-\&gt;b</c>, <c>^&gt;</c>), so one shell reads plain text where another reads a
    /// redirect: what follows it is both in <see cref="Redirects"/> and in <see cref="Arguments"/>.
    /// </summary>
    public bool HasEscapedRedirect { get; init; }

    public bool HasArgument(string argument) =>
        Arguments.Any(a => a.Equals(argument, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A redirect to or from a file; for <c>&lt;&lt;&lt;</c> the target is the input text itself, for <c>&lt;&lt;</c> the end mark.</summary>
public sealed record ShellRedirect(string Target, string Operator)
{
    public bool Writes => Operator.Contains('>', StringComparison.Ordinal);
}

/// <summary>
/// A statement: what runs between sequential separators (<c>;</c>, newline, <c>&amp;&amp;</c>, <c>||</c>, <c>&amp;</c>).
/// <see cref="Connected"/> is true when its commands are joined by pipes or sub-expressions (<c>|</c>, <c>$( )</c>, <c>( )</c>, <c>&lt;( )</c>),
/// i.e. one command's output can feed another.
/// </summary>
public sealed record ShellStatement(string Text, IReadOnlyList<SimpleCommand> Commands, bool Connected);

/// <summary>
/// Shell-agnostic, conservative parsing of PowerShell, cmd and POSIX command lines. It does not execute or fully
/// understand any shell; it splits chained commands, resolves common aliases and unwraps nested shells (<see cref="NestedCode"/>).
/// </summary>
public static partial class ShellParser
{
    private const int MaxDepth = 4;

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        // Remove-Item
        ["rm"] = "rm", ["del"] = "del", ["erase"] = "del", ["rd"] = "rd", ["rmdir"] = "rd", ["ri"] = "remove-item",
        // Web
        ["iwr"] = "invoke-webrequest", ["irm"] = "invoke-restmethod", ["wget"] = "wget", ["curl"] = "curl",
        // Expression / process
        ["iex"] = "invoke-expression", ["saps"] = "start-process", ["start"] = "start-process",
        // Items
        ["ac"] = "add-content", ["clc"] = "clear-content", ["ni"] = "new-item", ["si"] = "set-item", ["sp"] = "set-itemproperty", ["rp"] = "remove-itemproperty",
        ["cpi"] = "copy-item", ["copy"] = "copy", ["cp"] = "cp", ["mi"] = "move-item", ["move"] = "move", ["mv"] = "mv",
        ["ren"] = "rename-item", ["rni"] = "rename-item", ["md"] = "mkdir",
    };

    private static readonly HashSet<string> Prefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "env", "nohup", "time", "command", "exec", "call", "builtin", "nice", "timeout", "setsid", "stdbuf",
        // Shell keywords a command follows: if …; then sudo ls; fi
        "if", "then", "elif", "else", "while", "until", "do", "!",
    };

    /// <summary>Prefixes that take options of their own, with those whose value is the next word (<c>nice -n 5 sudo ls</c>).</summary>
    private static readonly Dictionary<string, string[]> PrefixOptions = new(StringComparer.Ordinal)
    {
        ["env"] = ["-u", "--unset", "-C", "--chdir"], ["nice"] = ["-n", "--adjustment"], ["timeout"] = ["-s", "--signal", "-k", "--kill-after"],
        ["exec"] = ["-a"], ["time"] = ["-f", "--format", "-o", "--output"], ["stdbuf"] = ["-i", "-o", "-e", "--input", "--output", "--error"], ["setsid"] = [],
    };

    /// <summary>Splits a command line into statements, unwrapping nested shells into further statements.</summary>
    public static IReadOnlyList<ShellStatement> Parse(string commandLine) => Parse(commandLine, out _);

    /// <summary>
    /// Splits a command line into statements, unwrapping nested shells into further statements.
    /// <paramref name="incomplete"/> is true when something could not be unwrapped: nesting deeper than the parser
    /// follows, code or arguments the command line does not show, a variable that names a program, or a quote shells read differently. The statements then do not show everything that would run.
    /// </summary>
    public static IReadOnlyList<ShellStatement> Parse(string commandLine, out bool incomplete)
    {
        var result = new List<ShellStatement>();
        incomplete = false;
        ParseReadings(commandLine, result, 0, ref incomplete);
        return result;
    }

    /// <summary>
    /// The shell is not known, so what shells read differently is judged in every reading. <c>&gt;|</c> and <c>&amp;&gt;</c>
    /// are a redirect in POSIX shells, but in cmd a pipe after an escaped <c>^&gt;</c> and a separator before a redirect.
    /// A <c>\</c> or <c>^</c> at the end of a line continues it in one shell and is plain text in another.
    /// </summary>
    private static void ParseReadings(string commandLine, List<ShellStatement> result, int depth, ref bool incomplete)
    {
        incomplete |= HasDoubtfulQuote(commandLine);
        var redirects = commandLine.Replace(">|", ">", StringComparison.Ordinal).Replace("&>", ">", StringComparison.Ordinal);
        string[] readings = [commandLine, redirects, LineContinuation().Replace(commandLine, ""), LineContinuation().Replace(redirects, "")];
        foreach (var reading in readings.Distinct(StringComparer.Ordinal))
        {
            Parse(reading, result, depth, ref incomplete);
        }
    }

    [GeneratedRegex(@"[\\^]\r?\n")]
    private static partial Regex LineContinuation();

    /// <summary>
    /// A quote that never closes, or an apostrophe inside a word (<c>don't</c>): plain text in cmd, a quote elsewhere, so
    /// redirects and commands behind it may only look quoted.
    /// </summary>
    private static bool HasDoubtfulQuote(string text)
    {
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c == '\'' && i > 0 && char.IsLetterOrDigit(text[i - 1]))
            {
                return true;
            }
            else if (c is '\'' or '"')
            {
                quote = c;
            }
        }

        return quote != '\0';
    }

    private static void Parse(string commandLine, List<ShellStatement> result, int depth, ref bool incomplete)
    {
        foreach (var statementText in SplitStatements(commandLine))
        {
            var connected = false;
            var commands = new List<SimpleCommand>();
            foreach (var part in SplitCommands(statementText, ref connected))
            {
                var (assigned, skipped, words) = SkipPrefixes(Split(part).Words);
                incomplete |= ProgramVariables.AreSet(assigned, words);
                var previous = commands.LastOrDefault();
                if (skipped.Any(w => w.IndexOfAny(['$', '%', '/', '\\']) >= 0))
                {
                    commands.Add(new SimpleCommand("", skipped, "")); // a path or variable before the command is judged like any argument
                }

                var command = ToCommand(part);
                if (command is null)
                {
                    continue;
                }

                var nested = NestedCode.Of(command, previous);
                incomplete |= nested.Incomplete;
                commands.Add(command);
                foreach (var code in nested.Code.Where(c => c.Length > 0))
                {
                    if (depth < MaxDepth)
                    {
                        ParseReadings(code, result, depth + 1, ref incomplete);
                    }
                    else
                    {
                        incomplete = true;
                    }
                }
            }

            if (commands.Count > 0)
            {
                result.Add(new ShellStatement(statementText.Trim(), commands, connected));
            }
        }
    }

    /// <summary>True when <paramref name="arg"/> is a (possibly abbreviated) PowerShell parameter name, e.g. -Rec for -Recurse.</summary>
    public static bool IsParameter(string arg, string fullName, int minLength)
    {
        var name = arg.Split(':', 2)[0];
        return name.Length >= minLength && name.StartsWith('-') && !name.StartsWith("--", StringComparison.Ordinal)
            && fullName.StartsWith(name, StringComparison.OrdinalIgnoreCase);
    }

    private static SimpleCommand? ToCommand(string text)
    {
        var (tokens, redirects, escaped) = Split(text);
        var (_, _, words) = SkipPrefixes(tokens);
        if (words.Count == 0)
        {
            // A bare "env" (with only assignments) lists the environment: it is a command of its own.
            if (tokens.Any(t => Canonical(t) == "env"))
            {
                return new SimpleCommand("env", [], "env") { Redirects = redirects, HasEscapedRedirect = escaped };
            }

            // Only redirects are left: (Get-Date) >file, exec >file.
            return redirects.Count > 0 ? new SimpleCommand("", [], "") { Redirects = redirects, HasEscapedRedirect = escaped } : null;
        }

        if (CmdWithSwitch().Match(words[0]) is { Success: true } cmd)
        {
            words[0] = cmd.Groups[1].Value; // cmd needs no space before its switches: cmd/c dir
            words.Insert(1, cmd.Groups[2].Value);
        }

        var raw = words[0];
        return new SimpleCommand(Canonical(raw), words.Skip(1).ToList(), raw) { Redirects = redirects, HasEscapedRedirect = escaped };
    }

    /// <summary>cmd with glued one-letter switches, or with glued code that has a blank; <c>cmd/server/run</c> is a path.</summary>
    [GeneratedRegex(@"^((?:.*[\\/])?cmd(?:\.exe)?)((?:/[a-z])+|(?:/[a-z])*/[ckr].*\s.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CmdWithSwitch();

    /// <summary>
    /// The variables set before the command, the skipped words that only start it (<c>/usr/bin/env -i</c>, <c>timeout 5</c>),
    /// and the words from the command on.
    /// </summary>
    private static (List<string> Assigned, List<string> Skipped, List<string> Words) SkipPrefixes(IEnumerable<string> tokens)
    {
        var words = tokens.ToList();
        var assigned = new List<string>();
        var skipped = new List<string>();
        var i = 0;
        while (i < words.Count)
        {
            if (IsAssignment(words[i]))
            {
                assigned.Add(words[i++]);
                continue;
            }

            var name = Canonical(words[i]);
            if (words[i].Length > 0 && !Prefixes.Contains(name))
            {
                break;
            }

            skipped.Add(words[i++]);
            if (!PrefixOptions.TryGetValue(name, out var withValue))
            {
                continue;
            }

            for (; i < words.Count && words[i].StartsWith('-'); i++)
            {
                skipped.Add(words[i]);
                if (name == "env" && SplitString().Match(words[i]) is { Success: true } m)
                {
                    // env -S "X=1 git log": the words are in one string.
                    var glued = words[i][m.Length..];
                    var text = glued.Length > 0 ? glued : i + 1 < words.Count ? words[i + 1] : "";
                    words = [.. Tokenize(text), .. words.Skip(i + (glued.Length > 0 ? 1 : 2))];
                    i = -1;
                }
                else if (name == "env" && SearchPath().Match(words[i]) is { Success: true } path)
                {
                    if (path.Groups["path"].Length == 0)
                    {
                        i++;
                        skipped.AddRange(words.Skip(i).Take(1));
                    }

                    assigned.Add($"PATH={path.Groups["path"].Value}");
                }
                else if (withValue.Contains(words[i], StringComparer.Ordinal))
                {
                    i++;
                    skipped.AddRange(words.Skip(i).Take(1));
                }
            }

            if (name == "timeout")
            {
                skipped.AddRange(words.Skip(i++).Take(1)); // the duration
            }
        }

        return (assigned, skipped, [.. words.Skip(i)]);
    }

    /// <summary>env's <c>-P</c>, where it looks for the command.</summary>
    [GeneratedRegex("^-[i0v]*P(?<path>.*)")]
    private static partial Regex SearchPath();

    /// <summary>env's <c>-S</c>, alone or after letters without a value (<c>-iS</c>), and its long form.</summary>
    [GeneratedRegex("^(--split-string=?|-[i0v]*S)")]
    private static partial Regex SplitString();

    private static bool IsAssignment(string token) => Assignment().IsMatch(token);

    /// <summary><c>X=1</c>, and bash's <c>X+=1</c> and <c>X[0]=1</c>.</summary>
    [GeneratedRegex(@"^\w+(\[[^\]]*\])?\+?=")]
    private static partial Regex Assignment();

    /// <summary>Lower-case command name without directory and executable extension, aliases resolved.</summary>
    public static string Canonical(string word)
    {
        var w = word.TrimStart('@'); // cmd's @echo
        var slash = w.LastIndexOfAny(['\\', '/']);
        if (slash >= 0)
        {
            w = w[(slash + 1)..];
        }

        foreach (var ext in new[] { ".exe", ".com", ".cmd", ".bat" })
        {
            if (w.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                w = w[..^ext.Length];
                break;
            }
        }

        w = w.ToLowerInvariant();
        return Aliases.TryGetValue(w, out var canonical) ? canonical : w;
    }

    private static IEnumerable<string> SplitStatements(string text)
    {
        var sb = new StringBuilder();
        char quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                sb.Append(c);
                if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (c is '\'' or '"')
            {
                quote = c;
                sb.Append(c);
                continue;
            }

            var isSeparator = c is ';' or '\n' or '\r'
                || (c == '&' && !(i > 0 && text[i - 1] is '>' or '<' && !(i > 1 && text[i - 2] is '^' or '\\')))
                || (c == '|' && i + 1 < text.Length && text[i + 1] == '|');
            if (isSeparator)
            {
                if (c is '&' or '|' && i + 1 < text.Length && text[i + 1] == c)
                {
                    i++;
                }

                yield return sb.ToString();
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        yield return sb.ToString();
    }

    private static List<string> SplitCommands(string statement, ref bool connected)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        char quote = '\0';
        for (var i = 0; i < statement.Length; i++)
        {
            var c = statement[i];
            if (quote != '\0')
            {
                sb.Append(c);
                if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (c is '\'' or '"')
            {
                quote = c;
                sb.Append(c);
                continue;
            }

            // ${env:NAME} / ${HOME} is a variable, not a script block.
            if (c == '$' && i + 1 < statement.Length && statement[i + 1] == '{' && statement.IndexOf('}', i) is var close and > 0)
            {
                sb.Append(statement, i, close - i + 1);
                i = close;
                continue;
            }

            if (c is '|' or '(' or ')' or '{' or '}' or '`')
            {
                connected |= c is '|' or '(' or '`';
                if (c == '(' && sb.Length > 0 && sb[^1] is '$' or '<' or '@')
                {
                    sb.Length--;
                }

                parts.Add(sb.ToString());
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        parts.Add(sb.ToString());
        return parts;
    }

    /// <summary>The words of a command line and the files its redirects name, without quotes and cmd's ^ escapes.</summary>
    public static List<string> Tokenize(string text)
    {
        var (words, redirects, _) = Split(text);
        return [.. words, .. redirects.Select(r => r.Target)];
    }

    /// <summary>
    /// Splits on whitespace outside quotes, removes the quotes and cmd's ^ escapes, and takes every unquoted redirect out
    /// of the words, wherever it stands and with or without spaces (<c>echo x&gt;a 2&gt; b</c> is <c>echo x</c> with the
    /// targets <c>a</c> and <c>b</c>): no redirect hides another one, the command word or an argument (SECURITY.md S-21).
    /// </summary>
    private static (List<string> Words, List<ShellRedirect> Redirects, bool Escaped) Split(string text)
    {
        var words = new List<string>();
        var redirects = new List<ShellRedirect>();
        var escaped = false;
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            if (text[i] is not ('>' or '<'))
            {
                var start = i;
                var word = ReadWord(text, ref i);
                var isStream = i < text.Length && text[i] is '>' or '<' && text.AsSpan(start, i - start).TrimStart(StreamPrefix).IsEmpty;
                if (!isStream)
                {
                    words.Add(word); // otherwise the 2 of 2>file
                }

                continue;
            }

            var from = i;
            while (i < text.Length && text[i] is '>' or '<')
            {
                i++;
            }

            var op = text[from..i];
            var ampersand = i < text.Length && text[i] == '&';
            if (ampersand)
            {
                i++;
            }

            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            var target = ReadWord(text, ref i);
            if (from > 0 && text[from - 1] is '^' or '\\')
            {
                escaped = true;
                words.Add(target); // cmd's ^> and POSIX \> are plain text, so what follows may be an argument too
            }

            target = target.TrimStart('=', ','); // cmd skips these like spaces
            var joinsStreams = ampersand && target.All(ch => char.IsDigit(ch) || ch == '-'); // 2>&1, 2>&-
            if (target.Length > 0 && !joinsStreams)
            {
                redirects.Add(new ShellRedirect(target, op));
            }
        }

        return (words, redirects, escaped);
    }

    /// <summary>Reads up to the next whitespace or redirect outside quotes.</summary>
    private static string ReadWord(string text, ref int i)
    {
        var sb = new StringBuilder();
        char quote = '\0';
        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
                else
                {
                    sb.Append(c);
                }
            }
            else if (c is '\'' or '"')
            {
                quote = c;
            }
            else if (char.IsWhiteSpace(c) || c is '>' or '<')
            {
                break;
            }
            else if (c != '^')
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>What may stand before a redirect without being a word: a stream number, <c>*</c> or <c>&amp;</c>.</summary>
    private const string StreamPrefix = "0123456789*&";
}
