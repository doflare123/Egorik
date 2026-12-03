using Egorik.Core.Platform;
using Egorik.Infrastructure.Platform;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class DesktopMediaControlTests
{
    [TestMethod]
    [DataRow(MediaAction.PlayPause, YandexMusicAction.PlayPause)]
    [DataRow(MediaAction.Next, YandexMusicAction.Next)]
    [DataRow(MediaAction.Previous, YandexMusicAction.Previous)]
    [DataRow(MediaAction.Stop, YandexMusicAction.Stop)]
    public async Task CurrentYandexMusicSessionHandlesPlaybackWithoutMediaKeys(
        MediaAction action,
        YandexMusicAction expected)
    {
        using var cancellation = new CancellationTokenSource();
        var playbackResult = new LaunchResult(true, "Команда выполнена.");
        var service = new DesktopMediaControlService(
            (requested, token) =>
            {
                Assert.AreEqual(expected, requested);
                Assert.AreEqual(cancellation.Token, token);
                return ValueTask.FromResult<LaunchResult?>(playbackResult);
            },
            _ => Assert.Fail("Адресная команда не должна дублироваться медиаклавишей."));

        Assert.AreSame(playbackResult, await service.ExecuteAsync(action, cancellation.Token));
    }

    [TestMethod]
    public async Task RejectedYandexMusicCommandDoesNotSendMediaKey()
    {
        var playbackResult = new LaunchResult(false, "Команда отклонена.");
        var service = new DesktopMediaControlService(
            (_, _) => ValueTask.FromResult<LaunchResult?>(playbackResult),
            _ => Assert.Fail("После отказа Яндекс Музыки нельзя повторять команду медиаклавишей."));

        Assert.AreSame(playbackResult, await service.ExecuteAsync(MediaAction.Next));
    }

    [TestMethod]
    public async Task CancellationWhileLookingUpTheCurrentPlayerPreventsMediaKey()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new DesktopMediaControlService(
            (_, _) =>
            {
                cancellation.Cancel();
                return ValueTask.FromResult<LaunchResult?>(null);
            },
            _ => Assert.Fail("Отменённая команда не должна отправлять медиаклавишу."));

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            async () => await service.ExecuteAsync(MediaAction.Stop, cancellation.Token));
    }

    [TestMethod]
    [DataRow(MediaAction.Next, true)]
    [DataRow(MediaAction.Stop, true)]
    [DataRow(MediaAction.VolumeUp, false)]
    [DataRow(MediaAction.Mute, false)]
    public async Task OtherPlayersAndSystemVolumeUseMediaKeys(MediaAction action, bool checksSession)
    {
        var sessionChecks = 0;
        var keys = new List<MediaAction>();
        var service = new DesktopMediaControlService(
            (_, _) =>
            {
                sessionChecks++;
                return ValueTask.FromResult<LaunchResult?>(null);
            },
            keys.Add);

        Assert.IsTrue((await service.ExecuteAsync(action)).IsSuccess);
        Assert.AreEqual(checksSession ? 1 : 0, sessionChecks);
        CollectionAssert.AreEqual(new[] { action }, keys);
    }

    [TestMethod]
    [DataRow("Яндекс Музыка.exe", true)]
    [DataRow(@"C:\Programs\YandexMusic\Яндекс Музыка.exe", true)]
    [DataRow("ru.yandex.desktop.music", true)]
    [DataRow("YandexMusic", true)]
    [DataRow(@"C:\Programs\YandexMusic\browser.exe", false)]
    [DataRow("YandexMusicOtherPlayer.exe", false)]
    [DataRow("msedge.exe", false)]
    public void YandexMusicSessionRequiresKnownIdentifier(string identifier, bool expected) =>
        Assert.AreEqual(expected, WindowsYandexMusicPlayback.IsYandexMusicSession(identifier));
}
