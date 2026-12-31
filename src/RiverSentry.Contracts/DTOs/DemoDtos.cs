namespace RiverSentry.Contracts.DTOs.V1;

/// <param name="Enabled">Whether this system allows demo data at all. False everywhere but development.</param>
/// <param name="Sounding">Demo towers in the simulated alarm now.</param>
public sealed record DemoStatusDto(bool Enabled, int Families, int Towers, int Guards, int Sounding, int Step, int Steps)
{
    public bool Loaded => Towers > 0;
}
