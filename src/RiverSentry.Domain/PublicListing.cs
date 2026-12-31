using System.Linq.Expressions;
using RiverSentry.Domain.Entities;

namespace RiverSentry.Domain;

/// <summary>
/// Which towers anonymous callers may see. The visibility setting must allow it, and a tower of a model that
/// reports must also have been registered, or have been listed before registration was required.
/// </summary>
/// <param name="grandfatherCutoffUtc">
/// From this time the earlier towers need registration too. Unset: they stay listed.
/// </param>
public sealed class PublicListing(DateTime? grandfatherCutoffUtc = null)
{
    public const string CutoffSetting = "PublicListing:GrandfatherCutoffUtc";

    private bool Honoured => grandfatherCutoffUtc is not { } cutoff || DateTime.UtcNow < cutoff;

    /// <summary>Registered, or in no need of it, whether or not it is public. Needs ProductType loaded.</summary>
    public bool Registered(Device d) =>
        d.ProductType?.ReportsState == false || d.RegisteredAt != null || d.GrandfatheredAt != null && Honoured;

    /// <summary>Needs ProductType loaded.</summary>
    public bool Lists(Device d) => !d.IsSimulated && d.IsPubliclyVisible && Registered(d);

    /// <summary>Towers still to be registered; simulated ones never are and are left out. For signed-in views.</summary>
    public Expression<Func<Device, bool>> Unregistered
    {
        get
        {
            var honoured = Honoured;
            return d => !d.IsSimulated && d.ProductType.ReportsState != false && d.RegisteredAt == null
                && (d.GrandfatheredAt == null || !honoured);
        }
    }

    /// <summary>The same rule for a database query.</summary>
    public Expression<Func<Device, bool>> Listed
    {
        get
        {
            var honoured = Honoured;
            return d => !d.IsSimulated && (d.PublicVisibility ?? d.ProductType.IsPublicByDefault)
                && (d.ProductType.ReportsState == false || d.RegisteredAt != null
                    || d.GrandfatheredAt != null && honoured);
        }
    }
}
