using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Accessibility;
using Egorik.Core.Platform;

namespace Egorik.Infrastructure.Platform;

public sealed partial class DesktopYandexMusicWindowService
{
    public async ValueTask<LaunchResult?> TryStartMyWaveAsync(
        bool waitForStartup,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        try
        {
            return await Task.Run(() => StartMyWaveInWindowAsync(waitForStartup, token), token)
                .WaitAsync(token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new LaunchResult(false, "Кнопка запуска Моей волны недоступна. Открой Мою волну в Яндекс Музыке и повтори команду.");
        }
    }

    [SupportedOSPlatform("windows")]
    private async Task<LaunchResult?> StartMyWaveInWindowAsync(
        bool waitForStartup,
        CancellationToken cancellationToken)
    {
        var (isRunning, window) = FindWindow(cancellationToken);
        if (!isRunning && !waitForStartup)
        {
            return null;
        }

        nint shownWindow = 0;
        var openedWavePage = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (window != 0)
            {
                if (window != shownWindow)
                {
                    var show = ShowWindow(window);
                    if (!show.IsSuccess)
                    {
                        return show;
                    }

                    shownWindow = window;
                    openedWavePage = false;
                }

                try
                {
                    if (GetAccessibleContent(window) is { } content &&
                        TryUseWaveControls(content, ref openedWavePage, cancellationToken) is { } result)
                    {
                        return result;
                    }
                }
                catch (COMException exception)
                {
                    Trace.WriteLine(
                        $"Не удалось прочитать элементы Яндекс Музыки при запуске Моей волны: {exception.Message}");
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
            (_, window) = FindWindow(cancellationToken);
        }
    }

    private static LaunchResult? TryUseWaveControls(
        AccessibleControl content,
        ref bool openedWavePage,
        CancellationToken cancellationToken)
    {
        const int paneRole = 0x10;
        const int linkRole = 0x1e;
        const int buttonRole = 0x2b;

        if (!openedWavePage &&
            Uri.TryCreate(content.Element.get_accValue(content.ChildId), UriKind.Absolute, out var page) &&
            page.Scheme == "music-application" && page.Host == "desktop" && page.AbsolutePath != "/")
        {
            var link = FindControl(content, linkRole, "Моя волна", "My Vibe", cancellationToken);
            openedWavePage = link?.TryInvoke(cancellationToken) == true;
            return null;
        }

        var wave = FindControl(content, paneRole, "Моя волна", "My Vibe", cancellationToken);
        var player = wave is null ? null : FindControl(wave, paneRole, "Плеер", "Player", cancellationToken);
        var pause = player is null
            ? FindControl(content, buttonRole, "Пауза Моей волны", "Pause My Vibe", cancellationToken)
            : FindControl(player, buttonRole, "Пауза", "Pause", cancellationToken);
        if (pause?.IsAvailable == true)
        {
            return new LaunchResult(true, "Моя волна уже играет.");
        }

        var play = player is null
            ? FindControl(content, buttonRole, "Воспроизведение Моей волны", "Play My Vibe", cancellationToken)
            : FindControl(player, buttonRole, "Воспроизведение", "Play", cancellationToken);
        if (play?.TryInvoke(cancellationToken) == true)
        {
            return new LaunchResult(true, "Моя волна запущена.");
        }

        if (wave is null && play is null && !openedWavePage)
        {
            var link = FindControl(content, linkRole, "Моя волна", "My Vibe", cancellationToken);
            openedWavePage = link?.TryInvoke(cancellationToken) == true;
        }

        return null;
    }

    private static AccessibleControl? GetAccessibleContent(nint window)
    {
        nint renderer = 0;
        var className = new StringBuilder(64);
        _ = EnumChildWindows(window, (handle, parameter) =>
        {
            _ = GetClassName(handle, className, className.Capacity);
            if (className.ToString() != "Chrome_RenderWidgetHostHWND")
            {
                return true;
            }

            renderer = handle;
            return false;
        }, 0);

        const uint objectIdClient = 0xfffffffc;
        var accessibleId = typeof(IAccessible).GUID;
        var result = AccessibleObjectFromWindow(renderer != 0 ? renderer : window, objectIdClient, accessibleId, out var accessible);
        return result >= 0 && accessible is not null ? new AccessibleControl(accessible, 0) : null;
    }

    private static AccessibleControl? FindControl(
        AccessibleControl root,
        int role,
        string russianName,
        string englishName,
        CancellationToken cancellationToken)
    {
        var pending = new Queue<AccessibleControl>();
        pending.Enqueue(root);
        const int maxVisits = 180;
        for (var visited = 0; visited < maxVisits && pending.TryDequeue(out var control); visited++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (control.Element.get_accRole(control.ChildId) is int elementRole && elementRole == role)
            {
                var name = control.Element.get_accName(control.ChildId);
                if (string.Equals(name, russianName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, englishName, StringComparison.OrdinalIgnoreCase))
                {
                    return control;
                }
            }

            if (control.ChildId != 0)
            {
                continue;
            }

            var count = Math.Min(control.Element.accChildCount, maxVisits - visited - pending.Count);
            if (count <= 0)
            {
                continue;
            }

            var children = new object[count];
            if (AccessibleChildren(control.Element, 0, count, children, out var obtained) < 0)
            {
                continue;
            }

            foreach (var child in children.AsSpan(0, obtained))
            {
                if (child is IAccessible element)
                {
                    pending.Enqueue(new AccessibleControl(element, 0));
                }
                else if (child is int childId && childId > 0)
                {
                    pending.Enqueue(new AccessibleControl(control.Element, childId));
                }
            }
        }

        return null;
    }

    private sealed record AccessibleControl(IAccessible Element, int ChildId)
    {
        public bool IsAvailable
        {
            get
            {
                const int unavailableOrInvisible = 0x1 | 0x8000;
                return Element.get_accState(ChildId) is int state && (state & unavailableOrInvisible) == 0;
            }
        }

        public bool TryInvoke(CancellationToken cancellationToken)
        {
            if (!IsAvailable || string.IsNullOrEmpty(Element.get_accDefaultAction(ChildId)))
            {
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            Element.accDoDefaultAction(ChildId);
            return true;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint window, EnumWindowsCallback callback, nint parameter);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder className, int size);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(
        nint window,
        uint objectId,
        in Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible? accessible);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(
        [MarshalAs(UnmanagedType.Interface)] IAccessible parent,
        int start,
        int count,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Struct, SizeParamIndex = 2)] object[] children,
        out int obtained);
}
