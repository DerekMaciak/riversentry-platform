using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Changing a licensed client without giving it a new key.</summary>
public sealed partial class LicensedApiTests
{
    private async Task<AdminApiClientDto> ReadAsync(Guid client) =>
        (await Admin.GetFromJsonAsync<AdminApiClientDto>($"api/v1/admin/api-clients/{client}"))!;

    private static AdminApiClientRequest Same(AdminApiClientDto c) => new()
    {
        Version = c.Version, Name = c.Name, Scopes = [.. c.Scopes], AreaIds = [.. c.Areas.Select(a => a.Id)],
        FamilyIds = [.. c.Families.Select(f => f.Id)], ExpiresAt = c.ExpiresAt, RequestsPerMinute = c.RequestsPerMinute
    };

    private async Task<HttpResponseMessage> ChangeAsync(Guid client, Action<AdminApiClientRequest> change)
    {
        var request = Same(await ReadAsync(client));
        change(request);
        return await Admin.PutAsJsonAsync($"api/v1/admin/api-clients/{client}", request);
    }

    private async Task ChangedAsync(Guid client, Action<AdminApiClientRequest> change)
    {
        var response = await ChangeAsync(client, change);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;

    [Fact]
    public async Task A_removed_family_or_area_is_gone_at_once_for_the_same_key_and_its_polling()
    {
        var (client, key) = await ClientAsync(families: [_camp.Id], areas: [_area.Id]);
        await AlarmAsync();
        Assert.Contains(_camps[0].Id, Ids(await GetAsync(key, "towers")));
        Assert.Contains(_countyTower.Id, Ids(await GetAsync(key, "towers")));
        Assert.NotEmpty(await EventsAsync(key));

        await ChangedAsync(client, r => r.FamilyIds = []);

        Assert.Equal([_countyTower.Id], Ids(await GetAsync(key, "towers")));
        Assert.Equal(HttpStatusCode.NotFound, (await WithKey(key).GetAsync($"api/licensed/v1/towers/{_camps[0].Id}")).StatusCode);
        Assert.Empty(await EventsAsync(key));

        await ChangedAsync(client, r => (r.AreaIds, r.FamilyIds) = ([], [_other.Id]));
        Assert.Equal([_otherTower.Id], Ids(await GetAsync(key, "towers")));
        Assert.Equal(1, await _host.DbAsync(db => db.ApiClientKeys.CountAsync(k => k.ClientId == client)));
    }

    [Fact]
    public async Task A_removed_permission_is_gone_at_once_for_the_same_key()
    {
        var (client, key) = await ClientAsync();
        await AlarmAsync();
        Assert.NotEmpty(await EventsAsync(key));

        await ChangedAsync(client, r => r.Scopes = ["status"]);

        Assert.Equal(HttpStatusCode.Forbidden, (await WithKey(key).GetAsync("api/licensed/v1/events")).StatusCode);
        var seen = (await GetAsync(key, "towers")).EnumerateArray().First();
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("health").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("activeAlarms").ValueKind);
    }

    [Theory]
    [InlineData("family")]
    [InlineData("area")]
    [InlineData("scope")]
    public async Task A_delivery_already_queued_is_not_sent_once_its_cover_is_removed(string removed)
    {
        var byArea = removed == "area";
        var (client, _) = byArea
            ? await ClientAsync(families: [_other.Id], areas: [_area.Id])
            : await ClientAsync(families: [_camp.Id, _other.Id]);
        await WebhookAsync(client);
        _receiver.Answer = HttpStatusCode.ServiceUnavailable;
        if (byArea)
            await _host.DbAsync(db => db.AreaFamilies.Where(l => l.AreaId == _area.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.FamilyId, _camp.Id)));
        await AlarmAsync();
        Assert.Equal(3, await RunWebhooksAsync());
        _receiver.Received.Clear();

        await ChangedAsync(client, r =>
        {
            if (removed == "family") r.FamilyIds = [_other.Id];
            else if (removed == "area") r.AreaIds = [];
            else r.Scopes = ["status"];
        });
        // Cancelled by the change itself, not only when next tried.
        Assert.All(await _host.DbAsync(db => db.WebhookDeliveries.AsNoTracking().ToListAsync()),
            d => Assert.Equal(DeliveryStatus.Cancelled, d.Status));

        // Giving it back does not bring back what was waiting.
        await ChangedAsync(client, r =>
        {
            if (removed == "family") r.FamilyIds = [_camp.Id, _other.Id];
            else if (removed == "area") r.AreaIds = [_area.Id];
            else r.Scopes = ["status", "alarms"];
        });
        _receiver.Answer = HttpStatusCode.OK;
        await DueNowAsync();
        await RunWebhooksAsync();
        Assert.Empty(_receiver.Received);
    }

    [Fact]
    public async Task A_new_request_limit_applies_to_a_client_that_is_already_calling()
    {
        var (client, key) = await ClientAsync(perMinute: 1);
        Assert.True((await WithKey(key).GetAsync("api/licensed/v1/me")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await WithKey(key).GetAsync("api/licensed/v1/me")).StatusCode);

        await ChangedAsync(client, r => r.RequestsPerMinute = 600);
        Assert.Equal(600, (await GetAsync(key, "me")).GetProperty("requestsPerMinute").GetInt32());

        await ChangedAsync(client, r => r.RequestsPerMinute = 2);
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++) codes.Add((await WithKey(key).GetAsync("api/licensed/v1/me")).StatusCode);
        Assert.Equal(2, codes.Count(c => c == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task A_change_is_checked_like_a_new_client_and_nothing_is_changed_when_refused()
    {
        var (client, _) = await ClientAsync();
        var before = await ReadAsync(client);

        foreach (var bad in new Action<AdminApiClientRequest>[]
                 {
                     r => r.Name = "   ",
                     r => r.Scopes = [],
                     r => r.Scopes = ["admin"],
                     r => r.FamilyIds = [],
                     r => r.FamilyIds = [Guid.NewGuid()],
                     r => r.AreaIds = [Guid.NewGuid()],
                     r => r.RequestsPerMinute = 0,
                     r => r.RequestsPerMinute = 601,
                     r => r.ExpiresAt = DateTime.UtcNow.AddMinutes(-1),
                     r => r.ExpiresAt = DateTime.UtcNow.AddDays(731)
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await ChangeAsync(client, bad)).StatusCode);

        Assert.Equal(before.Version, (await ReadAsync(client)).Version);
    }

    [Fact]
    public async Task A_stale_change_and_a_change_to_a_revoked_client_are_refused()
    {
        var (client, _) = await ClientAsync();
        var old = Same(await ReadAsync(client));
        await ChangedAsync(client, r => r.Name = "First change");

        old.Name = "Second change";
        var stale = await Admin.PutAsJsonAsync($"api/v1/admin/api-clients/{client}", old);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(AdminMessages.Stale, await ErrorAsync(stale));
        Assert.Equal("First change", (await ReadAsync(client)).Name);

        Assert.True((await Admin.PostAsync($"api/v1/api-clients/{client}/revoke", null)).IsSuccessStatusCode);
        var revoked = await ChangeAsync(client, r => r.Name = "After revoking");
        Assert.Equal(HttpStatusCode.Conflict, revoked.StatusCode);
        Assert.Contains("revoked", await ErrorAsync(revoked));
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a =>
            a.EntityType == nameof(ApiClient) && a.Outcome == AuditOutcome.Refused)));
    }

    [Fact]
    public async Task An_expired_client_can_be_renamed_or_renewed_with_its_old_key()
    {
        var (client, key) = await ClientAsync();
        await _host.DbAsync(db => db.ApiClients.Where(c => c.Id == client)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddDays(-1))));

        await ChangedAsync(client, r => r.Name = "Renamed while expired");
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKey(key).GetAsync("api/licensed/v1/me")).StatusCode);

        await ChangedAsync(client, r => r.ExpiresAt = DateTime.UtcNow.AddDays(30));
        Assert.True((await WithKey(key).GetAsync("api/licensed/v1/me")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Every_change_is_in_the_clients_history_with_who_before_and_after_and_no_secrets()
    {
        var (client, key) = await ClientAsync(families: [_camp.Id]);
        await WebhookAsync(client);
        var name = (await ReadAsync(client)).Name;
        await ChangedAsync(client, r => (r.Name, r.FamilyIds, r.AreaIds) = ("Renamed", [_other.Id], [_area.Id]));

        var history = (await Admin.GetFromJsonAsync<PageDto<AdminAuditDto>>(
            $"api/v1/admin/history/ApiClient/{client}?pageSize=100"))!;

        var update = Assert.Single(history.Items, a => a.EntityType == nameof(ApiClient) && a.Action == "Updated");
        Assert.Contains(name, update.OldValues);
        Assert.Contains("Renamed", update.NewValues);
        Assert.Equal(_admin.Email, update.Who);
        Assert.Equal(_admin.Id.ToString(), update.ActorId);
        var grants = history.Items.Where(a => a.EntityType == nameof(ApiClientGrant)).ToList();
        Assert.Contains(grants, g => g.Action == "Deleted" && g.OldValues!.Contains(_camp.Id.ToString()));
        Assert.Contains(grants, g => g.Action == "Created" && g.NewValues!.Contains(_other.Id.ToString()));
        Assert.Contains(grants, g => g.Action == "Created" && g.NewValues!.Contains(_area.Id.ToString()));
        Assert.Contains(history.Items, a => a.EntityType == nameof(Webhook));
        Assert.Contains(history.Items, a => a.EntityType == nameof(ApiClientKey));

        var everything = string.Join('\n', history.Items.Select(a => a.OldValues + a.NewValues + a.Source + a.Reason));
        var hash = await _host.DbAsync(db => db.ApiClientKeys.Where(k => k.ClientId == client).Select(k => k.SecretHash).SingleAsync());
        var secret = await _host.DbAsync(db => db.Webhooks.Select(w => w.SecretProtected).SingleAsync());
        foreach (var hidden in new[] { key.Split('_')[2], hash, secret, _receiver.Secret })
            Assert.DoesNotContain(hidden, everything);

        // The rows themselves keep their past in SQL too.
        var names = await _host.DbAsync(db => db.ApiClients.TemporalAll().Where(c => c.Id == client).Select(c => c.Name).ToListAsync());
        Assert.Equal(new[] { "Renamed", name }.Order(), names.Order());
    }

    [Fact]
    public async Task Only_River_Sentry_administrators_change_a_client()
    {
        var (client, _) = await ClientAsync();
        var request = Same(await ReadAsync(client));
        var owner = _host.As(_owner);

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("api/v1/admin/api-clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"api/v1/admin/api-clients/{client}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.PutAsJsonAsync($"api/v1/admin/api-clients/{client}", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().PutAsJsonAsync($"api/v1/admin/api-clients/{client}", request)).StatusCode);
    }

    [Fact]
    public async Task The_client_list_is_searched_filtered_sorted_and_paged()
    {
        var made = new List<Guid>();
        foreach (var n in new[] { 30, 10, 20 }) made.Add((await ClientAsync(perMinute: n)).Client);
        Assert.True((await Admin.PostAsync($"api/v1/api-clients/{made[0]}/revoke", null)).IsSuccessStatusCode);

        async Task<PageDto<AdminApiClientDto>> List(string query) =>
            (await Admin.GetFromJsonAsync<PageDto<AdminApiClientDto>>("api/v1/admin/api-clients?" + query))!;

        var first = await List("page=0&pageSize=2&sort=rate");
        Assert.Equal(3, first.Total);
        Assert.Equal([10, 20], first.Items.Select(c => c.RequestsPerMinute));
        Assert.Equal([30], (await List("page=1&pageSize=2&sort=rate")).Items.Select(c => c.RequestsPerMinute));
        Assert.Equal([30, 20, 10], (await List("sort=rate&desc=true")).Items.Select(c => c.RequestsPerMinute));
        Assert.Equal(made[0], Assert.Single((await List("state=revoked")).Items).Id);
        Assert.Equal(2, (await List("state=active")).Total);
        Assert.Equal(1, (await List("search=" + Uri.EscapeDataString(first.Items[0].Name))).Total);
        Assert.Equal(3, (await List("sort=used")).Total);
    }
}
