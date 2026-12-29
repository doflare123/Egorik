using Egorik.Core.Commands;
using Egorik.Core.Commands.Voice;
using Egorik.Core.Configuration;
using Egorik.Core.Plugins;

namespace Egorik.Infrastructure.Plugins;

public sealed class DeclarativePluginCommand : IAssistantCommand, IVoiceDefinitionProvider
{
    private readonly IPluginCatalog _catalog;
    private readonly IAssistantSettingsService _settings;
    private readonly IReadOnlyDictionary<string, IPluginCapabilityHandler> _handlers;

    public DeclarativePluginCommand(
        IPluginCatalog catalog,
        IAssistantSettingsService settings,
        IEnumerable<IPluginCapabilityHandler> handlers)
    {
        _catalog = catalog;
        _settings = settings;
        _handlers = handlers.ToDictionary(
            handler => handler.Capability,
            StringComparer.Ordinal);
    }

    public CommandDescriptor Descriptor { get; } = new(
        "plugin.command",
        "Команда подключённого плагина",
        "Выполняет декларативную команду через зарегистрированную capability.",
        CommandRisk.Medium);

    public IEnumerable<VoiceBinding> GetVoiceDefinitions()
    {
        foreach (var plugin in _catalog.Plugins.Where(p => !p.IsScriptPlugin))
        {
            foreach (var command in plugin.Commands)
            {
                var manifest = command.Manifest;
                bool Available() => _settings.Current.EnabledPlugins.Contains(plugin.Manifest.Id) &&
                    JsonPluginCatalog.Owns(plugin.Manifest, manifest.Capability) &&
                    _handlers.TryGetValue(manifest.Capability, out var handler) && handler.Risk <= CommandRisk.Medium &&
                    handler.SupportsCommand(plugin.Manifest.Id, manifest.Id);
                if (Available() && command.Dictionary is { } dictionary &&
                    manifest.Prefixes.All(VoiceCatalogSnapshot.IsSpoken) &&
                    dictionary.Entries.All(e => VoiceCatalogSnapshot.IsSpoken(e.Name) && e.Aliases.All(VoiceCatalogSnapshot.IsSpoken)))
                {
                    yield return new VoiceBinding(new(plugin.Manifest.Id, manifest.Id, [.. manifest.Prefixes],
                        new(manifest.EntityArgument, "entity", dictionary.Id)), this,
                        id => command.Entities.Any(e => e.Id == id) ? CreateMatch(plugin, manifest, id!) : null,
                        dictionary, Available);
                }
            }
        }
    }

    private static CommandMatch CreateMatch(LoadedAssistantPlugin plugin, PluginCommandManifest command, string id) =>
        CommandMatch.Create(0.995, ("plugin", plugin.Manifest.Id), ("command", command.Id),
            ("capability", command.Capability), ("entity", id));

    public ValueTask<CommandMatch?> MatchAsync(string normalizedText, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var plugin in _catalog.Plugins.Where(p => !p.IsScriptPlugin && _settings.Current.EnabledPlugins.Contains(p.Manifest.Id)))
        {
            foreach (var command in plugin.Commands)
            {
                foreach (var prefix in command.Manifest.Prefixes.OrderByDescending(value => value.Length))
                {
                    if (normalizedText.StartsWith(prefix + " ", StringComparison.Ordinal) &&
                        command.Dictionary?.Find(normalizedText[(prefix.Length + 1)..]) is { } id)
                    {
                        return ValueTask.FromResult<CommandMatch?>(CreateMatch(plugin, command.Manifest, id));
                    }
                }
            }
        }

        return ValueTask.FromResult<CommandMatch?>(null);
    }

    public async ValueTask<CommandResult> ExecuteAsync(
        CommandContext context,
        CommandMatch match,
        CancellationToken cancellationToken = default)
    {
        var pluginId = match.Argument("plugin");
        var commandId = match.Argument("command");
        var capability = match.Argument("capability");
        var entityId = match.Argument("entity");
        if (pluginId is null || commandId is null || capability is null || entityId is null ||
            !_settings.Current.EnabledPlugins.Contains(pluginId))
        {
            return CommandResult.Failure(
                "Плагин выключен или команда больше недоступна.",
                Descriptor.Id);
        }

        var plugin = _catalog.Plugins.FirstOrDefault(candidate =>
            string.Equals(candidate.Manifest.Id, pluginId, StringComparison.Ordinal));
        var command = plugin?.Commands.FirstOrDefault(candidate =>
            string.Equals(candidate.Manifest.Id, commandId, StringComparison.Ordinal));
        var entity = command?.Entities.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, entityId, StringComparison.Ordinal));
        if (plugin is null || command is null || entity is null ||
            !string.Equals(command.Manifest.Capability, capability, StringComparison.Ordinal) ||
            !JsonPluginCatalog.Owns(plugin.Manifest, capability))
        {
            return CommandResult.Failure(
                "Декларативная команда плагина не прошла повторную проверку.",
                Descriptor.Id);
        }

        if (!_handlers.TryGetValue(capability, out var handler) ||
            handler.Risk > CommandRisk.Medium || !handler.SupportsCommand(pluginId, commandId))
        {
            return CommandResult.Failure(
                "Для capability плагина нет разрешённого локального обработчика.",
                Descriptor.Id);
        }

        return await handler.ExecuteAsync(
            new PluginCapabilityRequest(
                plugin.Manifest.Id,
                command.Manifest.Id,
                entity.Id,
                entity.Name,
                entity.Value),
            cancellationToken);
    }
}
