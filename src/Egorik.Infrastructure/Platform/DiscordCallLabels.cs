namespace Egorik.Infrastructure.Platform;

internal static class DiscordCallLabels
{
    public static IReadOnlyList<string> IncomingLabels { get; } =
    [
        "Incoming Call", "Incoming Voice Call", "Incoming Video Call", "Входящий звонок", "Входящий вызов",
        "Входящий голосовой звонок", "Входящий видеозвонок"
    ];

    public static bool TryReadCaller(IReadOnlyList<string> labels, out string? caller)
    {
        caller = null;
        var texts = labels.Select(label => label.Trim()).Where(label => label.Length > 0)
            .Distinct(StringComparer.Ordinal).ToArray();
        for (var index = 0; index < texts.Length; index++)
        {
            var text = texts[index].TrimEnd('…', '.').TrimEnd();
            if (!IsIncomingLabel(text))
            {
                continue;
            }

            // Discord commonly exposes the display name and the incoming-call label as separate text nodes.
            if (index == 1)
            {
                var name = texts[0];
                caller = ReadName(name);
            }

            return true;
        }

        return false;
    }

    public static string? ReadName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length is > 0 and <= 80 && !IsIncomingLabel(trimmed.TrimEnd('…', '.').TrimEnd())
            ? trimmed
            : null;
    }

    public static bool TryReadRingingChannel(string label, out string? caller)
    {
        caller = null;
        var lastSeparator = label.LastIndexOf(", ", StringComparison.Ordinal);
        if (lastSeparator < 0 || !IsIncomingLabel(label[(lastSeparator + 2)..].Trim()))
        {
            return false;
        }

        var name = label[..lastSeparator].Trim();
        var unreadSeparator = name.LastIndexOf(", ", StringComparison.Ordinal);
        if (unreadSeparator >= 0)
        {
            var unread = name[(unreadSeparator + 2)..];
            if (unread.Length > 0 && char.IsAsciiDigit(unread[0]) &&
                (unread.Contains("непрочитанн", StringComparison.OrdinalIgnoreCase) ||
                 unread.Contains("unread", StringComparison.OrdinalIgnoreCase)))
            {
                name = name[..unreadSeparator];
            }
        }

        caller = ReadName(name);
        return true;
    }

    private static bool IsIncomingLabel(string text) => IncomingLabels.Contains(text, StringComparer.OrdinalIgnoreCase);
}
