using System.Text.RegularExpressions;

namespace RiverSentry.Mobile.Core;

/// <summary>What the app does with an address a web view is about to open.</summary>
public enum NavigationKind
{
    /// <summary>Load it in the web view: a page of the River Sentry website.</summary>
    Load,

    /// <summary>An app:// call from the website.</summary>
    Bridge,

    /// <summary>A tower page: opened as the app's own window.</summary>
    Tower,

    /// <summary>Microsoft's sign-in. Never inside a web view: the app signs in through the phone's browser.</summary>
    SignIn,

    /// <summary>Another website, a phone number, an e-mail address: the phone opens it.</summary>
    Outside
}

public sealed record Navigation(NavigationKind Kind, Guid TowerId = default);

public sealed record BridgeCall(string Action, string Argument, IReadOnlyDictionary<string, string> Query)
{
    public static BridgeCall? Parse(string url)
    {
        if (!url.StartsWith("app://", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            query[Uri.UnescapeDataString(parts[0])] = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "";
        }

        return new BridgeCall(uri.Host.ToLowerInvariant(), uri.AbsolutePath.Trim('/'), query);
    }
}

public static partial class Navigating
{
    [GeneratedRegex("^/device/([a-fA-F0-9-]{36})/?$")]
    private static partial Regex TowerPath();

    public static Navigation Decide(string url, string webBaseUrl, bool towersOpenTheirOwnWindow = true)
    {
        if (url.StartsWith("app:", StringComparison.OrdinalIgnoreCase)) return new(NavigationKind.Bridge);
        if (url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return new(NavigationKind.Load);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return new(NavigationKind.Load);

        var web = new Uri(webBaseUrl);
        if (uri.Scheme == web.Scheme && uri.Host.Equals(web.Host, StringComparison.OrdinalIgnoreCase) && uri.Port == web.Port)
        {
            // The website's own sign-in routes would take the web view to Microsoft.
            var path = uri.AbsolutePath;
            if (path is "/auth/sign-in" or "/auth/sign-up" or "/auth/reset") return new(NavigationKind.SignIn);

            return towersOpenTheirOwnWindow && TowerPath().Match(path) is { Success: true } match
                && Guid.TryParse(match.Groups[1].Value, out var id)
                ? new(NavigationKind.Tower, id)
                : new(NavigationKind.Load);
        }

        return IsSignInHost(uri.Host) ? new(NavigationKind.SignIn) : new(NavigationKind.Outside);
    }

    private static bool IsSignInHost(string host) =>
        host.EndsWith(".ciamlogin.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The platform app's tabs, in the order they are shown.</summary>
public enum AppTab { Map, Towers, Alarms, More }

public static class AppTabs
{
    /// <summary>The tab for an <c>app://tab/{name}</c> call; home and anything unknown is More, which lists the overview.</summary>
    public static AppTab For(string name) => name.ToLowerInvariant() switch
    {
        "map" => AppTab.Map,
        "devices" => AppTab.Towers,
        "alarms" => AppTab.Alarms,
        _ => AppTab.More
    };
}
