using Egorik.Core.Configuration;
using Egorik.Core.Speech;
using Egorik.Infrastructure.Speech;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class ZapretRecoveryPromptTests
{
    [TestMethod]
    public async Task ItListensForConfirmationOnlyAfterThePromptHasFinished()
    {
        var confirmation = new VoiceConfirmation();
        var events = new List<string>();
        var voice = new Voice(events);
        var speaker = new Speaker(events, () => Assert.IsFalse(confirmation.TryAccept("да")));
        var prompt = new ZapretRecoveryPrompt(voice, speaker, new Settings(true), confirmation);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        Task<bool?> answer = prompt.AskAsync(deadline.Token, deadline.Token);
        CollectionAssert.AreEqual(new[] { "pause", "speak", "resume" }, events);
        Assert.IsTrue(confirmation.TryAccept("да"));

        Assert.AreEqual(true, await answer);
    }

    [TestMethod]
    public async Task DisabledVoiceDoesNotSpeakOrTakeOverTheMicrophone()
    {
        var events = new List<string>();
        var prompt = new ZapretRecoveryPrompt(new Voice(events), new Speaker(events, () => { }), new Settings(false), new());

        Assert.IsNull(await prompt.AskAsync(CancellationToken.None, CancellationToken.None));
        Assert.AreEqual(0, events.Count);
    }

    private sealed class Settings(bool enabled) : IAssistantSettingsService
    {
        public AssistantSettings Current { get; } = new() { VoiceActivationEnabled = enabled };
        public ValueTask LoadAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SaveAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class Voice(List<string> events) : IVoiceCommandSource
    {
        public bool IsAvailable => true;
        public VoiceInputState State { get; private set; } = VoiceInputState.WaitingForWakeWord;
        public event EventHandler<VoiceInputStateChangedEventArgs>? StateChanged { add { } remove { } }
        public event EventHandler<VoiceCommandRecognizedEventArgs>? CommandRecognized { add { } remove { } }
        public event EventHandler<VoiceInputActivityEventArgs>? ActivityChanged { add { } remove { } }
        public ValueTask StartAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask StopAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public ValueTask PauseAsync(CancellationToken cancellationToken = default)
        {
            events.Add("pause");
            State = VoiceInputState.Disabled;
            return ValueTask.CompletedTask;
        }

        public ValueTask ResumeAsync(CancellationToken cancellationToken = default)
        {
            events.Add("resume");
            State = VoiceInputState.WaitingForWakeWord;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Speaker(List<string> events, Action duringSpeech) : ISpeechSynthesizer
    {
        public bool IsAvailable => true;
        public string VoiceName => "test";
        public ValueTask SpeakAsync(string text, CancellationToken cancellationToken = default)
        {
            events.Add("speak");
            StringAssert.Contains(text, "да или нет");
            duringSpeech();
            return ValueTask.CompletedTask;
        }
    }
}
