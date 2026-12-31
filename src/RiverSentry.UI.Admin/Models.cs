using System.Text.Json;

namespace RiverSentry.UI.Admin;

/// <summary>What a grid asks its page for. Pages are numbered from 0.</summary>
public sealed record RsQuery(int Page, int PageSize, string? SortBy, bool Descending, string Search);

public sealed record RsPageResult<T>(IReadOnlyList<T> Items, int Total);

/// <summary>Why something could not be read; the message may be shown to the person.</summary>
public sealed class RsProblem(string message) : Exception(message);

/// <param name="Stale">Someone else changed the record: it has to be read again before another try.</param>
public sealed record RsSaveResult(string? Error, bool Stale = false)
{
    public static readonly RsSaveResult Saved = new((string?)null);
}

public sealed record RsSortOption(string Key, string Label);

public sealed record RsOption(string Value, string Label);

public sealed record RsChange(string Field, string? Before, string? After);

/// <summary>One line of a record's history, already in words and in the reader's time.</summary>
public sealed record RsHistoryEntry(
    Guid Id, string When, string Who, string Action, string Thing, bool Refused, string? Reason, string Source,
    IReadOnlyList<RsChange> Changes);

public static class RsChanges
{
    /// <summary>
    /// Turns the audit log's before and after JSON into one row per field. <paramref name="describe"/> may
    /// put a name in place of an id.
    /// </summary>
    public static IReadOnlyList<RsChange> From(
        string? before, string? after, Func<string, string, string>? describe = null)
    {
        var old = Read(before);
        var now = Read(after);
        return old.Keys.Union(now.Keys).Select(field => new RsChange(field,
            old.TryGetValue(field, out var a) ? Text(field, a) : null,
            now.TryGetValue(field, out var b) ? Text(field, b) : null)).ToList();

        string Text(string field, string value) => describe?.Invoke(field, value) ?? value;
    }

    private static Dictionary<string, string> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind switch
            {
                JsonValueKind.Null => "(empty)",
                JsonValueKind.True => "yes",
                JsonValueKind.False => "no",
                JsonValueKind.String => p.Value.GetString() is { Length: > 0 } text ? text : "(empty)",
                _ => p.Value.GetRawText()
            });
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new() { ["Recorded"] = json };
        }
    }
}
