#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Serilog;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Wino.Core.Domain.Enums;

namespace Wino.Platform.Windows.Helpers;

public static partial class NotificationSoundPlayer
{
    private const uint SoundAsync = 0x0001;
    private const uint SoundNoDefault = 0x0002;
    private const uint SoundAlias = 0x00010000;

    private static readonly object FileGate = new();
    private static FilePlayback? CurrentFilePlayback;
    private static long FilePlaybackGeneration;

    public static void Play(NotificationSoundEvent soundEvent)
    {
        StopFile();

        if (soundEvent == NotificationSoundEvent.None)
            return;

        var soundAlias = soundEvent switch
        {
            NotificationSoundEvent.IM => "Notification.IM",
            NotificationSoundEvent.Mail => "Notification.Mail",
            NotificationSoundEvent.Reminder => "Notification.Reminder",
            NotificationSoundEvent.SMS => "Notification.SMS",
            _ => "Notification.Default"
        };

        PlaySound(soundAlias, IntPtr.Zero, SoundAsync | SoundNoDefault | SoundAlias);
    }

    /// <summary>Plays a WAV or MP3 file. A file that cannot be opened stays silent.</summary>
    public static async void PlayFile(string path)
    {
        var previous = InvalidateFilePlayback(out var generation);
        previous?.Dispose();

        MediaPlayer? player = null;
        MediaSource? source = null;
        FilePlayback? playback = null;

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);

            lock (FileGate)
            {
                if (generation != FilePlaybackGeneration)
                    return;
            }

            player = CreateFilePlayer();
            source = MediaSource.CreateFromStorageFile(file);
            playback = new FilePlayback(generation, player, source);
            player = null;
            source = null;

            var installed = false;
            lock (FileGate)
            {
                if (generation == FilePlaybackGeneration && CurrentFilePlayback is null)
                {
                    CurrentFilePlayback = playback;
                    installed = true;
                }
            }

            if (!installed)
            {
                playback.Dispose();
                return;
            }

            playback.Start();
        }
        catch (Exception ex)
        {
            if (playback is not null)
            {
                if (!ReleaseIfCurrent(playback))
                    playback.Dispose();
            }
            else
            {
                if (source is not null)
                {
                    try { source.Dispose(); } catch (Exception) { }
                }

                if (player is not null)
                {
                    try { player.Dispose(); } catch (Exception) { }
                }
            }

            Log.Warning(ex, "Could not play a custom notification sound file.");
        }
    }

    /// <summary>
    /// Plays the sound of a toast that was shown muted. Windows hides toasts while an app is full screen or a
    /// presentation runs, and then the file stays silent too. Do not disturb is not readable here, so the file
    /// still plays while it is on.
    /// </summary>
    public static void PlayFileWithToast(string path)
    {
        if (SHQueryUserNotificationState(out var state) == 0 && state != UserNotificationStateAcceptsNotifications)
            return;

        PlayFile(path);
    }

    public static void StopFile()
    {
        var previous = InvalidateFilePlayback(out _);
        previous?.Dispose();
    }

    private static FilePlayback? InvalidateFilePlayback(out long generation)
    {
        FilePlayback? playback;
        lock (FileGate)
        {
            generation = ++FilePlaybackGeneration;
            playback = CurrentFilePlayback;
            CurrentFilePlayback = null;
        }

        return playback;
    }

    private static bool ReleaseIfCurrent(FilePlayback playback)
    {
        var released = false;
        lock (FileGate)
        {
            if (ReferenceEquals(CurrentFilePlayback, playback))
            {
                CurrentFilePlayback = null;
                if (FilePlaybackGeneration == playback.Generation)
                    FilePlaybackGeneration++;

                released = true;
            }
        }

        if (released)
            playback.Dispose();

        return released;
    }

    private sealed partial class FilePlayback(long generation, MediaPlayer player, MediaSource source) : IDisposable
    {
        private int _disposed;

        public long Generation { get; } = generation;

        public void Start()
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            player.MediaEnded += OnMediaEnded;
            player.MediaFailed += OnMediaFailed;
            player.Source = source;
            player.Play();
        }

        private void OnMediaEnded(MediaPlayer sender, object args) => ReleaseIfCurrent(this);

        private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) => ReleaseIfCurrent(this);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try { player.MediaEnded -= OnMediaEnded; } catch (Exception) { }
            try { player.MediaFailed -= OnMediaFailed; } catch (Exception) { }
            try { player.Source = null; } catch (Exception) { }
            try { source.Dispose(); } catch (Exception) { }
            try { player.Dispose(); } catch (Exception) { }
        }
    }

    private static MediaPlayer CreateFilePlayer()
    {
        var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Alerts };

        // Otherwise the preview appears in the Windows media controls.
        player.CommandManager.IsEnabled = false;

        return player;
    }

    private const int UserNotificationStateAcceptsNotifications = 5;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string soundName, IntPtr moduleHandle, uint flags);
}
