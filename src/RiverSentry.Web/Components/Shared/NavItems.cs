using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Web.Services;

namespace RiverSentry.Web.Components.Shared;

public sealed record NavItem(string Path, string Label, string Icon, bool Manage = false);

/// <summary>Only destinations the person may use are listed.</summary>
public static class NavItems
{
    public static IReadOnlyList<NavItem> For(MeDto? me)
    {
        var items = new List<NavItem>
        {
            new("", "Overview", "home"),
            new("monitor", "Monitor", "monitor"),
            new("towers", "Towers", "tower"),
            new("map", "Map", "map"),
            new("alerts", "Alarms", "bell"),
            new("locations", "Locations", "pin")
        };
        if (me is not null)
        {
            items.Add(new("events", "Event history", "log"));
            items.Add(new("notifications", "Notifications", "bell"));
            items.Add(new("following", "Following", "star"));
        }
        if (Session.SeesAreas(me)) items.Add(new("areas", "Areas", "area", true));
        if (Session.SeesFamilies(me)) items.Add(new("families", "Families", "family", true));
        if (me is not null) items.Add(new("triggers", "Trigger towers", "tower", true));
        items.Add(new("maintenance", "Maintenance", "wrench", true));
        if (Session.ManagesUsers(me)) items.Add(new("users", "Users & access", "users", true));
        if (me is { IsPlatformAdmin: true } or { IsPlatformTechnician: true })
            items.Add(new("tower-keys", "Tower keys", "key", true));
        if (me?.IsPlatformAdmin == true)
        {
            items.Add(new("admin", "Data tables", "types", true));
            items.Add(new("remote", "Remote controls", "tower", true));
            items.Add(new("device-types", "Device types", "types", true));
            items.Add(new("phone-credentials", "Phone certificates", "key", true));
            items.Add(new("api-clients", "Licensed API", "key", true));
            items.Add(new("audit", "Audit log", "log", true));
        }
        items.Add(new("account", "Account", "user", true));
        return items;
    }

    /// <summary>Whether <paramref name="relative"/> (the address without the site) belongs under this item.</summary>
    public static bool IsCurrent(NavItem item, string relative)
    {
        var path = relative.Split('?', '#')[0].TrimEnd('/');
        var first = path.Split('/')[0];
        return item.Path switch
        {
            "towers" => first is "towers" or "devices" or "device",
            "alerts" => first is "alerts" or "alarms",
            _ => first == item.Path
        };
    }
}
