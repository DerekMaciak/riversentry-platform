using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

public sealed class AuditTests : IAsyncLifetime
{
    private Database _db = null!;

    public async Task InitializeAsync() => _db = await Database.CreateAsync();
    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task Create_update_and_delete_record_who_when_and_the_values()
    {
        var started = DateTime.UtcNow.AddSeconds(-1);
        var area = new Area { Id = Guid.NewGuid(), Name = "Kerr County" };
        await _db.SaveAsync(area);
        await _db.RunAsync(async db =>
        {
            (await db.Areas.SingleAsync()).Name = "Kendall County";
            await db.SaveChangesAsync();
        });
        await _db.RunAsync(async db =>
        {
            db.Areas.Remove(await db.Areas.SingleAsync());
            await db.SaveChangesAsync();
        });

        var entries = await _db.AuditAsync(area.Id.ToString());

        Assert.Equal(["Created", "Updated", "Deleted"], entries.Select(e => e.Action));
        Assert.All(entries, e =>
        {
            Assert.Equal(ActorType.User, e.ActorType);
            Assert.Equal("tester", e.ActorId);
            Assert.Equal("test", e.Source);
            Assert.Equal("Area", e.EntityType);
            Assert.Equal(AuditOutcome.Succeeded, e.Outcome);
            Assert.InRange(e.OccurredAtUtc, started, DateTime.UtcNow.AddSeconds(1));
        });
        Assert.Null(entries[0].OldValues);
        Assert.Contains("Kerr County", entries[0].NewValues);
        Assert.Contains("Kerr County", entries[1].OldValues);
        Assert.Contains("Kendall County", entries[1].NewValues);
        Assert.DoesNotContain("CreatedAt", entries[1].NewValues);
        Assert.Contains("Kendall County", entries[2].OldValues);
        Assert.Null(entries[2].NewValues);
    }

    [Fact]
    public async Task Updating_a_detached_record_still_records_what_really_changed()
    {
        var device = Database.NewDevice("AUDIT0000001");
        await _db.SaveAsync(device);

        device.Name = "Changed while detached";
        await _db.RunAsync(async db =>
        {
            db.Devices.Update(device);
            await db.SaveChangesAsync();
        });

        var update = (await _db.AuditAsync(device.Id.ToString())).Single(e => e.Action == "Updated");
        Assert.Contains("Test AUDIT0000001", update.OldValues);
        Assert.Contains("Changed while detached", update.NewValues);
        Assert.DoesNotContain("Latitude", update.NewValues);
    }

    [Fact]
    public async Task Telemetry_alone_is_not_audited()
    {
        var device = Database.NewDevice("AUDIT0000002");
        await _db.SaveAsync(device);

        await _db.RunAsync(async db =>
        {
            var stored = await db.Devices.SingleAsync(d => d.Id == device.Id);
            stored.LastStatusAt = DateTime.UtcNow;
            db.DeviceStatuses.Add(new DeviceStatus { Id = Guid.NewGuid(), DeviceId = device.Id });
            await db.SaveChangesAsync();
        });

        Assert.Single(await _db.AuditAsync(device.Id.ToString()));
        Assert.False(await _db.QueryAsync(db => db.AuditEntries.AnyAsync(a => a.EntityType == "DeviceStatus")));
    }

    [Fact]
    public async Task Secrets_and_account_details_are_never_written()
    {
        var device = Database.NewDevice("AUDIT0000003");
        device.ApiKeyHash = "secret-hash-one";
        var user = Database.NewUser();
        user.DisplayName = "Private Person";
        var phone = new DeviceRegistration { Id = Guid.NewGuid(), UserId = user.Id, PushHandle = "secret-push-handle" };
        await _db.SaveAsync(device, user, phone);
        await _db.RunAsync(async db =>
        {
            (await db.Devices.SingleAsync(d => d.Id == device.Id)).ApiKeyHash = "secret-hash-two";
            await db.SaveChangesAsync();
        });

        var all = string.Concat(await _db.QueryAsync(db =>
            db.AuditEntries.Select(a => (a.OldValues ?? "") + (a.NewValues ?? "")).ToListAsync()));

        Assert.DoesNotContain("secret-hash", all);
        Assert.DoesNotContain("secret-push-handle", all);
        Assert.DoesNotContain("Private Person", all);
        Assert.DoesNotContain(user.Email, all);
        // That it changed is still recorded.
        Assert.Contains("ApiKeyHash", (await _db.AuditAsync(device.Id.ToString())).Last().NewValues);
    }

    [Fact]
    public async Task A_save_that_fails_leaves_no_audit_and_no_leftovers_for_the_next_save()
    {
        var first = Database.NewDevice("AUDIT0000004");
        await _db.SaveAsync(first);
        var duplicate = Database.NewDevice("AUDIT0000004");

        await _db.RunAsync(async db =>
        {
            db.Devices.Add(duplicate);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.Entry(duplicate).State = EntityState.Detached;
            db.Areas.Add(new Area { Id = Guid.NewGuid(), Name = "After the failure" });
            await db.SaveChangesAsync();
        });

        Assert.Empty(await _db.AuditAsync(duplicate.Id.ToString()));
    }

    [Fact]
    public async Task The_change_and_its_audit_entry_are_one_transaction()
    {
        var area = new Area { Id = Guid.NewGuid(), Name = "Never saved" };
        await _db.SqlAsync($"ALTER TABLE AuditEntries WITH NOCHECK ADD CONSTRAINT CK_Test_Block CHECK (EntityType <> 'Area')");

        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveAsync(area));

        Assert.False(await _db.QueryAsync(db => db.Areas.AnyAsync(a => a.Id == area.Id)));
    }

    [Fact]
    public async Task Audit_entries_cannot_be_changed_or_removed()
    {
        await _db.RunAsync(async db =>
        {
            var entry = await db.AuditEntries.FirstAsync();
            entry.Source = "rewritten";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.Entry(entry).State = EntityState.Deleted;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        });

        await Assert.ThrowsAsync<SqlException>(() => _db.SqlAsync($"UPDATE AuditEntries SET Source = 'x'"));
        await Assert.ThrowsAsync<SqlException>(() => _db.SqlAsync($"DELETE FROM AuditEntries"));
    }

    [Fact]
    public async Task A_refused_attempt_is_recorded()
    {
        await _db.ServiceAsync<IAuditLog, bool>(async log =>
        {
            await log.RecordRefusedAsync("Delete", "Device", "refused-key", "No role on this family");
            return true;
        });

        var entry = Assert.Single(await _db.AuditAsync("refused-key"));
        Assert.Equal(AuditOutcome.Refused, entry.Outcome);
        Assert.Equal("Delete", entry.Action);
        Assert.Equal("tester", entry.ActorId);
        Assert.Equal("No role on this family", entry.Reason);
    }

    [Theory]
    [InlineData("Devices")]
    [InlineData("Families")]
    [InlineData("ProductTypes")]
    [InlineData("Areas")]
    [InlineData("AreaFamilies")]
    [InlineData("AccessGrants")]
    [InlineData("ApiClients")]
    [InlineData("ApiClientGrants")]
    public async Task Main_configuration_tables_keep_history_in_SQL(string table)
    {
        var temporal = await _db.QueryAsync(db => db.Database
            .SqlQuery<int>($"SELECT CAST(temporal_type AS int) AS Value FROM sys.tables WHERE name = {table}")
            .SingleAsync());

        Assert.Equal(2, temporal);
    }

    [Fact]
    public async Task An_old_value_can_be_read_back_from_history()
    {
        var device = Database.NewDevice("AUDIT0000005");
        await _db.SaveAsync(device);
        await _db.SqlAsync($"UPDATE Devices SET Name = 'New' WHERE Id = {device.Id}");

        var names = await _db.QueryAsync(db => db.Devices.TemporalAll()
            .Where(d => d.Id == device.Id).Select(d => d.Name).ToListAsync());

        Assert.Equal(["New", "Test AUDIT0000005"], names.Order());
    }
}
