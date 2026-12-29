using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>The one effective-access query, and the constraints on the grants it reads.</summary>
public sealed class AccessTests : IAsyncLifetime
{
    private Database _db = null!;
    private int _mac;

    public async Task InitializeAsync() => _db = await Database.CreateAsync();
    public async Task DisposeAsync() => await _db.DisposeAsync();

    private Task<EffectiveAccess> AccessOf(Guid userId) =>
        _db.ServiceAsync<IAccessQuery, EffectiveAccess>(q => q.GetAsync(userId));

    private static Family NewFamily(bool active = true) =>
        new() { Id = Guid.NewGuid(), Name = "Family " + Guid.NewGuid().ToString("N"), IsActive = active };

    private static Area NewArea(bool active = true) => new() { Id = Guid.NewGuid(), Name = "Area", IsActive = active };

    private static AreaFamily Link(Area area, Family family) =>
        new() { Id = Guid.NewGuid(), AreaId = area.Id, FamilyId = family.Id };

    private static AccessGrant Grant(AppUser user, AccessRole role, Area? area = null, Family? family = null) => new()
    {
        Id = Guid.NewGuid(), UserId = user.Id, Role = role, AreaId = area?.Id, FamilyId = family?.Id
    };

    private Device Tower(Family? family, bool? isPublic = null)
    {
        var device = Database.NewDevice($"ACCESS{++_mac:D6}", family?.Id);
        device.PublicVisibility = isPublic;
        return device;
    }

    [Fact]
    public async Task Every_mix_of_family_grant_area_grant_and_privacy()
    {
        var user = Database.NewUser();
        var rows = new List<object> { user };
        var cases = new List<(Family Family, Device Device, int Direct, int Area, bool Private)>();
        foreach (var direct in new[] { 0, 1, 2, 3 })
        foreach (var area in new[] { 0, 1, 2, 3 })
        foreach (var isPrivate in new[] { false, true })
        {
            var family = NewFamily();
            var county = NewArea();
            var device = Tower(family, isPublic: !isPrivate);
            rows.AddRange([family, county, Link(county, family), device]);
            if (direct > 0) rows.Add(Grant(user, (AccessRole)direct, family: family));
            if (area > 0) rows.Add(Grant(user, (AccessRole)area, area: county));
            cases.Add((family, device, direct, area, isPrivate));
        }
        await _db.SaveAsync([.. rows]);

        var access = await AccessOf(user.Id);

        Assert.False(access.IsPlatformAdmin);
        foreach (var (family, device, direct, area, isPrivate) in cases)
        {
            var label = $"direct {direct}, area {area}, private {isPrivate}";
            var expected = Math.Max(direct, isPrivate ? Math.Min(area, 1) : area);
            if (expected == 0)
            {
                Assert.False(access.Families.ContainsKey(family.Id), label);
                Assert.False(access.Devices.ContainsKey(device.Id), label);
                continue;
            }
            Assert.True(access.Families[family.Id].Role == (AccessRole)expected, label);
            Assert.True(access.Devices[device.Id].Role == (AccessRole)expected, label);
            Assert.True(access.Devices[device.Id].IsPublic == !isPrivate, label);
        }
        Assert.Equal(cases.Count(c => c.Direct + c.Area > 0), access.Families.Count);
        Assert.Equal(cases.Count(c => c.Direct + c.Area > 0), access.Devices.Count);
    }

    [Fact]
    public async Task A_private_house_in_a_shared_family_limits_area_grants_to_viewing_it()
    {
        var user = Database.NewUser();
        var family = NewFamily();
        var county = NewArea();
        var tower = Tower(family);
        var house = Tower(family);
        house.ProductTypeId = await _db.QueryAsync(db =>
            db.ProductTypes.Where(t => t.Code == "RG-1A").Select(t => t.Id).SingleAsync());
        await _db.SaveAsync(user, family, county, Link(county, family), tower, house,
            Grant(user, AccessRole.Administrator, area: county));

        var access = await AccessOf(user.Id);

        Assert.Equal(AccessRole.Administrator, access.Devices[tower.Id].Role);
        Assert.Equal(AccessRole.Viewer, access.Devices[house.Id].Role);
        Assert.Equal(AccessRole.Viewer, access.Families[family.Id].Role);
    }

    [Fact]
    public async Task Highest_of_several_areas_wins_and_a_family_appears_once()
    {
        var user = Database.NewUser();
        var family = NewFamily();
        var county = NewArea();
        var river = NewArea();
        await _db.SaveAsync(user, family, county, river, Link(county, family), Link(river, family), Tower(family),
            Grant(user, AccessRole.Viewer, area: county), Grant(user, AccessRole.Owner, area: river));

        var access = await AccessOf(user.Id);

        Assert.Equal(AccessRole.Owner, Assert.Single(access.Families).Value.Role);
        Assert.Single(access.Devices);
    }

    [Fact]
    public async Task Revoked_grants_give_nothing_but_stay_on_record()
    {
        var user = Database.NewUser();
        var family = NewFamily();
        var county = NewArea();
        var direct = Grant(user, AccessRole.Owner, family: family);
        var area = Grant(user, AccessRole.Owner, area: county);
        await _db.SaveAsync(user, family, county, Link(county, family), Tower(family), direct, area);
        Assert.Single((await AccessOf(user.Id)).Families);

        await _db.RunAsync(async db =>
        {
            foreach (var grant in await db.AccessGrants.ToListAsync()) grant.RevokedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        });

        var access = await AccessOf(user.Id);
        Assert.Empty(access.Families);
        Assert.Empty(access.Devices);
        Assert.Equal(2, await _db.QueryAsync(db => db.AccessGrants.CountAsync()));
        // The same role can be granted again after revocation.
        await _db.SaveAsync(Grant(user, AccessRole.Owner, family: family));
        Assert.Single((await AccessOf(user.Id)).Families);
    }

    [Fact]
    public async Task Inactive_areas_and_families_give_nothing()
    {
        var user = Database.NewUser();
        var closedFamily = NewFamily(active: false);
        var openFamily = NewFamily();
        var closedArea = NewArea(active: false);
        var openArea = NewArea();
        await _db.SaveAsync(user, closedFamily, openFamily, closedArea, openArea,
            Link(closedArea, openFamily), Link(openArea, closedFamily), Tower(closedFamily), Tower(openFamily),
            Grant(user, AccessRole.Owner, family: closedFamily),
            Grant(user, AccessRole.Owner, area: closedArea),
            Grant(user, AccessRole.Owner, area: openArea));

        var access = await AccessOf(user.Id);

        Assert.Empty(access.Families);
        Assert.Empty(access.Devices);
    }

    [Fact]
    public async Task A_platform_admin_sees_everything_including_private_and_unassigned_devices()
    {
        var admin = Database.NewUser(admin: true);
        var house = Tower(null, isPublic: false);
        await _db.SaveAsync(admin, house);

        var access = await AccessOf(admin.Id);

        Assert.True(access.IsPlatformAdmin);
        Assert.Equal(AccessRole.Owner, access.Devices[house.Id].Role);
        Assert.Equal(await _db.QueryAsync(db => db.Devices.CountAsync()), access.Devices.Count);
        Assert.Equal(await _db.QueryAsync(db => db.Families.CountAsync()), access.Families.Count);
    }

    [Fact]
    public async Task Users_without_grants_and_unknown_users_see_nothing()
    {
        var user = Database.NewUser();
        var other = Database.NewUser();
        var family = NewFamily();
        await _db.SaveAsync(user, other, family, Tower(family), Grant(other, AccessRole.Owner, family: family));

        foreach (var id in new[] { user.Id, Guid.NewGuid() })
        {
            var access = await AccessOf(id);
            Assert.False(access.IsPlatformAdmin);
            Assert.Empty(access.Families);
            Assert.Empty(access.Devices);
        }
    }

    [Fact]
    public async Task A_grant_needs_exactly_one_scope_a_real_role_and_no_active_duplicate()
    {
        var user = Database.NewUser();
        var family = NewFamily();
        var county = NewArea();
        await _db.SaveAsync(user, family, county);

        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveAsync(Grant(user, AccessRole.Viewer)));
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            _db.SaveAsync(Grant(user, AccessRole.Viewer, county, family)));
        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveAsync(Grant(user, (AccessRole)9, family: family)));

        await _db.SaveAsync(Grant(user, AccessRole.Viewer, family: family), Grant(user, AccessRole.Viewer, county));
        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveAsync(Grant(user, AccessRole.Viewer, family: family)));
        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveAsync(Grant(user, AccessRole.Viewer, county)));
    }

    [Fact]
    public async Task Grant_history_blocks_deleting_what_it_refers_to()
    {
        var user = Database.NewUser();
        var family = NewFamily();
        await _db.SaveAsync(user, family, Grant(user, AccessRole.Viewer, family: family));

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            _db.SqlAsync($"DELETE FROM Families WHERE Id = {family.Id}"));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            _db.SqlAsync($"DELETE FROM Users WHERE Id = {user.Id}"));
    }
}
