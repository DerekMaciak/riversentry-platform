using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace RiverSentry.Mobile.Core;

/// <summary>A code the website exchanges for a signed-in session, once and only for a moment.</summary>
public sealed record HandOffCode(string Code, DateTimeOffset SessionEnds);

/// <summary>
/// Gives the website's session to the app's web views. The access token goes to the website in a header,
/// and the code it answers with goes back in a header too: neither is ever part of an address.
/// </summary>
public static class HandOffClient
{
    public const string CodePath = "auth/app/code";
    public const string OpenPath = "auth/app/open";
    public const string CodeHeader = "X-RiverSentry-App-Code";

    /// <summary>Null when the website refused or could not be reached: nobody is signed in by that.</summary>
    public static async Task<HandOffCode?> RequestAsync(
        HttpClient http, string webBaseUrl, string accessToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{webBaseUrl.TrimEnd('/')}/{CodePath}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            var code = await response.Content.ReadFromJsonAsync<HandOffCode>(ct);
            return string.IsNullOrEmpty(code?.Code) ? null : code;
        }
        // Anything, including Android's WebException.
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    public static string OpenUrl(string webBaseUrl, string returnPath) =>
        $"{webBaseUrl.TrimEnd('/')}/{OpenPath}?returnUrl={Uri.EscapeDataString(returnPath)}";
}
