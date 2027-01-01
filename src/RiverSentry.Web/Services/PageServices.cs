using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using RiverSentry.Domain;

namespace RiverSentry.Web.Services;

/// <summary>
/// ?shell=mobile: the page is inside a River Sentry app. Once seen it holds for the visit, and
/// <see cref="Href"/> keeps it on every link. With appv=2 it is the platform app, which can sign in
/// through the phone's browser (app://signin); the released app cannot.
/// </summary>
public sealed class ShellState(NavigationManager nav)
{
    private bool _shell;
    private bool _platformApp;

    public bool IsShell => _shell |= Asks("shell=mobile");

    public bool IsPlatformApp => IsShell && (_platformApp |= Asks("appv=2"));

    /// <summary>Inside the app already in the stores, which keeps the screens and words it shipped with.</summary>
    public bool IsReleasedApp => IsShell && !IsPlatformApp;

    private bool Asks(string what) => new Uri(nav.Uri).Query.Contains(what, StringComparison.OrdinalIgnoreCase);

    public string Href(string path)
    {
        if (!IsShell) return path.Length == 0 ? "/" : path;

        var hash = path.IndexOf('#');
        var fragment = hash < 0 ? "" : path[hash..];
        var rest = hash < 0 ? path : path[..hash];
        if (rest.Length == 0) rest = "/";
        var app = IsPlatformApp ? "&appv=2" : "";
        return rest + (rest.Contains('?') ? '&' : '?') + "shell=mobile" + app + fragment;
    }

    public void Go(string path) => nav.NavigateTo(Href(path));

    /// <summary>Inside an app the app opens its own tower window; on the website this is the tower page.</summary>
    public async Task OpenTowerAsync(IJSRuntime js, Guid id)
    {
        if (IsShell) await js.InvokeVoidAsync("rsBridge", $"app://device/{id}");
        else Go($"device/{id}");
    }
}

/// <summary>Times as the visitor's own clock shows them; UTC, and said so, until the zone is known.</summary>
public sealed class ClientClock
{
    private TimeZoneInfo? _zone;

    public async Task LearnAsync(IJSRuntime js)
    {
        if (_zone is not null) return;
        try
        {
            var id = await js.InvokeAsync<string>("rsTimeZone");
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) _zone = zone;
        }
        catch (JSException)
        {
        }
    }

    public bool IsKnown => _zone is not null;

    public DateTime Local(DateTime at) =>
        TimeZoneInfo.ConvertTimeFromUtc(ReportedState.AsUtc(at), _zone ?? TimeZoneInfo.Utc);

    public DateTime ToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _zone ?? TimeZoneInfo.Utc);

    public string Time(DateTime at) => Format(at, "h:mm tt");

    public string Date(DateTime at) => Local(at).ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The time alone for today, otherwise with the date.</summary>
    public string When(DateTime at) =>
        Format(at, Local(at).Date == Local(DateTime.UtcNow).Date ? "h:mm tt" : "MMM d, yyyy h:mm tt");

    private string Format(DateTime at, string format) =>
        Local(at).ToString(format, System.Globalization.CultureInfo.InvariantCulture) + (_zone is null ? " UTC" : "");
}

/// <summary>
/// The one short message saying that something the person did is done. Never for alarms, faults, errors, long
/// jobs or anything a tower has yet to confirm: those stay where they are until they change.
/// </summary>
public sealed class Toasts
{
    public string? Message { get; private set; }

    /// <summary>Grows with each message, so that the same words said again are a new message.</summary>
    public int Number { get; private set; }

    public event Action? Changed;

    public void Show(string message)
    {
        (Message, Number) = (message, Number + 1);
        Changed?.Invoke();
    }

    public void Close()
    {
        Message = null;
        Changed?.Invoke();
    }
}

/// <summary>What the header says about the current page.</summary>
public sealed class PageInfo
{
    public string Title { get; private set; } = "";
    public string Updated { get; private set; } = "";
    public bool Failing { get; private set; }

    public event Action? Changed;

    public void Set(string title, string updated, bool failing)
    {
        if (title == Title && updated == Updated && failing == Failing) return;
        (Title, Updated, Failing) = (title, updated, failing);
        Changed?.Invoke();
    }
}
