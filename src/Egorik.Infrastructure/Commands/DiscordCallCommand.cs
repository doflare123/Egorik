using Egorik.Core.Applications;
using Egorik.Core.Commands;
using Egorik.Core.Commands.Voice;

namespace Egorik.Infrastructure.Commands;

public sealed class DiscordCallCommand(IDiscordCallClient client) : IAssistantCommand, IVoiceDefinitionProvider
{
    public IEnumerable<VoiceBinding> GetVoiceDefinitions() =>
        DiscordCallPhrases.Actions.GroupBy(pair => pair.Value).Select(group => VoiceBinding.Fixed(this,
            group.Key switch
            {
                DiscordCallAction.AcceptIncoming => "discord.accept",
                DiscordCallAction.DeclineIncoming => "discord.decline",
                DiscordCallAction.HangUp => "discord.hang_up",
                DiscordCallAction.DismissOrHangUp => "discord.dismiss_or_hang_up",
                _ => throw new InvalidOperationException()
            }, group.Select(pair => pair.Key), CommandMatch.Create(1, ("action", group.Key.ToString()))));

    public CommandDescriptor Descriptor { get; } = new(
        "discord.call.respond", "Звонки Discord", "Принять или отклонить входящий звонок, завершить текущий разговор.", CommandRisk.Medium);

    public ValueTask<CommandMatch?> MatchAsync(string normalizedText, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(DiscordCallPhrases.Parse(normalizedText) is { } action
            ? CommandMatch.Create(1, ("action", action.ToString()))
            : null);
    }

    public async ValueTask<CommandResult> ExecuteAsync(
        CommandContext context, CommandMatch match, CancellationToken cancellationToken = default)
    {
        if (!Enum.TryParse<DiscordCallAction>(match.Argument("action"), out var action) || !Enum.IsDefined(action))
        {
            return CommandResult.Failure("Не удалось распознать действие со звонком Discord.", Descriptor.Id);
        }

        if (action != DiscordCallAction.HangUp)
        {
            var call = await client.GetIncomingCallAsync(cancellationToken);
            if (call is not null)
            {
                var accept = action == DiscordCallAction.AcceptIncoming;
                if (!await client.TryRespondAsync(call, accept, cancellationToken))
                {
                    return CommandResult.Failure("Входящий звонок больше недоступен в окне Discord.", Descriptor.Id);
                }

                return CommandResult.Success(accept ? "Принимаю звонок Discord." : "Отклоняю звонок Discord.", Descriptor.Id);
            }
        }

        if (action is DiscordCallAction.HangUp or DiscordCallAction.DismissOrHangUp)
        {
            return await client.TryHangUpAsync(cancellationToken)
                ? CommandResult.Success("Завершаю текущий разговор в Discord.", Descriptor.Id)
                : CommandResult.Failure("Не вижу доступной кнопки завершения текущего разговора в Discord.", Descriptor.Id);
        }

        return CommandResult.Failure(
            "Не вижу входящего звонка в Discord. Если вызов ещё идёт, разверни окно Discord и повтори команду.",
            Descriptor.Id);
    }
}
