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

    /// <summary>Needs ProductType loaded.</summary>
    public bool Lists(Device d) => d.IsPubliclyVisible
        && (d.ProductType?.ReportsState == false || d.RegisteredAt != null || d.GrandfatheredAt != null && Honoured);

    /// <summary>The same rule for a database query.</summary>
    public Expression<Func<Device, bool>> Listed
    {
        get
        {
            var honoured = Honoured;
            return d => (d.PublicVisibility ?? d.ProductType.IsPublicByDefault)
                && (d.ProductType.ReportsState == false || d.RegisteredAt != null
                    || d.GrandfatheredAt != null && honoured);
        }
    }
}
