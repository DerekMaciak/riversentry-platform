using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.Assistant;

namespace RiverSentry.Assistant;

/// <summary>Prepared changes: shown, then confirmed once by the same person, or not at all.</summary>
public sealed class ActionService(
    AssistantStore store, Operations operations, Platform platform, AssistantOptions options)
{
    public async Task<AssistantActionDto> PrepareAsync(Guid user, string operation, JsonElement args, CancellationToken ct)
    {
        var plan = await operations.BuildAsync(operation, args, ct);
        var now = DateTime.UtcNow;
        var card = new AssistantActionDto(Guid.NewGuid(), plan.Title, plan.Lines, plan.Warnings, plan.TypeToConfirm,
            now.AddMinutes(options.ActionMinutes), "pending", null, plan.Link);
        store.Actions.Add(new PendingAction
        {
            Id = card.Id, UserId = user, CreatedAtUtc = now, ExpiresAtUtc = card.ExpiresAt, Operation = operation,
            Arguments = args.GetRawText(), Fingerprint = plan.Fingerprint,
            Card = JsonSerializer.Serialize(card, JsonSerializerOptions.Web), Status = ActionStatus.Pending
        });
        await store.SaveChangesAsync(ct);
        return card;
    }

    /// <summary>Null when this user has no such action.</summary>
    public async Task<AssistantActionDto?> GetAsync(Guid user, Guid id, CancellationToken ct) =>
        await store.Actions.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.UserId == user, ct) is { } action
            ? Card(action) : null;

    public async Task<AssistantActionDto?> CancelAsync(Guid user, Guid id, CancellationToken ct)
    {
        await store.Actions.Where(a => a.Id == id && a.UserId == user && a.Status == ActionStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, ActionStatus.Cancelled)
                .SetProperty(a => a.Outcome, "Cancelled. Nothing was changed."), ct);
        return await GetAsync(user, id, ct);
    }

    /// <summary>
    /// Makes the change, once. The targets are read again as the user; anything that differs from the card stops
    /// it. The platform's own endpoint then applies its permission, second-step and rate checks.
    /// </summary>
    public async Task<AssistantActionDto?> ConfirmAsync(Guid user, Guid id, string? typed, CancellationToken ct)
    {
        var action = await store.Actions.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.UserId == user, ct);
        if (action is null) return null;
        if (action.Status != ActionStatus.Pending) return Card(action);
        var card = Card(action);
        if (action.ExpiresAtUtc <= DateTime.UtcNow)
            return await FinishAsync(action.Id, ActionStatus.Pending, ActionStatus.Expired, "This expired. Nothing was changed. Ask again.", ct);
        // A mistyped name leaves the card waiting.
        if (card.TypeToConfirm is { } name && !string.Equals(typed?.Trim(), name, StringComparison.Ordinal))
            return card with { Outcome = $"Type {name} exactly to confirm. Nothing was changed." };

        // One request only gets past this line.
        var claimed = await store.Actions.Where(a => a.Id == id && a.Status == ActionStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, ActionStatus.Executing), ct);
        if (claimed != 1) return await GetAsync(user, id, ct);

        var sent = false;
        try
        {
            using var args = JsonDocument.Parse(action.Arguments);
            var plan = await operations.BuildAsync(action.Operation, args.RootElement.Clone(), CancellationToken.None);
            if (plan.Fingerprint != action.Fingerprint)
                return await FinishAsync(id, ActionStatus.Executing, ActionStatus.Failed,
                    "Something changed since this was shown. Nothing was changed. Ask again.", CancellationToken.None);

            var body = plan.Body;
            if (plan.TypeToConfirm is not null && body is Dictionary<string, object?> fields) fields["confirm"] = typed!.Trim();
            sent = true;
            // The browser going away must not leave the outcome unrecorded.
            var answer = await platform.SendAsync(plan.Method, plan.Path, body, CancellationToken.None);
            return answer.Ok
                ? await FinishAsync(id, ActionStatus.Executing, ActionStatus.Done, plan.Done + Detail(answer.Body), CancellationToken.None)
                : await FinishAsync(id, ActionStatus.Executing, ActionStatus.Failed, "Not done. " + answer.Error, CancellationToken.None);
        }
        catch (Refused refused)
        {
            return await FinishAsync(id, ActionStatus.Executing, ActionStatus.Failed, "Not done. " + refused.Message, CancellationToken.None);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return await FinishAsync(id, ActionStatus.Executing, sent ? ActionStatus.Unknown : ActionStatus.Failed,
                sent ? "The platform did not answer. It may or may not have been done: check the page."
                    : "The platform could not be reached. Nothing was changed.", CancellationToken.None);
        }
    }

    /// <summary>What each tower's command stands at, in the platform's own words.</summary>
    private static string Detail(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("commands", out var commands)) return "";
        var lines = commands.EnumerateArray()
            .Select(c => $" {c.GetProperty("towerName").GetString()}: {c.GetProperty("summary").GetString()}").ToList();
        if (body.TryGetProperty("skipped", out var skipped))
            lines.AddRange(skipped.EnumerateArray()
                .Select(s => $" {s.GetProperty("name").GetString()} was left out: {s.GetProperty("why").GetString()}"));
        return string.Concat(lines);
    }

    private async Task<AssistantActionDto> FinishAsync(
        Guid id, ActionStatus from, ActionStatus to, string outcome, CancellationToken ct)
    {
        await store.Actions.Where(a => a.Id == id && a.Status == from)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, to).SetProperty(a => a.Outcome, outcome)
                .SetProperty(a => a.CompletedAtUtc, DateTime.UtcNow), ct);
        return Card(await store.Actions.AsNoTracking().SingleAsync(a => a.Id == id, ct));
    }

    private static AssistantActionDto Card(PendingAction action) =>
        JsonSerializer.Deserialize<AssistantActionDto>(action.Card, JsonSerializerOptions.Web)! with
        {
            Status = action.Status == ActionStatus.Executing ? "unknown" : action.Status.ToString().ToLowerInvariant(),
            Outcome = action.Outcome
        };
}
