using System.Collections.Immutable;
using System.Text.Json;
using Egorik.Core.Commands.Voice;
using Egorik.Infrastructure.Commands;
using Egorik.Infrastructure.Persistence;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class VoiceSuggestionTests
{
    private readonly ApplicationDataPaths _paths = new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

    [TestMethod]
    public async Task RequiresCurrentExactSchemaAndFiniteScore()
    {
        var settings = new JsonAssistantSettingsService(_paths);
        var catalog = new VoiceCatalogService([new OpenSiteCommand(settings, null!), new MediaCommand(null!)],
            settings, new JsonScenarioRepository(_paths));
        var snapshot = await catalog.GetSnapshotAsync();
        var args = ImmutableDictionary<string, string>.Empty.Add("site", settings.Current.SiteIds["яндекс"]);
        var valid = new VoiceSuggestion("suggestion", snapshot.Revision, "builtin", "website.open", args, 0.99);
        Assert.IsTrue(VoiceSuggestionValidator.IsValid(catalog, valid));
        foreach (var invalid in new[]
        {
            valid with { Status = "no_match" }, valid with { Source = "other" }, valid with { CommandId = "media.next" },
            valid with { Score = double.NaN }, valid with { Score = double.PositiveInfinity }, valid with { Score = -1 },
            valid with { Score = 1.01 }, valid with { Score = null }, valid with { Arguments = null },
            valid with { Arguments = args.Clear() }, valid with { Arguments = args.Add("payload", "x") },
            valid with { Arguments = args.SetItem("site", settings.Current.ApplicationIds.Values.First()) },
            valid with { Arguments = args.Clear().Add("Site", args["site"]) }
        })
        {
            Assert.IsFalse(VoiceSuggestionValidator.IsValid(catalog, invalid));
        }

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<VoiceSuggestion>(
            """{"status":"suggestion","revision":"x","payload":{}}""", VoiceCatalogSnapshot.JsonOptions));
        catalog.Invalidate();
        await catalog.GetSnapshotAsync();
        Assert.IsFalse(VoiceSuggestionValidator.IsValid(catalog, valid));
    }

    [TestMethod]
    public async Task FaultTimeoutAndNoMatchAreIsolatedButCallerCancellationPropagates()
    {
        var catalog = new VoiceCatalogService([new HelpCommand()], new JsonAssistantSettingsService(_paths),
            new JsonScenarioRepository(_paths));
        var diagnostics = new VoiceDiagnostics(catalog, new Source());
        Assert.IsFalse(await diagnostics.InspectAsync("ошибка"));
        Assert.IsFalse(await diagnostics.InspectAsync("ожидание"));
        Assert.IsFalse(await diagnostics.InspectAsync("нет"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => diagnostics.InspectAsync("нет", cancellation.Token).AsTask());
    }

    private sealed class Source : IVoiceSuggestionSource
    {
        public ValueTask<VoiceSuggestion?> SuggestAsync(string revision, string normalizedText, CancellationToken cancellationToken = default)
            => normalizedText switch
            {
                "ошибка" => throw new IOException(),
                "ожидание" => new(new TaskCompletionSource<VoiceSuggestion?>().Task),
                _ => ValueTask.FromResult<VoiceSuggestion?>(new("no_match", revision, Reason: "unknown"))
            };
    }
}
