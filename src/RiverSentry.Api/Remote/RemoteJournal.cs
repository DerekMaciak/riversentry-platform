using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Remote;

/// <summary>
/// Writes what happened to a tower's history and tells every River Sentry administrator and the family's
/// owners, whatever they follow. Nothing is saved here: the caller saves it with the change it is about.
/// </summary>
public sealed class RemoteJournal(RiverSentryDbContext db)
{
    public void Note(Device tower, string what, string? detail = null, Guid? command = null, Guid? by = null) =>
        db.RemoteEvents.Add(new RemoteEvent
        {
            Id = Guid.CreateVersion7(), DeviceId = tower.Id, CommandId = command, At = DateTime.UtcNow,
            What = Fit(what, 200), Detail = detail is null ? null : Fit(detail, 600), ByUserId = by
        });

    public async Task TellAsync(
        Device tower, NotificationKind kind, string title, string body, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var family = tower.FamilyId;
        var admins = await db.Users.Where(u => u.IsPlatformAdmin).Select(u => u.Id).ToListAsync(ct);
        var owners = family is null ? [] : await db.AccessGrants
            .Where(g => g.RevokedAt == null && g.Role == AccessRole.Owner
                && (g.FamilyId == family
                    || g.AreaId != null && db.AreaFamilies.Any(l => l.AreaId == g.AreaId && l.FamilyId == family)))
            .Select(g => g.UserId).ToListAsync(ct);

        db.UserNotifications.AddRange(admins.Union(owners).Select(user => new UserNotification
        {
            Id = Guid.CreateVersion7(), UserId = user, DeviceId = tower.Id, Kind = kind,
            Title = Fit(title, 300), Body = Fit(body, 600), OccurredAt = now, CreatedAt = now,
            DedupKey = $"r:{Guid.CreateVersion7():N}"
        }));
    }

    public async Task NoteAndTellAsync(
        Device tower, NotificationKind kind, string what, string detail, CancellationToken ct,
        Guid? command = null, Guid? by = null)
    {
        Note(tower, what, detail, command, by);
        await TellAsync(tower, kind, $"{what}: {tower.Name}", detail, ct);
    }

    private static string Fit(string text, int length) => text.Length <= length ? text : text[..length];

    public static string ActionWords(RemoteAction action, int stage = 1) => action switch
    {
        RemoteAction.AlarmOff => "Alarm off",
        RemoteAction.Disable => "Disable",
        RemoteAction.Permanent => stage == 2 ? "Permanent disable (signed part)" : "Permanent disable (first 72 hours)",
        RemoteAction.Enable => "Enable",
        _ => "Command"
    };

    public static string RefusalWords(RemoteResult result) => result switch
    {
        RemoteResult.OldNumber => "a newer command had already been used",
        RemoteResult.WrongKey => "it was made for another tower key",
        RemoteResult.Limit => "the tower's own limit is used up (72 hours of disable in 7 days, or 3 silences in 24 hours); it is unchanged",
        RemoteResult.CannotSave => "the tower could not save it, so it did not disable",
        RemoteResult.NotInThatIncident => "it is not in that alarm",
        RemoteResult.Invalid => "the tower did not accept the command",
        RemoteResult.AlreadyPermanent => "it is already permanently disabled",
        _ => $"result {(byte)result}"
    };
}
