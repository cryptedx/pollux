using System.Text.RegularExpressions;
using Pollux.Core.Navigation;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// Writes into git's own folder ask, because git starts the programs its settings and hooks name (SECURITY.md S-35). Too many
/// commands can write a file to list them, so every command that names the folder asks unless it is known to only read.
/// </summary>
public sealed partial class GuardRules
{
    /// <summary>Commands that only read the files they name; their redirects still count.</summary>
    private static readonly HashSet<string> ReadOnlyCommands = new(StringComparer.Ordinal)
    {
        "cat", "type", "get-content", "gc", "head", "tail", "more", "bat", "cut", "jq", "nl", "wc", "strings", "ls", "dir", "get-childitem", "gci", "du",
        "grep", "egrep", "fgrep", "rg", "ag", "findstr", "select-string", "sls", "diff", "cmp", "stat", "file", "test", "[", "[[", "test-path",
        "get-item", "gi", "resolve-path", "realpath", "readlink", "basename", "dirname", "get-filehash", "md5sum", "sha256sum", "shasum",
        "cd", "chdir", "pushd", "set-location", "push-location", "echo", "printf", "write-output", "write-host",
    };

    /// <summary>Commands that write the text they are piped, not the files the commands before them name.</summary>
    private static readonly HashSet<string> TextWriters = new(StringComparer.Ordinal) { "tee", "tee-object", "set-content", "add-content", "out-file" };

    private static readonly HashSet<string> ItemReaders = new(StringComparer.Ordinal) { "get-item", "gi", "get-childitem", "gci", "dir", "ls" };

    private static readonly HashSet<string> LinkCommands = new(StringComparer.Ordinal) { "ln", "mklink", "new-symlink", "new-item" };

    /// <summary>
    /// Asks when <paramref name="path"/>, as written or where its links point, changes how git works. For a new link every
    /// name in the folder counts (<paramref name="links"/>): a harmless one may lead to the settings.
    /// </summary>
    private void CheckGitFolder(string path, GuardContext context, Findings findings, bool links = false)
    {
        var spellings = PathSpellings.Of(path).Prepend(path).Append(PathSpellings.InBash(path)).OfType<string>();
        foreach (var local in spellings.Select(LocalPath).OfType<string>())
        {
            var resolved = GuardPaths.Resolve(local, context);
            if (GitFolder.Controls(resolved, links) || (!WinPath.IsUnc(resolved) && !GuardPaths.IsDevicePath(resolved) && _folders.Canonical(resolved) is { } real && GitFolder.Controls(real, links)))
            {
                findings.Ask(WritesGitFolder);
                return;
            }
        }
    }

    /// <summary>
    /// A copied or moved folder that is a repository brings its settings and hooks along (<c>cp -r evil/. .</c>), which the command
    /// line does not show. Every word of the statement counts, the target too; the Working Folder's own repository does not.
    /// </summary>
    private void CheckCopiedFolders(ShellStatement statement, GuardContext context, Findings findings)
    {
        var repacks = statement.Connected && statement.Commands.Count(c => c.Name == "tar") > 1; // tar -c evil | tar -x
        if (!repacks && !statement.Commands.Any(CopiesFolders))
        {
            return;
        }

        var words = statement.Commands.SelectMany(c => PathArguments(c).Concat(GluedWriteTargets(c)).Concat(c.Arguments.Where(IsDollarText)).Append(c.RawName)).ToList();
        var spellings = words.Concat(words.SelectMany(PathSpellings.Of)).Concat(PathSpellings.Expanded(statement.Text) ?? []);
        if (spellings.Any(w => IsOtherRepository(w, context)))
        {
            findings.Ask(WritesGitFolder);
        }
    }

    /// <summary>Whether a folder other than the Working Folder is a repository. Shares are not looked at: that would contact the host.</summary>
    private bool IsOtherRepository(string path, GuardContext context)
    {
        if (LocalPath(path) is not { } local || GuardPaths.Resolve(local, context) is var folder && (WinPath.IsUnc(folder) || GuardPaths.IsDevicePath(folder)))
        {
            return false;
        }

        // Links are resolved up to the first name with a wildcard, which no file has.
        var wildcard = folder.AsSpan().IndexOfAny('*', '?', '[');
        var end = wildcard < 0 ? folder.Length : folder.LastIndexOf('\\', wildcard) + 1;
        return _folders.Canonical(folder[..end]) is { } parent
            && (wildcard < 0 ? parent : WinPath.Combine(parent, folder[end..])) is var real && !WinPath.IsUnc(real)
            && !real.Equals(RealWorkingFolder(context), StringComparison.OrdinalIgnoreCase) && _folders.IsRepository(real);
    }

    /// <summary>The command copies or moves folders with everything below them, <c>.git</c> included.</summary>
    private static bool CopiesFolders(SimpleCommand c) => c.Name switch
    {
        "mv" or "move" or "move-item" or "rename-item" => true,
        "cp" => c.Arguments.Any(a => DeepCopyOption().IsMatch(a) || ShellParser.IsParameter(a, "-recurse", 2)),
        "copy" or "copy-item" => c.Arguments.Any(a => ShellParser.IsParameter(a, "-recurse", 2)),
        "xcopy" => c.Arguments.Any(a => DeepCopySwitch().IsMatch(a)),
        "robocopy" => c.Arguments.Any(a => DeepCopySwitch().IsMatch(a))
            && !c.Arguments.Where((a, i) => a == ".git" && "/XD".Equals(c.Arguments.Take(i).LastOrDefault(s => s.StartsWith('/')), StringComparison.OrdinalIgnoreCase)).Any(),
        _ => false,
    };

    [GeneratedRegex("^(-[a-zA-Z]*[rRa]|--[ra])")]
    private static partial Regex DeepCopyOption();

    [GeneratedRegex("^/(e|s|mir)$", RegexOptions.IgnoreCase)]
    private static partial Regex DeepCopySwitch();

    /// <summary>What a command names and may write. Over-inclusive: a false hit only asks.</summary>
    private static IEnumerable<string> GitFolderTargets(SimpleCommand c)
    {
        var redirects = c.Redirects.Where(r => r.Writes).Select(r => r.Target);
        if (ReadOnlyCommands.Contains(c.Name))
        {
            return redirects;
        }

        var args = WithoutExclusions(c);
        switch (c.Name)
        {
            case "git":
                return redirects.Concat(GitOptions.ReadsConfig(args) ? [] : NamedPaths(args));
            case "find":
                return args.Any(a => FindAction().IsMatch(a)) ? redirects.Concat(args.Where((_, i) => !IsLeftOut(args, i))) : redirects;
            case "sed" or "gsed" or "awk" or "gawk":
                return redirects.Concat(args.Select(a => ScriptTarget().Match(a)).Where(m => m.Success).Select(m => m.Groups["path"].Value));
            case "cp" or "copy" or "copy-item" when args.All(a => !a.StartsWith('-') || PlainCopyOption().IsMatch(a))
                && args.Where(a => !a.StartsWith('-') && !IsSwitch(c, a)).ToList() is [var source, var target] && !GitFolder.IsGitFolder(WinPath.Name(source.Replace('/', '\\').TrimEnd('\\'))):
                return redirects.Append(target); // the source is only read
        }

        return redirects
            .Concat(NamedPaths(args))
            .Concat(args.Select(QuotedRedirectTarget).OfType<string>())
            .Append(c.RawName);
    }

    /// <summary>Every argument, and the path in <c>OUT=.git/x</c>, <c>-Path:.git\x</c>, <c>/out:.git\x</c> and <c>-t.git/x</c>.</summary>
    private static IEnumerable<string> NamedPaths(IEnumerable<string> args)
    {
        foreach (var a in args)
        {
            yield return a;
            if (a.IndexOf('=', StringComparison.Ordinal) is > 0 and var eq)
            {
                yield return a[(eq + 1)..];
            }

            if (a.StartsWith('-') || a.StartsWith('/'))
            {
                yield return a[(a.IndexOf(':', StringComparison.Ordinal) + 1)..];
            }

            if (GluedTarget().Match(a) is { Success: true } glued)
            {
                yield return a[glued.Length..];
            }
        }
    }

    /// <summary>The value of find's <c>-not -path x</c> or <c>-path x -prune</c>.</summary>
    private static bool IsLeftOut(List<string> args, int i) =>
        i > 0 && args[i - 1] is "-path" or "-wholename" or "-name"
        && ((i > 1 && args[i - 2] is "-not" or "!") || (i + 1 < args.Count && args[i + 1] == "-prune"));

    /// <summary>The arguments without what they leave out: <c>--exclude=.git</c>, <c>--exclude .git</c>, robocopy's <c>/XD .git</c>, zip's <c>-x</c>.</summary>
    private static List<string> WithoutExclusions(SimpleCommand c)
    {
        var kept = new List<string>();
        for (var i = 0; i < c.Arguments.Count; i++)
        {
            var a = c.Arguments[i];
            if (c.Name == "robocopy" ? a.ToUpperInvariant() is "/XD" or "/XF" : c.Name == "zip" && a == "-x")
            {
                while (i + 1 < c.Arguments.Count && c.Arguments[i + 1][..Math.Min(1, c.Arguments[i + 1].Length)] is not ("/" or "-"))
                {
                    i++;
                }
            }
            else if (a is "--exclude" or "--exclude-dir")
            {
                i++;
            }
            else if (!a.StartsWith("--exclude=", StringComparison.Ordinal) && !a.StartsWith("--exclude-dir=", StringComparison.Ordinal))
            {
                kept.Add(a);
            }
        }

        return kept;
    }

    /// <summary>The commands before a pipe only print text, and those after it only write that text to files of their own.</summary>
    private static bool PipesText(ShellStatement statement) =>
        statement.Commands.All(c => ReadOnlyCommands.Contains(c.Name) || TextWriters.Contains(c.Name))
        && !statement.Commands.Any(TakesPathsFromPipe)
        && !(statement.Commands.Any(c => ItemReaders.Contains(c.Name)) && statement.Commands.Any(c => c.Name is "set-content" or "add-content"));

    /// <summary>Set-Content and Add-Content write the piped files themselves when they get a value and no path of their own.</summary>
    private static bool TakesPathsFromPipe(SimpleCommand c) =>
        c.Name is "set-content" or "add-content" && (c.Arguments.Any(a => ShellParser.IsParameter(a, "-value", 2)) || c.Arguments.All(a => a.StartsWith('-')));

    /// <summary>A path written into a short option (<c>cp -t.git/hooks x</c>, <c>tar -C.git</c>, <c>patch -o.git/config</c>).</summary>
    [GeneratedRegex(@"^-[a-zA-Z]+(?=[./~\\$%?\[]|[a-zA-Z]:[\\/])")]
    private static partial Regex GluedTarget();

    [GeneratedRegex("^-(exec|execdir|ok|okdir|delete|fprint.*|fls)$")]
    private static partial Regex FindAction();

    /// <summary>A file a sed or awk script writes: <c>w .git/config</c>, <c>print &gt; ".git/config"</c>.</summary>
    [GeneratedRegex("""[\sw"'=](?<path>[^\s"'=]*\.git[/\\][^\s"']*)""", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTarget();

    [GeneratedRegex("^-([rRafpvnid]+|recurse|force|verbose)$", RegexOptions.IgnoreCase)]
    private static partial Regex PlainCopyOption();

    /// <summary>A brace expansion that may build the folder's name (<c>.g{i,x}t/config</c>); globs such as <c>*.{png,svg}</c> do not count.</summary>
    [GeneratedRegex(@"(?<![\w*])\.(\{[^}]*g|gi?t?\{)|\{[^{}]*,[^{}]*\}(git|it|t)(?=[\s/\\""']|$)", RegexOptions.IgnoreCase)]
    private static partial Regex BuildsGitFolderName();
}
