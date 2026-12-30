using RiverSentry.Domain.Entities;

namespace RiverSentry.Api.Notifications;

/// <summary>
/// A way of reaching a person outside the app. The inbox is the stored notification itself and needs none.
/// None is registered today: push needs Apple and Google credentials and a store release, email needs a sender.
/// A channel added here should keep its own outbox and retry before anyone relies on it.
/// </summary>
public interface INotificationChannel
{
    /// <summary>"push" or "email".</summary>
    string Key { get; }

    Task SendAsync(AppUser user, UserNotification notification, CancellationToken ct);
}

/// <summary>
/// Who may follow. Everyone signed in, today: plans and payment are not decided, and this is where they will go.
/// </summary>
public sealed class FollowEntitlements
{
    /// <summary>Why this person may not add a follow; null when they may.</summary>
    public Task<string?> RefusalAsync(Guid userId, CancellationToken ct) => Task.FromResult<string?>(null);
}

/// <summary>Wakes the worker when something may have changed.</summary>
public sealed class NotificationSignal
{
    private readonly SemaphoreSlim _wake = new(0, 1);

    public void Nudge()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    public Task WaitAsync(TimeSpan atMost, CancellationToken ct) => _wake.WaitAsync(atMost, ct);
}
