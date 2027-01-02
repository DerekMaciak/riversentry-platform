using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Diagnostics;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Issues;

/// <summary>Groups errors into issues, reopens fixed ones and tells administrators of serious ones.</summary>
public sealed class IssueStore(RiverSentryDbContext db)
{
    /// <summary>AdminNotice kinds; the notice's tower fields hold the issue's id and title.</summary>
    public const string NewNotice = "issueNew";
    public const string ReopenedNotice = "issueReopened";

    public const int MaxIssues = 5000;
    public const int KeptOccurrences = 20;

    public async Task RecordAsync(IReadOnlyList<ErrorItemDto> errors, CancellationToken ct)
    {
        foreach (var error in errors)
        {
            var clean = Clean(error);
            try
            {
                await RecordOneAsync(clean, ct);
            }
            catch (DbUpdateException)
            {
                // Another instance made the same issue at once: count it there.
                db.ChangeTracker.Clear();
                await RecordOneAsync(clean, ct);
            }

            db.ChangeTracker.Clear();
        }
    }

    // Scrubbed again here: what arrives from outside this process is not trusted to have been.
    private static ErrorItemDto Clean(ErrorItemDto e)
    {
        var now = DateTime.UtcNow;
        var last = e.LastAt > now || e.LastAt < now.AddDays(-7) ? now : e.LastAt;
        return new ErrorItemDto(
            Name(e.App, 30), Name(e.ExceptionType, 100), Scrubber.Text(e.Message), Scrubber.Stack(e.Stack),
            Scrubber.Path(e.Operation), Name(e.Version, 50), ErrorReference.Clean(e.Reference) ?? "",
            Math.Clamp(e.Count, 1, 100_000), e.FirstAt > last || e.FirstAt < now.AddDays(-7) ? last : e.FirstAt, last);
    }

    private static string Name(string? value, int max)
    {
        var kept = new string((value ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+' or '`').ToArray());
        return kept.Length > max ? kept[..max] : kept;
    }

    private async Task RecordOneAsync(ErrorItemDto error, CancellationToken ct)
    {
        var print = Classifier.Fingerprint(error.App, error.ExceptionType, error.Operation, error.Message, error.Stack);
        var issue = await db.Issues.SingleOrDefaultAsync(i => i.Fingerprint == print, ct);
        var notice = (string?)null;
        if (issue is null)
        {
            if (await db.Issues.CountAsync(ct) >= MaxIssues) return;
            issue = new Issue
            {
                Id = Guid.CreateVersion7(), Fingerprint = print, App = error.App, Status = IssueStatus.New,
                Severity = Classifier.Severity(error.ExceptionType, error.Operation, error.Message, error.Stack),
                ExceptionType = error.ExceptionType, Message = error.Message, Operation = error.Operation,
                Stack = string.IsNullOrEmpty(error.Stack) ? null : error.Stack,
                FirstSeenAt = error.FirstAt, FirstVersion = error.Version
            };
            db.Issues.Add(issue);
            db.IssueEntries.Add(Entry(issue.Id, IssueEntry.Created, $"First seen in version {error.Version}."));
            notice = NewNotice;
        }
        else if (issue.Status == IssueStatus.Fixed)
        {
            issue.Status = IssueStatus.New;
            db.IssueEntries.Add(Entry(issue.Id, IssueEntry.Reopened, $"Happened again in version {error.Version}."));
            notice = ReopenedNotice;
        }

        issue.Count += error.Count;
        issue.LastSeenAt = error.LastAt > issue.LastSeenAt ? error.LastAt : issue.LastSeenAt;
        issue.LastVersion = error.Version;
        db.IssueOccurrences.Add(new IssueOccurrence
        {
            Id = Guid.CreateVersion7(), IssueId = issue.Id, At = error.LastAt, Reference = error.Reference,
            Version = error.Version
        });

        if (notice is not null && issue.Severity != IssueSeverity.Normal)
        {
            var title = $"{issue.App}: {issue.ExceptionType} in {issue.Operation}";
            db.AdminNotices.Add(new AdminNotice
            {
                Id = Guid.CreateVersion7(), At = DateTime.UtcNow, Kind = notice, DeviceId = issue.Id,
                TowerName = title.Length > 200 ? title[..200] : title, Reason = issue.Severity.ToString()
            });
        }

        await db.SaveChangesAsync(ct);

        var old = await db.IssueOccurrences.Where(o => o.IssueId == issue.Id)
            .OrderByDescending(o => o.At).ThenByDescending(o => o.Id).Skip(KeptOccurrences).ToListAsync(ct);
        if (old.Count == 0) return;
        db.IssueOccurrences.RemoveRange(old);
        await db.SaveChangesAsync(ct);
    }

    private static IssueEntry Entry(Guid issue, string kind, string text) => new()
    {
        Id = Guid.CreateVersion7(), IssueId = issue, At = DateTime.UtcNow, Kind = kind, Text = text
    };
}

/// <summary>The API's own errors go straight to its database.</summary>
public sealed class DatabaseErrorSink(IServiceScopeFactory scopes) : IErrorSink
{
    public async Task SendAsync(IReadOnlyList<ErrorItemDto> errors, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IssueStore>().RecordAsync(errors, ct);
    }
}
