using System.Diagnostics;
using System.Security.Cryptography;

namespace RiverSentry.Diagnostics;

/// <summary>
/// The short reference shown with an error. In a request it is the start of the trace id, which Application
/// Insights calls operation_Id.
/// </summary>
public static class ErrorReference
{
    public const string Header = "X-Reference";
    public const int Length = 12;

    private static readonly AsyncLocal<string?> Held = new();

    /// <summary>The reference of work that is not a request, such as a person's visit to the website.</summary>
    public static string? Ambient
    {
        get => Held.Value;
        set => Held.Value = value;
    }

    public static string New() => RandomNumberGenerator.GetHexString(Length, lowercase: true);

    public static string Current() => Ambient
        ?? (Activity.Current is { IdFormat: ActivityIdFormat.W3C } a ? a.TraceId.ToHexString()[..Length] : New());

    /// <summary>Only what a reference looks like is accepted from outside.</summary>
    public static string? Clean(string? value) =>
        value is { Length: > 0 and <= 32 } && value.All(char.IsAsciiLetterOrDigit) ? value.ToLowerInvariant() : null;
}
