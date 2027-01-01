using System.Text.RegularExpressions;

namespace RiverSentry.Help;

/// <summary>
/// A topic file: front matter between "---" lines, then a small part of Markdown: "## " headings, paragraphs,
/// "- " and "1. " lists and **bold**. Nothing else, so that the same words can be shown or read as plain text.
/// </summary>
public static partial class HelpParser
{
    public static HelpTopic Parse(string text, string file)
    {
        var lines = text.TrimStart('\uFEFF').Replace("\r", "").Split('\n');
        if (lines.Length < 3 || lines[0] != "---") throw Bad(file, "no front matter");

        var matter = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 1;
        for (; i < lines.Length && lines[i] != "---"; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon < 1) throw Bad(file, $"front matter line '{lines[i]}'");
            matter[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }
        if (i == lines.Length) throw Bad(file, "front matter is not closed");

        string Need(string key) => matter.GetValueOrDefault(key) is { Length: > 0 } value
            ? value : throw Bad(file, $"no {key}");
        IReadOnlyList<string> List(string value) =>
            value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var roles = List(Need("roles"));
        if (roles.FirstOrDefault(r => !HelpAudience.AllRoles.Contains(r)) is { } unknown)
            throw Bad(file, $"unknown role '{unknown}'");
        var kind = Need("kind");
        if (kind is not ("page" or "task")) throw Bad(file, "kind is page or task");

        return new HelpTopic(Need("id"), Need("title"), kind == "page",
            List(matter.GetValueOrDefault("routes", "")), roles, matter.GetValueOrDefault("words", ""),
            Blocks(lines.Skip(i + 1), file));
    }

    private static List<HelpBlock> Blocks(IEnumerable<string> lines, string file)
    {
        var blocks = new List<HelpBlock>();
        var kind = HelpBlockKind.Paragraph;
        var items = new List<string>();

        void End()
        {
            if (items.Count > 0) blocks.Add(new(kind, items.ToArray()));
            items.Clear();
        }

        void Add(HelpBlockKind of, string item)
        {
            if (kind != of) End();
            kind = of;
            items.Add(item);
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) End();
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                End();
                blocks.Add(new(HelpBlockKind.Heading, [line[3..]]));
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal)) Add(HelpBlockKind.Bullets, line[2..]);
            else if (Step().Match(line) is { Success: true } step) Add(HelpBlockKind.Steps, line[step.Length..]);
            else if (line.StartsWith('#') || line.StartsWith('|') || line.StartsWith('`') || line.Contains("]("))
                throw Bad(file, $"markup that is not supported: '{line}'");
            // A line that only wraps belongs to what came before it.
            else if (items.Count > 0) items[^1] += " " + line;
            else Add(HelpBlockKind.Paragraph, line);
        }
        End();
        if (blocks.Count == 0) throw Bad(file, "no text");
        return blocks;
    }

    private static InvalidDataException Bad(string file, string why) => new($"Help topic {file}: {why}.");

    [GeneratedRegex(@"^\d+\. ")]
    private static partial Regex Step();
}
