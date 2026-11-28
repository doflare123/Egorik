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
    public static DiscordCallAction? Parse(string normalizedText) => normalizedText switch
    {
        "ответь на звонок" or "ответь на вызов" or "прими звонок" or "прими вызов" or
            "прими звонок в дискорде" or "ответь на звонок в дискорде" => DiscordCallAction.AcceptIncoming,
        "отклони звонок" or "отклони вызов" or "отклони звонок в дискорде" => DiscordCallAction.DeclineIncoming,
        "заверши звонок" or "заверши вызов" or "положи трубку" or
            "заверши звонок в дискорде" => DiscordCallAction.HangUp,
        "сбрось звонок" or "сбрось вызов" or "брось звонок" or "брось вызов" or
            "сбрось звонок в дискорде" or "брось звонок в дискорде" => DiscordCallAction.DismissOrHangUp,
        _ => null
    };

    public static bool? ParseIncomingAnswer(string normalizedText) => Parse(normalizedText) switch
    {
        DiscordCallAction.AcceptIncoming => true,
        DiscordCallAction.DeclineIncoming or DiscordCallAction.DismissOrHangUp => false,
        _ => null
    };
}
