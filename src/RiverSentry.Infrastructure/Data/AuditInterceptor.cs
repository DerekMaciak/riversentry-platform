using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Infrastructure.Data;

/// <summary>
/// Adds an audit entry for every change to the same SaveChanges, so both are written in one
/// transaction or neither is. Bulk ExecuteUpdate/ExecuteDelete and raw SQL bypass this; the
/// temporal tables still keep the old rows.
/// </summary>
internal sealed class AuditInterceptor : SaveChangesInterceptor
{
    public static readonly AuditInterceptor Instance = new();

    public const string Redacted = "[not recorded]";

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Telemetry: too frequent to audit, and not a decision anyone made.
    private static readonly HashSet<string> Telemetry =
    [
        $"{nameof(Device)}.{nameof(Device.LastStatusAt)}",
        $"{nameof(Device)}.{nameof(Device.LastCommunicationCheckAt)}",
        $"{nameof(Device)}.{nameof(Device.WifiRssi)}",
        $"{nameof(Device)}.{nameof(Device.UpdatedAt)}",
        $"{nameof(AppUser)}.{nameof(AppUser.LastLoginAt)}",
        $"{nameof(Device)}.{nameof(Device.LastIngestAt)}",
        $"{nameof(TowerKey)}.{nameof(TowerKey.LastUsedAt)}",
        $"{nameof(ApiClientKey)}.{nameof(ApiClientKey.LastUsedAt)}",
        // Delivery bookkeeping; disabling and enabling a webhook are audited.
        $"{nameof(Webhook)}.{nameof(Webhook.ConsecutiveFailures)}",
        $"{nameof(Webhook)}.{nameof(Webhook.QueuedUpTo)}",
        $"{nameof(Webhook)}.{nameof(Webhook.Version)}"
    ];

    /// <summary>Secrets are never written; nor is account data, which must be erasable.</summary>
    internal static bool IsRedacted(Type entity, string property) =>
        property.Contains("Hash", StringComparison.OrdinalIgnoreCase)
        || property.Contains("Secret", StringComparison.OrdinalIgnoreCase)
        || property.Contains("Password", StringComparison.OrdinalIgnoreCase)
        || property.Contains("Token", StringComparison.OrdinalIgnoreCase)
        || property.Contains("ApiKey", StringComparison.OrdinalIgnoreCase)
        || property == nameof(DeviceRegistration.PushHandle)
        // A person's own words, which must be erasable.
        || (entity == typeof(UserReport)
            && property is nameof(UserReport.Text) or nameof(UserReport.Reply) or nameof(UserReport.Page))
        || (entity == typeof(PhoneCredential)
            && property is nameof(PhoneCredential.DeviceName) or nameof(PhoneCredential.Attestation))
        || (entity == typeof(AppUser)
            && property is nameof(AppUser.Email) or nameof(AppUser.DisplayName) or nameof(AppUser.ExternalId));

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is RiverSentryDbContext db)
        {
            var stored = Changes(db).ToDictionary(e => e, e => e.State == EntityState.Added ? null : e.GetDatabaseValues());
            Record(db, stored);
        }
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is RiverSentryDbContext db)
        {
            var stored = new Dictionary<EntityEntry, PropertyValues?>();
            var changes = Changes(db);
            var towers = await StoredTowersAsync(db, changes, cancellationToken);
            foreach (var entry in changes)
                stored[entry] = entry.State == EntityState.Added ? null
                    : entry.Entity is Device device && towers is not null ? towers.GetValueOrDefault(device.Id)
                    : await entry.GetDatabaseValuesAsync(cancellationToken);
            Record(db, stored);
        }
        return result;
    }

    /// <summary>
    /// What is stored of the towers about to change, in one read: hundreds can change at once, and one read for
    /// each takes minutes on the small database. Null when there is at most one, which is read as any other row.
    /// </summary>
    private static async Task<Dictionary<Guid, PropertyValues>?> StoredTowersAsync(
        RiverSentryDbContext db, List<EntityEntry> changes, CancellationToken ct)
    {
        var entries = changes.Where(e => e.Entity is Device && e.State != EntityState.Added).ToList();
        if (entries.Count < 2) return null;

        var ids = entries.Select(e => ((Device)e.Entity).Id).ToList();
        var rows = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        var stored = new Dictionary<Guid, PropertyValues>();
        foreach (var entry in entries)
        {
            var id = ((Device)entry.Entity).Id;
            if (!rows.TryGetValue(id, out var row)) continue;
            var values = entry.CurrentValues.Clone();
            values.SetValues(row);
            stored[id] = values;
        }
        return stored;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        (eventData.Context as RiverSentryDbContext)?.PendingAudit.Clear();
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        (eventData.Context as RiverSentryDbContext)?.PendingAudit.Clear();
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Discard(eventData.Context);

    public override Task SaveChangesFailedAsync(
        DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Discard(eventData.Context);
        return Task.CompletedTask;
    }

    // Entries for a save that failed must not ride along with the next one.
    private static void Discard(DbContext? context)
    {
        if (context is not RiverSentryDbContext db) return;
        foreach (var entry in db.PendingAudit) db.Entry(entry).State = EntityState.Detached;
        db.PendingAudit.Clear();
    }

    private static List<EntityEntry> Changes(RiverSentryDbContext db)
    {
        db.ChangeTracker.DetectChanges();
        var entries = db.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        if (entries.Any(e => e.Entity is AuditEntry && e.State != EntityState.Added))
            throw new InvalidOperationException("The audit log is append-only.");

        // What towers measured and recorded is kept in its own tables, which are the history.
        return entries.Where(e => e.Entity is not (AuditEntry or SeedBaseline or DeviceStatus or TowerEvent
            or TowerLog or TowerReport or Incident or IncidentTower or TowerPhone or LicensedEvent
            or WebhookDelivery or UserNotification or TowerWatch or TowerHistory
            or RemoteTowerState or RemoteEvent
            // Errors counted by the system; what people do to an issue is in its own history.
            or Issue or IssueOccurrence or IssueEntry)
            // Nothing of a row with only telemetry changed is written down, so it is not read back either:
            // one read for each of hundreds of towers heard from would be hundreds of round trips.
            && !(e.State == EntityState.Modified && e.Properties.All(p =>
                !p.IsModified || Telemetry.Contains($"{e.Metadata.ClrType.Name}.{p.Metadata.Name}")))).ToList();
    }

    private static void Record(RiverSentryDbContext db, Dictionary<EntityEntry, PropertyValues?> changes)
    {
        var actor = db.CurrentActor;
        var now = DateTime.UtcNow;

        foreach (var (entry, stored) in changes)
        {
            var type = entry.Metadata.ClrType;
            var before = new Dictionary<string, object?>();
            var after = new Dictionary<string, object?>();
            var state = entry.State;
            var seedFieldChanged = false;

            // A row that is already gone: the save itself will report that.
            if (state != EntityState.Added && stored is null) continue;

            foreach (var property in entry.Properties)
            {
                var name = property.Metadata.Name;
                if (name is "PeriodStart" or "PeriodEnd") continue;

                if (state == EntityState.Modified)
                {
                    if (!property.IsModified || Telemetry.Contains($"{type.Name}.{name}")) continue;
                    if (property.Metadata.GetValueComparer().Equals(stored![property.Metadata], property.CurrentValue))
                        continue;
                    seedFieldChanged |= SeedFields.For(type).Contains(name);
                }

                var redacted = IsRedacted(type, name);
                if (state != EntityState.Added)
                    before[name] = Shown(stored![property.Metadata], redacted);
                if (state != EntityState.Deleted)
                    after[name] = property.IsTemporary ? "(assigned on save)" : Shown(property.CurrentValue, redacted);
            }

            if (state == EntityState.Modified && after.Count == 0) continue;

            // Any change to seeded fields that did not come from seeding is somebody's decision.
            if (seedFieldChanged && actor.Type is not (ActorType.Seed or ActorType.Tower)
                && entry.Metadata.FindProperty(nameof(Device.ManuallyEditedAt)) is not null)
            {
                var marker = entry.Property(nameof(Device.ManuallyEditedAt));
                if (marker.CurrentValue is null)
                {
                    marker.CurrentValue = now;
                    before[nameof(Device.ManuallyEditedAt)] = null;
                    after[nameof(Device.ManuallyEditedAt)] = now;
                }
            }

            var audit = new AuditEntry
            {
                Id = Guid.CreateVersion7(),
                OccurredAtUtc = now,
                ActorType = actor.Type,
                ActorId = actor.Id,
                Source = actor.Source,
                Action = state switch
                {
                    EntityState.Added => "Created",
                    EntityState.Deleted => "Deleted",
                    _ => "Updated"
                },
                Outcome = AuditOutcome.Succeeded,
                EntityType = type.Name,
                EntityKey = KeyOf(entry),
                OldValues = before.Count == 0 ? null : JsonSerializer.Serialize(before, Json),
                NewValues = after.Count == 0 ? null : JsonSerializer.Serialize(after, Json)
            };
            db.AuditEntries.Add(audit);
            db.PendingAudit.Add(audit);
        }
    }

    private static object? Shown(object? value, bool redacted) => redacted && value is not null ? Redacted : value;

    private static string KeyOf(EntityEntry entry)
    {
        // Product type numbers are assigned by the database, after this runs; the code identifies them.
        if (entry.Entity is ProductType type) return type.Code;

        return string.Join(",", entry.Metadata.FindPrimaryKey()!.Properties
            .Select(p => entry.Property(p.Name))
            .Select(p => p.IsTemporary ? "(new)" : p.CurrentValue?.ToString()));
    }
}
