namespace RiverSentry.Mobile.Pages;

public partial class StartupWarningPage : ContentPage
{
    public event EventHandler? Acknowledged;

    public StartupWarningPage()
    {
        InitializeComponent();
    }

    // The app keeps this one page. After Back has closed the window it is shown again on the next open,
    // and a button left disabled would lock the person out of the map and the alarms.
    protected override void OnAppearing()
    {
        base.OnAppearing();
        AcknowledgeButton.IsEnabled = true;
    }

    private void OnAcknowledgeClicked(object? sender, EventArgs e)
    {
        AcknowledgeButton.IsEnabled = false;
        Acknowledged?.Invoke(this, EventArgs.Empty);
    }
}