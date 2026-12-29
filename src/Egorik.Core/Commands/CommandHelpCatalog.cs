using Egorik.Core.Configuration;
using Egorik.Core.Commands.Voice;
using Egorik.Core.Plugins;

namespace Egorik.Core.Commands;

public sealed record CommandHelpEntry(string Title, string Description, string Examples, string Source);

public static class CommandHelpCatalog
{
    public static IReadOnlyList<CommandHelpEntry> Build(
        IReadOnlyList<CommandDescriptor> commands,
        IReadOnlyList<LoadedAssistantPlugin> plugins,
        AssistantSettings settings, IEnumerable<VoiceBinding>? definitions = null)
    {
        var bindings = (definitions ?? []).OrderBy(b => b.Command.Id).ToArray();
        string Examples(string source, string? id = null)
        {
            var examples = bindings.Where(b => b.Command.Source == source &&
                    (id is null || (source == "builtin" ? b.Handler?.Descriptor.Id : b.Command.Id) == id))
                .SelectMany(b => b.Command.Phrases.Take(2).Select(phrase => b.Dictionary is { } dictionary
                    ? $"{phrase} {dictionary.Entries[0].Aliases.FirstOrDefault() ?? dictionary.Entries[0].Name}"
                    : phrase)).ToList();
            var fallback = source == "builtin" ? BuiltInExamples(id!) : "";
            if (fallback.Length > 0) examples.Add(fallback);
            return string.Join("; ", examples);
        }

        var entries = commands.Where(command => !command.Id.StartsWith("plugin.", StringComparison.Ordinal))
            .Select(command => new CommandHelpEntry(
                command.Title, command.Description, Examples("builtin", command.Id), "Встроенная команда"))
            .ToList();

        foreach (var scenario in bindings.Where(b => b.Command.Source == "scenario"))
        {
            entries.Add(new(scenario.Command.Phrases[0], "Запускает сохранённый сценарий.",
                string.Join("; ", scenario.Command.Phrases), "Сценарий"));
        }

        foreach (var plugin in plugins)
        {
            var enabled = settings.EnabledPlugins.Contains(plugin.Manifest.Id) &&
                          (!plugin.IsScriptPlugin ||
                           settings.TrustedPluginFingerprints.TryGetValue(plugin.Manifest.Id, out var fingerprint) &&
                           string.Equals(fingerprint, plugin.Fingerprint, StringComparison.Ordinal));
            var source = $"Плагин: {plugin.Manifest.Name} · {(enabled ? "включён" : "выключен")}";
            if (plugin.IsScriptPlugin)
            {
                entries.Add(new CommandHelpEntry(
                    plugin.Manifest.Name, plugin.Manifest.Description,
                    plugin.Manifest.Voice is null ? string.Join("; ", plugin.Manifest.Examples ?? []) : Examples(plugin.Manifest.Id), source));
            }
            else
            {
                foreach (var command in plugin.Commands)
                {
                    var entity = command.Entities.FirstOrDefault();
                    entries.Add(new CommandHelpEntry(
                        command.Manifest.Title, command.Manifest.Description,
                        enabled && definitions is not null ? Examples(plugin.Manifest.Id, command.Manifest.Id) :
                        string.Join("; ", command.Manifest.Prefixes.Take(3)
                            .Select(prefix => $"{prefix} {entity?.Aliases.FirstOrDefault() ?? entity?.Name}".Trim())),
                        source));
                }
            }
        }

        return entries;
    }

    private static string BuiltInExamples(string id) => id switch
    {
        "web.search" => "найди погоду в Калининграде",
        "calculator.evaluate" => "сколько будет 2 + 2",
        "application.action" => "найди игру в стиме шахматы; запиши в ворд заметка",
        _ => string.Empty
    };
}
