using Egorik.Core.Configuration;
using Egorik.Core.Speech;

namespace Egorik.Infrastructure.Speech;

public sealed class ZapretRecoveryPrompt(IVoiceCommandSource voice, ISpeechSynthesizer speaker,
    IAssistantSettingsService settings, VoiceConfirmation confirmation)
{
    private const string Question = "Текущий обход нестабилен. Запрет Хаб предлагает подобрать рабочий конфиг. " +
        "Подключение может кратковременно прерваться. Начать подбор? Скажи да или нет.";

    public async Task<bool?> AskAsync(CancellationToken cancellationToken, CancellationToken applicationStopping)
    {
        if (!settings.Current.VoiceActivationEnabled || !settings.Current.SpeakResponses || !speaker.IsAvailable ||
            voice.State != VoiceInputState.WaitingForWakeWord)
            return null;

        await voice.PauseAsync(cancellationToken);
        try { await speaker.SpeakAsync(Question, cancellationToken); }
        finally
        {
            if (settings.Current.VoiceActivationEnabled && !applicationStopping.IsCancellationRequested)
                await voice.ResumeAsync(applicationStopping);
        }

        if (!settings.Current.VoiceActivationEnabled || voice.State is VoiceInputState.Disabled or VoiceInputState.Error
            or VoiceInputState.ModelMissing)
            return null;

        using var answer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        answer.CancelAfter(TimeSpan.FromSeconds(15));
        try { return await confirmation.WaitAsync(answer.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
    }
}
