using Egorik.Core.Commands;
using Egorik.Core.Configuration;
using Egorik.Core.Platform;
using Egorik.Core.Commands.Voice;

namespace Egorik.Infrastructure.Commands;

public sealed class OpenApplicationCommand(
    IAssistantSettingsService settings,
    IApplicationLauncher launcher) : IAssistantCommand, IVoiceDefinitionProvider
{
    internal static readonly string[] Prefixes = ["открой", "запусти"];

    public IEnumerable<VoiceBinding> GetVoiceDefinitions()
    {
        var current = settings.Current;
        current.EnsureVoiceIds();
        var keys = current.Applications.Keys.Where(VoiceCatalogSnapshot.IsSpoken)
            .ToDictionary(key => current.ApplicationIds[key], key => key);
        var dictionary = new VoiceDictionary("builtin/applications",
            [.. keys.Select(pair => new VoiceEntry(pair.Key, pair.Value, []))]);
        yield return new VoiceBinding(new("builtin", Descriptor.Id, [.. Prefixes],
            new("application", "entity", dictionary.Id)), this,
            id => id is not null && keys.TryGetValue(id, out var key) &&
                settings.Current.ApplicationIds.GetValueOrDefault(key) == id && settings.Current.Applications.ContainsKey(key)
                ? CommandMatch.Create(0.88, ("application", key)) : null, dictionary);
    }

    public CommandDescriptor Descriptor { get; } = new(
        "application.open",
        "Открыть приложение",
        "Открывает настроенное приложение по имени.");

    public ValueTask<CommandMatch?> MatchAsync(
        string normalizedText,
        CancellationToken cancellationToken = default)
    {
        var target = CommandText.AfterPrefix(normalizedText, Prefixes);
        if (target is null || target.Length == 0)
        {
            return ValueTask.FromResult<CommandMatch?>(null);
        }

        var application = KnownEntityMatcher.FindUniqueMatch(settings.Current.Applications.Keys, target);

        return ValueTask.FromResult(application is null
            ? null
            : CommandMatch.Create(0.88, ("application", application)));
    }

    public async ValueTask<CommandResult> ExecuteAsync(
        CommandContext context,
        CommandMatch match,
        CancellationToken cancellationToken = default)
    {
        var alias = match.Argument("application");
        if (alias is null || !settings.Current.Applications.TryGetValue(alias, out var target))
        {
            return CommandResult.Failure("Приложение не настроено.", Descriptor.Id);
        }

        var result = await launcher.LaunchAsync(target, cancellationToken);
        return result.IsSuccess
            ? CommandResult.Success($"Открываю {alias}.", Descriptor.Id)
            : CommandResult.Failure(result.Message, Descriptor.Id);
    }
}
