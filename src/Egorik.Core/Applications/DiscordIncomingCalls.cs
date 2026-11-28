using Egorik.Core.Configuration;
using Egorik.Core.Speech;

namespace Egorik.Core.Applications;

public sealed record DiscordIncomingCall(string Id, string? CallerName);

public interface IDiscordCallClient
{
    ValueTask<DiscordIncomingCall?> GetIncomingCallAsync(CancellationToken cancellationToken);

    ValueTask<bool> TryRespondAsync(DiscordIncomingCall call, bool accept, CancellationToken cancellationToken);

    ValueTask<bool> TryHangUpAsync(CancellationToken cancellationToken);
}

public enum DiscordCallResult
{
    Accepted,
    Declined,
    Unavailable
}

public sealed class DiscordIncomingCalls(
    IDiscordCallClient client,
    IAssistantSettingsService settings,
    IVoiceCommandSource voice,
    ISpeechSynthesizer speaker,
    VoiceConfirmation confirmation,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan AnswerWindow = TimeSpan.FromSeconds(12);

    public async Task RunAsync(
        Func<DiscordIncomingCall, CancellationToken, Task<bool>> handleCall,
        CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(PollInterval, timeProvider);
        CancellationTokenSource? callLifetime = null;
        Task<bool>? handling = null;
        DiscordIncomingCall? lastCall = null;
        var announced = false;

        try
        {
            do
            {
                stopping.ThrowIfCancellationRequested();
                var current = CanUseVoice()
                    ? await client.GetIncomingCallAsync(stopping).ConfigureAwait(false)
                    : null;
                if (!string.Equals(current?.Id, lastCall?.Id, StringComparison.Ordinal))
                {
                    callLifetime?.Cancel();
                    lastCall = current;
                    announced = false;
                }

                if (handling is { IsCompleted: true })
                {
                    if (!await handling.ConfigureAwait(false))
                    {
                        announced = false;
                    }
                    callLifetime!.Dispose();
                    callLifetime = null;
                    handling = null;
                }

                if (handling is null && current is not null && !announced && CanPrompt)
                {
                    announced = true;
                    callLifetime = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    handling = HandleCallAsync(current, callLifetime.Token);
                }
            }
            while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false));
        }
        finally
        {
            if (callLifetime is not null)
            {
                using (callLifetime)
                {
                    callLifetime.Cancel();
                    if (handling is not null)
                    {
                        await handling.ConfigureAwait(false);
                    }
                }
            }
        }

        async Task<bool> HandleCallAsync(DiscordIncomingCall call, CancellationToken cancellationToken)
        {
            try
            {
                return await handleCall(call, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }
    }

    public static string GetQuestion(DiscordIncomingCall call) =>
        string.IsNullOrWhiteSpace(call.CallerName)
            ? "Вам звонят в Дискорде. Ответить?"
            : $"Вам звонок от {call.CallerName}, ответить?";

    public bool CanPrompt => CanUseVoice() && voice.State == VoiceInputState.WaitingForWakeWord;

    public async Task<DiscordCallResult?> HandleAsync(
        DiscordIncomingCall call,
        CancellationToken callLifetime,
        CancellationToken applicationStopping)
    {
        using var dialog = CancellationTokenSource.CreateLinkedTokenSource(callLifetime, applicationStopping);
        var cancellationToken = dialog.Token;
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanPrompt)
        {
            return null;
        }

        await voice.PauseAsync(cancellationToken);
        try
        {
            await speaker.SpeakAsync(GetQuestion(call), cancellationToken);
        }
        finally
        {
            if (settings.Current.VoiceActivationEnabled && !applicationStopping.IsCancellationRequested)
            {
                await voice.ResumeAsync(applicationStopping);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!CanUseVoice() || voice.State is not (VoiceInputState.Starting or VoiceInputState.WaitingForWakeWord))
        {
            return null;
        }

        using var timeout = new CancellationTokenSource(AnswerWindow, timeProvider);
        using var answerDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var accept = false;
        try
        {
            accept = await confirmation.WaitAsync(answerDeadline.Token, DiscordCallPhrases.ParseIncomingAnswer);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Молчание по истечении времени означает отказ.
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!CanUseVoice() || voice.State is not (VoiceInputState.WaitingForWakeWord or VoiceInputState.ListeningForCommand))
        {
            return null;
        }

        if (!await client.TryRespondAsync(call, accept, cancellationToken))
        {
            return DiscordCallResult.Unavailable;
        }

        return accept ? DiscordCallResult.Accepted : DiscordCallResult.Declined;
    }

    private bool CanUseVoice() => settings.Current.DiscordIncomingCallsEnabled &&
        settings.Current.VoiceActivationEnabled && settings.Current.SpeakResponses && speaker.IsAvailable;
}
