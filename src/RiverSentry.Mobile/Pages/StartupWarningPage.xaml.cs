namespace RiverSentry.Mobile.Pages;

public partial class StartupWarningPage : ContentPage
{
    public event EventHandler? Acknowledged;

    public StartupWarningPage()
    {
        InitializeComponent();
    }

    private void OnAcknowledgeClicked(object? sender, EventArgs e)
    {
        AcknowledgeButton.IsEnabled = false;
        Acknowledged?.Invoke(this, EventArgs.Empty);
    }
}