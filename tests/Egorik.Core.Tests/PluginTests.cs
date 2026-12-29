using System.Text.Json;
using Egorik.Core.Commands;
using Egorik.Core.Commands.Voice;
using Egorik.Infrastructure.Persistence;
using Egorik.Core.Configuration;
using Egorik.Core.Plugins;
using Egorik.Infrastructure.Plugins;
using Egorik.Infrastructure.Platform;
using System.Diagnostics;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class PluginTests
{
    [TestMethod]
    public void DotaPicker_UsesNativeWindowsInputStructureSize()
    {
        Assert.AreEqual(IntPtr.Size == 8 ? 40 : 28, DesktopDotaHeroPicker.WindowsInputStructureSize);
    }

    [TestMethod]
    public void DotaPicker_TargetsCenterOfConfirmButtonAtScreenshotResolution()
    {
        var point = DesktopDotaHeroPicker.HeroConfirmPointForClient(1868, 1079);

        Assert.IsInRange(1425, 1430, point.X);
        Assert.IsInRange(825, 830, point.Y);
    }

    [TestMethod]
    public void Catalog_LoadsBundledDotaJavaScriptPlugin()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "plugins");
        var catalog = new JsonPluginCatalog([root], root);

        Assert.AreEqual(0, catalog.Issues.Count, DescribeIssues(catalog));
        var plugin = catalog.Plugins.Single(candidate =>
            candidate.Manifest.Id == "egorik.dota2.hero-picker");

        Assert.IsTrue(plugin.IsScriptPlugin);
        Assert.IsTrue(File.Exists(plugin.EntryPointPath));
        Assert.IsTrue(plugin.DataFilePaths?.ContainsKey("heroes.json"));
        Assert.AreEqual(64, plugin.Fingerprint.Length);
    }

    [TestMethod]
    public async Task JavaScriptCommand_RequiresTrustAndMatchesExplicitSlangCommand()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "plugins");
        var catalog = new JsonPluginCatalog([root], root);
        var plugin = catalog.Plugins.Single();
        var settings = new MemorySettingsService();
        var handler = new RecordingCapabilityHandler();
        var command = new JavaScriptPluginCommand(catalog, settings, [handler]);

        Assert.IsNull(await command.MatchAsync("пикни пуджа"));

        settings.Current.EnabledPlugins.Add(plugin.Manifest.Id);
        settings.Current.TrustedPluginFingerprints[plugin.Manifest.Id] = plugin.Fingerprint;
        Assert.IsNull(await command.MatchAsync("пудж"));
        Assert.IsNull(await command.MatchAsync("пикни пужда"));

        var pudge = await command.MatchAsync("пикни пуджа");
        var spiritBreaker = await command.MatchAsync("возьми баратрума");
        var screenshotCommand = await command.MatchAsync("выбери героя бару");

        Assert.IsNotNull(pudge);
        Assert.IsNotNull(spiritBreaker);
        Assert.IsNotNull(screenshotCommand);

        var result = await command.ExecuteAsync(
            new CommandContext("пикни пуджа", "пикни пуджа"),
            pudge);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("Pudge", handler.LastRequest?.Value);
        Assert.AreEqual("javascript", handler.LastRequest?.CommandId);
    }

    [TestMethod]
    public async Task JavaScriptCommand_RejectsPackageChangedAfterTrust()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "plugins", "egorik.dota2.hero-picker");
        var root = Path.Combine(Path.GetTempPath(), $"egorik-plugin-test-{Guid.NewGuid():N}");
        var copy = Path.Combine(root, "egorik.dota2.hero-picker");
        Directory.CreateDirectory(copy);
        try
        {
            foreach (var file in Directory.EnumerateFiles(source))
            {
                File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
            }

            var catalog = new JsonPluginCatalog([root], root);
            var plugin = catalog.Plugins.Single();
            var settings = new MemorySettingsService();
            settings.Current.EnabledPlugins.Add(plugin.Manifest.Id);
            settings.Current.TrustedPluginFingerprints[plugin.Manifest.Id] = plugin.Fingerprint;
            var command = new JavaScriptPluginCommand(
                catalog,
                settings,
                [new RecordingCapabilityHandler()]);

            Assert.AreEqual(1, command.GetVoiceDefinitions().Count());
            File.AppendAllText(plugin.EntryPointPath!, Environment.NewLine + "// changed");

            Assert.IsNull(await command.MatchAsync("пикни пуджа"));
            Assert.IsEmpty(command.GetVoiceDefinitions());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void Catalog_RejectsDirectoryContainingExecutableDll()
    {
        var root = Path.Combine(Path.GetTempPath(), $"egorik-plugin-test-{Guid.NewGuid():N}");
        var pluginDirectory = Path.Combine(root, "unsafe");
        Directory.CreateDirectory(pluginDirectory);
        try
        {
            File.WriteAllText(Path.Combine(pluginDirectory, "plugin.json"), "{}");
            File.WriteAllBytes(Path.Combine(pluginDirectory, "unsafe.dll"), [0]);

            var catalog = new JsonPluginCatalog([root], root);

            Assert.AreEqual(0, catalog.Plugins.Count);
            Assert.AreEqual(1, catalog.Issues.Count);
            StringAssert.Contains(catalog.Issues[0].Message, "DLL-плагины запрещены");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task JavaScriptPlugin_HasNoClrOrProcessAccessAndRunawayCodeIsBounded()
    {
        var root = Path.Combine(Path.GetTempPath(), $"egorik-plugin-test-{Guid.NewGuid():N}");
        var pluginDirectory = Path.Combine(root, "example.sandbox");
        Directory.CreateDirectory(pluginDirectory);
        try
        {
            File.WriteAllText(
                Path.Combine(pluginDirectory, "plugin.json"),
                """
                {
                  "id": "example.sandbox",
                  "name": "Sandbox test",
                  "version": "1.0.0",
                  "apiVersion": "1",
                  "kind": "javascript",
                  "entryPoint": "plugin.js",
                  "permissions": []
                }
                """);
            File.WriteAllText(
                Path.Combine(pluginDirectory, "plugin.js"),
                """
                function match() {
                  if (typeof System !== "undefined" || typeof require !== "undefined" ||
                      typeof process !== "undefined") {
                    return { matched: true };
                  }
                  while (true) {}
                }
                function execute() { return null; }
                """);

            var catalog = new JsonPluginCatalog([root], root);
            var plugin = catalog.Plugins.Single();
            var settings = new MemorySettingsService();
            settings.Current.EnabledPlugins.Add(plugin.Manifest.Id);
            settings.Current.TrustedPluginFingerprints[plugin.Manifest.Id] = plugin.Fingerprint;
            var command = new JavaScriptPluginCommand(catalog, settings, []);
            Assert.IsEmpty(command.GetVoiceDefinitions());
            var stopwatch = Stopwatch.StartNew();

            Assert.IsNull(await command.MatchAsync("test"));
            Assert.IsLessThan(TimeSpan.FromSeconds(2), stopwatch.Elapsed);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task SharedDictionaryIsReadOnceAndLimitsAreIndependent()
    {
        var root = Path.Combine(Path.GetTempPath(), $"voice-{Guid.NewGuid():N}");
        var directory = Directory.CreateDirectory(Path.Combine(root, "package")).FullName;
        const string owner = "egorik.dota2.hero-picker";
        void WritePackage(int actions, int count)
        {
            var commands = Enumerable.Range(0, actions).Select(i => new PluginCommandManifest(
                $"pick_{i}", "Pick", "Pick", "dota2.hero_pick", [$"pick {i}"], "hero", "heroes.json")).ToArray();
            var entities = Enumerable.Range(0, count).Select(i => new PluginEntity($"item_{i}",
                $"Hero {i}", $"SECRET{i}", [$"alias {i}", "shared"])).ToArray();
            File.WriteAllText(Path.Combine(directory, "plugin.json"), JsonSerializer.Serialize(
                new PluginManifest(owner, "Test", "1", "1", ["dota2.hero_pick"], commands)));
            File.WriteAllText(Path.Combine(directory, "heroes.json"), JsonSerializer.Serialize(entities));
        }

        try
        {
            WritePackage(2, 1000);
            var plugins = new JsonPluginCatalog([root], root);
            Assert.IsEmpty(plugins.Issues, DescribeIssues(plugins));
            var commands = plugins.Plugins.Single().Commands;
            Assert.AreSame(commands[0].Entities, commands[1].Entities);
            Assert.AreSame(commands[0].Dictionary, commands[1].Dictionary);
            var settings = new MemorySettingsService();
            settings.Current.EnabledPlugins.Add(owner);
            var handler = new RecordingCapabilityHandler();
            var command = new DeclarativePluginCommand(plugins, settings, [handler]);
            Assert.IsEmpty(new DeclarativePluginCommand(plugins, settings, []).GetVoiceDefinitions());
            Assert.IsNull(await command.MatchAsync("pick 0 shared"));
            Assert.IsNull(await command.MatchAsync("pick 0"));
            var match = await command.MatchAsync("pick 1 alias 999");
            Assert.IsNotNull(match);
            await command.ExecuteAsync(new("", ""), match);
            Assert.AreEqual("SECRET999", handler.LastRequest?.Value);
            var catalog = new VoiceCatalogService([command], settings, new JsonScenarioRepository(new(root)));
            using var stream = new MemoryStream();
            await catalog.ExportAsync(stream);
            var json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            Assert.IsFalse(json.Contains("SECRET", StringComparison.Ordinal));
            using var document = JsonDocument.Parse(json);
            Assert.AreEqual(1, document.RootElement.GetProperty("dictionaries").GetArrayLength());
            Assert.AreEqual(2, document.RootElement.GetProperty("commands").GetArrayLength());

            // Same corpus and warm lookup queries for the original linear matcher and the shared index.
            var entries = commands[0].Entities;
            string? Linear(string word) => entries.Where(e => e.Aliases.Append(e.Name)
                .Any(a => TextNormalizer.Normalize(a) == word)).SingleOrDefault()?.Id;
            static void Measure(string name, Func<string, string?> lookup)
            {
                var queries = Enumerable.Range(0, 100).Select(i => $"alias {i * 10}").ToArray();
                _ = lookup(queries[0]);
                var start = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                foreach (var query in queries) Assert.IsNotNull(lookup(query));
                watch.Stop();
                var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                Console.WriteLine($"{name} 100 lookups {watch.Elapsed.TotalMilliseconds:F3} ms {bytes} bytes");
            }
            Measure("linear", Linear);
            Measure("shared", commands[0].Dictionary!.Find);
            settings.Current.EnabledPlugins.Clear();
            Assert.IsNull(catalog.Resolve((await catalog.GetSnapshotAsync()).Revision, owner, "pick_0"));
            WritePackage(2, 0);
            var empty = new JsonPluginCatalog([root], root);
            settings.Current.EnabledPlugins.Add(owner);
            var emptyCatalog = new VoiceCatalogService([new DeclarativePluginCommand(empty, settings, [handler])],
                settings, new JsonScenarioRepository(new(root)));
            Assert.IsEmpty((await emptyCatalog.GetSnapshotAsync()).Commands);
            foreach (var (actions, objects) in new[] { (2, 1001), (17, 1), (1000, 1) })
            {
                WritePackage(actions, objects);
                var rejected = new JsonPluginCatalog([root], root);
                Assert.IsEmpty(rejected.Plugins);
                Assert.AreEqual(1, rejected.Issues.Count);
                StringAssert.Contains(rejected.Issues[0].Message, actions == 1000 ? "размер" : actions == 17 ? "16" : "1000");
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    [DataRow("heroes.json", "../heroes.json")]
    [DataRow("heroes.json", "absent.json")]
    [DataRow("schemaVersion", "badVersion")]
    [DataRow("1", "2")]
    [DataRow("dota2.hero_pick", "other.action")]
    [DataRow("entity", "text")]
    public void InvalidVoiceIsRejectedAsOnePackage(string before, string after)
    {
        var root = Path.Combine(Path.GetTempPath(), $"voice-{Guid.NewGuid():N}");
        var directory = Directory.CreateDirectory(Path.Combine(root, "package")).FullName;
        try
        {
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "plugins", "egorik.dota2.hero-picker")))
            {
                File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
            }
            var path = Path.Combine(directory, "plugin.json");
            var manifest = File.ReadAllText(path);
            var index = manifest.IndexOf(before, manifest.IndexOf("\"schemaVersion\"", StringComparison.Ordinal), StringComparison.Ordinal);
            File.WriteAllText(path, manifest.Remove(index, before.Length).Insert(index, after));
            var catalog = new JsonPluginCatalog([root], root);
            Assert.IsEmpty(catalog.Plugins);
            Assert.AreEqual(1, catalog.Issues.Count);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static string DescribeIssues(IPluginCatalog catalog) =>
        string.Join(Environment.NewLine, catalog.Issues.Select(issue => issue.Message));

    private sealed class MemorySettingsService : IAssistantSettingsService
    {
        public AssistantSettings Current { get; } = new();

        public ValueTask LoadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SaveAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class RecordingCapabilityHandler : IPluginCapabilityHandler
    {
        public string Capability => "dota2.hero_pick";

        public CommandRisk Risk => CommandRisk.Medium;

        public PluginCapabilityRequest? LastRequest { get; private set; }

        public ValueTask<CommandResult> ExecuteAsync(
            PluginCapabilityRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return ValueTask.FromResult(CommandResult.Success("Готово."));
        }
    }
}
