using AVFoundation;
using Foundation;
using UIKit;

namespace RiverSentry.Mobile.Services;

public partial class AlarmNotificationService
{
    private AVAudioPlayer? _foregroundAudioPlayer;

    partial void StartForegroundAlarmSound(string alarmType)
    {
        UIApplication.SharedApplication.BeginInvokeOnMainThread(() => StartForegroundAlarmSoundOnMainThread(alarmType));
    }

    private void StartForegroundAlarmSoundOnMainThread(string alarmType)
    {
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active)
        {
            return;
        }

        var soundFile = GetNotificationSound(alarmType);
        if (string.IsNullOrWhiteSpace(soundFile))
        {
            return;
        }

        var soundPath = ResolveSoundPath(soundFile);

        if (string.IsNullOrWhiteSpace(soundPath))
        {
            return;
        }

        StopForegroundAlarmSoundOnMainThread();

        try
        {
            var session = AVAudioSession.SharedInstance();
            session.SetCategory(AVAudioSessionCategory.Playback);
            session.SetActive(true);

            var player = AVAudioPlayer.FromUrl(NSUrl.FromFilename(soundPath));
            if (player is null)
            {
                return;
            }

            _foregroundAudioPlayer = player;
            _foregroundAudioPlayer.NumberOfLoops = 0;
            _foregroundAudioPlayer.Volume = 1.0f;
            _foregroundAudioPlayer.PrepareToPlay();
            _foregroundAudioPlayer.Play();
        }
        catch
        {
            // Best effort only; the local notification still shows and vibrates.
        }
    }

    partial void StopForegroundAlarmSound()
    {
        UIApplication.SharedApplication.BeginInvokeOnMainThread(StopForegroundAlarmSoundOnMainThread);
    }

    private static string? ResolveSoundPath(string soundFile)
    {
        var resourceName = Path.GetFileNameWithoutExtension(soundFile);
        var resourceExtension = Path.GetExtension(soundFile).TrimStart('.');
        var candidates = new[]
        {
            NSBundle.MainBundle.PathForResource(resourceName, resourceExtension),
            NSBundle.MainBundle.PathForResource(resourceName, resourceExtension, "Resources"),
            Path.Combine(NSBundle.MainBundle.BundlePath, soundFile),
            Path.Combine(NSBundle.MainBundle.BundlePath, "Resources", soundFile),
        };

        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }

    private void StopForegroundAlarmSoundOnMainThread()
    {
        _foregroundAudioPlayer?.Stop();
        _foregroundAudioPlayer?.Dispose();
        _foregroundAudioPlayer = null;
    }
}
