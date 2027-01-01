using Microsoft.AspNetCore.Components.Server.Circuits;
using RiverSentry.Diagnostics;

namespace RiverSentry.Web.Services;

/// <summary>
/// One reference for a person's visit. An error in it that has no reference of its own is recorded under this
/// one, which the page shows.
/// </summary>
public sealed class CircuitReference : CircuitHandler
{
    public string Value { get; } = ErrorReference.New();

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next) => async context =>
    {
        ErrorReference.Ambient = Value;
        await next(context);
    };
}

/// <summary>The reference of the failure now on screen, if any.</summary>
public sealed class LastFailure
{
    public string? Reference { get; set; }
}

public static class ReportLinks
{
    /// <summary>The report form with the page and reference filled in.</summary>
    public static string For(string relative, string? reference, bool suggestion = false)
    {
        var page = relative.Split('?', '#')[0];
        if (page == "report") page = "";
        var query = new List<string> { suggestion ? "kind=suggestion" : "kind=problem" };
        query.Add("from=" + Uri.EscapeDataString("/" + page));
        if (ErrorReference.Clean(reference) is { } held) query.Add("ref=" + held);
        return "report?" + string.Join('&', query);
    }

    /// <summary>The reference at the end of an error message, if it has one.</summary>
    public static string? In(string? message)
    {
        if (message is null) return null;
        var at = message.LastIndexOf(" Reference ", StringComparison.Ordinal);
        return at < 0 ? null : ErrorReference.Clean(message[(at + " Reference ".Length)..].TrimEnd('.'));
    }
}
