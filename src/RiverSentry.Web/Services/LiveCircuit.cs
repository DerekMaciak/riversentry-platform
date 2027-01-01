using Microsoft.AspNetCore.Components.Server.Circuits;

namespace RiverSentry.Web.Services;

/// <summary>
/// Whether this page's browser is connected. A page whose browser has gone is kept for ten minutes so that it can
/// come back, and until then nothing it reads can be shown, so it does not read on its timers. The browser says
/// "Not connected. This screen is not updating" meanwhile, and on return everything is read again at once.
/// </summary>
public sealed class LiveCircuit : CircuitHandler
{
    public bool Connected { get; private set; } = true;

    /// <summary>The browser is back: what is on screen is from before it left.</summary>
    public event Action? Reconnected;

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Connected = false;
        return Task.CompletedTask;
    }

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (Connected) return Task.CompletedTask;
        Connected = true;
        Reconnected?.Invoke();
        return Task.CompletedTask;
    }
}
