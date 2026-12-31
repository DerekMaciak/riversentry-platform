using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>/api/v1/admin: the data maintenance screens of River Sentry administrators.</summary>
public sealed class AdminDataTests : IAsyncLifetime
{
    private readonly SignedInHost _host = new();
    private readonly Family _alpha = new() { Id = Guid.NewGuid(), Name = "Alpha family" };
    private readonly Family _bravo = new() { Id = Guid.NewGuid(), Name = "Bravo family", ContactEmail = "b@example.test" };
    private readonly Area _area = new() { Id = Guid.NewGuid(), Name = "North reach" };
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _owner = Database.NewUser();
    private readonly List<Device> _towers = [];

    public async Task InitializeAsync()
    {
        _owner.DisplayName = "Olive Owner";
        for (var i = 0; i < 12; i++)
        {
            var device = Database.NewDevice($"02AD000000{i:X2}", i < 8 ? _alpha.Id : _bravo.Id);
            device.Name = $"Zed {i:00}";
            _towers.Add(device);
        }
        await _host.SaveAsync([_alpha, _bravo, _area, _admin, _owner, .. _towers,
            new AccessGrant { Id = Guid.NewGuid(), UserId = _owner.Id, FamilyId = _alpha.Id, Role = AccessRole.Owner }]);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private HttpClient Admin => _host.As(_admin);

    private async Task<T> ReadAsync<T>(string path) => (await Admin.GetFromJsonAsync<T>("api/v1/admin/" + path))!;

    private Task<PageDto<T>> ListAsync<T>(string path) => ReadAsync<PageDto<T>>(path);

    private static async Task<string> ErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;

    private static AdminTowerRequest Same(AdminTowerDto t) => new()
    {
        Version = t.Version, Name = t.Name, FamilyId = t.FamilyId, TypeCode = t.TypeCode,
        LocationDescription = t.LocationDescription, Notes = t.Notes, Latitude = t.Latitude, Longitude = t.Longitude,
        Altitude = t.Altitude, Elevation = t.Elevation, WaterElevation = t.WaterElevation,
        HeightAboveWater = t.HeightAboveWater, OwnerName = t.OwnerName, OwnerPhone = t.OwnerPhone,
        OwnerEmail = t.OwnerEmail, OwnerAddress1 = t.OwnerAddress1, OwnerAddress2 = t.OwnerAddress2,
        OwnerCity = t.OwnerCity, OwnerState = t.OwnerState, OwnerZip = t.OwnerZip, IsPublic = t.IsPublic
    };

    [Fact]
    public async Task Every_admin_route_is_for_River_Sentry_administrators_only()
    {
        var routes = _host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("api/v1/admin/", StringComparison.Ordinal))
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => (m, e.RoutePattern.RawText!)))
            .ToList();
        Assert.True(routes.Count >= 20, $"Only {routes.Count} admin routes were found.");

        var owner = _host.As(_owner);
        var anonymous = _host.Anonymous();
        foreach (var (method, pattern) in routes)
        {
            var path = pattern.Replace("{id:guid}", _alpha.Id.ToString()).Replace("{id:int}", "1")
                .Replace("{entityType}", "Device").Replace("{key}", _towers[0].Id.ToString());
            // A body that passes validation, so that what refuses is permission.
            object body = new
            {
                version = "x", name = "x", code = "XX", typeCode = "RS-1B", latitude = 1, longitude = 1,
                isPublic = true, isActive = true, displayOrder = 1, isPublicByDefault = false, capabilities = new { },
                isPlatformAdmin = true, isPlatformTechnician = true, scopes = new[] { "status" },
                expiresAt = DateTime.UtcNow.AddDays(1), requestsPerMinute = 1
            };
            foreach (var (client, expected) in new[] { (owner, HttpStatusCode.Forbidden), (anonymous, HttpStatusCode.Unauthorized) })
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (method is "PUT" or "POST") request.Content = JsonContent.Create(body);
                var response = await client.SendAsync(request);
                Assert.True(expected == response.StatusCode, $"{method} {path}: {(int)response.StatusCode}");
            }
        }
        Assert.False((await _host.DbAsync(db => db.Users.SingleAsync(u => u.Id == _owner.Id))).IsPlatformAdmin);
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a =>
            a.Outcome == AuditOutcome.Refused && a.ActorId == _owner.Id.ToString())));
    }

    [Fact]
    public async Task Towers_are_paged_sorted_searched_and_filtered_by_the_server()
    {
        var first = await ListAsync<AdminTowerDto>($"towers?page=0&pageSize=5&sort=name&familyId={_alpha.Id}");
        Assert.Equal(8, first.Total);
        Assert.Equal(["Zed 00", "Zed 01", "Zed 02", "Zed 03", "Zed 04"], first.Items.Select(t => t.Name));
        var second = await ListAsync<AdminTowerDto>($"towers?page=1&pageSize=5&sort=name&familyId={_alpha.Id}");
        Assert.Equal(["Zed 05", "Zed 06", "Zed 07"], second.Items.Select(t => t.Name));
        var down = await ListAsync<AdminTowerDto>($"towers?pageSize=2&sort=name&desc=true&familyId={_bravo.Id}");
        Assert.Equal(["Zed 11", "Zed 10"], down.Items.Select(t => t.Name));
        Assert.Equal("Zed 03", Assert.Single((await ListAsync<AdminTowerDto>("towers?search=Zed+03")).Items).Name);
        Assert.Equal(1, (await ListAsync<AdminTowerDto>("towers?search=02AD0000000B")).Total);

        // A page size or number out of range is brought into range, never an error or everything.
        Assert.True((await ListAsync<AdminTowerDto>("towers?pageSize=1000000&page=-3")).Items.Count <= 200);
        Assert.Empty((await ListAsync<AdminTowerDto>("towers?page=2000000000")).Items);
        foreach (var sort in new[] { "family", "type", "location", "id", "created", "nonsense" })
            Assert.NotEmpty((await ListAsync<AdminTowerDto>("towers?sort=" + sort)).Items);
    }

    [Fact]
    public async Task A_tower_edit_is_saved_once_and_a_stale_one_is_refused_without_overwriting()
    {
        var read = await ReadAsync<AdminTowerDto>($"towers/{_towers[0].Id}");
        var one = Same(read);
        one.Name = "Bridge tower";
        one.OwnerPhone = "555-0100";
        var two = Same(read);
        two.LocationDescription = "Under the bridge";

        Assert.True((await Admin.PutAsJsonAsync($"api/v1/admin/towers/{read.Id}", one)).IsSuccessStatusCode);
        var refused = await Admin.PutAsJsonAsync($"api/v1/admin/towers/{read.Id}", two);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(AdminMessages.Stale, await ErrorAsync(refused));
        var now = await ReadAsync<AdminTowerDto>($"towers/{read.Id}");
        Assert.Equal(("Bridge tower", "555-0100", null), (now.Name, now.OwnerPhone, now.LocationDescription));

        var history = await ListAsync<AdminAuditDto>($"history/Device/{read.Id}");
        var update = Assert.Single(history.Items, a => a.Action == "Updated");
        Assert.Contains("Zed 00", update.OldValues);
        Assert.Contains("Bridge tower", update.NewValues);
        Assert.Equal(_admin.Email, update.Who);
    }

    [Fact]
    public async Task Two_saves_from_the_same_copy_at_the_same_moment_give_one_winner()
    {
        for (var round = 0; round < 5; round++)
        {
            var read = await ReadAsync<AdminTowerDto>($"towers/{_towers[1].Id}");
            var requests = new[] { "left", "right", "middle" }.Select(word =>
            {
                var request = Same(read);
                request.Notes = $"{word} {round}";
                return Admin.PutAsJsonAsync($"api/v1/admin/towers/{read.Id}", request);
            }).ToArray();

            var codes = (await Task.WhenAll(requests)).Select(r => r.StatusCode).ToList();

            Assert.Single(codes, HttpStatusCode.OK);
            Assert.Equal(2, codes.Count(c => c == HttpStatusCode.Conflict));
        }
    }

    [Fact]
    public async Task A_bad_tower_edit_is_refused()
    {
        var read = await ReadAsync<AdminTowerDto>($"towers/{_towers[0].Id}");
        foreach (var bad in new Action<AdminTowerRequest>[]
                 {
                     r => r.Name = " ", r => r.Latitude = 91, r => r.Longitude = -181, r => r.TypeCode = "NOPE",
                     r => r.FamilyId = Guid.NewGuid(), r => r.Version = null
                 })
        {
            var request = Same(read);
            bad(request);
            Assert.Equal(HttpStatusCode.BadRequest,
                (await Admin.PutAsJsonAsync($"api/v1/admin/towers/{read.Id}", request)).StatusCode);
        }
        Assert.Equal(read.Version, (await ReadAsync<AdminTowerDto>($"towers/{read.Id}")).Version);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Admin.DeleteAsync($"api/v1/admin/towers/{read.Id}")).StatusCode);
    }

    [Fact]
    public async Task Families_are_added_changed_marked_not_in_use_and_keep_the_history_of_their_access()
    {
        var made = await Admin.PostAsJsonAsync("api/v1/admin/families",
            new AdminFamilyRequest { Name = "Charlie family", IsActive = true });
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        var family = (await made.Content.ReadFromJsonAsync<AdminFamilyDto>())!;

        var change = new AdminFamilyRequest { Version = family.Version, Name = "Charlie family", IsActive = false };
        Assert.True((await Admin.PutAsJsonAsync($"api/v1/admin/families/{family.Id}", change)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync($"api/v1/admin/families/{family.Id}", change)).StatusCode);
        Assert.Equal(family.Id, Assert.Single((await ListAsync<AdminFamilyDto>("families?active=false")).Items).Id);
        Assert.Equal("Alpha family", (await ListAsync<AdminFamilyDto>("families?sort=towers&desc=true&search=family")).Items[0].Name);
        Assert.Equal(1, (await ListAsync<AdminFamilyDto>("families?search=b%40example.test")).Total);

        // A grant that has since been taken away still shows in the family's history.
        var grant = new AccessGrant { Id = Guid.NewGuid(), UserId = _owner.Id, FamilyId = family.Id, Role = AccessRole.Viewer };
        await _host.SaveAsync(grant);
        await _host.DbAsync(async db =>
        {
            db.AccessGrants.Remove(await db.AccessGrants.SingleAsync(g => g.Id == grant.Id));
            return await db.SaveChangesAsync();
        });
        var history = await ListAsync<AdminAuditDto>($"history/Family/{family.Id}");
        Assert.Contains(history.Items, a => a.EntityType == nameof(AccessGrant) && a.Action == "Deleted");
        Assert.Contains(history.Items, a => a.EntityType == nameof(Family) && a.Action == "Updated");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Admin.DeleteAsync($"api/v1/admin/families/{family.Id}")).StatusCode);
    }

    [Fact]
    public async Task Areas_are_added_and_changed_with_a_stale_change_refused()
    {
        var made = await Admin.PostAsJsonAsync("api/v1/admin/areas", new AdminAreaRequest { Name = "South reach", IsActive = true });
        var area = (await made.Content.ReadFromJsonAsync<AdminAreaDto>())!;
        var change = new AdminAreaRequest { Version = area.Version, Name = "Lower reach", IsActive = true };

        Assert.True((await Admin.PutAsJsonAsync($"api/v1/admin/areas/{area.Id}", change)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync($"api/v1/admin/areas/{area.Id}", change)).StatusCode);
        Assert.Equal(["Lower reach", "North reach"],
            (await ListAsync<AdminAreaDto>("areas?search=reach")).Items.Select(a => a.Name));
        Assert.Equal(2, (await ListAsync<AdminAuditDto>($"history/Area/{area.Id}")).Total);
    }

    [Fact]
    public async Task Device_types_keep_their_code_and_their_safety_functions()
    {
        var type = (await ListAsync<AdminDeviceTypeDto>("device-types?search=RS-1B")).Items.Single(t => t.Code == "RS-1B");
        AdminDeviceTypeRequest Change(Action<AdminDeviceTypeRequest> change)
        {
            var request = new AdminDeviceTypeRequest
            {
                Version = type.Version, Code = type.Code, Name = type.Name, Description = type.Description,
                IsActive = type.IsActive, DisplayOrder = type.DisplayOrder, ImageRef = type.ImageRef,
                IsPublicByDefault = type.IsPublicByDefault, Capabilities = type.Capabilities
            };
            change(request);
            return request;
        }
        var path = $"api/v1/admin/device-types/{type.Id}";

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync(path,
            Change(r => r.Capabilities = type.Capabilities with { Speaker = false }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PutAsJsonAsync(path, Change(r => r.Code = "RS-9"))).StatusCode);
        var renamed = Change(r => r.Name = "River tower");
        Assert.True((await Admin.PutAsJsonAsync(path, renamed)).IsSuccessStatusCode);
        Assert.Equal(AdminMessages.Stale, await ErrorAsync(await Admin.PutAsJsonAsync(path, renamed)));

        var history = await ListAsync<AdminAuditDto>($"history/ProductType/{type.Id}");
        Assert.Contains(history.Items, a => a.Action == "Updated" && a.NewValues!.Contains("River tower"));
        Assert.Contains(history.Items, a => a.Outcome == "Refused");
    }

    [Fact]
    public async Task Roles_are_changed_without_writing_names_or_emails_into_the_log()
    {
        var page = await ListAsync<AdminUserDto>("users?search=Olive");
        var user = Assert.Single(page.Items);
        var change = new AdminUserRequest { Version = user.Version, IsPlatformAdmin = false, IsPlatformTechnician = true };

        Assert.True((await Admin.PutAsJsonAsync($"api/v1/admin/users/{user.Id}", change)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync($"api/v1/admin/users/{user.Id}", change)).StatusCode);
        Assert.Equal(user.Id, Assert.Single((await ListAsync<AdminUserDto>("users?role=technician")).Items).Id);

        var history = await ListAsync<AdminAuditDto>($"history/AppUser/{user.Id}");
        Assert.Contains(history.Items, a => a.Action == "Updated" && a.NewValues!.Contains("IsPlatformTechnician"));
        Assert.Contains(history.Items, a => a.EntityType == nameof(AccessGrant));
        var stored = await _host.DbAsync(db => db.AuditEntries.AsNoTracking().ToListAsync());
        Assert.DoesNotContain(stored, a => (a.OldValues + a.NewValues + a.Source + a.Reason).Contains("Olive"));
        Assert.DoesNotContain(stored, a => (a.OldValues + a.NewValues + a.Source + a.Reason).Contains(_owner.Email!));
    }

    [Fact]
    public async Task The_last_administrator_stays_even_when_two_try_to_remove_each_other()
    {
        var alone = await ReadAsync<AdminUserDto>($"users/{_admin.Id}");
        var refused = await Admin.PutAsJsonAsync($"api/v1/admin/users/{_admin.Id}",
            new AdminUserRequest { Version = alone.Version, IsPlatformAdmin = false, IsPlatformTechnician = false });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.NotEqual(AdminMessages.Stale, await ErrorAsync(refused));

        var second = Database.NewUser(admin: true);
        await _host.SaveAsync(second);
        var other = await ReadAsync<AdminUserDto>($"users/{second.Id}");
        await Task.WhenAll(
            Admin.PutAsJsonAsync($"api/v1/admin/users/{second.Id}",
                new AdminUserRequest { Version = other.Version, IsPlatformAdmin = false, IsPlatformTechnician = false }),
            _host.As(second).PutAsJsonAsync($"api/v1/admin/users/{_admin.Id}",
                new AdminUserRequest { Version = alone.Version, IsPlatformAdmin = false, IsPlatformTechnician = false }));

        Assert.Equal(1, await _host.DbAsync(db => db.Users.CountAsync(u => u.IsPlatformAdmin)));
    }

    [Fact]
    public async Task The_audit_log_is_paged_and_filtered_and_history_is_only_of_known_things()
    {
        var all = await ListAsync<AdminAuditDto>("audit?pageSize=5");
        Assert.True(all.Total > 5);
        Assert.Equal(5, all.Items.Count);
        Assert.Equal(all.Items.OrderByDescending(a => a.OccurredAtUtc).Select(a => a.Id), all.Items.Select(a => a.Id));
        var towers = await ListAsync<AdminAuditDto>("audit?entityType=Device&action=Created&pageSize=200");
        Assert.All(towers.Items, a => Assert.Equal(("Device", "Created"), (a.EntityType, a.Action)));
        Assert.True(towers.Total >= 12);
        Assert.Equal(1, (await ListAsync<AdminAuditDto>("audit?entityType=Device&search=02AD0000000B")).Total);
        Assert.Equal(0, (await ListAsync<AdminAuditDto>(
            "audit?from=" + Uri.EscapeDataString(DateTime.UtcNow.AddDays(1).ToString("O")))).Total);
        foreach (var sort in new[] { "when", "thing", "action", "result" })
            Assert.NotEmpty((await ListAsync<AdminAuditDto>("audit?sort=" + sort)).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync("api/v1/admin/history/Secret/1")).StatusCode);
    }
}
