namespace RiverSentry.Help;

public enum HelpBlockKind
{
    Heading,
    Paragraph,
    Bullets,
    Steps
}

/// <summary>One heading or paragraph (one item), or a list (an item for each line).</summary>
public sealed record HelpBlock(HelpBlockKind Kind, IReadOnlyList<string> Items);

/// <param name="Id">Stable: a link or an assistant's citation keeps working when the words change.</param>
/// <param name="IsPage">True for the topic about a page itself, false for a task or an explanation.</param>
/// <param name="Routes">The pages it belongs to, as routes with {id} for a changing part.</param>
/// <param name="Roles">Any one of these may see it (<see cref="HelpAudience"/>).</param>
/// <param name="Words">Other words people search for.</param>
public sealed record HelpTopic(
    string Id, string Title, bool IsPage, IReadOnlyList<string> Routes, IReadOnlyList<string> Roles, string Words,
    IReadOnlyList<HelpBlock> Blocks)
{
    /// <summary>The text without any markup, for searching and for reading by a program.</summary>
    public string Text => string.Join("\n", Blocks.SelectMany(b => b.Items)).Replace("**", "");
}
