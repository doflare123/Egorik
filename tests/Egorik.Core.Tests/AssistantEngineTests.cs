using Egorik.Core.Ai;
using Egorik.Core.Commands;
using Egorik.Core.Commands.Voice;
using Egorik.Core.Configuration;
using Egorik.Core.Scenarios;
using Egorik.Core.Platform;
using Egorik.Infrastructure.Commands;
using Egorik.Infrastructure.Ai;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class AssistantEngineTests
{
    [TestMethod]
    [DataRow("посчитай 2 + 3 * 4")]
    [DataRow("посчитай интеграл от x в квадрате")]
    public async Task ConfiguredAiReceivesComputationsAfterScenarioAndOtherCommands(string request)
    {
        var planner = new FixedAiPlanner(new AiPlan([new PlannedToolCall("assistant_reply",
            new Dictionary<string, string> { ["message"] = "Разобрал пример." })]));
        var engine = new AssistantEngine(new CommandRouter([new CalculatorCommand(planner)]),
            new MemoryScenarioRepository([]), new MemorySettingsService(), planner,
            new AiToolExecutor([new AssistantReplyAiTool()]));

        var result = await engine.ExecuteAsync(request);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("Разобрал пример.", result.Message);
        Assert.AreEqual(1, planner.Calls);
    }

    [TestMethod]
    public async Task SearchStaysDeterministicEvenWhenQueryContainsWeatherAndNumbers()
    {
        var planner = new FixedAiPlanner(new AiPlan([]));
        var browser = new RecordingBrowser();
        var settings = new MemorySettingsService();
        var engine = new AssistantEngine(new CommandRouter([new CalculatorCommand(planner), new WebSearchCommand(settings, browser)]),
            new MemoryScenarioRepository([]), settings, planner, new AiToolExecutor([]));

        var result = await engine.ExecuteAsync("найди точную погоду в калининграде на 5 октября");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("точную погоду в калининграде на 5 октября", browser.Query);
        Assert.AreEqual(0, planner.Calls);
    }

    [TestMethod]
    public async Task ArithmeticRemainsLocalWhenAiIsUnavailable()
    {
        var planner = new DisabledAiPlanner();
        var engine = new AssistantEngine(new CommandRouter([new CalculatorCommand(planner)]),
            new MemoryScenarioRepository([]), new MemorySettingsService(), planner, new AiToolExecutor([]));

        var result = await engine.ExecuteAsync("посчитай 2 + 3 * 4");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("Получается 14.", result.Message);
    }

    [TestMethod]
    [DataRow("пауза", "media.control", 0.97, "action=PlayPause")]
    [DataRow("следующий трек", "media.control", 0.97, "action=Next")]
    [DataRow("предыдущая песня", "media.control", 0.97, "action=Previous")]
    [DataRow("останови музыку", "media.control", 0.97, "action=Stop")]
    [DataRow("сделай громче", "media.control", 0.97, "action=VolumeUp")]
    [DataRow("звук потише", "media.control", 0.97, "action=VolumeDown")]
    [DataRow("включи звук", "media.control", 0.97, "action=Mute")]
    [DataRow("покажи настройки", "client.navigate", 0.99, "destination=OpenSettings")]
    [DataRow("открой сценарии", "client.navigate", 0.99, "destination=OpenScenarios")]
    [DataRow("который час", "system.datetime", 0.98, "kind=time")]
    [DataRow("какое сегодня число", "system.datetime", 0.98, "kind=date")]
    [DataRow("помощь", "assistant.help", 1.0, "")]
    [DataRow("прими вызов", "discord.call.respond", 1.0, "action=AcceptIncoming")]
    [DataRow("отклони звонок", "discord.call.respond", 1.0, "action=DeclineIncoming")]
    [DataRow("положи трубку", "discord.call.respond", 1.0, "action=HangUp")]
    [DataRow("сбрось вызов", "discord.call.respond", 1.0, "action=DismissOrHangUp")]
    [DataRow("открой тест", "application.open", 0.88, "application=тест")]
    [DataRow("открой тест", "website.open", 0.93, "site=тест")]
    [DataRow("открой example.org", "website.open", 0.91, "url=example.org")]
    [DataRow("включи волну", "application.action", 0.99, "application=yandex_music,action=start_my_wave")]
    [DataRow("найди погоду", "web.search", 0.9, "query=погоду")]
    [DataRow("посчитай 2 плюс 3", "calculator.evaluate", 0.96, "expression=2 + 3")]
    public async Task OriginalMatches(string text, string id, double confidence, string arguments)
    {
        var settings = new MemorySettingsService();
        settings.Current.Applications["тест"] = "test.exe";
        settings.Current.Sites["тест"] = "example.org";
        IAssistantCommand[] commands = [new MediaCommand(null!), new NavigationCommand(), new HelpCommand(),
            new DiscordCallCommand(null!), new DateTimeCommand(null!), new OpenApplicationCommand(settings, null!),
            new OpenSiteCommand(settings, null!), new ApplicationActionCommand(new Applications.ApplicationActionRegistry([]), settings),
            new WebSearchCommand(settings, null!), new CalculatorCommand()];
        var match = await commands.Single(c => c.Descriptor.Id == id).MatchAsync(text);
        Assert.IsNotNull(match);
        Assert.AreEqual(confidence, match.Confidence);
        Assert.AreEqual(arguments, string.Join(",", match.Arguments.Select(pair => $"{pair.Key}={pair.Value}")));
    }

    [TestMethod]
    public async Task SiteWinsAndFailureStopsFallback()
    {
        var settings = new MemorySettingsService();
        settings.Current.Applications["тест"] = "test.exe";
        settings.Current.Sites["тест"] = "";
        var planner = new FixedAiPlanner(new AiPlan([]));
        var engine = new AssistantEngine(new CommandRouter([new OpenSiteCommand(settings, new RecordingBrowser()),
            new OpenApplicationCommand(settings, null!)]), new MemoryScenarioRepository([]), settings, planner, new AiToolExecutor([]));
        var result = await engine.ExecuteAsync("открой тест");
        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual("website.open", result.CommandId);
        Assert.AreEqual(0, planner.Calls);
    }

    [TestMethod]
    public async Task DiagnosticDoesNotExecuteOrRetryAndRunsOnlyForOriginalMiss()
    {
        var settings = new MemorySettingsService();
        var scenarios = new MemoryScenarioRepository([new AssistantScenario { Trigger = "утро", Commands = ["неизвестно"] }]);
        var help = new HelpCommand();
        var catalog = new VoiceCatalogService([help], settings, scenarios);
        var source = new SuggestionSource();
        var planner = new FixedAiPlanner(new AiPlan([]));
        var engine = new AssistantEngine(new CommandRouter([help, new OpenSiteCommand(settings, null!)]),
            scenarios, settings, planner, new AiToolExecutor([]), catalog, new VoiceDiagnostics(catalog, source));
        settings.Current.Sites["ошибка"] = "";
        Assert.AreEqual("assistant.help", (await engine.ExecuteAsync("помощь")).CommandId);
        Assert.IsFalse((await engine.ExecuteAsync("открой ошибка")).IsSuccess);
        Assert.AreEqual(0, planner.Calls);
        Assert.AreEqual(0, source.Calls);
        Assert.AreEqual("ai.plan", (await engine.ExecuteAsync("Егорик, пропуск")).CommandId);
        Assert.AreEqual("пропуск", source.Text);
        Assert.AreEqual(1, planner.Calls);
        Assert.AreEqual(1, source.Calls);
        await engine.ExecuteAsync("утро");
        Assert.AreEqual(2, planner.Calls);
        Assert.AreEqual(1, source.Calls);
    }

    private sealed class SuggestionSource : IVoiceSuggestionSource
    {
        public int Calls { get; private set; }
        public string? Text { get; private set; }

        public ValueTask<VoiceSuggestion?> SuggestAsync(string revision, string normalizedText, CancellationToken cancellationToken = default)
        {
            Calls++;
            Text = normalizedText;
            return ValueTask.FromResult<VoiceSuggestion?>(new("suggestion", revision, "builtin", "assistant.help",
                System.Collections.Immutable.ImmutableDictionary<string, string>.Empty, 1));
        }
    }

    private sealed class RecordingBrowser : IWebBrowserService
    {
        public string? Query { get; private set; }
        public ValueTask<LaunchResult> OpenUrlAsync(Uri uri, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new LaunchResult(true, "Готово"));
        public ValueTask<LaunchResult> SearchAsync(string query, string provider, CancellationToken cancellationToken = default)
        {
            Query = query;
            return ValueTask.FromResult(new LaunchResult(true, "Готово"));
        }
    }
    [TestMethod]
    public async Task ExecuteAsync_RemovesAssistantNameBeforeRouting()
    {
        var command = new ExactCommand("пинг", "понг");
        var engine = CreateEngine([command], []);

        var result = await engine.ExecuteAsync("Егорик, пинг");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("понг", result.Message);
    }

    [TestMethod]
    public async Task ExecuteAsync_RunsScenarioCommandsInOrder()
    {
        var calls = new List<string>();
        var commands = new IAssistantCommand[]
        {
            new ExactCommand("первый", "один", calls),
            new ExactCommand("второй", "два", calls)
        };
        var scenarios = new[]
        {
            new AssistantScenario
            {
                Name = "Тест",
                Trigger = "запусти тест",
                Commands = ["первый", "второй"]
            }
        };
        var engine = CreateEngine(commands, scenarios);

        var result = await engine.ExecuteAsync("запусти тест");

        Assert.IsTrue(result.IsSuccess);
        CollectionAssert.AreEqual(new[] { "первый", "второй" }, calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_UsesValidatedAiPlanAsFallback()
    {
        var calls = new List<string>();
        var tool = new RecordingAiTool(calls);
        var executor = new AiToolExecutor([tool]);
        var planner = new FixedAiPlanner(new AiPlan(
            [
                new PlannedToolCall(
                    tool.Descriptor.Id,
                    new Dictionary<string, string>
                    {
                        ["value"] = "готово"
                    })
            ]));
        var engine = new AssistantEngine(
            new CommandRouter([]),
            new MemoryScenarioRepository([]),
            new MemorySettingsService(),
            planner,
            executor);

        var result = await engine.ExecuteAsync("сделай неизвестное действие");

        Assert.IsTrue(result.IsSuccess);
        CollectionAssert.AreEqual(new[] { "готово" }, calls);
    }

    private static AssistantEngine CreateEngine(
        IEnumerable<IAssistantCommand> commands,
        IReadOnlyList<AssistantScenario> scenarios)
    {
        var router = new CommandRouter(commands);
        return new AssistantEngine(
            router,
            new MemoryScenarioRepository(scenarios),
            new MemorySettingsService(),
            new DisabledAiPlanner(),
            new AiToolExecutor([]));
    }

    private sealed class ExactCommand(
        string phrase,
        string response,
        List<string>? calls = null) : IAssistantCommand
    {
        public CommandDescriptor Descriptor { get; } =
            new($"test.{phrase}", phrase, phrase);

        public ValueTask<CommandMatch?> MatchAsync(
            string normalizedText,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                normalizedText == phrase ? CommandMatch.Create(1) : null);

        public ValueTask<CommandResult> ExecuteAsync(
            CommandContext context,
            CommandMatch match,
            CancellationToken cancellationToken = default)
        {
            calls?.Add(phrase);
            return ValueTask.FromResult(CommandResult.Success(response, Descriptor.Id));
        }
    }

    private sealed class FixedAiPlanner(AiPlan plan) : IAiPlanner
    {
        public bool IsConfigured => true;

        public int Calls { get; private set; }

        public ValueTask<AiPlan?> CreatePlanAsync(
            string userRequest,
            IReadOnlyList<AiToolDescriptor> availableTools,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return ValueTask.FromResult<AiPlan?>(plan);
        }
    }

    private sealed class RecordingAiTool(List<string> calls) : IAiTool
    {
        public AiToolDescriptor Descriptor { get; } = new(
            "test_tool",
            "Тест",
            [new AiToolParameterDescriptor("value", "Значение")]);

        public ValueTask<CommandResult> ExecuteAsync(
            IReadOnlyDictionary<string, string> arguments,
            CancellationToken cancellationToken = default)
        {
            calls.Add(arguments["value"]);
            return ValueTask.FromResult(
                CommandResult.Success(arguments["value"], Descriptor.Id));
        }
    }

    private sealed class MemoryScenarioRepository(IReadOnlyList<AssistantScenario> scenarios)
        : IScenarioRepository
    {
        public ValueTask<IReadOnlyList<AssistantScenario>> GetAllAsync(
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(scenarios);

        public ValueTask SaveAsync(
            IReadOnlyCollection<AssistantScenario> updated,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class MemorySettingsService : IAssistantSettingsService
    {
        public AssistantSettings Current { get; } = new()
        {
            AssistantName = "Егорик",
            OnboardingCompleted = true
        };

        public ValueTask LoadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SaveAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
