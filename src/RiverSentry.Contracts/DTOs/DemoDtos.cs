namespace RiverSentry.Contracts.DTOs.V1;

/// <param name="Enabled">Whether this system allows demo data at all. False everywhere but development.</param>
/// <param name="Sounding">Demo towers in the simulated alarm now.</param>
/// <param name="Playing">A flood is running, which it is before its first step is written.</param>
public sealed record DemoStatusDto(bool Enabled, int Families, int Towers, int Guards, int Sounding, int Step, int Steps,
    bool Playing = false)
{
    public bool Loaded => Towers > 0;
}

/// <summary>
/// The latest thing a demo button asked for. It runs on the server on its own, so it can take longer than a
/// request does. Only <see cref="Done"/> says that it happened.
/// </summary>
/// <param name="Kind">"load", "play", "stop" or "remove".</param>
/// <param name="State">"running", "done" or "failed".</param>
/// <param name="Stage">What is being done now, for the person waiting.</param>
/// <param name="Seconds">How long it has been running, or ran.</param>
/// <param name="Error">Why it failed, in words that may be shown.</param>
public sealed record DemoJobDto(Guid Id, string Kind, string State, string Stage, int Seconds, string? Error)
{
    public const string Load = "load", Play = "play", Stop = "stop", Remove = "remove";
    public const string Working = "running", Done = "done", Failed = "failed";

    public bool Running => State == Working;
}
