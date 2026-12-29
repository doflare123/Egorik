using System.Text;
using System.Text.Json;
using Egorik.Core.Ai;
using Egorik.Core.Applications;
using Egorik.Infrastructure.Applications;
using Egorik.Core.Commands;
using Egorik.Core.Commands.Voice;
using Egorik.Core.Plugins;
using Egorik.Core.Scenarios;
using Egorik.Infrastructure.Ai;
using Egorik.Infrastructure.Commands;
using Egorik.Infrastructure.Persistence;
using Egorik.Infrastructure.Plugins;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class VoiceCatalogTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"voice-{Guid.NewGuid():N}");

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [TestMethod]
    public void DocumentedSnapshotIsValid()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "voice-catalog.example.json"));
        var snapshot = JsonSerializer.Deserialize<VoiceCatalogSnapshot>(json, VoiceCatalogSnapshot.JsonOptions)!;
        snapshot.Validate();
        Assert.AreEqual("pudge", snapshot.Dictionaries.Single(d => d.Id.EndsWith("/heroes", StringComparison.Ordinal)).Find("пуджа"));
    }

    [TestMethod]
    public async Task ExportUsesOnlySpokenDataAndRevokesOldBindings()
    {
        var paths = new ApplicationDataPaths(_root);
        var settings = new JsonAssistantSettingsService(paths);
        var scenarios = new JsonScenarioRepository(paths);
        var plugins = new JsonPluginCatalog([Path.Combine(AppContext.BaseDirectory, "plugins")], _root);
        var plugin = plugins.Plugins.Single();
        var source = plugin.Manifest.Id;
        var scenario = new AssistantScenario { Trigger = "утро", Commands = ["SECRET_STEP"] };
        await scenarios.SaveAsync([scenario]);
        settings.Current.Applications["редактор"] = @"C:\SECRET_PATH.exe";
        settings.Current.Sites["портал"] = "https://secret.example";
        settings.Current.EnabledPlugins.Add(source);
        settings.Current.TrustedPluginFingerprints[source] = plugin.Fingerprint;
        await settings.SaveAsync();
        var script = new JavaScriptPluginCommand(plugins, settings, [new Handler()]);
        var catalog = new VoiceCatalogService([script, new OpenApplicationCommand(settings, null!),
            new OpenSiteCommand(settings, null!), new MediaCommand(null!)], settings, scenarios);
        using var buffer = new MemoryStream();
        await catalog.ExportAsync(buffer);
        var json = Encoding.UTF8.GetString(buffer.ToArray());
        var snapshot = JsonSerializer.Deserialize<VoiceCatalogSnapshot>(json, VoiceCatalogSnapshot.JsonOptions)!;
        snapshot.Validate();
        foreach (var secret in new[] { "SECRET", "https:", "secret.example", "heroId", "dota2.hero_pick",
            "value", "payload", plugin.Fingerprint, plugin.Directory })
        {
            Assert.IsFalse(json.Contains(secret, StringComparison.Ordinal));
        }

        Assert.AreEqual(3, snapshot.Dictionaries.Length);
        Assert.IsNotNull(catalog.Resolve(snapshot.Revision, "scenario", scenario.Id.ToString()));
        var pick = catalog.Resolve(snapshot.Revision, source, "hero.pick");
        Assert.IsNotNull(pick);
        Assert.AreEqual("{\"heroId\":\"axe\"}", pick.Bind("axe")?.Argument("__payload"));
        Assert.IsNull(pick.Bind("foreign"));
        var suggestion = new VoiceSuggestion("suggestion", snapshot.Revision, source, "hero.pick",
            System.Collections.Immutable.ImmutableDictionary<string, string>.Empty.Add("hero", "axe"), 0.99);
        Assert.IsTrue(VoiceSuggestionValidator.IsValid(catalog, suggestion));
        settings.Current.TrustedPluginFingerprints[source] = "wrong";
        await settings.SaveAsync();
        Assert.IsNull(catalog.Resolve(snapshot.Revision, source, "hero.pick"));
        Assert.IsFalse(VoiceSuggestionValidator.IsValid(catalog, suggestion));
        var next = await catalog.GetSnapshotAsync();
        Assert.AreNotEqual(snapshot.Revision, next.Revision);
        Assert.IsFalse(next.Commands.Any(c => c.Source == source));
        scenario.Enabled = false;
        await scenarios.SaveAsync([scenario]);
        Assert.IsNull(catalog.Resolve(next.Revision, "scenario", scenario.Id.ToString()));
        Assert.IsFalse((await catalog.GetSnapshotAsync()).Commands.Any(c => c.Source == "scenario"));
    }

    [TestMethod]
    public async Task UserAlternativesRespectBuiltInsAndOnlyResolveUniqueCurrentObjects()
    {
        var paths = new ApplicationDataPaths(_root);
        var settings = new JsonAssistantSettingsService(paths);
        var scenarios = new JsonScenarioRepository(paths);
        var scenario = new AssistantScenario { Trigger = "утро", Commands = ["помощь"] };
        await scenarios.SaveAsync([scenario]);
        var help = new HelpCommand();
        var nav = new NavigationCommand();
        var catalog = new VoiceCatalogService([help, nav, new OpenSiteCommand(settings, null!)], settings, scenarios);
        var engine = new AssistantEngine(new CommandRouter([help, nav]), scenarios, settings,
            new DisabledAiPlanner(), new AiToolExecutor([]), catalog);
        var previous = await catalog.GetSnapshotAsync();
        settings.Current.Sites["сервис"] = "secret.example";
        await settings.SaveAsync();
        var id = settings.Current.SiteIds["сервис"];
        settings.Current.VoicePhrases.Add(new("builtin", "navigation.settings", "помощь"));
        settings.Current.VoicePhrases.Add(new("builtin", "navigation.settings", "параметры"));
        settings.Current.VoicePhrases.Add(new("scenario", scenario.Id.ToString(), "доброе утро"));
        settings.Current.VoicePhrases.Add(new("builtin", "website.open", "покажи"));
        settings.Current.VoiceAliases.Add(new("builtin/sites", id, "портал"));
        await settings.SaveAsync();
        Assert.AreEqual("assistant.help", (await engine.ExecuteAsync("помощь")).CommandId);
        Assert.AreEqual(ClientAction.OpenSettings, (await engine.ExecuteAsync("параметры")).ClientAction);
        Assert.AreEqual("scenario.execute", (await engine.ExecuteAsync("доброе утро")).CommandId);
        Assert.IsFalse((await engine.ExecuteAsync("не параметры")).IsSuccess);
        Assert.AreNotEqual(previous.Revision, (await catalog.GetSnapshotAsync()).Revision);
        Assert.AreEqual("сервис", (await catalog.MatchAlternativeAsync("покажи портал"))?.Match.Argument("site"));
        Assert.IsNull(await catalog.MatchAlternativeAsync("покажи"));
        settings.Current.VoiceAliases.Add(new("builtin/sites", settings.Current.SiteIds["яндекс"], "портал"));
        await settings.SaveAsync();
        Assert.IsNull(await catalog.MatchAlternativeAsync("покажи портал"));
        settings.Current.Sites.Remove("сервис");
        await settings.SaveAsync();
        Assert.IsNull(await catalog.MatchAlternativeAsync("покажи сервис"));
    }

    [TestMethod]
    public async Task ThousandIndependentActionsKeepSourceAndRevision()
    {
        var settings = new JsonAssistantSettingsService(new(_root));
        var scenarios = new JsonScenarioRepository(new(_root));
        var providers = Enumerable.Range(0, 10).Select(i => new Group($"plugin.{i}")).ToArray();
        var catalog = new VoiceCatalogService(providers, settings, scenarios);
        var snapshot = await catalog.GetSnapshotAsync();
        Assert.AreEqual(1000, snapshot.Commands.Length);
        Assert.IsEmpty(snapshot.Dictionaries);
        Assert.AreNotSame(catalog.Resolve(snapshot.Revision, "plugin.0", "action_1")?.Handler,
            catalog.Resolve(snapshot.Revision, "plugin.1", "action_1")?.Handler);
        var restarted = new VoiceCatalogService(providers, settings, scenarios);
        Assert.AreNotEqual(snapshot.Revision, (await restarted.GetSnapshotAsync()).Revision);
        Assert.Throws<InvalidDataException>(() => (snapshot with { SchemaVersion = 2 }).Validate());
        Assert.Throws<InvalidDataException>(() => (snapshot with { Commands = snapshot.Commands.Add(snapshot.Commands[0]) }).Validate());
        foreach (var bad in new[]
        {
            snapshot.Commands[0] with { Id = "" },
            snapshot.Commands[0] with { Phrases = ["!?"] },
            snapshot.Commands[0] with { Argument = new("hero", "entity", "plugin.0/missing") },
            snapshot.Commands[0] with { Argument = new("hero", "text", "plugin.0/missing") }
        })
        {
            Assert.Throws<InvalidDataException>(() => (snapshot with { Commands = [bad] }).Validate());
        }

        providers[0].Duplicate = true;
        await settings.SaveAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.GetSnapshotAsync().AsTask());
        Assert.IsNull(catalog.Resolve(snapshot.Revision, "plugin.0", "action_1"));
    }

    private sealed class Group(string source) : IVoiceDefinitionProvider
    {
        public bool Duplicate { get; set; }
        private readonly HelpCommand _handler = new();

        public IEnumerable<VoiceBinding> GetVoiceDefinitions() => Enumerable.Range(0, 100).Select(i =>
            new VoiceBinding(new(source, $"action_{(Duplicate ? 0 : i)}", [$"действие {i}"]), _handler, _ => CommandMatch.Create(1)));
    }

    [TestMethod]
    public async Task EveryFixedPhraseRoundTripsThroughOriginalHandler()
    {
        var settings = new JsonAssistantSettingsService(new(_root));
        var registry = new ApplicationActionRegistry([new YandexMusicApplicationIntegration(null!),
            new SteamApplicationIntegration(null!, null!, null!)]);
        IVoiceDefinitionProvider[] providers = [new ApplicationActionCommand(registry, settings), new MediaCommand(null!),
            new DateTimeCommand(null!), new DiscordCallCommand(null!), new NavigationCommand(), new HelpCommand()];
        var catalog = new VoiceCatalogService(providers, settings, new JsonScenarioRepository(new(_root)));
        var snapshot = await catalog.GetSnapshotAsync();
        Assert.AreEqual(28, snapshot.Commands.Length);
        Assert.IsFalse(snapshot.Commands.Any(c => c.Id.Contains("search", StringComparison.Ordinal)));
        foreach (var command in snapshot.Commands)
        {
            var binding = catalog.Resolve(snapshot.Revision, command.Source, command.Id)!;
            var expected = binding.Bind(null)!;
            foreach (var text in command.Phrases)
            {
                var actual = await binding.Handler!.MatchAsync(TextNormalizer.Normalize(text));
                Assert.IsNotNull(actual, text);
                Assert.AreEqual(expected.Confidence, actual.Confidence, text);
                CollectionAssert.AreEquivalent(expected.Arguments.ToArray(), actual.Arguments.ToArray(), text);
            }
        }
    }

    private sealed class Handler : IPluginCapabilityHandler
    {
        public string Capability => "dota2.hero_pick";
        public CommandRisk Risk => CommandRisk.Medium;
        public ValueTask<CommandResult> ExecuteAsync(PluginCapabilityRequest request, CancellationToken cancellationToken = default)
            => throw new AssertFailedException();
    }
}
