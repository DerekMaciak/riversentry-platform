using System.Net;
using System.Text.Json;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.UI.Admin;
using RiverSentry.UI.Admin.Components;
using RiverSentry.Web.Components.Shared;
using RiverSentry.Web.Services;

namespace RiverSentry.Web.Components.Pages.Admin;

/// <summary>
/// What every data table page shares: only River Sentry administrators (the API enforces it too), reading a
/// page of records, saving with a confirmation where access or safety changes, and each record's history.
/// </summary>
public abstract class AdminPage : RsPage
{
    private const int HistoryPage = 25;

    protected override bool RequiresSignIn => true;

    protected override async Task LoadAsync()
    {
        if ((await Session.MeAsync())?.IsPlatformAdmin != true) throw Refused();
        await LookupsAsync();
    }

    /// <summary>Names used by filters, forms and history.</summary>
    protected virtual Task LookupsAsync() => Task.CompletedTask;

    protected async Task<RsPageResult<T>> QueryAsync<T>(
        string path, RsQuery query, params (string Name, string? Value)[] filters)
    {
        var url = $"{path}?page={query.Page}&pageSize={query.PageSize}&desc={(query.Descending ? "true" : "false")}";
        if (query.SortBy is { Length: > 0 }) url += $"&sort={Uri.EscapeDataString(query.SortBy)}";
        if (query.Search.Length > 0) url += $"&search={Uri.EscapeDataString(query.Search)}";
        foreach (var (name, value) in filters)
            if (!string.IsNullOrEmpty(value)) url += $"&{name}={Uri.EscapeDataString(value)}";

        var page = await ReadAsync(() => Api.GetAsync<PageDto<T>>(url));
        return new RsPageResult<T>(page.Items, page.Total);
    }

    protected static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (ApiProblem problem)
        {
            throw new RsProblem(problem.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new RsProblem("The service could not be reached.");
        }
    }

    // Saving

    private Func<Task<RsSaveResult>>? _held;

    /// <summary>What the person is asked to agree to; null when nothing is waiting.</summary>
    protected IReadOnlyList<string>? Consequences { get; private set; }

    protected RsEditDialog? Editor { get; set; }

    /// <summary>Sends at once, or first asks when there is something to say about what will change.</summary>
    protected Task<RsSaveResult> SaveOrAskAsync(IReadOnlyList<string> consequences, Func<Task<RsSaveResult>> send)
    {
        if (consequences.Count == 0) return send();
        (Consequences, _held) = (consequences, send);
        StateHasChanged();
        return Task.FromResult(RsSaveResult.Saved with { });
    }

    protected async Task ConfirmedAsync()
    {
        var send = _held;
        (Consequences, _held) = (null, null);
        if (send is null) return;
        var result = await send();
        Editor?.Show(result);
    }

    protected void NotConfirmed() => (Consequences, _held) = (null, null);

    /// <summary>One change. <paramref name="done"/> runs only after the API has accepted it.</summary>
    protected async Task<RsSaveResult> SendAsync(Func<Task> change, Func<Task> done, string said = "Saved.")
    {
        ActionError = ActionDone = null;
        try
        {
            await change();
        }
        catch (ApiProblem problem)
        {
            return new RsSaveResult(problem.Message,
                problem.Status == HttpStatusCode.Conflict && problem.Message == AdminMessages.Stale);
        }
        ActionDone = said;
        await done();
        StateHasChanged();
        return RsSaveResult.Saved;
    }

    // History

    protected (string Entity, string Key, string Title)? HistoryOf { get; private set; }

    protected void ShowHistory(string entity, object key, string title) => HistoryOf = (entity, key.ToString()!, title);
    protected void CloseHistory() => HistoryOf = null;

    protected async Task<RsPageResult<RsHistoryEntry>> HistoryAsync(int page, bool peopleOnly)
    {
        var (entity, key, _) = HistoryOf!.Value;
        var rows = await ReadAsync(() => Api.GetAsync<PageDto<AdminAuditDto>>(
            $"api/v1/admin/history/{entity}/{Uri.EscapeDataString(key)}?page={page}&pageSize={HistoryPage}"
            + $"&peopleOnly={(peopleOnly ? "true" : "false")}"));
        return new RsPageResult<RsHistoryEntry>(rows.Items.Select(Entry).ToList(), rows.Total);
    }

    protected RsHistoryEntry Entry(AdminAuditDto a) => new(
        a.Id, Clock.When(a.OccurredAtUtc), a.Who, a.Action, Word(a.EntityType), a.Outcome == "Refused", a.Reason,
        a.Source, RsChanges.From(a.OldValues, a.NewValues, Describe));

    public static readonly IReadOnlyList<(string Type, string Word)> Things =
    [
        ("Device", "Tower"), ("Family", "Family"), ("Area", "Area"), ("AreaFamily", "Family in an area"),
        ("AccessGrant", "Access"), ("AppUser", "Account"), ("ProductType", "Device type"),
        ("ApiClient", "Licensed client"), ("ApiClientGrant", "Client's coverage"), ("ApiClientKey", "Client key"),
        ("Webhook", "Webhook"), ("TowerKey", "Tower upload key"), ("TowerIdentityKey", "Tower identity key"),
        ("PhoneCredential", "Phone certificate"), ("MaintenanceRecord", "Maintenance record"),
        ("AuditEntry", "Audit log")
    ];

    protected static string Word(string type) => Things.FirstOrDefault(t => t.Type == type).Word ?? type;

    /// <summary>Names for the ids in history; pages that know more override.</summary>
    protected Dictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    private string Describe(string field, string value) =>
        field.EndsWith("Id", StringComparison.Ordinal) && Names.TryGetValue(value, out var name) ? name : value;

    protected async Task NameFamiliesAndAreasAsync()
    {
        foreach (var family in await Api.GetAsync<List<FamilyDetailDto>>("api/v1/families"))
            Names[family.Id.ToString()] = family.Name;
        foreach (var area in await Api.GetAsync<List<AreaDto>>("api/v1/areas"))
            Names[area.Id.ToString()] = area.Name;
    }
}
