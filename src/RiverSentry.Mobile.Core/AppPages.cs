namespace RiverSentry.Mobile.Core;

/// <summary>The website's pages as an app opens them.</summary>
public static class AppPages
{
    /// <summary>
    /// <c>?shell=mobile</c>, and for the platform app <c>&amp;appv=2</c> so the website knows that
    /// this app can sign in through the phone's browser (docs/ux/design.md, section 5).
    /// </summary>
    public static string Url(string webBaseUrl, string path)
    {
        var hash = path.IndexOf('#');
        var fragment = hash < 0 ? "" : path[hash..];
        var rest = (hash < 0 ? path : path[..hash]).TrimStart('/');
        var separator = rest.Contains('?') ? '&' : '?';
        if (!rest.Contains("shell=mobile", StringComparison.OrdinalIgnoreCase))
            rest += $"{separator}shell=mobile";
        if (!rest.Contains("appv=2", StringComparison.OrdinalIgnoreCase))
            rest += "&appv=2";
        return $"{webBaseUrl.TrimEnd('/')}/{rest}{fragment}";
    }
}
