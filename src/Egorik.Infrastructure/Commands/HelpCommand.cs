using Egorik.Core.Commands;
using Egorik.Core.Commands.Voice;

namespace Egorik.Infrastructure.Commands;

public sealed class HelpCommand : IAssistantCommand, IVoiceDefinitionProvider
{
    private static readonly string[] Phrases =
    [
        "что ты умеешь",
        "покажи команды",
        "список команд",
        "помощь"
    ];

    public IEnumerable<VoiceBinding> GetVoiceDefinitions()
    {
        yield return VoiceBinding.Fixed(this, Descriptor.Id, Phrases, CommandMatch.Create(1));
    }

    public CommandDescriptor Descriptor { get; } = new(
        "assistant.help",
        "Помощь",
        "Показывает примеры доступных команд.");

    public ValueTask<CommandMatch?> MatchAsync(
        string normalizedText,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Phrases.Contains(normalizedText, StringComparer.Ordinal)
            ? CommandMatch.Create(1)
            : null);

    public ValueTask<CommandResult> ExecuteAsync(
        CommandContext context,
        CommandMatch match,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(CommandResult.Success(
            "Открываю справочник команд.",
            Descriptor.Id,
            ClientAction.OpenCommandCatalog));
}
