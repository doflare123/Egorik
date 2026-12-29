using System.Diagnostics;

namespace Egorik.Core.Commands.Voice;

public interface IVoiceSuggestionSource
{
    ValueTask<VoiceSuggestion?> SuggestAsync(string revision, string normalizedText,
        CancellationToken cancellationToken = default);
}

public static class VoiceSuggestionValidator
{
    public static bool IsValid(IVoiceCatalogService catalog, VoiceSuggestion? suggestion)
    {
        if (suggestion is not
            {
                Status: "suggestion", Reason: null, Source: { } source,
                CommandId: { } id, Score: >= 0 and <= 1, Arguments: { } arguments
            } ||
            !double.IsFinite(suggestion.Score.Value) ||
            catalog.Resolve(suggestion.Revision, source, id) is not { } binding ||
            binding.Handler?.Descriptor.Risk > CommandRisk.Medium)
        {
            return false;
        }

        // Medium is allowed for inspection of manual actions only. No execution authorization is issued.
        if (binding.Command.Argument is not { } argument)
        {
            return arguments.Count == 0 && binding.Bind(null) is not null;
        }

        if (argument.Type != "entity" || arguments.Count != 1 || arguments.Single().Key != argument.Name ||
            binding.Dictionary is not { } dictionary || dictionary.Id != argument.DictionaryId)
        {
            return false;
        }

        var entity = arguments.Single().Value;
        return dictionary.Entries.Any(e => e.Id == entity) && binding.Bind(entity) is not null;
    }
}

public sealed class VoiceDiagnostics(IVoiceCatalogService catalog, IVoiceSuggestionSource source)
{
    public async ValueTask<bool> InspectAsync(string normalizedText, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(500));
        try
        {
            var snapshot = await catalog.GetSnapshotAsync(timeout.Token);
            var suggestion = await source.SuggestAsync(snapshot.Revision, normalizedText, timeout.Token)
                .AsTask().WaitAsync(timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            return suggestion?.Revision == snapshot.Revision && VoiceSuggestionValidator.IsValid(catalog, suggestion);
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Trace.TraceWarning("Диагностика голосовой команды недоступна ({0}).", exception.GetType().Name);
            return false;
        }
    }
}
