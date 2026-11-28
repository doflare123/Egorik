using Egorik.Core.Applications;
using Egorik.Core.Commands;
using Egorik.Infrastructure.Commands;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class DiscordCallCommandTests
{
    [TestMethod]
    [DataRow("Ответь на звонок!", true)]
    [DataRow("сбрось звонок", false)]
    public async Task LocalRouterExecutesExactCallCommand(string phrase, bool expectedAnswer)
    {
        var call = new DiscordIncomingCall("call-1", "Тест");
        var client = new CallClient { Incoming = call };
        var router = new CommandRouter([new DiscordCallCommand(client)]);

        var result = await router.RouteAsync(new CommandContext(phrase, TextNormalizer.Normalize(phrase)));

        Assert.IsNotNull(result);
        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("discord.call.respond", result.CommandId);
        Assert.AreEqual((call, expectedAnswer), client.Response);
    }

    [TestMethod]
    [DataRow("позвони в дискорде")]
    [DataRow("не отвечай на звонок")]
    [DataRow("кто сказал ответь на звонок")]
    [DataRow("мне надо сбросить звонок")]
    public async Task UnrelatedSpeechDoesNotMatch(string phrase)
    {
        var client = new CallClient();
        var command = new DiscordCallCommand(client);

        Assert.IsNull(await command.MatchAsync(phrase));
        Assert.AreEqual(0, client.Scans);
    }

    [TestMethod]
    [DataRow("сбрось звонок", 1)]
    [DataRow("брось звонок", 1)]
    [DataRow("заверши звонок", 0)]
    [DataRow("положи трубку", 0)]
    public async Task LocalCommandCanEndAnActiveConversation(string phrase, int expectedIncomingScans)
    {
        var client = new CallClient { IsConnected = true };
        var router = new CommandRouter([new DiscordCallCommand(client)]);

        var result = await router.RouteAsync(new CommandContext(phrase, phrase));

        Assert.IsNotNull(result);
        Assert.IsTrue(result.IsSuccess);
        Assert.Contains("текущий разговор", result.Message);
        Assert.AreEqual(expectedIncomingScans, client.Scans);
        Assert.AreEqual(1, client.HangUps);
        Assert.IsNull(client.Response);
    }

    [TestMethod]
    public async Task DroppingARingingCallDoesNotEndAnExistingConversation()
    {
        var call = new DiscordIncomingCall("call-2", "Тест");
        var client = new CallClient { Incoming = call, IsConnected = true };
        var router = new CommandRouter([new DiscordCallCommand(client)]);
        const string phrase = "сбрось звонок";

        var result = await router.RouteAsync(new CommandContext(phrase, phrase));

        Assert.IsNotNull(result);
        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual((call, false), client.Response);
        Assert.AreEqual(0, client.HangUps);
    }

    [TestMethod]
    public async Task MissingCallProducesLocalFeedbackWithoutSendingAnAction()
    {
        var client = new CallClient();
        var router = new CommandRouter([new DiscordCallCommand(client)]);
        const string phrase = "ответь на звонок";

        var result = await router.RouteAsync(new CommandContext(phrase, phrase));

        Assert.IsNotNull(result);
        Assert.IsFalse(result.IsSuccess);
        Assert.Contains("Не вижу входящего звонка", result.Message);
        Assert.AreEqual(1, client.Scans);
        Assert.IsNull(client.Response);
    }

    private sealed class CallClient : IDiscordCallClient
    {
        public DiscordIncomingCall? Incoming { get; init; }
        public bool IsConnected { get; init; }
        public (DiscordIncomingCall Call, bool Accept)? Response { get; private set; }
        public int Scans { get; private set; }
        public int HangUps { get; private set; }

        public ValueTask<DiscordIncomingCall?> GetIncomingCallAsync(CancellationToken cancellationToken)
        {
            Scans++;
            return ValueTask.FromResult(Incoming);
        }

        public ValueTask<bool> TryRespondAsync(DiscordIncomingCall call, bool accept, CancellationToken cancellationToken)
        {
            Response = (call, accept);
            return ValueTask.FromResult(true);
        }

        public ValueTask<bool> TryHangUpAsync(CancellationToken cancellationToken)
        {
            HangUps++;
            return ValueTask.FromResult(IsConnected);
        }
    }
}
