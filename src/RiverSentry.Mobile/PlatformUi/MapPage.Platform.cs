using RiverSentry.Contracts.DTOs;
using RiverSentry.Domain;
using RiverSentry.Domain.Enums;
using RiverSentry.Mobile.Core;
using RiverSentry.Mobile.PlatformUi;
using RiverSentry.UI.Shared.Services;

namespace RiverSentry.Mobile.Pages;

/// <summary>
/// The platform app's map reads again every 30 seconds and says how old what it shows is. A tower not
/// heard from, or read too long ago, is Unknown; an alarm stays. A tower with no software never
/// reports and shows what the server says of it while the server is being read.
/// </summary>
public partial class MapPage
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(30);

    private readonly TowerFeed _feed = new();
    private Label? _status;
    private IDispatcherTimer? _timer;
    private DateTime _waitingSince;
    private string? _drawnPins;
    private int _announcedAlarms;

    private void StartPlatform()
    {
        Look.Set(this, BackgroundColorProperty, Palette.Bg); // the strip behind the status bar, as on the other tabs
        _status = new Label
        {
            FontSize = 13, Padding = new Thickness(12, 8),
            LineBreakMode = LineBreakMode.WordWrap
        };
        // Below the map, not over it: the map's own buttons and the Google mark stay visible.
        var grid = (Grid)Content;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.Add(_status, 0, 1);
        _waitingSince = DateTime.UtcNow;

        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(5);
        _timer.Tick += async (_, _) => await TickAsync();

        Appearing += async (_, _) =>
        {
            _timer.Start();
            await TickAsync();
        };
        Disappearing += (_, _) => _timer.Stop();
        AppSession.Current.Resumed += async () => await TickAsync();

        ShowStatus();
        _ = ReadAsync();
    }

    private async Task TickAsync()
    {
        if (_feed.LastReadUtc is not { } at || _feed.LastReadFailed || DateTime.UtcNow - at >= ReadEvery)
            await ReadAsync();
        ShowStatus();
        DrawIfChanged(); // a tower's last report ages without a new read
    }

    private async Task ReadAsync()
    {
        if (_isLoading) return;
        _isLoading = true;
        try
        {
            var devices = (await _deviceService.GetAllDevicesAsync()).ToList();
            _feed.Succeeded(DateTime.UtcNow);
            _devices = devices;
            ApplyDevices();
        }
        // Anything: Android reports a failed connection as WebException, not HttpRequestException.
        catch (Exception)
        {
            _feed.Failed();
        }
        finally
        {
            _isLoading = false;
            ShowStatus();
            DrawIfChanged();
        }
    }

    // Keeps the chosen family across reads.
    private void ApplyDevices()
    {
        var families = _devices.Select(d => d.FamilyName).OfType<string>().Where(f => f.Length > 0)
            .Distinct().OrderBy(f => f).ToList();
        if (!families.SequenceEqual(_families) || FamilyPicker.Items.Count == 0)
        {
            var chosen = _selectedFamily;
            _families = families;
            PopulateFamilyPicker();
            if (chosen is not null && families.IndexOf(chosen) is var index and >= 0)
                FamilyPicker.SelectedIndex = index + 1;
        }

        _filteredDevices = _selectedFamily is null
            ? _devices
            : _devices.Where(d => d.FamilyName == _selectedFamily).ToList();
    }

    private DeviceState PinState(DeviceDto device) => _feed.Shown(
        device.State, device.LastStatusAt is { } at ? ReportedState.AsUtc(at) : null, DateTime.UtcNow,
        device.ReportsState);

    private void DrawIfChanged()
    {
        var pins = string.Join('|', _filteredDevices.Select(d => $"{d.Id},{d.Latitude},{d.Longitude},{PinState(d)}"));
        if (pins == _drawnPins) return;
        _drawnPins = pins;
        UpdateMapPins();

        if (!_hasInitiallyZoomed && _filteredDevices.Count > 0)
        {
            _hasInitiallyZoomed = true;
            CenterMapOnDevices();
        }
    }

    private void ShowStatus()
    {
        var line = _feed.Describe(DateTime.UtcNow, DateTime.UtcNow - _waitingSince,
            Connectivity.Current.NetworkAccess == NetworkAccess.Internet,
            at => at.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture));
        var alarms = _devices.Count(d => ReportedState.IsAlarm(d.State));
        var text = alarms == 0 ? line.Text : $"{(alarms == 1 ? "1 tower" : $"{alarms} towers")} in alarm or drill. {line.Text}";
#if RS_DEV
        text = "DEV · test data. " + text;
#endif
        _status!.Text = text;
        // White on brown when failing; the theme's surface otherwise. The words say which it is.
        if (line.Failing)
        {
            _status.TextColor = Colors.White;
            _status.BackgroundColor = Color.FromArgb("#744a00");
        }
        else
        {
            Look.Set(_status, Label.TextColorProperty, Palette.Text);
            Look.Set(_status, VisualElement.BackgroundColorProperty, Palette.Surface);
        }

        // A screen reader says a new alarm without being asked to look.
        if (alarms > _announcedAlarms) SemanticScreenReader.Default.Announce(text);
        _announcedAlarms = alarms;
    }
}
