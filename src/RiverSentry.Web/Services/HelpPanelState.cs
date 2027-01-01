namespace RiverSentry.Web.Services;

/// <summary>Whether the side panel is open and on which tab. The top bar's buttons and the panel share it.</summary>
public sealed class HelpPanelState
{
    public const string Help = "help";
    public const string Ask = "ask";

    /// <summary>Null when closed.</summary>
    public string? Tab { get; private set; }

    public event Action? Changed;

    /// <summary>The same button closes; the other one switches.</summary>
    public void Toggle(string tab) => Show(Tab == tab ? null : tab);

    public void Show(string? tab)
    {
        if (Tab == tab) return;
        Tab = tab;
        Changed?.Invoke();
    }
}
