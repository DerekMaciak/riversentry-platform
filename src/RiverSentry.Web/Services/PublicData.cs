using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using RiverSentry.Contracts.DTOs.V1;

namespace RiverSentry.Web.Services;

/// <summary>
/// The anonymous /api/v1 reads. Every visitor reaches the API from the website's one address, which has a
/// request limit, so the answers are kept for a short while. Failures are not kept.
/// </summary>
public sealed class PublicData(IHttpClientFactory clients, IMemoryCache cache)
{
    public Task<IReadOnlyList<DeviceTypeDto>> DeviceTypesAsync() =>
        CachedAsync<DeviceTypeDto>("api/v1/device-types", TimeSpan.FromMinutes(1));

    public Task<IReadOnlyList<PublicMaintenanceDto>> MaintenanceAsync(Guid? deviceId = null) =>
        CachedAsync<PublicMaintenanceDto>(
            "api/v1/public/maintenance?count=200" + (deviceId is null ? "" : $"&deviceId={deviceId}"),
            TimeSpan.FromMinutes(1));

    /// <summary>Not kept here: the API keeps it for a moment, and drops it when towers upload.</summary>
    public async Task<LiveDto> LiveAsync() =>
        await clients.CreateClient(PlatformApi.ClientName).GetFromJsonAsync<LiveDto>("api/v1/public/live")
        ?? throw new HttpRequestException("No answer.");

    public async Task<MonitorDto> MonitorAsync() =>
        await clients.CreateClient(PlatformApi.ClientName).GetFromJsonAsync<MonitorDto>("api/v1/public/monitor")
        ?? throw new HttpRequestException("No answer.");

    public void Forget() => cache.Remove("api/v1/device-types");

    private async Task<IReadOnlyList<T>> CachedAsync<T>(string path, TimeSpan life)
    {
        if (cache.TryGetValue(path, out IReadOnlyList<T>? held)) return held!;

        var rows = await clients.CreateClient(PlatformApi.ClientName).GetFromJsonAsync<List<T>>(path) ?? [];
        cache.Set<IReadOnlyList<T>>(path, rows, life);
        return rows;
    }
}
