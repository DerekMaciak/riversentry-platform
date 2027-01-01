using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;

namespace RiverSentry.Web.Services;

/// <summary>One family being warned: when its first tower started, and when each of its towers did.</summary>
public sealed record FamilyWarning(
    Guid IncidentId, string Family, DateTime At, IReadOnlyList<(Guid Tower, DateTime At)> Towers, string Cause);

/// <summary>
/// Alarms that belong together, family by family in the order they were warned. Real, drill and demo are never
/// put in the same one.
/// </summary>
public sealed record FloodEvent(
    string Key, bool Demo, bool Drill, bool Active, DateTime Start, DateTime End, IReadOnlyList<FamilyWarning> Warnings)
{
    public bool Real => !Demo && !Drill;

    /// <summary>The moments something was warned, in order: the steps of a replay.</summary>
    public IReadOnlyList<DateTime> Moments { get; } = Warnings.SelectMany(w => w.Towers.Select(t => t.At))
        .Concat(Warnings.Select(w => w.At)).Select(Second).Distinct().Order().ToList();

    public IReadOnlySet<Guid> WarnedBy(DateTime at) =>
        Warnings.SelectMany(w => w.Towers).Where(t => Second(t.At) <= at).Select(t => t.Tower).ToHashSet();

    public static DateTime Second(DateTime at) => new(at.Ticks - at.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);

    /// <summary>A new event starts when nothing of the last one was on for this long.</summary>
    private static readonly TimeSpan Apart = TimeSpan.FromHours(3);

    /// <summary>Active ones first, real before drill before demo, then the newest.</summary>
    public static IReadOnlyList<FloodEvent> From(IEnumerable<IncidentDto> incidents)
    {
        var events = new List<FloodEvent>();
        var kinds = incidents.Where(i => i.Towers.Count > 0)
            .GroupBy(i => (Demo: i.Towers.All(t => DemoData.IsDemo(t.TowerId)), i.Drill));
        foreach (var kind in kinds)
        {
            var group = new List<IncidentDto>();
            var until = DateTime.MinValue;
            foreach (var incident in kind.OrderBy(i => i.StartedAt))
            {
                if (group.Count > 0 && incident.StartedAt - until > Apart)
                {
                    events.Add(Make(kind.Key.Demo, kind.Key.Drill, group));
                    group = [];
                }
                group.Add(incident);
                var end = incident.Active ? DateTime.MaxValue : incident.EndedAt ?? incident.StartedAt;
                if (end > until) until = end;
            }
            events.Add(Make(kind.Key.Demo, kind.Key.Drill, group));
        }

        return events.OrderByDescending(e => e.Active).ThenBy(e => e.Demo).ThenBy(e => e.Drill)
            .ThenByDescending(e => e.Start).ToList();
    }

    private static FloodEvent Make(bool demo, bool drill, List<IncidentDto> incidents)
    {
        var warnings = incidents.Select(i =>
        {
            var towers = i.Towers.Select(t => (t.TowerId, At: Utc(t.StartedAt ?? t.ReceivedAt))).ToList();
            return new FamilyWarning(i.Id, i.FamilyName ?? i.Towers[0].Name, Utc(i.StartedAt), towers, i.Cause);
        }).OrderBy(w => w.At).ThenBy(w => w.Family, TowerView.ByName).ToList();
        var start = warnings[0].At;
        var last = warnings.SelectMany(w => w.Towers).Select(t => t.At).DefaultIfEmpty(start).Max();
        return new FloodEvent($"{(demo ? "demo" : drill ? "drill" : "real")}-{warnings[0].IncidentId}",
            demo, drill, incidents.Any(i => i.Active), start, last, warnings);
    }

    private static DateTime Utc(DateTime at) => ReportedState.AsUtc(at);
}
