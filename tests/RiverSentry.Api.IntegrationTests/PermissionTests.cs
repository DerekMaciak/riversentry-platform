using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Every mix of a family grant and an area grant (none, viewer, administrator, owner), against a public
/// family, a private one and one the person has nothing on, for every route that takes a role.
/// </summary>
public sealed class PermissionTests : IAsyncLifetime
{
    private sealed record Scope(Family Family, Device Tower, bool Private);

    private sealed record Person(AppUser User, int Direct, int AreaRole, Area Area, Scope Public, Scope Private);

    private readonly SignedInHost _host = new();
    private readonly List<Person> _people = [];
    private readonly AppUser _nobody = Database.NewUser();
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _someone = Database.NewUser();
    private Scope _outside = null!;
    private int _mac;

    public async Task InitializeAsync()
    {
        var rows = new List<object> { _nobody, _admin, _someone };
        _outside = NewScope(rows, isPrivate: false);

        foreach (var direct in new[] { 0, 1, 2, 3 })
        foreach (var areaRole in new[] { 0, 1, 2, 3 })
        {
            var user = Database.NewUser();
            var area = new Area { Id = Guid.NewGuid(), Name = $"Area {direct}{areaRole}" };
            var person = new Person(user, direct, areaRole, area, NewScope(rows, false), NewScope(rows, true));
            rows.AddRange([user, area]);
            foreach (var scope in new[] { person.Public, person.Private })
            {
                rows.Add(new AreaFamily { Id = Guid.NewGuid(), AreaId = area.Id, FamilyId = scope.Family.Id });
                if (direct > 0) rows.Add(Grant(user, (AccessRole)direct, familyId: scope.Family.Id));
            }
            if (areaRole > 0) rows.Add(Grant(user, (AccessRole)areaRole, areaId: area.Id));
            _people.Add(person);
        }

        await _host.SaveAsync([.. rows]);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private Scope NewScope(List<object> rows, bool isPrivate)
    {
        var family = new Family { Id = Guid.NewGuid(), Name = "Family " + Guid.NewGuid().ToString("N") };
        var tower = Database.NewDevice($"PERM{++_mac:D8}", family.Id);
        tower.PublicVisibility = !isPrivate;
        rows.AddRange([family, tower]);
        return new Scope(family, tower, isPrivate);
    }

    private static AccessGrant Grant(AppUser user, AccessRole role, Guid? familyId = null, Guid? areaId = null) =>
        new() { Id = Guid.NewGuid(), UserId = user.Id, Role = role, FamilyId = familyId, AreaId = areaId };

    // The rule, written out here independently of the code under test.
    private static int RoleOn(Person person, Scope scope) =>
        Math.Max(person.Direct, scope.Private ? Math.Min(person.AreaRole, 1) : person.AreaRole);

    private static HttpStatusCode Expected(int held, int needed, HttpStatusCode success) =>
        held == 0 ? HttpStatusCode.NotFound : held >= needed ? success : HttpStatusCode.Forbidden;

    private static async Task Check(
        HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected, string who)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == expected,
            $"{who}: {method} {url} gave {(int)response.StatusCode}, expected {(int)expected}. " +
            await response.Content.ReadAsStringAsync());
    }

    private static string Who(Person person, Scope scope) =>
        $"direct {person.Direct}, area {person.AreaRole}, {(scope.Private ? "private" : "public")}";

    [Fact]
    public async Task Towers_families_and_maintenance_follow_the_role_on_the_family()
    {
        foreach (var person in _people)
        foreach (var scope in new[] { person.Public, person.Private })
        {
            var client = _host.As(person.User);
            var role = RoleOn(person, scope);
            var who = Who(person, scope);
            var tower = scope.Tower.Id;
            var family = scope.Family.Id;

            await Check(client, HttpMethod.Get, $"/api/v1/towers/{tower}", null, Expected(role, 1, HttpStatusCode.OK), who);
            // No report yet: 204 for those who may see the tower.
            await Check(client, HttpMethod.Get, $"/api/v1/towers/{tower}/status", null,
                Expected(role, 1, HttpStatusCode.NoContent), who);
            await Check(client, HttpMethod.Get, $"/api/v1/families/{family}", null, Expected(role, 1, HttpStatusCode.OK), who);
            await Check(client, HttpMethod.Get, $"/api/v1/maintenance?deviceId={tower}", null,
                Expected(role, 1, HttpStatusCode.OK), who);
            await Check(client, HttpMethod.Patch, $"/api/v1/towers/{tower}", new { notes = "checked" },
                Expected(role, 2, HttpStatusCode.OK), who);
            await Check(client, HttpMethod.Patch, $"/api/v1/families/{family}", new { description = "checked" },
                Expected(role, 2, HttpStatusCode.OK), who);
            // Names, activation, the family a tower is in and its type are River Sentry's.
            await Check(client, HttpMethod.Patch, $"/api/v1/families/{family}", new { name = "Mine now" },
                Expected(role, 4, HttpStatusCode.OK), who);
            await Check(client, HttpMethod.Patch, $"/api/v1/towers/{tower}", new { familyId = _outside.Family.Id },
                Expected(role, 4, HttpStatusCode.OK), who);
            await Check(client, HttpMethod.Patch, $"/api/v1/towers/{tower}", new { typeCode = "RS-1B" },
                Expected(role, 4, HttpStatusCode.OK), who);

            await Check(client, HttpMethod.Get, $"/api/v1/grants?familyId={family}", null,
                Expected(role, 2, HttpStatusCode.OK), who);
            foreach (var (given, needed) in new[] { (AccessRole.Viewer, 2), (AccessRole.Administrator, 3), (AccessRole.Owner, 4) })
                await Check(client, HttpMethod.Post, "/api/v1/grants",
                    new { userId = _someone.Id, role = given.ToString(), familyId = family },
                    // Each pass uses the same grantee: clear it first.
                    await ClearSomeone(Expected(role, needed, HttpStatusCode.Created)), who);

            var maintenance = new { deviceId = tower, serviceType = 2, performedAt = DateTime.UtcNow };
            await Check(client, HttpMethod.Post, "/api/v1/maintenance", maintenance,
                Expected(role, 2, HttpStatusCode.Created), who);
            var record = new MaintenanceRecord
            {
                Id = Guid.NewGuid(), DeviceId = tower, ServiceType = ServiceType.Inspection, PerformedAt = DateTime.UtcNow
            };
            await _host.SaveAsync(record);
            await Check(client, HttpMethod.Delete, $"/api/v1/maintenance/{record.Id}", null,
                Expected(role, 2, HttpStatusCode.NoContent), who);
        }
    }

    private async Task<HttpStatusCode> ClearSomeone(HttpStatusCode expected)
    {
        await _host.DbAsync(async db =>
        {
            foreach (var grant in await db.AccessGrants.Where(g => g.UserId == _someone.Id && g.RevokedAt == null).ToListAsync())
                grant.RevokedAt = DateTime.UtcNow;
            return await db.SaveChangesAsync();
        });
        return expected;
    }

    [Fact]
    public async Task Revoking_needs_the_same_role_as_giving()
    {
        foreach (var person in _people)
        foreach (var scope in new[] { person.Public, person.Private })
        foreach (var (given, needed) in new[] { (AccessRole.Viewer, 2), (AccessRole.Administrator, 3), (AccessRole.Owner, 4) })
        {
            await ClearSomeone(default);
            var grant = Grant(_someone, given, familyId: scope.Family.Id);
            await _host.SaveAsync(grant);
            var role = RoleOn(person, scope);

            // Who may not manage that grant learns no more than that they may not.
            await Check(_host.As(person.User), HttpMethod.Delete, $"/api/v1/grants/{grant.Id}", null,
                Expected(role, needed, HttpStatusCode.NoContent), Who(person, scope) + $", revoking {given}");
        }
    }

    [Fact]
    public async Task Areas_follow_the_role_on_the_area()
    {
        foreach (var person in _people)
        {
            var client = _host.As(person.User);
            var role = person.AreaRole;
            var who = $"direct {person.Direct}, area {role}";
            var area = person.Area.Id;

            await Check(client, HttpMethod.Get, $"/api/v1/areas/{area}", null, Expected(role, 1, HttpStatusCode.OK), who);
            await Check(client, HttpMethod.Get, $"/api/v1/grants?areaId={area}", null,
                Expected(role, 2, HttpStatusCode.OK), who);
            foreach (var (given, needed) in new[] { (AccessRole.Viewer, 2), (AccessRole.Administrator, 3), (AccessRole.Owner, 4) })
                await Check(client, HttpMethod.Post, "/api/v1/grants",
                    new { userId = _someone.Id, role = given.ToString(), areaId = area },
                    await ClearSomeone(Expected(role, needed, HttpStatusCode.Created)), who);
        }
    }

    [Fact]
    public async Task Publishing_or_hiding_a_tower_is_for_its_direct_owner()
    {
        foreach (var person in _people)
        foreach (var scope in new[] { person.Public, person.Private })
        {
            var role = RoleOn(person, scope);
            var expected = role == 0 ? HttpStatusCode.NotFound
                : person.Direct == 3 ? HttpStatusCode.OK : HttpStatusCode.Forbidden;

            await Check(_host.As(person.User), HttpMethod.Patch, $"/api/v1/towers/{scope.Tower.Id}",
                new { isPublic = scope.Private }, expected, Who(person, scope));
        }
    }

    [Fact]
    public async Task Lists_hold_exactly_what_was_granted()
    {
        foreach (var person in _people)
        {
            var client = _host.As(person.User);
            var mine = new[] { person.Public, person.Private }.Where(s => RoleOn(person, s) > 0).ToList();
            var towers = await SignedInHost.JsonAsync(await client.GetAsync("/api/v1/towers"));
            var families = await SignedInHost.JsonAsync(await client.GetAsync("/api/v1/families"));
            var areas = await SignedInHost.JsonAsync(await client.GetAsync("/api/v1/areas"));

            Assert.Equal(mine.Select(s => s.Tower.Id).Order(), Ids(towers).Order());
            Assert.Equal(mine.Select(s => s.Family.Id).Order(), Ids(families).Order());
            Assert.Equal(person.AreaRole > 0 ? [person.Area.Id] : [], Ids(areas));
            foreach (var tower in towers.EnumerateArray())
            {
                var scope = mine.Single(s => s.Tower.Id == tower.GetProperty("id").GetGuid());
                var role = (AccessRole)RoleOn(person, scope);
                Assert.Equal(role.ToString(), tower.GetProperty("role").GetString());
                // Contact details are for administrators.
                Assert.Equal(role == AccessRole.Viewer ? JsonValueKind.Null : JsonValueKind.Object,
                    tower.GetProperty("owner").ValueKind);
            }
        }

        static IEnumerable<Guid> Ids(JsonElement list) => list.EnumerateArray().Select(e => e.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task River_Sentry_routes_refuse_everybody_else()
    {
        var family = _outside.Family.Id;
        var area = _people[0].Area.Id;
        var type = await _host.DbAsync(db => db.ProductTypes.Where(t => t.Code == "CT-1A").Select(t => t.Id).SingleAsync());
        (HttpMethod Method, string Url, object? Body, HttpStatusCode Success)[] routes =
        [
            (HttpMethod.Get, "/api/v1/users", null, HttpStatusCode.OK),
            (HttpMethod.Put, $"/api/v1/users/{_someone.Id}/platform-admin", new { isPlatformAdmin = false }, HttpStatusCode.NoContent),
            (HttpMethod.Get, "/api/v1/audit", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/users/{_someone.Id}", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/users/{_someone.Id}/grants", null, HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/areas", new { name = "New area" }, HttpStatusCode.Created),
            (HttpMethod.Patch, $"/api/v1/areas/{area}", new { description = "x" }, HttpStatusCode.OK),
            (HttpMethod.Put, $"/api/v1/areas/{area}/families/{family}", null, HttpStatusCode.NoContent),
            (HttpMethod.Delete, $"/api/v1/areas/{area}/families/{family}", null, HttpStatusCode.NoContent),
            (HttpMethod.Post, "/api/v1/families", new { name = "New family" }, HttpStatusCode.Created),
            (HttpMethod.Post, "/api/v1/device-types", new { code = "ZZ-1A", name = "New type" }, HttpStatusCode.Created),
            (HttpMethod.Patch, $"/api/v1/device-types/{type}", new { description = "x" }, HttpStatusCode.OK)
        ];

        // The strongest grants there are, short of River Sentry itself.
        foreach (var user in _people.Where(p => p is { Direct: 3, AreaRole: 3 }).Select(p => p.User).Append(_nobody))
            foreach (var route in routes)
                await Check(_host.As(user), route.Method, route.Url, route.Body, HttpStatusCode.Forbidden, "not River Sentry");

        foreach (var route in routes)
            await Check(_host.As(_admin), route.Method, route.Url, route.Body, route.Success, "River Sentry");
    }

    [Fact]
    public async Task River_Sentry_may_do_everything_without_grants()
    {
        var client = _host.As(_admin);
        var scope = _people[0].Private;

        await Check(client, HttpMethod.Get, $"/api/v1/towers/{scope.Tower.Id}", null, HttpStatusCode.OK, "admin");
        await Check(client, HttpMethod.Patch, $"/api/v1/towers/{scope.Tower.Id}", new { isPublic = true }, HttpStatusCode.OK, "admin");
        await Check(client, HttpMethod.Post, "/api/v1/grants",
            new { userId = _someone.Id, role = "Owner", familyId = scope.Family.Id }, HttpStatusCode.Created, "admin");
    }

    [Fact]
    public async Task A_signed_in_person_without_grants_sees_nothing()
    {
        var client = _host.As(_nobody);

        foreach (var list in new[] { "towers", "families", "areas", "maintenance" })
            Assert.Equal(0, (await SignedInHost.JsonAsync(await client.GetAsync($"/api/v1/{list}"))).GetArrayLength());
        await Check(client, HttpMethod.Get, $"/api/v1/towers/{_outside.Tower.Id}", null, HttpStatusCode.NotFound, "nobody");
    }

    [Fact]
    public async Task A_revoked_grant_stops_at_the_next_request_and_refusals_are_audited()
    {
        var person = _people.Single(p => p is { Direct: 2, AreaRole: 0 });
        var client = _host.As(person.User);
        var url = $"/api/v1/towers/{person.Public.Tower.Id}";
        await Check(client, HttpMethod.Get, url, null, HttpStatusCode.OK, "before");
        var grant = await _host.DbAsync(db => db.AccessGrants
            .SingleAsync(g => g.UserId == person.User.Id && g.FamilyId == person.Public.Family.Id));

        await Check(_host.As(_admin), HttpMethod.Delete, $"/api/v1/grants/{grant.Id}", null, HttpStatusCode.NoContent, "admin");
        await Check(client, HttpMethod.Get, url, null, HttpStatusCode.NotFound, "after");

        var refused = await _host.DbAsync(db => db.AuditEntries.SingleAsync(a =>
            a.Outcome == AuditOutcome.Refused && a.ActorId == person.User.Id.ToString()));
        Assert.Equal((ActorType.User, "Device", person.Public.Tower.Id.ToString(), "No access"),
            (refused.ActorType, refused.EntityType, refused.EntityKey, refused.Reason));
        var revoked = await _host.DbAsync(db => db.AccessGrants.AsNoTracking().SingleAsync(g => g.Id == grant.Id));
        Assert.Equal(_admin.Id, revoked.RevokedByUserId);
    }
}
