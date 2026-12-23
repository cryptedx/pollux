using System.Text;
using System.Text.RegularExpressions;

namespace Pollux.Core.Copilot.Guards;

/// <summary>
/// The other paths a word of a command line may name (SECURITY.md S-36). The shell is not known, so what one of them reads
/// in a special way is judged in that reading too.
/// </summary>
internal static partial class PathSpellings
{
    /// <summary>More expansions than this are not followed; the command then asks.</summary>
    private const int MaxExpansions = 256;

    /// <summary>
    /// What <paramref name="word"/> (without quotes) may name besides itself: bash drops a backslash and an empty parameter
    /// inside a word (<c>.en\v</c>, <c>.en$@v</c>), knows <c>~name</c>, and on Windows <c>/c/</c>; PowerShell takes lists
    /// (<c>a,.env</c>), provider paths and typographic quotes and dashes.
    /// </summary>
    public static IEnumerable<string> Of(string word)
    {
        var plain = TypographicQuotes().Replace(word, "");
        plain = TypographicParameter().Replace(plain, "");
        plain = Provider().Replace(plain, "");
        plain = NamedHome().Replace(plain, "~");
        plain = Glob.SimplifySets(EmptyParameter().Replace(plain, ""));

        // Parts of a list hold no blank; a sentence such as "Support .npmrc, .env" is text.
        return plain.Split(',').Where(p => !p.Any(char.IsWhiteSpace)).Prepend(plain)
            .SelectMany(p => new[] { p, WithoutBackslashes(p, FolderBackslash()) })
            .SelectMany(p => new[] { p, PosixDrive().Replace(p, "${drive}:/"), DriveFolder().Replace(p, "") })
            .Where(p => p.Length > 0 && p != word)
            .Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// The word as bash reads it, when it holds a <c>.\</c>: <c>.\env</c> is <c>.env</c> there but <c>env</c> in this folder in
    /// PowerShell and cmd. Null when both read the same.
    /// </summary>
    public static string? InBash(string word) =>
        CurrentFolder().IsMatch(word) ? WithoutBackslashes(EmptyParameter().Replace(word, ""), AnyBackslash()) : null;

    /// <summary>The words brace expansion makes of <paramref name="text"/> (<c>.{env,x}</c>); null when there are too many.</summary>
    public static IReadOnlyList<string>? Expanded(string text)
    {
        var words = new List<string>();
        foreach (var word in Words(text).Select(w => Range().Replace(w, "?")).Where(w => w.Contains('?', StringComparison.Ordinal) || List().IsMatch(w)))
        {
            var open = new Queue<string>([word]);
            while (open.TryDequeue(out var next))
            {
                if (List().Match(next) is not { Success: true } m)
                {
                    words.Add(next.Replace(QuotedSign, '_'));
                }
                else
                {
                    foreach (var item in m.Groups["items"].Value.Split(','))
                    {
                        open.Enqueue(next[..m.Index] + item + next[(m.Index + m.Length)..]);
                    }
                }

                if (words.Count + open.Count > MaxExpansions)
                {
                    return null;
                }
            }
        }

        return words;
    }

    /// <summary>bash's <c>$'\x2eenv'</c>: escapes spell the text.</summary>
    public static bool HasEscapedText(string text) => EscapedText().IsMatch(text);

    /// <summary>Stands for a quoted brace, comma or blank, which no shell expands or splits at.</summary>
    private const char QuotedSign = '\uE000';

    /// <summary>The words of <paramref name="text"/> without quotes.</summary>
    private static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var escaped = quote == '\0' && c == '\\' && i + 1 < text.Length && text[i + 1] is ' ' or '{' or '}' or ',';
            if (escaped)
            {
                i++;
                word.Append(QuotedSign);
            }
            else if (quote == '\0' ? c is '\'' or '"' : c == quote)
            {
                quote = quote == '\0' ? c : '\0';
            }
            else if (quote != '\0')
            {
                word.Append(c is '{' or '}' or ',' || char.IsWhiteSpace(c) ? QuotedSign : c);
            }
            else if (char.IsWhiteSpace(c) || c is '<' or '>' or ';' or '|' or '&')
            {
                yield return word.ToString();
                word.Clear();
            }
            else
            {
                word.Append(c);
            }
        }

        yield return word.ToString();
    }

    /// <summary>An escaped wildcard is a plain character in bash.</summary>
    private static string WithoutBackslashes(string word, Regex which) => which.Replace(EscapedWildcard().Replace(word, "x"), "");

    [GeneratedRegex("[\u2018-\u201E]")]
    private static partial Regex TypographicQuotes();

    /// <summary><c>–Path:</c> with a typographic dash.</summary>
    [GeneratedRegex(@"^[\u2013-\u2015]\w+[:=]")]
    private static partial Regex TypographicParameter();

    [GeneratedRegex(@"^([\w.]+\\)?FileSystem::", RegexOptions.IgnoreCase)]
    private static partial Regex Provider();

    [GeneratedRegex(@"^~[\w.-]+(?=/)")]
    private static partial Regex NamedHome();

    /// <summary>A drive in Git Bash, WSL and Cygwin.</summary>
    [GeneratedRegex("^(/mnt|/cygdrive)?/(?<drive>[A-Za-z])/")]
    private static partial Regex PosixDrive();

    /// <summary><c>C:.env</c> is a file in the current folder of the drive.</summary>
    [GeneratedRegex(@"^[A-Za-z]:(?![\\/])")]
    private static partial Regex DriveFolder();

    /// <summary><c>$@</c>, <c>$*</c>, <c>$1</c>, <c>$!</c>, and the <c>$</c> of <c>$'…'</c> before a path.</summary>
    [GeneratedRegex(@"\$[@*!\d]|^\$(?=[./~\\])")]
    private static partial Regex EmptyParameter();

    [GeneratedRegex(@"\\[*?\[]")]
    private static partial Regex EscapedWildcard();

    /// <summary>A backslash that is not the one of <c>.\</c> (this folder).</summary>
    [GeneratedRegex(@"(?<!(^|[/\\])\.)\\")]
    private static partial Regex FolderBackslash();

    [GeneratedRegex(@"\\")]
    private static partial Regex AnyBackslash();

    [GeneratedRegex(@"(^|[/\\])\.\\")]
    private static partial Regex CurrentFolder();

    [GeneratedRegex(@"\{(?<items>[^{}]*,[^{}]*)\}")]
    private static partial Regex List();

    /// <summary><c>{a..z}</c>, which stands for one character each.</summary>
    [GeneratedRegex(@"\{[^{},]+\.\.[^{},]+\}")]
    private static partial Regex Range();

    [GeneratedRegex(@"\$'[^']*\\[xuU0-7]")]
    private static partial Regex EscapedText();
}
