using System.Text.RegularExpressions;

namespace RiverSentry.Diagnostics;

/// <summary>
/// Removes secrets and personal data from text before it leaves the process or is kept. It errs towards removing:
/// quoted values go too. It cannot recognise a person's name written as ordinary words.
/// </summary>
public static partial class Scrubber
{
    public const string Removed = "[removed]";
    private const int MaxInput = 20_000;

    /// <summary>A message or any other free text.</summary>
    public static string Text(string? value, int max = 1000)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var text = Secrets(value.Length > MaxInput ? value[..MaxInput] : value);
        try
        {
            text = SqlValues().Replace(text, "$1(" + Removed + ")");
            text = Quoted().Replace(text, "'" + Removed + "'");
            text = Guids().Replace(text, "{id}");
            text = LongTokens().Replace(text, Removed);
            text = IpAddresses().Replace(text, "[ip]");
            text = Phones().Replace(text, "[number]");
            text = Decimals().Replace(text, "[number]");
            text = Numbers().Replace(text, "[number]");
        }
        catch (RegexMatchTimeoutException)
        {
            return Removed;
        }

        return Cut(text, max);
    }

    /// <summary>A stack trace: code names and line numbers are kept, folders and secrets are not.</summary>
    public static string Stack(string? value, int max = 8000)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var text = Secrets(value.Length > MaxInput ? value[..MaxInput] : value);
        try
        {
            text = Folders().Replace(text, " in ");
        }
        catch (RegexMatchTimeoutException)
        {
            return Removed;
        }

        return Cut(text, max);
    }

    /// <summary>A path of an address: never its query or fragment, and no long codes in it.</summary>
    public static string Path(string? value, int max = 200)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var end = value.IndexOfAny(['?', '#']);
        var path = end < 0 ? value : value[..end];
        try
        {
            path = Emails().Replace(Guids().Replace(path, "{id}"), Removed);
            path = LongSegment().Replace(path, "{value}");
        }
        catch (RegexMatchTimeoutException)
        {
            return Removed;
        }

        return Cut(path, max);
    }

    /// <summary>Whether a value may be recorded at all under this name.</summary>
    public static bool IsSensitiveName(string name) => SensitiveName().IsMatch(name);

    private static string Secrets(string text)
    {
        try
        {
            text = Jwt().Replace(text, Removed);
            text = Authorization().Replace(text, "$1 " + Removed);
            text = Assignments().Replace(text, "$1=" + Removed);
            text = Queries().Replace(text, "?" + Removed);
            text = UrlUsers().Replace(text, "://" + Removed + "@");
            return Emails().Replace(text, "[email]");
        }
        catch (RegexMatchTimeoutException)
        {
            return Removed;
        }
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private const int Timeout = 200;

    [GeneratedRegex(@"eyJ[\w-]+\.[\w-]+\.[\w-]*", RegexOptions.None, Timeout)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\b(Bearer|Basic|SharedAccessSignature)\s+[^\s,;""']+", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex Authorization();

    [GeneratedRegex(@"\b((?:[\w-]*(?:password|passwd|pwd|secret|token|api[_-]?key|accountkey|sharedaccesskey|instrumentationkey|connectionstring|signature|cookie|passcode|pin|otp))|code|key|sig|user id|uid)\s*[=:]\s*(?:""[^""\r\n]*""|'[^'\r\n]*'|[^\s;,&""')}\]]+)", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex Assignments();

    [GeneratedRegex(@"(?<=[\w/])\?[\w%.~+-]+=[^\s""'<>]*", RegexOptions.None, Timeout)]
    private static partial Regex Queries();

    [GeneratedRegex(@"://[^/\s:@]+:[^/\s@]+@", RegexOptions.None, Timeout)]
    private static partial Regex UrlUsers();

    [GeneratedRegex(@"[\p{L}\p{N}._%+-]+@[\p{L}\p{N}.-]+\.[\p{L}]{2,}", RegexOptions.None, Timeout)]
    private static partial Regex Emails();

    // SQL Server names the values that clashed.
    [GeneratedRegex(@"(key value is |value is )\([^\r\n]*\)", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex SqlValues();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:'[^'\r\n]{1,300}'|""[^""\r\n]{1,300}"")(?![\p{L}\p{N}])", RegexOptions.None, Timeout)]
    private static partial Regex Quoted();

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.None, Timeout)]
    private static partial Regex Guids();

    // Long runs that contain a digit: keys, hashes, codes. Long type names have none.
    [GeneratedRegex(@"(?<![\w+/=-])(?=[A-Za-z_+/=-]*\d)[A-Za-z0-9_+/=-]{20,}", RegexOptions.None, Timeout)]
    private static partial Regex LongTokens();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b|\b(?:[0-9a-fA-F]{1,4}:){4,7}[0-9a-fA-F]{1,4}\b", RegexOptions.None, Timeout)]
    private static partial Regex IpAddresses();

    [GeneratedRegex(@"(?<!\w)(?:\+?1[ .-]?)?(?:\(\d{3}\)[ .-]?|\d{3}[ .-])\d{3}[ .-]\d{4}(?!\w)|(?<!\w)\d{3}-\d{4}(?!\w)", RegexOptions.None, Timeout)]
    private static partial Regex Phones();

    // Positions of places.
    [GeneratedRegex(@"-?\b\d{1,3}\.\d{3,}\b", RegexOptions.None, Timeout)]
    private static partial Regex Decimals();

    [GeneratedRegex(@"\b\d{4,}\b", RegexOptions.None, Timeout)]
    private static partial Regex Numbers();

    [GeneratedRegex(@" in (?:[A-Za-z]:)?[^\r\n:]*[\\/](?=[^\\/\r\n]+:line)", RegexOptions.None, Timeout)]
    private static partial Regex Folders();

    [GeneratedRegex(@"(?<=/)[^/]{33,}", RegexOptions.None, Timeout)]
    private static partial Regex LongSegment();

    [GeneratedRegex(@"password|passwd|secret|token|key$|apikey|authorization|cookie|email|phone|address|\bname$|username|displayname|owner|latitude|longitude|body|content|prompt|completion|question|answer|chat|transcript|query$|db\.query|statement|^code$|passcode|client\.ip|enduser", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex SensitiveName();
}
