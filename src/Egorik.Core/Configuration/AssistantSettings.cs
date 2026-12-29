namespace Egorik.Core.Configuration;

public sealed record UserVoicePhrase(string Source, string CommandId, string Phrase);
public sealed record UserVoiceAlias(string DictionaryId, string EntryId, string Alias);

public sealed class AssistantSettings
{
    public Dictionary<string, string> ApplicationIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SiteIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<UserVoicePhrase> VoicePhrases { get; set; } = [];
    public HashSet<UserVoiceAlias> VoiceAliases { get; set; } = [];

    public bool EnsureVoiceIds()
    {
        static bool Sync(Dictionary<string, string> ids, Dictionary<string, string> values)
        {
            var changed = false;
            foreach (var removed in ids.Keys.Except(values.Keys, StringComparer.OrdinalIgnoreCase).ToArray())
            {
                changed |= ids.Remove(removed);
            }

            var used = new HashSet<Guid>();
            foreach (var key in values.Keys)
            {
                if (!ids.TryGetValue(key, out var value) || !Guid.TryParseExact(value, "N", out var id) ||
                    id == Guid.Empty || !used.Add(id))
                {
                    ids[key] = Guid.NewGuid().ToString("N");
                    changed = true;
                }
            }

            return changed;
        }

        return Sync(ApplicationIds, Applications) | Sync(SiteIds, Sites);
    }

    public string AssistantName { get; set; } = "Егорик";

    public bool OnboardingCompleted { get; set; }

    public bool SpeakResponses { get; set; } = true;

    public bool ShortResponses { get; set; }

    public bool DetailedFailureInformation { get; set; }

    public bool StartWithSystem { get; set; }

    public bool VoiceActivationEnabled { get; set; }

    public bool DiscordIncomingCallsEnabled { get; set; }

    public string AudioInputDeviceId { get; set; } = string.Empty;

    public string SearchProvider { get; set; } = "Yandex";

    public bool AiEnabled { get; set; }

    public string AiEndpoint { get; set; } =
        "https://api.openai.com/v1/chat/completions";

    public string AiModel { get; set; } = "gpt-4o-mini";

    public string DefaultWeatherCity { get; set; } = "Калининград";

    public Dictionary<string, string> Applications { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> Sites { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> Documents { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> EnabledPlugins { get; set; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, string> TrustedPluginFingerprints { get; set; } =
        new(StringComparer.Ordinal);
}

public interface IAssistantSettingsService
{
    AssistantSettings Current { get; }

    ValueTask LoadAsync(CancellationToken cancellationToken = default);

    ValueTask SaveAsync(CancellationToken cancellationToken = default);
}
