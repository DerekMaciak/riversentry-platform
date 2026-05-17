using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using RiverSentry.Domain.Enums;
using RiverSentry.UI.Shared.Services;

namespace RiverSentry.Web.Services;

/// <summary>
/// Web-based alarm audio playback using JavaScript Audio API.
/// </summary>
public class WebAlarmAudioService : IAlarmAudioService
{
    private readonly IJSRuntime _js;
    private readonly NavigationManager _nav;

    public WebAlarmAudioService(IJSRuntime js, NavigationManager nav)
    {
        _js = js;
        _nav = nav;
    }

    public bool IsPlaying { get; private set; }

    public async Task PlayAlarmAsync(AlarmType alarmType)
    {
        if (_nav.Uri.Contains("shell=mobile", StringComparison.OrdinalIgnoreCase))
        {
            await _js.InvokeVoidAsync("riverSentryAudio.stop");
            IsPlaying = false;
            return;
        }

        var soundFile = alarmType switch
        {
            AlarmType.FloodWarning => "sounds/flood-warning.mp3",
            AlarmType.HighWaterAlarm => "sounds/high-water-alarm.mp3",
            _ => throw new ArgumentOutOfRangeException(nameof(alarmType))
        };

        await _js.InvokeVoidAsync("riverSentryAudio.play", soundFile);
        IsPlaying = true;
    }

    public async Task StopAsync()
    {
        await _js.InvokeVoidAsync("riverSentryAudio.stop");
        IsPlaying = false;
    }
}
