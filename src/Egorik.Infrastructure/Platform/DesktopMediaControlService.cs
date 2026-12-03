using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Egorik.Core.Platform;

namespace Egorik.Infrastructure.Platform;

public sealed partial class DesktopMediaControlService : IMediaControlService
{
    private readonly Func<YandexMusicAction, CancellationToken, ValueTask<LaunchResult?>> _tryYandexMusicPlayback;
    private readonly Action<MediaAction> _sendMediaKey;

    public DesktopMediaControlService()
        : this(TryYandexMusicPlaybackAsync, SendWindowsMediaKey)
    {
    }

    internal DesktopMediaControlService(
        Func<YandexMusicAction, CancellationToken, ValueTask<LaunchResult?>> tryYandexMusicPlayback,
        Action<MediaAction> sendMediaKey)
    {
        _tryYandexMusicPlayback = tryYandexMusicPlayback;
        _sendMediaKey = sendMediaKey;
    }

    public async ValueTask<LaunchResult> ExecuteAsync(
        MediaAction action,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!OperatingSystem.IsWindows())
        {
            return new LaunchResult(
                false,
                "Управление медиа для этой операционной системы ещё не подключено.");
        }

        YandexMusicAction? playbackAction = action switch
        {
            MediaAction.PlayPause => YandexMusicAction.PlayPause,
            MediaAction.Next => YandexMusicAction.Next,
            MediaAction.Previous => YandexMusicAction.Previous,
            MediaAction.Stop => YandexMusicAction.Stop,
            _ => null
        };
        if (playbackAction is { } yandexAction &&
            await _tryYandexMusicPlayback(yandexAction, cancellationToken) is { } result)
        {
            return result;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _sendMediaKey(action);
        return new LaunchResult(true, "Медиа-команда выполнена.");
    }

    private static ValueTask<LaunchResult?> TryYandexMusicPlaybackAsync(
        YandexMusicAction action,
        CancellationToken cancellationToken) =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)
            ? WindowsYandexMusicPlayback.TryExecuteCurrentAsync(action, cancellationToken)
            : ValueTask.FromResult<LaunchResult?>(null);

    private static void SendWindowsMediaKey(MediaAction action)
    {
        const uint keyUp = 0x0002;
        var virtualKey = action switch
        {
            MediaAction.PlayPause => 0xB3,
            MediaAction.Next => 0xB0,
            MediaAction.Previous => 0xB1,
            MediaAction.Stop => 0xB2,
            MediaAction.VolumeUp => 0xAF,
            MediaAction.VolumeDown => 0xAE,
            MediaAction.Mute => 0xAD,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        NativeMethods.KeybdEvent((byte)virtualKey, 0, 0, UIntPtr.Zero);
        NativeMethods.KeybdEvent((byte)virtualKey, 0, keyUp, UIntPtr.Zero);
    }

    private static partial class NativeMethods
    {
        [LibraryImport("user32.dll", EntryPoint = "keybd_event")]
        internal static partial void KeybdEvent(
            byte virtualKey,
            byte scanCode,
            uint flags,
            UIntPtr extraInfo);
    }
}
