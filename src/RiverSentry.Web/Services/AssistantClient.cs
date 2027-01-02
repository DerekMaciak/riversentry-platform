using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using RiverSentry.Contracts.DTOs.Assistant;

namespace RiverSentry.Web.Services;

/// <summary>
/// The assistant service, as the signed-in user. The website only shows what it says: no model, key or tool is
/// here. Any failure reads as "not available" and leaves the rest of the site working.
/// </summary>
public sealed class AssistantClient(IHttpClientFactory clients, PlatformApi api)
{
    public const string ClientName = "assistant";
    public const string Unavailable = "The assistant is not available. Everything else on River Sentry works without it.";

    private HttpClient Client => clients.CreateClient(ClientName);

    /// <summary>Null when there is no service, or it cannot be reached.</summary>
    public async Task<AssistantStatusDto?> StatusAsync()
    {
        var client = Client;
        if (client.BaseAddress is null) return null;
        try
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            return await client.GetFromJsonAsync<AssistantStatusDto>("v1/status", wait.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    public async IAsyncEnumerable<AssistantEventDto> AskAsync(
        AssistantMessageRequest question, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, "v1/messages", question,
            HttpCompletionOption.ResponseHeadersRead, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        var done = false;
        while (true)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(ct);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                break;
            }
            if (line is null) break;
            if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
            var item = JsonSerializer.Deserialize<AssistantEventDto>(line[6..], JsonSerializerOptions.Web)!;
            done |= item.Type == "done";
            yield return item;
        }
        if (!done) yield return new("error", "The answer was cut off. Nothing was changed.");
    }

    public Task<AssistantActionDto> ConfirmAsync(Guid id, string? typed) =>
        ActionAsync($"v1/actions/{id}/confirm", new AssistantConfirmRequest(typed));

    public Task<AssistantActionDto> CancelAsync(Guid id) => ActionAsync($"v1/actions/{id}/cancel", null);

    /// <summary>Removes the person's conversations. Best effort: they also expire by themselves.</summary>
    public async Task ForgetAsync()
    {
        if (Client.BaseAddress is null) return;
        try
        {
            using var response = await SendAsync(HttpMethod.Delete, "v1/history", null);
        }
        catch (ApiProblem)
        {
        }
    }

    private async Task<AssistantActionDto> ActionAsync(string path, object? body)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body);
        return (await response.Content.ReadFromJsonAsync<AssistantActionDto>())!;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead, CancellationToken ct = default)
    {
        var client = Client;
        if (client.BaseAddress is null) throw new ApiProblem(HttpStatusCode.ServiceUnavailable, Unavailable);
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        await api.AuthorizeAsync(request);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, completion, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ApiProblem(HttpStatusCode.ServiceUnavailable, Unavailable);
        }
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            var said = response.StatusCode == HttpStatusCode.Unauthorized ? "Your sign-in has ended. Sign in again." : Unavailable;
            try
            {
                var answer = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                if (answer.TryGetProperty("error", out var error) && error.GetString() is { } text) said = text;
            }
            catch (JsonException)
            {
            }
            throw new ApiProblem(response.StatusCode, said);
        }
    }
}
