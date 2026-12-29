namespace Egorik.Core.Applications;

public enum DiscordCallAction
{
    AcceptIncoming,
    DeclineIncoming,
    HangUp,
    DismissOrHangUp
}

public static class DiscordCallPhrases
{
    public static IReadOnlyDictionary<string, DiscordCallAction> Actions { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, DiscordCallAction>(
            new Dictionary<string, DiscordCallAction>
            {
                ["ответь на звонок"] = DiscordCallAction.AcceptIncoming,
                ["ответь на вызов"] = DiscordCallAction.AcceptIncoming,
                ["прими звонок"] = DiscordCallAction.AcceptIncoming,
                ["прими вызов"] = DiscordCallAction.AcceptIncoming,
                ["прими звонок в дискорде"] = DiscordCallAction.AcceptIncoming,
                ["ответь на звонок в дискорде"] = DiscordCallAction.AcceptIncoming,
                ["отклони звонок"] = DiscordCallAction.DeclineIncoming,
                ["отклони вызов"] = DiscordCallAction.DeclineIncoming,
                ["отклони звонок в дискорде"] = DiscordCallAction.DeclineIncoming,
                ["заверши звонок"] = DiscordCallAction.HangUp,
                ["заверши вызов"] = DiscordCallAction.HangUp,
                ["положи трубку"] = DiscordCallAction.HangUp,
                ["заверши звонок в дискорде"] = DiscordCallAction.HangUp,
                ["сбрось звонок"] = DiscordCallAction.DismissOrHangUp,
                ["сбрось вызов"] = DiscordCallAction.DismissOrHangUp,
                ["брось звонок"] = DiscordCallAction.DismissOrHangUp,
                ["брось вызов"] = DiscordCallAction.DismissOrHangUp,
                ["сбрось звонок в дискорде"] = DiscordCallAction.DismissOrHangUp,
                ["брось звонок в дискорде"] = DiscordCallAction.DismissOrHangUp,
            });

    public static DiscordCallAction? Parse(string normalizedText) =>
        Actions.TryGetValue(normalizedText, out var action) ? action : null;

    public static bool? ParseIncomingAnswer(string normalizedText) => Parse(normalizedText) switch
    {
        DiscordCallAction.AcceptIncoming => true,
        DiscordCallAction.DeclineIncoming or DiscordCallAction.DismissOrHangUp => false,
        _ => null
    };
}
