using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Egorik.Core.Commands.Voice;

public sealed record VoiceEntry(string Id, string Name, ImmutableArray<string> Aliases);

public sealed class VoiceDictionary(string id, ImmutableArray<VoiceEntry> entries)
{
    public string Id { get; } = id;
    public ImmutableArray<VoiceEntry> Entries { get; } = entries;

    private readonly Lazy<Dictionary<string, string?>> _index = new(() =>
    {
        var index = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            foreach (var word in entry.Aliases.Append(entry.Name))
            {
                var key = TextNormalizer.Normalize(word);
                if (!index.TryAdd(key, entry.Id) && index[key] != entry.Id)
                {
                    index[key] = null;
                }
            }
        }

        return index;
    });

    public string? Find(string text) => _index.Value.GetValueOrDefault(TextNormalizer.Normalize(text));
}

public sealed record VoiceArgument(string Name, string Type, string DictionaryId);
public sealed record VoiceCommand(string Source, string Id, ImmutableArray<string> Phrases, VoiceArgument? Argument = null);

public sealed record VoiceCatalogSnapshot(
    int SchemaVersion, string Revision, ImmutableArray<VoiceDictionary> Dictionaries, ImmutableArray<VoiceCommand> Commands)
{
    public static JsonSerializerOptions JsonOptions => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };

    public void Validate()
    {
        static void Require(bool condition)
        {
            if (!condition)
            {
                throw new InvalidDataException("Неверная версия, ключ, фраза или ссылка голосового каталога.");
            }
        }

        Require(SchemaVersion == 1 && !string.IsNullOrWhiteSpace(Revision) &&
            !Commands.IsDefault && !Dictionaries.IsDefault);
        var ids = new HashSet<string>();
        foreach (var dictionary in Dictionaries)
        {
            Require(dictionary.Id?.Split('/') is [var owner, var local] &&
                !string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(local) &&
                ids.Add(dictionary.Id) && !dictionary.Entries.IsDefault);
            var objects = new HashSet<string>();
            foreach (var entry in dictionary.Entries)
            {
                Require(!string.IsNullOrWhiteSpace(entry.Id) && objects.Add(entry.Id) &&
                    !entry.Aliases.IsDefault && entry.Aliases.Append(entry.Name).All(IsSpoken));
            }
        }

        var actions = new HashSet<(string, string)>();
        foreach (var command in Commands)
        {
            Require(!string.IsNullOrWhiteSpace(command.Source) && !string.IsNullOrWhiteSpace(command.Id) &&
                actions.Add((command.Source, command.Id)) && !command.Phrases.IsDefaultOrEmpty &&
                command.Phrases.All(IsSpoken));
            if (command.Argument is { } argument)
            {
                Require(argument.Type == "entity" && !string.IsNullOrWhiteSpace(argument.Name) &&
                    ids.Contains(argument.DictionaryId) && argument.DictionaryId.StartsWith(command.Source + "/", StringComparison.Ordinal));
            }
        }
    }

    public static bool IsSpoken(string? text)
    {
        if (text is null || text.IndexOfAny(['/', '\\', ':']) >= 0) return false;
        var normalized = TextNormalizer.Normalize(text);
        return normalized.Length > 0 && !normalized.Contains('.');
    }
}

// Host-only. Bind maps a verified entity ID to the original local arguments; it never executes.
public sealed record VoiceBinding(
    VoiceCommand Command, IAssistantCommand? Handler, Func<string?, CommandMatch?> Bind,
    VoiceDictionary? Dictionary = null, Func<bool>? Available = null)
{
    public static VoiceBinding Fixed(IAssistantCommand handler, string id, IEnumerable<string> phrases,
        CommandMatch match) => new(new("builtin", id, [.. phrases]), handler, _ => match);
}

public interface IVoiceDefinitionProvider
{
    IEnumerable<VoiceBinding> GetVoiceDefinitions();
}

public sealed record VoiceMatch(VoiceBinding Binding, CommandMatch Match);

public interface IVoiceCatalogService
{
    ValueTask<VoiceCatalogSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default);
    ValueTask ExportAsync(Stream destination, CancellationToken cancellationToken = default);
    VoiceBinding? Resolve(string revision, string source, string id);
    ValueTask<VoiceMatch?> MatchAlternativeAsync(string text, CancellationToken cancellationToken = default);
    IEnumerable<VoiceBinding> PublishedBindings { get; }
    void Invalidate();
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VoiceSuggestion(string Status, string Revision, string? Source = null, string? CommandId = null,
    ImmutableDictionary<string, string>? Arguments = null, double? Score = null, string? Reason = null);
