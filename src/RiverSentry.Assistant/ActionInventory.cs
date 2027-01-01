namespace RiverSentry.Assistant;

/// <summary>
/// Every request of the platform API that changes something, and how the assistant stands on it: the tool that
/// prepares it, or why there is none. A test fails when the API gains one that is not listed here.
/// docs/assistant-design.md.
/// </summary>
public static class ActionInventory
{
    private const string Secret = "Not covered: answers with a secret that is shown once, which must not pass through a conversation.";
    private const string Later = "Not covered yet.";
    private const string Forms = "Not covered yet: a long form; use its page.";
    private const string Device = "Not a person's action: towers and phones carrying for them.";
    private const string Legacy = "Not covered: the older API for the released app and maintenance tools, with no button on the website.";

    public static readonly IReadOnlyDictionary<string, string> Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["PATCH api/v1/towers/{id}"] = "edit_tower",
        ["PUT api/v1/follows"] = "set_follow",
        ["DELETE api/v1/follows/{id}"] = "set_follow",
        ["POST api/v1/notifications/read-all"] = "mark_notifications_read",
        ["POST api/v1/maintenance"] = "add_maintenance_record",
        ["DELETE api/v1/maintenance/{id}"] = "delete_maintenance_record",
        ["PATCH api/v1/families/{id}"] = "edit_family",
        ["PUT api/v1/areas/{id}/families/{familyId}"] = "set_area_family",
        ["DELETE api/v1/areas/{id}/families/{familyId}"] = "set_area_family",
        ["POST api/v1/grants"] = "give_access",
        ["DELETE api/v1/grants/{id}"] = "remove_access",
        ["POST api/v1/remote/commands"] = "remote_command",
        ["POST api/v1/remote/commands/{id}/cancel"] = "cancel_remote_command",
        ["POST api/v1/remote/freeze"] = "stop_all_signing",
        ["POST api/v1/admin-notices/{id}/acknowledge"] = "acknowledge_admin_notice",
        ["POST api/v1/remote/commands/{id}/signature"] = "Not covered: signed with the security key on the Remote page.",
    };

    public static readonly IReadOnlyList<(string Prefix, string Why)> Others =
    [
        ("api/v1/notifications/", Later),
        ("api/v1/remote/carry/", Device),
        ("api/v1/follow-lists/", Device),
        ("api/v1/families/{id}/follow-list", Forms),
        ("api/v1/ingest", Device),
        ("api/v1/tower-commands", Device),
        ("api/v1/admin/api-clients", Secret),
        ("api/v1/api-clients", Secret),
        ("api/v1/towers/{id}/keys", Secret),
        ("api/v1/towers/{id}/identity-keys", "Not covered yet: revoking a tower key cannot be undone; use its page."),
        ("api/v1/tower-registrations", Device),
        ("api/v1/phone-credentials", "Not covered yet: approving a phone needs a person to check its owner."),
        ("api/v1/admin/", Forms),
        ("api/v1/areas", Forms),
        ("api/v1/families", Forms),
        ("api/v1/towers", Forms),
        ("api/v1/device-types", Forms),
        ("api/v1/users/", "Not covered yet: River Sentry administrator and technician roles."),
        ("api/v1/me", "Not covered: account deletion stays a person's own button."),
        ("api/v1/demo", "Not covered: made-up demonstration data on development systems."),
        ("api/licensed/", "Not covered: the licensed customers' API."),
        ("api/", Legacy)
    ];

    public static string? Of(string method, string route) =>
        Routes.TryGetValue($"{method} {route}", out var tool) ? tool
            : Others.FirstOrDefault(o => route.StartsWith(o.Prefix, StringComparison.OrdinalIgnoreCase)).Why;
}
