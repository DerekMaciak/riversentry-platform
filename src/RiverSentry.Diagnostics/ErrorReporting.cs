using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using RiverSentry.Contracts.DTOs.V1;

namespace RiverSentry.Diagnostics;

/// <summary>Sends a service's errors to the API, for services without the database.</summary>
public sealed class ApiErrorSink(IHttpClientFactory clients, IConfiguration configuration) : IErrorSink
{
    public const string ClientName = "diagnostics";

    public async Task SendAsync(IReadOnlyList<ErrorItemDto> errors, CancellationToken ct)
    {
        var key = configuration[ErrorReporting.KeySetting];
        // Not set up: they are in Application Insights and the host's log only.
        if (string.IsNullOrWhiteSpace(key)) return;

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/diagnostics/errors")
        {
            Content = JsonContent.Create(new ErrorBatchDto(errors))
        };
        request.Headers.Add(ErrorReporting.KeyHeader, key);
        using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
}

public static class ErrorReporting
{
    /// <summary>The same secret on the API and on each service that reports to it.</summary>
    public const string KeySetting = "Diagnostics:ReportKey";

    public const string KeyHeader = "X-Diagnostics-Key";
}
