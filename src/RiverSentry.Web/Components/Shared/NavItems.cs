using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Web.Services;

namespace RiverSentry.Web.Components.Shared;

public sealed record NavItem(string Path, string Label, string Icon, bool Manage = false);

/// <param name="Words">Other words people look for it by.</param>
public sealed record NavModule(string Path, string Label, string Icon, string Words, Func<MeDto?, bool> Shows);

/// <param name="RailLabel">A shorter name for the narrow rail, where the full one is too wide.</param>
public sealed record NavApp(string Key, string Label, string Icon, IReadOnlyList<NavModule> Modules, string? RailLabel = null);

/// <summary>Only destinations the person may use are listed.</summary>
public static class NavItems
{
    /// <summary>Modules whose list, for River Sentry administrators, is the data table of the same name.</summary>
    private static readonly HashSet<string> ListTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "api-clients", "areas", "audit", "device-types", "families", "users"
    };

    private static bool Anyone(MeDto? me) => true;
    private static bool SignedIn(MeDto? me) => me is not null;
    private static bool PlatformAdmin(MeDto? me) => me?.IsPlatformAdmin == true;
    private static bool Staff(MeDto? me) => me is { IsPlatformAdmin: true } or { IsPlatformTechnician: true };

    /// <summary>
    /// The website's applications and their modules, in the order shown. Moving a module, renaming it or adding a
    /// search word is done here. Icons are file names in Icons/tabler.
    /// </summary>
    private static readonly NavApp[] All =
    [
        new("monitoring", "Monitoring", "activity-heartbeat",
        [
            new("", "Overview", "layout-dashboard", "home dashboard summary start monitor live status central wall screen command centre river map", Anyone),
            new("map", "Map", "map-2", "where geography towers on a map", Anyone),
            new("river-map", "River map", "ripple", "who sets off whom downstream upstream connections", Staff),
            new("alerts", "Alarms", "alert-triangle", "alerts flood warning high water siren drill sounds", Anyone),
            new("events", "Event history", "history", "log past events timeline incidents", SignedIn)
        ]),
        new("towers", "Towers", "broadcast",
        [
            new("towers", "Towers", "antenna", "devices units sirens list", Anyone),
            new("families", "Families", "users-group", "groups mesh households", Session.SeesFamilies),
            new("locations", "Locations", "map-pin", "places rivers sites addresses", Anyone),
            new("areas", "Areas", "polygon", "regions zones county", Session.SeesAreas),
            new("triggers", "Trigger towers", "arrows-split", "set off other families cross-family warning", SignedIn),
            new("maintenance", "Maintenance", "tool", "service repair battery visits work", Anyone),
            new("towers/register", "Register tower", "circle-plus", "add new tower commission install", PlatformAdmin),
            new("device-types", "Device types", "devices", "models product types hardware", PlatformAdmin)
        ]),
        new("control", "Control", "adjustments-horizontal",
        [
            new("remote", "Remote controls", "device-remote", "disable enable silence alarm off command", PlatformAdmin),
            new("tower-keys", "Tower keys", "key", "security identity secrets encryption upload", Staff),
            new("phone-credentials", "Phone certificates", "certificate", "mobile credentials app access bluetooth", PlatformAdmin)
        ]),
        new("notifications", "Notifications", "bell",
        [
            new("notifications", "Notifications", "inbox", "inbox messages email text sms settings", SignedIn),
            new("following", "Following", "star", "watch subscribe follow list favourites", SignedIn),
            new("report", "Report or suggest", "message-report", "problem bug error improvement idea feedback", SignedIn)
        ]),
        new("administration", "Administration", "shield-lock",
        [
            new("issues", "Issues", "bug", "errors faults problems suggestions reports failures logging", PlatformAdmin),
            new("users", "Users & access", "user-cog", "people accounts roles permissions grants invite", Session.ManagesUsers),
            new("api-clients", "Licensed clients", "building", "licensed api third party integrations webhooks keys", PlatformAdmin),
            new("audit", "Audit log", "list-check", "history changes who did what", PlatformAdmin),
            new("admin", "Data tables", "table", "grid edit records maintain database", PlatformAdmin)
        ], RailLabel: "Admin")
    ];

    /// <summary>The applications the person has something in, each with only the modules they may open.</summary>
    public static IReadOnlyList<NavApp> Apps(MeDto? me) => All
        .Select(a => a with { Modules = a.Modules.Where(m => m.Shows(me)).ToList() })
        .Where(a => a.Modules.Count > 0).ToList();

    /// <summary>The module the address belongs to, or null (the account page and the like).</summary>
    public static NavModule? Current(string relative)
    {
        var path = relative.Split('?', '#')[0].TrimEnd('/');
        // A data table that replaced a module's own list still belongs to that module.
        if (path.Split('/') is ["admin", var table] && ListTables.Contains(table)) path = table;
        var first = path.Split('/')[0] switch
        {
            "devices" or "device" => "towers",
            "monitor" => "",
            "alarms" => "alerts",
            var other => other
        };
        var modules = All.SelectMany(a => a.Modules).ToList();
        return modules.FirstOrDefault(m => m.Path == path) ?? modules.FirstOrDefault(m => m.Path == first);
    }

    /// <summary>Whether every word typed is in the module's name, application or search words.</summary>
    public static bool Matches(NavApp app, NavModule module, string query) =>
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(w => $"{module.Label} {app.Label} {module.Words}".Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Modules whose name, application or search words contain every word typed; names that start with it first.
    /// </summary>
    public static IReadOnlyList<(NavApp App, NavModule Module)> Search(IReadOnlyList<NavApp> apps, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var all = apps.SelectMany(a => a.Modules.Select(m => (App: a, Module: m)));
        return all
            .Where(x => Matches(x.App, x.Module, query))
            .OrderBy(x => words.Length == 0 || x.Module.Label.StartsWith(query.Trim(), StringComparison.OrdinalIgnoreCase) ? 0
                : words.All(w => x.Module.Label.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 2)
            .ToList();
    }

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
        if (me?.IsPlatformAdmin == true) items.Add(new("issues", "Issues", "fault", true));
        if (me is not null) items.Add(new("report", "Report or suggest", "plus", true));
        items.Add(new("account", "Account", "user", true));
        return items;
    }

    /// <summary>Whether <paramref name="relative"/> (the address without the site) belongs under this item.</summary>
    public static bool IsCurrent(NavItem item, string relative)
    {
        var path = relative.Split('?', '#')[0].TrimEnd('/');
        if (path.Split('/') is ["admin", var table] && ListTables.Contains(table)) path = table;
        var first = path.Split('/')[0];
        return item.Path switch
        {
            "towers" => first is "towers" or "devices" or "device",
            "alerts" => first is "alerts" or "alarms",
            "" => first is "" or "monitor",
            _ => first == item.Path
        };
    }
}
