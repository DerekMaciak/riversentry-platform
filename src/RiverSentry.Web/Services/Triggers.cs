using RiverSentry.Contracts.DTOs.V1;

namespace RiverSentry.Web.Services;

public static class Triggers
{
    /// <summary>
    /// Null when nobody is signed in: then nothing is said either way. A failed read fails the page, so that
    /// "triggers no other family" is never said without having looked.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, TriggerTowerDto>?> TriggersAsync(
        this PlatformApi api, Session session) =>
        !await session.IsSignedInAsync() ? null
            : (await api.GetAsync<TriggersDto>("api/v1/follow-lists/triggers")).Towers.ToDictionary(t => t.TowerId);

    public static string Badge(TriggerTowerDto t) =>
        t.Followers.Count == 1 ? "Triggers 1 family" : $"Triggers {t.Followers.Count} families";

    public static string SetsOff(TriggerTowerDto t) => string.Join(", ",
        t.Followers.Select(f => f.OnSiteOnly ? $"{f.FamilyName} (set on site, not on the platform's list)" : f.FamilyName));
}
