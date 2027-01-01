namespace RiverSentry.Contracts.DTOs.Assistant;

// The assistant service's HTTP contract, version 1 (docs/assistant-design.md). Any client may use it: it only
// renders. Every request carries the signed-in user's platform access token.

/// <param name="Available">False when the service is not set up to answer.</param>
/// <param name="StandIn">Answers come from a stand-in that is not an AI.</param>
public sealed record AssistantStatusDto(bool Available, bool StandIn, int RetentionDays);

/// <param name="Role">user or assistant.</param>
public sealed record AssistantTurnDto(string Role, string Text);

public sealed record AssistantMessageRequest(string Message, IReadOnlyList<AssistantTurnDto>? History = null);

/// <summary>Where part of an answer came from, as the service saw it, whatever the model says.</summary>
/// <param name="Link">A path on the website.</param>
/// <param name="MeasuredAt">For a tower's status: when it last reported.</param>
public sealed record AssistantSourceDto(string Title, string Link, DateTime? MeasuredAt = null, string? Note = null);

public sealed record AssistantActionLineDto(string Label, string? Old, string? New);

/// <summary>A change that has been prepared and not made. Only the confirm request makes it.</summary>
/// <param name="TypeToConfirm">A name the person must type, as the website asks for the same command.</param>
/// <param name="Status">pending, done, failed, cancelled, expired or unknown.</param>
public sealed record AssistantActionDto(
    Guid Id, string Title, IReadOnlyList<AssistantActionLineDto> Lines, IReadOnlyList<string> Warnings,
    string? TypeToConfirm, DateTime ExpiresAt, string Status, string? Outcome, string Link);

public sealed record AssistantConfirmRequest(string? Typed = null);

/// <summary>One event of a streamed answer.</summary>
/// <param name="Type">delta (more text), replace (use this text instead), source, action, error or done.</param>
public sealed record AssistantEventDto(
    string Type, string? Text = null, AssistantSourceDto? Source = null, AssistantActionDto? Action = null);
