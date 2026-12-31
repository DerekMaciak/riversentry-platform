using System.Text;

namespace RiverSentry.UI.Admin;

/// <summary>
/// MudBlazor's style sheet resets elements for the whole page. Every rule is limited to our own wrapper, so
/// the rest of the website keeps its look.
/// </summary>
public static class ScopedStyles
{
    public const string Scope = ".rs-mud";

    private static readonly Lazy<string> Mud = new(() =>
    {
        using var stream = typeof(ScopedStyles).Assembly.GetManifestResourceStream("MudBlazor.min.css")
            ?? throw new InvalidOperationException("MudBlazor.min.css was not built into the library.");
        using var reader = new StreamReader(stream);
        return Limit(reader.ReadToEnd(), Scope);
    });

    public static string MudCss => Mud.Value;

    /// <summary>The style sheet with every selector inside <paramref name="scope"/>.</summary>
    public static string Limit(string css, string scope)
    {
        var output = new StringBuilder(css.Length * 2);
        Rules(WithoutComments(css), scope, output);
        return output.ToString();
    }

    private static void Rules(string css, string scope, StringBuilder output)
    {
        var at = 0;
        while (at < css.Length)
        {
            var open = Find(css, at, '{', ';');
            if (open < 0) return;
            var head = css[at..open].Trim();
            if (css[open] == ';') // @charset, @import: nothing to limit
            {
                output.Append(head).Append(';');
                at = open + 1;
                continue;
            }

            var close = Closing(css, open);
            var body = css[(open + 1)..close];
            if (head.StartsWith("@media", StringComparison.Ordinal) || head.StartsWith("@supports", StringComparison.Ordinal)
                || head.StartsWith("@layer", StringComparison.Ordinal) || head.StartsWith("@container", StringComparison.Ordinal))
            {
                output.Append(head).Append('{');
                Rules(body, scope, output);
                output.Append('}');
            }
            else if (head.StartsWith('@')) // keyframes, fonts: names, not selectors
                output.Append(head).Append('{').Append(body).Append('}');
            else
                output.Append(string.Join(",", Split(head).Select(s => Selector(s.Trim(), scope)).Distinct()))
                    .Append('{').Append(body).Append('}');
            at = close + 1;
        }
    }

    private static string Selector(string selector, string scope)
    {
        // MudBlazor puts this on <body> itself while a dialog is open.
        if (selector.StartsWith(".scroll-locked", StringComparison.Ordinal)) return selector;

        foreach (var root in new[] { ":root", "html", "body" })
            if (selector.StartsWith(root, StringComparison.Ordinal)
                && (selector.Length == root.Length || !char.IsLetterOrDigit(selector[root.Length]) && selector[root.Length] is not ('-' or '_')))
                return scope + selector[root.Length..];

        return scope + " " + selector;
    }

    private static IEnumerable<string> Split(string selectors)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < selectors.Length; i++)
        {
            var c = selectors[i];
            if (c is '"' or '\'') i = Quoted(selectors, i);
            else if (c is '(' or '[') depth++;
            else if (c is ')' or ']') depth--;
            else if (c == ',' && depth == 0)
            {
                yield return selectors[start..i];
                start = i + 1;
            }
        }
        yield return selectors[start..];
    }

    private static int Find(string css, int from, char a, char b)
    {
        for (var i = from; i < css.Length; i++)
        {
            if (css[i] is '"' or '\'') i = Quoted(css, i);
            else if (css[i] == a || css[i] == b) return i;
        }
        return -1;
    }

    private static int Closing(string css, int open)
    {
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] is '"' or '\'') i = Quoted(css, i);
            else if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return i;
        }
        throw new FormatException("Unbalanced braces in the style sheet.");
    }

    private static int Quoted(string text, int start)
    {
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == text[start]) return i;
        }
        return text.Length - 1;
    }

    private static string WithoutComments(string css)
    {
        var output = new StringBuilder(css.Length);
        for (var i = 0; i < css.Length; i++)
        {
            if (css[i] is '"' or '\'')
            {
                var end = Quoted(css, i);
                output.Append(css, i, end - i + 1);
                i = end;
            }
            else if (css[i] == '/' && i + 1 < css.Length && css[i + 1] == '*')
            {
                var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? css.Length : end + 1;
            }
            else output.Append(css[i]);
        }
        return output.ToString();
    }
}
