using System.Reflection;

namespace RiverSentry.Help;

/// <summary>
/// The help topics, by page, by id and by search. Every read names who is asking and returns only what they may
/// see. The assistant uses this same service as its source of knowledge: ids are stable and
/// <see cref="HelpTopic.Text"/> is plain text.
/// </summary>
public sealed class HelpService
{
    private static readonly char[] Between = [' ', '?', ',', '.', '!', ':', ';', '"', '(', ')'];

    private static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "can", "do", "does", "for", "how", "i", "in", "is", "it", "me", "my", "of",
        "on", "or", "the", "to", "what", "when", "where", "who", "why", "with"
    };

    private readonly IReadOnlyList<HelpTopic> _topics;

    public HelpService() =>
        _topics = Embedded().OrderByDescending(t => t.IsPage).ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<HelpTopic> All(HelpAudience audience) => _topics.Where(audience.MaySee).ToList();

    public HelpTopic? Get(string id, HelpAudience audience) =>
        _topics.FirstOrDefault(t => t.Id == id && audience.MaySee(t));

    /// <summary>The topics of a page, the page's own first. <paramref name="path"/> is the address without the site.</summary>
    public IReadOnlyList<HelpTopic> ForRoute(string path, HelpAudience audience) =>
        _topics.Where(t => audience.MaySee(t) && t.Routes.Any(r => Matches(r, path))).ToList();

    /// <summary>
    /// Topics holding every word asked for, those with them in the title first. When none holds them all,
    /// <paramref name="anyWord"/> gives those holding the most, which suits a whole question.
    /// </summary>
    public IReadOnlyList<HelpTopic> Search(string? query, HelpAudience audience, bool anyWord = false)
    {
        var asked = (query ?? "").Split(Between, StringSplitOptions.RemoveEmptyEntries);
        var words = asked.Where(w => w.Length > 1 && !Filler.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count == 0) return asked.Length == 0 ? All(audience) : [];

        static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
        var scored = _topics.Where(audience.MaySee)
            .Select(t => (Topic: t,
                Found: words.Count(w => Has(t.Title, w) || Has(t.Words, w) || Has(t.Text, w)),
                Weight: words.Sum(w => (Has(t.Title, w) ? 4 : 0) + (Has(t.Words, w) ? 2 : 0))))
            .Where(x => x.Found > 0)
            .ToList();

        var all = scored.Where(x => x.Found == words.Count).ToList();
        var chosen = all.Count > 0 || !anyWord ? all : scored;
        return chosen.OrderByDescending(x => x.Found).ThenByDescending(x => x.Weight).Select(x => x.Topic).ToList();
    }

    /// <summary>Whether a topic's route covers an address; a part in braces matches any one part.</summary>
    public static bool Matches(string route, string path)
    {
        var asked = Parts(path.Split('?', '#')[0]);
        var parts = Parts(route);
        return parts.Length == asked.Length && parts.Zip(asked).All(p =>
            p.First.StartsWith('{') ? !Fixed(asked) : string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase));

        static string[] Parts(string value) => value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // A fixed address wins over a pattern: /towers/register is not a tower's id.
        static bool Fixed(string[] asked) => asked is ["towers", "register"];
    }

    private static IEnumerable<HelpTopic> Embedded()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".md", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            yield return HelpParser.Parse(reader.ReadToEnd(), name);
        }
    }
}
