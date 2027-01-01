using Microsoft.EntityFrameworkCore;

namespace RiverSentry.Assistant;

/// <summary>A question and what was answered. Kept <see cref="AssistantOptions.RetentionDays"/> days.</summary>
public sealed class Exchange
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTime AtUtc { get; set; }
    public string Question { get; set; } = "";
    public string? Answer { get; set; }
    /// <summary>The tools used, by name.</summary>
    public string Tools { get; set; } = "";
    public string Provider { get; set; } = "";
}

public enum ActionStatus
{
    Pending,
    Executing,
    Done,
    Failed,
    Cancelled,
    Expired,
    /// <summary>Sent, and no answer came back: it may or may not have happened.</summary>
    Unknown
}

public sealed class PendingAction
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public string Operation { get; set; } = "";
    public string Arguments { get; set; } = "{}";
    /// <summary>What was true when it was shown; a different answer at confirm time stops it.</summary>
    public string Fingerprint { get; set; } = "";
    /// <summary>The card as shown (AssistantActionDto).</summary>
    public string Card { get; set; } = "";
    public ActionStatus Status { get; set; }
    public string? Outcome { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}

/// <summary>The assistant's own data, in its own file. It has no connection to the platform's database.</summary>
public sealed class AssistantStore(DbContextOptions<AssistantStore> options) : DbContext(options)
{
    public DbSet<Exchange> Exchanges => Set<Exchange>();
    public DbSet<PendingAction> Actions => Set<PendingAction>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Exchange>().HasIndex(e => new { e.UserId, e.AtUtc });
        model.Entity<PendingAction>().HasIndex(a => new { a.UserId, a.CreatedAtUtc });
        model.Entity<PendingAction>().Property(a => a.Status).HasConversion<string>();
    }

    public async Task PurgeAsync(int days, CancellationToken ct)
    {
        var before = DateTime.UtcNow.AddDays(-days);
        await Exchanges.Where(e => e.AtUtc < before).ExecuteDeleteAsync(ct);
        await Actions.Where(a => a.CreatedAtUtc < before).ExecuteDeleteAsync(ct);
    }

    public async Task ForgetAsync(Guid user, CancellationToken ct)
    {
        await Exchanges.Where(e => e.UserId == user).ExecuteDeleteAsync(ct);
        await Actions.Where(a => a.UserId == user).ExecuteDeleteAsync(ct);
    }
}
