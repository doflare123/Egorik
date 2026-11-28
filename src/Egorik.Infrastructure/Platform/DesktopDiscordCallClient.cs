using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Egorik.Core.Applications;
using Rect = System.Windows.Rect;

namespace Egorik.Infrastructure.Platform;

public sealed class DesktopDiscordCallClient : IDiscordCallClient
{
    private static readonly Condition DeclineButtons = ButtonNames(
        "Decline", "Decline Call", "Decline Incoming Call", "Отклонить", "Отклонить звонок", "Отклонить вызов");

    private static readonly Condition AcceptButtons = ButtonNames(
        "Join Call", "Join the Call", "Accept Call", "Accept", "Answer Incoming Call", "Присоединиться к звонку",
        "Принять звонок", "Ответить на звонок", "Принять вызов", "Ответить");

    private static readonly Condition VoiceJoinButtons = ButtonNames(
        "Join Call", "Join Voice Call", "Присоединиться к звонку", "Присоединиться к голосовому звонку");

    private static readonly Condition VideoJoinButtons = ButtonNames(
        "Join Video Call", "Join with Video", "Присоединиться к видеозвонку", "Присоединиться с видео");

    private static readonly Condition ChannelLinks = new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TreeItem));

    private static readonly Condition TextElements = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
    private static readonly Condition Documents = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
    private static readonly Condition CallHeaders = new AndCondition(TextElements,
        Names(DiscordCallLabels.IncomingLabels.SelectMany(label => new[] { label, label + "...", label + "…" })));

    private static readonly Condition ConnectedStatus = Names([
        "Voice Connected", "Video Connected", "Голосовая связь подключена", "Видео подключено",
        "Voice Call Info", "Video Call Info", "Video Info", "О голосовом звонке", "Сведения о видео",
        "О голосовом звонке Голосовая связь подключена", "Сведения о видео Видео подключено",
        "Voice Call Info Voice Connected", "Video Call Info Video Connected", "Video Info Video Connected"]);

    private static readonly Condition HangUpButtons = ButtonNames(
        "Disconnect", "End Call", "Отключиться", "Завершить звонок");

    public async ValueTask<DiscordIncomingCall?> GetIncomingCallAsync(CancellationToken cancellationToken) =>
        await Task.Run(() => FindCall(cancellationToken)?.Call, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> TryRespondAsync(
        DiscordIncomingCall call, bool accept, CancellationToken cancellationToken) =>
        await Task.Run(() => Respond(call, accept, cancellationToken), cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> TryHangUpAsync(CancellationToken cancellationToken) =>
        await Task.Run(() =>
        {
            try
            {
                return TryInvoke(FindHangUpButton(cancellationToken), cancellationToken);
            }
            catch (Exception error) when (IsUnavailable(error))
            {
                Debug.WriteLine($"Не удалось завершить разговор Discord: {error.Message}");
                return false;
            }
        }, cancellationToken).ConfigureAwait(false);

    private static bool Respond(DiscordIncomingCall expected, bool accept, CancellationToken cancellationToken)
    {
        try
        {
            var target = FindCall(cancellationToken);
            if (target is null || target.Call.Id != expected.Id)
            {
                return false;
            }

            return TryInvoke(accept ? target.Accept : target.Decline, cancellationToken);
        }
        catch (Exception error) when (IsUnavailable(error))
        {
            Debug.WriteLine($"Не удалось ответить на вызов Discord: {error.Message}");
            return false;
        }
    }

    private static CallButtons? FindCall(CancellationToken cancellationToken)
    {
        CallButtons? candidate = null;
        foreach (var (processId, root) in GetDiscordRoots(cancellationToken))
        {
            try
            {
                foreach (var match in FindCallsInWindow(processId, root, cancellationToken))
                {
                    if (candidate is not null && candidate.Call.Id != match.Call.Id)
                    {
                        return null;
                    }

                    if (candidate?.Call.CallerName is null)
                    {
                        candidate = match;
                    }
                }
            }
            catch (Exception error) when (IsUnavailable(error))
            {
                Debug.WriteLine($"Не удалось прочитать входящий вызов Discord: {error.Message}");
            }
        }

        return candidate;
    }

    private static IEnumerable<CallButtons> FindCallsInWindow(
        int processId, AutomationElement root, CancellationToken cancellationToken)
    {
        foreach (AutomationElement header in root.FindAll(TreeScope.Descendants, CallHeaders))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (MatchCall(processId, header, cancellationToken) is { } popup)
            {
                yield return popup;
            }
        }

        // Discord can render the incoming call directly in the open DM instead of using the popup.
        var pairs = new List<(AutomationElement Accept, AutomationElement Decline, bool HasVideoOption)>();
        foreach (AutomationElement decline in root.FindAll(TreeScope.Descendants, DeclineButtons))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (GetInvokePattern(decline) is not null && FindIncomingCallRow(decline) is { } row)
            {
                pairs.Add((row.Accept, decline, row.HasVideoOption));
            }
        }

        if (pairs.Count != 1)
        {
            yield break;
        }

        var (accept, reject, hasVideoOption) = pairs[0];
        var ringingChannels = ReadRingingChannels(root, cancellationToken);
        if (ringingChannels.Count > 1)
        {
            yield break;
        }

        if (ringingChannels.Count == 1 || hasVideoOption)
        {
            yield return CreateCall(processId, accept, reject, ringingChannels.SingleOrDefault());
        }
    }

    private static (AutomationElement Accept, bool HasVideoOption)? FindIncomingCallRow(AutomationElement decline)
    {
        var bounds = decline.Current.BoundingRectangle;
        var walker = TreeWalker.RawViewWalker;
        var container = walker.GetParent(decline);
        for (var depth = 0; depth < 3 && container is not null; depth++)
        {
            if (container.Current.ControlType == ControlType.Document || container.Current.ControlType == ControlType.Window)
            {
                break;
            }

            var accept = FindUniqueButton(container, VoiceJoinButtons, box => AreAdjacentButtons(bounds, box));
            if (accept is not null)
            {
                var acceptBounds = accept.Current.BoundingRectangle;
                return (accept, FindUniqueButton(container, VideoJoinButtons, box => AreAdjacentButtons(acceptBounds, box)) is not null);
            }

            container = walker.GetParent(container);
        }

        return null;
    }

    private static HashSet<string?> ReadRingingChannels(AutomationElement root, CancellationToken cancellationToken)
    {
        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        var callers = new HashSet<string?>(StringComparer.Ordinal);
        using (cache.Activate())
        {
            foreach (AutomationElement channel in root.FindAll(TreeScope.Descendants, ChannelLinks))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (DiscordCallLabels.TryReadRingingChannel(channel.Cached.Name, out var caller))
                {
                    callers.Add(caller);
                }
            }
        }

        return callers;
    }

    internal static bool AreAdjacentButtons(Rect first, Rect second)
    {
        if (first.IsEmpty || second.IsEmpty || first.Height <= 0 || second.Height <= 0)
        {
            return false;
        }

        var gap = Math.Max(first.Left, second.Left) - Math.Min(first.Right, second.Right);
        var height = Math.Max(first.Height, second.Height);
        var verticalDistance = Math.Abs(first.Top + first.Height / 2 - second.Top - second.Height / 2);
        return gap >= 0 && gap <= height * 2 && verticalDistance <= height / 2;
    }

    private static AutomationElement? FindHangUpButton(CancellationToken cancellationToken)
    {
        AutomationElement? candidate = null;
        foreach (var (_, root) in GetDiscordRoots(cancellationToken))
        {
            try
            {
                foreach (AutomationElement status in root.FindAll(TreeScope.Descendants, ConnectedStatus))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var button = FindHangUpNearStatus(status);
                    if (button is null)
                    {
                        continue;
                    }

                    if (candidate is not null && candidate != button)
                    {
                        return null;
                    }

                    candidate = button;
                }
            }
            catch (Exception error) when (IsUnavailable(error))
            {
                Debug.WriteLine($"Не удалось прочитать состояние разговора Discord: {error.Message}");
            }
        }

        return candidate;
    }

    private static AutomationElement? FindHangUpNearStatus(AutomationElement status)
    {
        if (status.Current.IsOffscreen)
        {
            return null;
        }

        var walker = TreeWalker.RawViewWalker;
        var container = walker.GetParent(status);
        for (var depth = 0; depth < 5 && container is not null; depth++)
        {
            if (container.Current.ControlType == ControlType.Document || container.Current.ControlType == ControlType.Window)
            {
                break;
            }

            var button = FindUniqueButton(container, HangUpButtons);
            if (button is not null)
            {
                return button;
            }

            container = walker.GetParent(container);
        }

        return null;
    }

    private static IEnumerable<(int ProcessId, AutomationElement Root)> GetDiscordRoots(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            yield break;
        }

        var processes = Process.GetProcessesByName("Discord");
        try
        {
            foreach (var process in processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AutomationElement[] roots;
                try
                {
                    var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
                        new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id));
                    roots = windows.Cast<AutomationElement>()
                        .SelectMany(window => GetSearchRoots(window, process.Id, cancellationToken)).ToArray();
                }
                catch (Exception error) when (IsUnavailable(error) || error is InvalidOperationException)
                {
                    Debug.WriteLine($"Окно Discord недоступно: {error.Message}");
                    continue;
                }

                foreach (var root in roots)
                {
                    yield return (process.Id, root);
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static IEnumerable<AutomationElement> GetSearchRoots(
        AutomationElement window, int processId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return window;
        var document = window.FindFirst(TreeScope.Descendants, Documents);
        if (document is not null && TreeWalker.RawViewWalker.GetFirstChild(document) is not null)
        {
            yield break;
        }

        foreach (var renderer in DiscordRendererWindows.Find(window.Current.NativeWindowHandle, processId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            DiscordRendererWindows.RequestAccessibility(renderer);
            yield return AutomationElement.FromHandle(renderer);
        }
    }

    private static CallButtons? MatchCall(int processId, AutomationElement header, CancellationToken cancellationToken)
    {
        if (header.Current.IsOffscreen)
        {
            return null;
        }

        var walker = TreeWalker.RawViewWalker;
        var container = walker.GetParent(header);
        for (var depth = 0; depth < 8 && container is not null; depth++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var type = container.Current.ControlType;
            if (type == ControlType.Document || type == ControlType.Window)
            {
                return MatchUngroupedCall(processId, header, container);
            }

            var accept = FindUniqueButton(container, AcceptButtons);
            var decline = FindUniqueButton(container, DeclineButtons);
            if (accept is not null && decline is not null)
            {
                var texts = container.FindAll(TreeScope.Descendants, TextElements).Cast<AutomationElement>();
                var labels = texts.Take(10).Select(text => text.Current.Name).Prepend(container.Current.Name).ToArray();
                DiscordCallLabels.TryReadCaller(labels, out var caller);
                return CreateCall(processId, accept, decline, caller ?? ReadAdjacentName(header));
            }

            container = walker.GetParent(container);
        }

        return null;
    }

    private static CallButtons? MatchUngroupedCall(int processId, AutomationElement header, AutomationElement scope)
    {
        // A Discord call card can be flattened into the Chromium document's accessibility tree.
        // The heading sits above a row with decline on the left and join on the right.
        var title = header.Current.BoundingRectangle;
        if (title.IsEmpty || title.Height <= 0)
        {
            return null;
        }

        var centerX = title.Left + title.Width / 2;
        var accept = FindUniqueButton(scope, AcceptButtons, bounds =>
            IsInCallButtonRow(title, bounds) && bounds.Right > centerX);
        if (accept is null)
        {
            return null;
        }

        var join = accept.Current.BoundingRectangle;
        var decline = FindUniqueButton(scope, DeclineButtons, bounds => IsInCallButtonRow(title, bounds) &&
            bounds.Right <= join.Left && join.Left - bounds.Right <= title.Height * 10 &&
            Math.Abs(bounds.Top - join.Top) <= title.Height && bounds.Left < centerX);

        return decline is null ? null : CreateCall(processId, accept, decline, ReadAdjacentName(header));
    }

    private static bool IsInCallButtonRow(Rect title, Rect button) => !button.IsEmpty &&
        button.Top >= title.Bottom - title.Height / 2 && button.Top <= title.Bottom + title.Height * 6 &&
        button.Right > title.Left - title.Height * 7 && button.Left < title.Right + title.Height * 7;

    private static string? ReadAdjacentName(AutomationElement header)
    {
        var sibling = TreeWalker.RawViewWalker.GetPreviousSibling(header);
        return sibling?.Current.ControlType == ControlType.Text && !sibling.Current.IsOffscreen
            ? DiscordCallLabels.ReadName(sibling.Current.Name)
            : null;
    }

    private static AutomationElement? FindUniqueButton(
        AutomationElement scope, Condition condition, Predicate<Rect>? withinCall = null)
    {
        var matches = scope.FindAll(TreeScope.Descendants, condition).Cast<AutomationElement>()
            .Where(button => (withinCall is null || withinCall(button.Current.BoundingRectangle)) &&
                GetInvokePattern(button) is not null).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static CallButtons CreateCall(
        int processId, AutomationElement accept, AutomationElement decline, string? caller)
    {
        var id = $"{processId}:{RuntimeId(accept)}:{RuntimeId(decline)}";
        return new CallButtons(new DiscordIncomingCall(id, caller), accept, decline);
    }

    private static InvokePattern? GetInvokePattern(AutomationElement button) =>
        button.Current.IsEnabled && !button.Current.IsOffscreen &&
        button.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)
            ? (InvokePattern)pattern
            : null;

    private static bool TryInvoke(AutomationElement? button, CancellationToken cancellationToken)
    {
        if (button is null || GetInvokePattern(button) is not { } invoke)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        invoke.Invoke();
        return true;
    }

    private static Condition ButtonNames(params string[] buttonNames) => new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), Names(buttonNames));

    private static Condition Names(IEnumerable<string> labels) => new OrCondition(labels.Select(name =>
        (Condition)new PropertyCondition(AutomationElement.NameProperty, name, PropertyConditionFlags.IgnoreCase)).ToArray());

    private static string RuntimeId(AutomationElement element) => string.Join('.', element.GetRuntimeId());

    private static bool IsUnavailable(Exception error) =>
        error is ElementNotAvailableException or ElementNotEnabledException or COMException;

    private sealed record CallButtons(DiscordIncomingCall Call, AutomationElement Accept, AutomationElement Decline);
}
