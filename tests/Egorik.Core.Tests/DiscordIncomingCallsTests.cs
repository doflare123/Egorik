using Egorik.Core.Applications;
using Egorik.Core.Configuration;
using Egorik.Core.Speech;
using Egorik.Infrastructure.Platform;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class DiscordIncomingCallsTests
{
    private static readonly DiscordIncomingCall Call = new("call-1", "Аня");

    [TestMethod]
    [DataRow("да", true)]
    [DataRow("нет", false)]
    [DataRow("ответь на звонок", true)]
    [DataRow("сбрось звонок", false)]
    [DataRow("брось звонок", false)]
    public async Task ExplicitAnswerRespondsToTheSameCall(string answer, bool accept)
    {
        using var cancellation = new CancellationTokenSource();
        var fixture = new Fixture();

        var handling = fixture.Calls.HandleAsync(Call, cancellation.Token, cancellation.Token);

        Assert.AreEqual("Вам звонок от Аня, ответить?", fixture.Speaker.LastQuestion);
        Assert.IsFalse(fixture.Confirmation.TryAccept("давай"));
        Assert.IsTrue(fixture.Confirmation.TryAccept(answer));
        Assert.AreEqual(accept ? DiscordCallResult.Accepted : DiscordCallResult.Declined, await handling);
        Assert.AreEqual((Call, accept), fixture.Client.LastResponse);
    }

    [TestMethod]
    public async Task SilenceDeclinesTheCall()
    {
        var fixture = new Fixture(new ImmediateTimeout());

        var result = await fixture.Calls.HandleAsync(Call, CancellationToken.None, CancellationToken.None);

        Assert.AreEqual(DiscordCallResult.Declined, result);
        Assert.AreEqual((Call, false), fixture.Client.LastResponse);
    }

    [TestMethod]
    public async Task TurningFeatureOffDuringPromptPreventsAnAnswer()
    {
        using var cancellation = new CancellationTokenSource();
        var fixture = new Fixture();
        var handling = fixture.Calls.HandleAsync(Call, cancellation.Token, cancellation.Token);

        fixture.Settings.Current.DiscordIncomingCallsEnabled = false;
        Assert.IsTrue(fixture.Confirmation.TryAccept("да"));

        Assert.IsNull(await handling);
        Assert.IsNull(fixture.Client.LastResponse);
    }

    [TestMethod]
    public async Task CallerHangingUpCancelsThePromptAndTheNextCallCanBeAnnounced()
    {
        using var stopping = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var fixture = new Fixture();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var nextCall = new TaskCompletionSource<DiscordIncomingCall>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Client.Current = Call;
        var monitor = fixture.Calls.RunAsync(async (call, lifetime) =>
        {
            if (call != Call)
            {
                nextCall.TrySetResult(call);
                return true;
            }

            started.SetResult();
            try
            {
                await fixture.Calls.HandleAsync(call, lifetime, stopping.Token);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                disconnected.SetResult();
                throw;
            }

            return true;
        }, stopping.Token);

        try
        {
            await started.Task.WaitAsync(stopping.Token);
            var replacement = new DiscordIncomingCall("call-2", "Паша");
            fixture.Client.Current = replacement;
            await disconnected.Task.WaitAsync(stopping.Token);
            Assert.AreEqual(replacement, await nextCall.Task.WaitAsync(stopping.Token));
            Assert.IsNull(fixture.Client.LastResponse);
        }
        finally
        {
            await stopping.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => monitor);
        }
    }

    [TestMethod]
    [DataRow("Incoming Call...", "Аня")]
    [DataRow("Входящий звонок…", "Саша")]
    [DataRow("Входящий видеозвонок...", "Даша")]
    public void IncomingCallLabelIdentifiesTheCaller(string label, string caller)
    {
        Assert.IsTrue(DiscordCallLabels.TryReadCaller([caller, label, "Join Call"], out var actualCaller));
        Assert.AreEqual(caller, actualCaller);
        Assert.IsFalse(DiscordCallLabels.TryReadCaller([caller, "Missed call"], out _));
        Assert.IsTrue(DiscordCallLabels.TryReadCaller([label], out actualCaller));
        Assert.IsNull(actualCaller);
    }

    [TestMethod]
    [DataRow("Аня , Входящий звонок", "Аня")]
    [DataRow("Саша, 2 непрочитанных сообщения, Входящий звонок", "Саша")]
    [DataRow("Alex, 1 unread message, Incoming Call", "Alex")]
    [DataRow("Комната, игры, Входящий звонок", "Комната, игры")]
    public void DiscordChannelLabelIdentifiesWhoIsRinging(string label, string caller)
    {
        Assert.IsTrue(DiscordCallLabels.TryReadRingingChannel(label, out var actualCaller));
        Assert.AreEqual(caller, actualCaller);
        Assert.IsFalse(DiscordCallLabels.TryReadRingingChannel("Саша, Пропущенный звонок", out _));
    }

    [TestMethod]
    public void DiscordCallRowSupportsTheDeclineButtonOnEitherSideAndNegativeMonitorCoordinates()
    {
        var accept = new System.Windows.Rect(-622, 1681, 101, 75);
        var decline = new System.Windows.Rect(-505, 1681, 101, 75);

        Assert.IsTrue(DesktopDiscordCallClient.AreAdjacentButtons(decline, accept));
        Assert.IsTrue(DesktopDiscordCallClient.AreAdjacentButtons(accept, decline));
        Assert.IsFalse(DesktopDiscordCallClient.AreAdjacentButtons(accept, new System.Windows.Rect(-505, 931, 101, 75)));
    }

    private sealed class Fixture
    {
        public Fixture(TimeProvider? timeProvider = null) =>
            Calls = new DiscordIncomingCalls(Client, Settings, new Voice(), Speaker, Confirmation,
                timeProvider ?? TimeProvider.System);

        public Client Client { get; } = new();
        public Settings Settings { get; } = new();
        public VoiceConfirmation Confirmation { get; } = new();
        public Speaker Speaker { get; } = new();
        public DiscordIncomingCalls Calls { get; }
    }

    private sealed class Client : IDiscordCallClient
    {
        public volatile DiscordIncomingCall? Current;
        public (DiscordIncomingCall Call, bool Accept)? LastResponse { get; private set; }

        public ValueTask<DiscordIncomingCall?> GetIncomingCallAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(Current);

        public ValueTask<bool> TryRespondAsync(DiscordIncomingCall call, bool accept, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastResponse = (call, accept);
            return ValueTask.FromResult(true);
        }

        public ValueTask<bool> TryHangUpAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
    }

    private sealed class Settings : IAssistantSettingsService
    {
        public AssistantSettings Current { get; } = new()
        {
            DiscordIncomingCallsEnabled = true,
            VoiceActivationEnabled = true
        };

        public ValueTask LoadAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SaveAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class Speaker : ISpeechSynthesizer
    {
        public string? LastQuestion { get; private set; }
        public bool IsAvailable => true;
        public string VoiceName => "Тест";

        public ValueTask SpeakAsync(string text, CancellationToken cancellationToken = default)
        {
            LastQuestion = text;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Voice : IVoiceCommandSource
    {
        public bool IsAvailable => true;
        public VoiceInputState State { get; private set; } = VoiceInputState.WaitingForWakeWord;
        public event EventHandler<VoiceInputStateChangedEventArgs>? StateChanged { add { } remove { } }
        public event EventHandler<VoiceCommandRecognizedEventArgs>? CommandRecognized { add { } remove { } }
        public event EventHandler<VoiceInputActivityEventArgs>? ActivityChanged { add { } remove { } }

        public ValueTask StartAsync(CancellationToken cancellationToken = default) => ResumeAsync(cancellationToken);

        public ValueTask PauseAsync(CancellationToken cancellationToken = default)
        {
            State = VoiceInputState.Disabled;
            return ValueTask.CompletedTask;
        }

        public ValueTask ResumeAsync(CancellationToken cancellationToken = default)
        {
            State = VoiceInputState.WaitingForWakeWord;
            return ValueTask.CompletedTask;
        }

        public ValueTask StopAsync(CancellationToken cancellationToken = default) => PauseAsync(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ImmediateTimeout : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
