using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RiverSentry.Contracts.DTOs.Assistant;

namespace RiverSentry.Assistant;

/// <summary>Why a change cannot be prepared; safe to show.</summary>
public sealed class Refused(string message) : Exception(message);

/// <param name="State">What the card was built from; if it differs at confirm time nothing is done.</param>
public sealed record Plan(
    string Title, List<AssistantActionLineDto> Lines, HttpMethod Method, string Path, object? Body, string Link,
    string Done, string State)
{
    public List<string> Warnings { get; } = [];
    public string? TypeToConfirm { get; init; }

    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(State)));
}

/// <summary>
/// Every change the assistant can prepare. Each builds its request from ids and values only, after reading the
/// targets as the user, so that what the card says comes from the platform and not from the model.
/// </summary>
public sealed class Operations(Platform platform)
{
    public static readonly string[] Names =
    [
        "edit_tower", "set_follow", "mark_notifications_read", "add_maintenance_record", "delete_maintenance_record",
        "edit_family", "set_area_family", "give_access", "remove_access", "remote_command", "cancel_remote_command",
        "stop_all_signing", "acknowledge_admin_notice"
    ];

    private static readonly string[] Reasons = ["", "False alarm", "Testing or maintenance", "Damaged or removed", "Other"];

    public Task<Plan> BuildAsync(string operation, JsonElement args, CancellationToken ct) => operation switch
    {
        "edit_tower" => EditTowerAsync(args, ct),
        "set_follow" => FollowAsync(args, ct),
        "mark_notifications_read" => MarkReadAsync(ct),
        "add_maintenance_record" => AddMaintenanceAsync(args, ct),
        "delete_maintenance_record" => DeleteMaintenanceAsync(args, ct),
        "edit_family" => EditFamilyAsync(args, ct),
        "set_area_family" => AreaFamilyAsync(args, ct),
        "give_access" => GiveAccessAsync(args, ct),
        "remove_access" => RemoveAccessAsync(args, ct),
        "remote_command" => RemoteAsync(args, ct),
        "cancel_remote_command" => CancelRemoteAsync(args, ct),
        "stop_all_signing" => FreezeAsync(args, ct),
        "acknowledge_admin_notice" => NoticeAsync(args, ct),
        _ => throw new Refused("That change is not available.")
    };

    private async Task<Plan> EditTowerAsync(JsonElement args, CancellationToken ct)
    {
        var id = Id(args, "towerId");
        var tower = await ReadAsync($"api/v1/towers/{id}", ct);
        var lines = new List<AssistantActionLineDto>();
        var change = new Dictionary<string, object?>();
        foreach (var (field, label) in new[]
                 { ("name", "Name"), ("locationDescription", "Location description"), ("notes", "Notes") })
        {
            if (Text(args, field) is not { } value) continue;
            change[field] = value;
            lines.Add(new(label, Text(tower, field) ?? "(empty)", value.Length == 0 ? "(empty)" : value));
        }
        if (Flag(args, "isPublic") is { } shown)
        {
            change["isPublic"] = shown;
            lines.Add(new("Shown to the public", Flag(tower, "isPublic") == true ? "Yes" : "No", shown ? "Yes" : "No"));
        }
        if (change.Count == 0) throw new Refused("Say what to change.");

        return new Plan($"Edit tower {Text(tower, "name")}", lines, HttpMethod.Patch, $"api/v1/towers/{id}", change,
            $"/towers/{id}/edit", "Saved. The record changed; nothing was changed on the tower itself.",
            State(tower, "name", "locationDescription", "notes", "isPublic"));
    }

    private async Task<Plan> FollowAsync(JsonElement args, CancellationToken ct)
    {
        var (kind, id) = (Text(args, "kind"), Id(args, "targetId"));
        if (kind is not ("tower" or "family" or "area")) throw new Refused("kind is tower, family or area.");
        var follow = Flag(args, "follow") ?? throw new Refused("Say whether to follow or stop following.");
        var path = kind == "family" ? $"api/v1/families/{id}" : $"api/v1/{kind}s/{id}";
        var name = Text(await ReadAsync(path, ct), "name");
        var follows = await ReadAsync("api/v1/follows", ct);
        var held = follows.EnumerateArray()
            .FirstOrDefault(f => f.TryGetProperty("targetId", out var t) && t.GetGuid() == id);
        var isHeld = held.ValueKind == JsonValueKind.Object;
        if (follow == isHeld) throw new Refused(follow ? "You already follow it." : "You do not follow it.");

        var lines = new List<AssistantActionLineDto> { new($"Following {kind} {name}", isHeld ? "Yes" : "No", follow ? "Yes" : "No") };
        return follow
            ? new Plan($"Follow {name}", lines, HttpMethod.Put, "api/v1/follows",
                new Dictionary<string, object?> { [kind + "Id"] = id }, "/following",
                "You now follow it. Following only affects your notifications.", "not followed")
            : new Plan($"Stop following {name}", lines, HttpMethod.Delete, $"api/v1/follows/{held.GetProperty("id").GetGuid()}",
                null, "/following", "You no longer follow it.", "followed");
    }

    private Task<Plan> MarkReadAsync(CancellationToken ct) => Task.FromResult(new Plan(
        "Mark all notifications as read", [new("Notifications", "Unread", "Read")], HttpMethod.Post,
        $"api/v1/notifications/read-all?before={Uri.EscapeDataString(DateTime.UtcNow.ToString("O"))}", null,
        "/notifications", "Marked as read. This does not end any alarm.", ""));

    private async Task<Plan> AddMaintenanceAsync(JsonElement args, CancellationToken ct)
    {
        var id = Id(args, "towerId");
        var tower = await ReadAsync($"api/v1/towers/{id}", ct);
        var type = Text(args, "serviceType") ?? "";
        string[] types = ["Installation", "Inspection", "Repair", "FirmwareUpdate", "BatteryReplacement",
            "SensorCalibration", "Decommission"];
        var number = Array.FindIndex(types, t => t.Equals(type, StringComparison.OrdinalIgnoreCase));
        if (number < 0) throw new Refused("serviceType is one of " + string.Join(", ", types) + ".");
        if (!DateTime.TryParse(Text(args, "performedAt"), System.Globalization.CultureInfo.InvariantCulture, out var on))
            throw new Refused("Give the date the work was done, as yyyy-mm-dd.");
        var notes = Text(args, "notes");
        var by = Text(args, "performedBy");
        var lines = new List<AssistantActionLineDto>
        {
            new("Tower", null, Text(tower, "name")), new("Work done", null, types[number]),
            new("Date", null, on.ToString("yyyy-MM-dd")), new("Done by", null, by ?? "you"),
            new("Notes", null, notes ?? "(none)")
        };
        // The platform's numbering: 1 to 6, then 8 (7, a relocation, needs a position and stays on the page).
        var value = types[number] == "Decommission" ? 8 : number + 1;
        return new Plan($"Add a maintenance record for {Text(tower, "name")}", lines, HttpMethod.Post,
            "api/v1/maintenance",
            new { deviceId = id, serviceType = value, performedAt = on, performedBy = by, notes },
            "/maintenance", "Record added.", State(tower, "name"));
    }

    private async Task<Plan> DeleteMaintenanceAsync(JsonElement args, CancellationToken ct)
    {
        var id = Id(args, "recordId");
        var record = Find(await ReadAsync("api/v1/maintenance", ct), id)
            ?? throw new Refused("That record is not among those you can see.");
        var lines = new List<AssistantActionLineDto>
        {
            new("Record", $"{Text(record, "deviceName")}, {Text(record, "performedAt")}", "Deleted")
        };
        return new Plan("Delete a maintenance record", lines, HttpMethod.Delete, $"api/v1/maintenance/{id}", null,
            "/maintenance", "Record deleted. The audit log keeps that it was deleted.", record.GetRawText());
    }

    private async Task<Plan> EditFamilyAsync(JsonElement args, CancellationToken ct)
    {
        var id = Id(args, "familyId");
        var family = await ReadAsync($"api/v1/families/{id}", ct);
        var lines = new List<AssistantActionLineDto>();
        var change = new Dictionary<string, object?>();
        string[] fields = ["name", "description", "contactEmail", "contactPhone", "address", "websiteUrl"];
        foreach (var field in fields)
        {
            if (Text(args, field) is not { } value) continue;
            change[field] = value;
            lines.Add(new(field, Text(family, field) ?? "(empty)", value.Length == 0 ? "(empty)" : value));
        }
        if (change.Count == 0) throw new Refused("Say what to change.");
        var plan = new Plan($"Edit family {Text(family, "name")}", lines, HttpMethod.Patch, $"api/v1/families/{id}",
            change, $"/families/{id}", "Saved.", State(family, fields));
        plan.Warnings.Add("Contact details may be shown on the public location list.");
        return plan;
    }

    private async Task<Plan> AreaFamilyAsync(JsonElement args, CancellationToken ct)
    {
        var (area, family) = (Id(args, "areaId"), Id(args, "familyId"));
        var add = Flag(args, "add") ?? throw new Refused("Say whether to add or remove.");
        var a = await ReadAsync($"api/v1/areas/{area}", ct);
        var f = await ReadAsync($"api/v1/families/{family}", ct);
        var isIn = Find(a.GetProperty("families"), family) is not null;
        if (isIn == add) throw new Refused(add ? "It is already in the area." : "It is not in the area.");
        var plan = new Plan(add ? "Add a family to an area" : "Remove a family from an area",
            [new($"{Text(f, "name")} in {Text(a, "name")}", isIn ? "Yes" : "No", add ? "Yes" : "No")],
            add ? HttpMethod.Put : HttpMethod.Delete, $"api/v1/areas/{area}/families/{family}", null, $"/areas/{area}",
            add ? "Family added." : "Family removed.", isIn.ToString());
        plan.Warnings.Add("This changes who can see that family's towers.");
        return plan;
    }

    private async Task<Plan> GiveAccessAsync(JsonElement args, CancellationToken ct)
    {
        var email = Text(args, "email") is { Length: > 3 } e && e.Contains('@') ? e : throw new Refused("Give the account's email.");
        var role = Text(args, "role") is "Viewer" or "Administrator" or "Owner"
            ? Text(args, "role")! : throw new Refused("role is Viewer, Administrator or Owner.");
        Guid? family = args.TryGetProperty("familyId", out _) ? Id(args, "familyId") : null;
        Guid? area = args.TryGetProperty("areaId", out _) ? Id(args, "areaId") : null;
        if (family is null == (area is null)) throw new Refused("Give a familyId or an areaId.");
        var scope = await ReadAsync(family is null ? $"api/v1/areas/{area}" : $"api/v1/families/{family}", ct);
        var name = Text(scope, "name");
        return new Plan($"Give access to {name}",
            [new("Account", null, email), new(family is null ? "Area" : "Family", null, name), new("Role", null, role)],
            HttpMethod.Post, "api/v1/grants", new { email, role, familyId = family, areaId = area }, "/users",
            "Access given.", State(scope, "name"));
    }

    private async Task<Plan> RemoveAccessAsync(JsonElement args, CancellationToken ct)
    {
        var id = Id(args, "grantId");
        var grant = Find(await ReadAsync("api/v1/grants", ct), id)
            ?? throw new Refused("That access is not among those you can manage.");
        var who = Text(grant, "email") ?? Text(grant, "displayName") ?? "someone";
        return new Plan($"Remove access for {who}",
            [new($"{who}: {Text(grant, "role")} of {Text(grant, "scopeName")}", "Has access", "Removed")],
            HttpMethod.Delete, $"api/v1/grants/{id}", null, "/users", "Access removed.", grant.GetRawText());
    }

    private async Task<Plan> RemoteAsync(JsonElement args, CancellationToken ct)
    {
        var action = Text(args, "action");
        var label = action switch
        {
            "alarmOff" => "Turn alarm off", "disable" => "Disable", "permanent" => "Disable permanently",
            "enable" => "Enable", _ => throw new Refused("action is alarmOff, disable, permanent or enable.")
        };
        Guid? tower = args.TryGetProperty("towerId", out _) ? Id(args, "towerId") : null;
        Guid? family = args.TryGetProperty("familyId", out _) ? Id(args, "familyId") : null;
        if (tower is null == (family is null)) throw new Refused("Give one tower or one family. There is no select all.");
        int? hours = action == "disable" ? Number(args, "hours") : null;
        if (action == "disable" && hours is not (>= 1 and <= 72)) throw new Refused("A disable is for 1 to 72 hours.");
        var code = Number(args, "reasonCode") ?? 4;
        if (code is < 1 or > 4) throw new Refused("reasonCode is 1 to 4.");
        var reason = Text(args, "reason") is { Length: >= 5 } r ? r : throw new Refused("Give a reason (at least 5 characters).");

        var overview = await ReadAsync(
            tower is null ? $"api/v1/remote?familyId={family}" : $"api/v1/remote?towerId={tower}", ct);
        if (Flag(overview, "mayCommand") != true) throw new Refused("Only River Sentry's named owner can send a command.");
        var towers = overview.GetProperty("towers").EnumerateArray().ToList();
        if (towers.Count == 0) throw new Refused("There is no tower to command.");
        var name = tower is null ? Text(towers[0], "familyName") ?? "" : Text(towers[0], "name") ?? "";

        var lines = towers.Select(t => new AssistantActionLineDto(
            Text(t, "name") ?? "Tower",
            $"disable: {Text(t, "disable")}{(Flag(t, "waterWet") == true ? ", sensor wet" : "")}",
            Flag(t, "canBeCommanded") == true ? label : $"Left out: {Text(t, "whyNot")}")).ToList();
        lines.Add(new("Why", null, $"{Reasons[code]}: {reason}"));
        if (hours is not null) lines.Add(new("For", null, $"{hours} hours"));

        var plan = new Plan($"{label}: {(tower is null ? "family" : "tower")} {name}", lines, HttpMethod.Post,
            "api/v1/remote/commands",
            new Dictionary<string, object?>
            {
                ["action"] = action, ["towerId"] = tower, ["familyId"] = family, ["hours"] = hours,
                ["reasonCode"] = code, ["reason"] = reason
            },
            "/remote", "Request sent. It is not done until each tower confirms it.",
            string.Join(";", towers.Select(t => State(t, "towerId", "canBeCommanded", "disable", "waterWet", "activeIncidents")))
                + Flag(overview, "frozen"))
        { TypeToConfirm = name };
        plan.Warnings.Add(action switch
        {
            "alarmOff" => "Stops siren and lights. A sensor that is still wet sounds again after 5 minutes.",
            "enable" => "The tower is not protecting again until it confirms.",
            "permanent" => "Starts as 72 hours. It becomes permanent only when signed with the security key on the Remote page.",
            _ => "A disabled tower's own sensor raises no alarm and warns nobody."
        });
        if (Flag(overview, "mfaNeeded") == true) plan.Warnings.Add("Your sign-in shows no second step, so this will be refused.");
        return plan;
    }

    private async Task<Plan> CancelRemoteAsync(JsonElement args, CancellationToken ct)
    {
        var id = Id(args, "commandId");
        var overview = await ReadAsync("api/v1/remote", ct);
        var command = Find(overview.GetProperty("commands"), id)
            ?? throw new Refused("That command is not among those you can see.");
        return new Plan($"Cancel a command for {Text(command, "towerName")}",
            [new($"{Text(command, "action")}", Text(command, "status"), "Cancel requested")], HttpMethod.Post,
            $"api/v1/remote/commands/{id}/cancel", null, "/remote",
            "Cancel requested. Check the tower's own answer.", State(command, "status"));
    }

    private async Task<Plan> FreezeAsync(JsonElement args, CancellationToken ct)
    {
        var frozen = Flag(args, "stop") ?? throw new Refused("Say whether to stop or allow signing.");
        var reason = Text(args, "reason") is { Length: >= 5 } r ? r : throw new Refused("Give a reason (at least 5 characters).");
        var overview = await ReadAsync("api/v1/remote", ct);
        var now = Flag(overview, "frozen") == true;
        if (now == frozen) throw new Refused(frozen ? "Signing is already stopped." : "Signing is not stopped.");
        return new Plan(frozen ? "Stop all signing" : "Allow signing again",
            [new("Signing of remote commands", now ? "Stopped" : "Allowed", frozen ? "Stopped" : "Allowed"), new("Reason", null, reason)],
            HttpMethod.Post, "api/v1/remote/freeze", new { frozen, reason }, "/remote",
            frozen ? "Signing is stopped. Only enable is let through." : "Signing is allowed again.", now.ToString());
    }

    private async Task<Plan> NoticeAsync(JsonElement args, CancellationToken ct)
    {
        var id = Id(args, "noticeId");
        var notice = Find(await ReadAsync("api/v1/admin-notices", ct), id)
            ?? throw new Refused("There is no such unacknowledged notice.");
        return new Plan("Acknowledge a notice", [new($"{Text(notice, "kind")}: {Text(notice, "towerName")}", "New", "Acknowledged")],
            HttpMethod.Post, $"api/v1/admin-notices/{id}/acknowledge", null, "/", "Acknowledged.", notice.GetRawText());
    }

    private async Task<JsonElement> ReadAsync(string path, CancellationToken ct)
    {
        var answer = await platform.GetAsync(path, ct);
        return answer.Ok ? answer.Body : throw new Refused(answer.Error!);
    }

    private static JsonElement? Find(JsonElement list, Guid id)
    {
        foreach (var item in list.EnumerateArray())
            if (item.TryGetProperty("id", out var i) && i.TryGetGuid(out var g) && g == id) return item;
        return null;
    }

    private static string State(JsonElement of, params string[] fields) =>
        string.Join("|", fields.Select(f => of.TryGetProperty(f, out var v) ? v.GetRawText() : ""));

    private static Guid Id(JsonElement args, string name) =>
        Guid.TryParse(Text(args, name), out var id) ? id : throw new Refused($"{name} must be an id from a list tool.");

    private static string? Text(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static bool? Flag(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var v)
        && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    private static int? Number(JsonElement of, string name) =>
        of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
}
