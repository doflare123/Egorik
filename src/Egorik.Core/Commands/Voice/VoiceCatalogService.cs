using System.Collections.Immutable;
using System.Text.Json;
using Egorik.Core.Configuration;
using Egorik.Core.Scenarios;

namespace Egorik.Core.Commands.Voice;

public interface IVoiceChangeSource
{
    event Action? Changed;
}

public sealed class VoiceCatalogService : IVoiceCatalogService
{
    private sealed record Publication(VoiceCatalogSnapshot Snapshot,
        ImmutableDictionary<(string Source, string Id), VoiceBinding> Bindings,
        ImmutableArray<Alternative> Alternatives);

    private sealed record Alternative(VoiceBinding Binding, string Phrase, VoiceDictionary? Original, bool AddedPhrase);

    private readonly IVoiceDefinitionProvider[] _providers;
    private readonly IAssistantSettingsService _settings;
    private readonly IScenarioRepository _scenarios;
    private readonly object _gate = new();
    private long _generation;
    private volatile Publication? _current;

    public VoiceCatalogService(IEnumerable<IVoiceDefinitionProvider> providers,
        IAssistantSettingsService settings, IScenarioRepository scenarios)
    {
        _providers = providers.ToArray();
        _settings = settings;
        _scenarios = scenarios;
        if (settings is IVoiceChangeSource configuration) configuration.Changed += Invalidate;
        if (scenarios is IVoiceChangeSource repository) repository.Changed += Invalidate;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _generation++;
            _current = null;
        }
    }

    private async ValueTask<Publication> GetAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long generation;
            lock (_gate)
            {
                if (_current is { } cached) return cached;
                generation = _generation;
            }

            var scenarios = await _scenarios.GetAllAsync(cancellationToken);
            var next = Build(scenarios, cancellationToken);
            lock (_gate)
            {
                if (generation == _generation) return _current ??= next;
            }
        }
    }

    public async ValueTask<VoiceCatalogSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        if (_current is { } state && state.Bindings.Values.Any(b => b.Available?.Invoke() == false))
        {
            Invalidate();
        }

        return (await GetAsync(cancellationToken)).Snapshot;
    }

    public async ValueTask ExportAsync(Stream destination, CancellationToken cancellationToken = default) =>
        await JsonSerializer.SerializeAsync(destination, await GetSnapshotAsync(cancellationToken),
            VoiceCatalogSnapshot.JsonOptions, cancellationToken);

    public VoiceBinding? Resolve(string revision, string source, string id)
    {
        var current = _current;
        if (current is null || current.Snapshot.Revision != revision ||
            !current.Bindings.TryGetValue((source, id), out var binding)) return null;
        if (binding.Available?.Invoke() == false)
        {
            Invalidate();
            return null;
        }

        return ReferenceEquals(current, _current) ? binding : null;
    }

    private Publication Build(IReadOnlyList<AssistantScenario> scenarios, CancellationToken cancellationToken)
    {
        var settings = _settings.Current;
        var phrases = settings.VoicePhrases.ToLookup(p => (p.Source, p.CommandId));
        var aliases = settings.VoiceAliases.ToLookup(a => a.DictionaryId);
        var originals = new Dictionary<string, VoiceDictionary>();
        var dictionaries = new Dictionary<string, VoiceDictionary>();
        var bindings = ImmutableDictionary.CreateBuilder<(string, string), VoiceBinding>();
        var alternatives = ImmutableArray.CreateBuilder<Alternative>();
        var actions = ImmutableArray.CreateBuilder<VoiceCommand>();
        var scenarioBindings = scenarios.Where(s => s.Enabled && s.Commands.Count > 0 &&
                s.Id != Guid.Empty && VoiceCatalogSnapshot.IsSpoken(s.Trigger))
            .Select(s => new VoiceBinding(new("scenario", s.Id.ToString(), [s.Trigger]), null,
                _ => CommandMatch.Create(1), Available: () => s.Enabled && s.Commands.Count > 0));

        foreach (var original in _providers.SelectMany(p => p.GetVoiceDefinitions()).Concat(scenarioBindings))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = original.Command;
            var key = (command.Source, command.Id);
            var dictionary = original.Dictionary;
            if (command.Phrases.IsDefaultOrEmpty || (original.Handler is null) != (command.Source == "scenario") ||
                dictionary?.Id != command.Argument?.DictionaryId || command.Argument is { Type: not "entity" })
            {
                throw new InvalidDataException("Нет локальной привязки команды или словаря.");
            }

            if (dictionary is not null)
            {
                if (originals.TryAdd(dictionary.Id, dictionary))
                {
                    if (aliases.Contains(dictionary.Id))
                    {
                        var extras = aliases[dictionary.Id].ToLookup(a => a.EntryId, a => a.Alias);
                        dictionary = new(dictionary.Id, [.. dictionary.Entries.Select(e => e with
                        {
                            Aliases = [.. e.Aliases.Concat(extras[e.Id].Where(VoiceCatalogSnapshot.IsSpoken))
                                .DistinctBy(TextNormalizer.Normalize)]
                        })]);
                    }
                    dictionaries.Add(dictionary.Id, dictionary);
                }
                else if (originals[dictionary.Id] != dictionary)
                {
                    throw new InvalidDataException("Повторный ID словаря.");
                }

                dictionary = dictionaries[dictionary.Id];
            }

            var all = command.Phrases.Concat(phrases[key].Select(p => p.Phrase).Where(VoiceCatalogSnapshot.IsSpoken))
                .DistinctBy(TextNormalizer.Normalize).ToImmutableArray();
            var binding = original with { Command = command with { Phrases = all }, Dictionary = dictionary };
            if (!bindings.TryAdd(key, binding)) throw new InvalidDataException("Повторный ключ голосового действия.");
            actions.Add(binding.Command);
            foreach (var phrase in all)
            {
                var added = !command.Phrases.Contains(phrase);
                if (added || dictionary != original.Dictionary)
                {
                    alternatives.Add(new(binding, TextNormalizer.Normalize(phrase), original.Dictionary, added));
                }
            }
        }

        var snapshot = new VoiceCatalogSnapshot(1, Guid.NewGuid().ToString("N"), [.. dictionaries.Values], actions.ToImmutable());
        snapshot.Validate();
        var active = snapshot.Commands.Where(c =>
        {
            var binding = bindings[(c.Source, c.Id)];
            if (binding.Dictionary?.Entries.IsEmpty != true && binding.Available?.Invoke() != false) return true;
            bindings.Remove((c.Source, c.Id));
            return false;
        }).ToImmutableArray();
        var referenced = active.Select(c => c.Argument?.DictionaryId).ToHashSet();
        return new(snapshot with
        {
            Commands = active,
            Dictionaries = [.. dictionaries.Values.Where(d => referenced.Contains(d.Id))]
        }, bindings.ToImmutable(), alternatives.ToImmutable());
    }

    public async ValueTask<VoiceMatch?> MatchAlternativeAsync(string text, CancellationToken cancellationToken = default)
    {
        if (_settings.Current.VoiceAliases.Count == 0 && _settings.Current.VoicePhrases.Count == 0) return null;
        var state = await GetAsync(cancellationToken);
        VoiceMatch? found = null;
        foreach (var option in state.Alternatives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var binding = option.Binding;
            string? id = null;
            if (binding.Dictionary is { } dictionary)
            {
                if (!text.StartsWith(option.Phrase + " ", StringComparison.Ordinal)) continue;
                var word = text[(option.Phrase.Length + 1)..];
                id = dictionary.Find(word);
                if (id is null || (!option.AddedPhrase && option.Original?.Find(word) == id)) continue;
            }
            else if (text != option.Phrase) continue;

            if (Resolve(state.Snapshot.Revision, binding.Command.Source, binding.Command.Id) is null ||
                binding.Bind(id) is not { } match) continue;
            if (found is not null) return null;
            found = new(binding, match);
        }

        return ReferenceEquals(state, _current) ? found : null;
    }

    public IEnumerable<VoiceBinding> PublishedBindings => _current?.Bindings.Values ?? [];
}
