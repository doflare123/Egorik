using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Egorik.Core.Platform;
using Windows.Media.Control;

namespace Egorik.Infrastructure.Platform;

[SupportedOSPlatform("windows10.0.17763")]
internal static class WindowsYandexMusicPlayback
{
    internal static bool IsYandexMusicSession(string sourceAppId) =>
        string.Equals(sourceAppId, "ru.yandex.desktop.music", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(sourceAppId) is { } name &&
        (string.Equals(name, DesktopYandexMusicController.ExecutableName, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(name, "Яндекс Музыка", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(name, "YandexMusic", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(name, "YandexMusic.exe", StringComparison.OrdinalIgnoreCase));

    internal static async ValueTask<LaunchResult?> TryExecuteCurrentAsync(
        YandexMusicAction action,
        CancellationToken cancellationToken)
    {
        GlobalSystemMediaTransportControlsSession? session;
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()
                .AsTask(cancellationToken);
            session = manager.GetCurrentSession();
            if (session is null || !IsYandexMusicSession(session.SourceAppUserModelId))
            {
                return null;
            }
        }
        catch (Exception exception) when (IsSessionError(exception))
        {
            Trace.WriteLine($"Не удалось определить текущую медиасессию Windows: {exception.Message}");
            return null;
        }

        return await ExecuteAsync(session, action, cancellationToken);
    }

    internal static async ValueTask<LaunchResult> ExecuteAsync(
        GlobalSystemMediaTransportControlsSession session,
        YandexMusicAction action,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var operation = action switch
            {
                YandexMusicAction.PlayPause => session.TryTogglePlayPauseAsync(),
                YandexMusicAction.Next => session.TrySkipNextAsync(),
                YandexMusicAction.Previous => session.TrySkipPreviousAsync(),
                YandexMusicAction.Stop => session.TryPauseAsync(),
                _ => null
            };
            return operation is not null && await operation.AsTask(cancellationToken)
                ? new LaunchResult(true, "Команда выполнена в Яндекс Музыке.")
                : new LaunchResult(false, "Яндекс Музыка отклонила медиакоманду.");
        }
        catch (Exception exception) when (IsSessionError(exception))
        {
            return new LaunchResult(false, $"Не удалось управлять медиасессией Яндекс Музыки: {exception.Message}");
        }
    }

    internal static bool IsSessionError(Exception exception) =>
        exception is UnauthorizedAccessException or InvalidOperationException or COMException;
}
