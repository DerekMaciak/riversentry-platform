using System.Globalization;
using RiverSentry.Domain;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Mobile.Core;

/// <summary>
/// Whether what the app's own map shows is current. Old data is never shown as current, and an alarm
/// never disappears because it is old (docs/ux/design.md, section 1).
/// </summary>
public sealed class TowerFeed
{
    /// <summary>The map reads every 30 seconds; three missed reads and it is no longer current.</summary>
    public static readonly TimeSpan CurrentFor = TimeSpan.FromSeconds(100);

    public DateTime? LastReadUtc { get; private set; }
    public bool LastReadFailed { get; private set; }

    public void Succeeded(DateTime nowUtc) => (LastReadUtc, LastReadFailed) = (nowUtc, false);

    public void Failed() => LastReadFailed = true;

    public bool IsCurrent(DateTime nowUtc) => LastReadUtc is { } at && nowUtc - at <= CurrentFor;

    /// <summary>
    /// The state a pin may show. A tower with no software never reports, so it has no report to age:
    /// what the server says of it stands for as long as the server is being read.
    /// </summary>
    public DeviceState Shown(DeviceState state, DateTime? reportedAtUtc, DateTime nowUtc, bool reports = true)
    {
        if (ReportedState.IsAlarm(state)) return state;
        if (!IsCurrent(nowUtc)) return DeviceState.Unknown;
        return reports ? ReportedState.Shown(state, reportedAtUtc, nowUtc) : state;
    }

    /// <summary>What the line over the map says. Never that everything is well.</summary>
    public FeedLine Describe(DateTime nowUtc, TimeSpan waiting, bool online, Func<DateTime, string> localTime)
    {
        if (LastReadUtc is not { } at)
        {
            if (!online) return new("No internet connection. Tower status is not known.", true);
            if (LastReadFailed)
                return new("Could not load tower status. This does not mean there are no alarms.", true);
            return new(waiting < ServerWait.SaysSlowAfter
                ? "Loading tower status… Status is not known yet."
                : "Still waiting for the server. It can take a few minutes. Status is not known yet.", false);
        }

        if (!IsCurrent(nowUtc) || LastReadFailed || !online)
            return new($"Not updating since {localTime(at)}. Alarms may be missing.", true);

        return new($"Updated {localTime(at)}", false);
    }
}

public sealed record FeedLine(string Text, bool Failing);

/// <summary>How long a person is left looking at "loading" before the app explains.</summary>
public static class ServerWait
{
    public static readonly TimeSpan SaysSlowAfter = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(5);

    public static string Message(bool online, TimeSpan waiting)
    {
        if (!online) return "No internet connection. Nothing shown here is current.";
        if (waiting < SaysSlowAfter) return "Loading…";
        var time = waiting.TotalMinutes < 1
            ? $"{(int)waiting.TotalSeconds} seconds"
            : $"{(int)waiting.TotalMinutes} min {waiting.Seconds} s";
        return string.Create(CultureInfo.InvariantCulture,
            $"Waiting for the server ({time}). It can take a few minutes to start. Tower status is not known.");
    }
}

/// <summary>When the web views need a new signed-in session from the app.</summary>
public static class WebSessionRule
{
    public static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(5);

    public static bool NeedsHandOff(bool signedIn, DateTimeOffset? webSessionEnds, DateTimeOffset now) =>
        signedIn && (webSessionEnds is not { } ends || ends - now <= RenewBefore);
}
