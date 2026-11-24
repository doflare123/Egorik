namespace Egorik.Core.Speech;

public sealed class VoiceConfirmation
{
    private readonly Lock _sync = new();
    private TaskCompletionSource<bool>? _pending;
    private CancellationToken _cancellation;

    public async Task<bool> WaitAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            if (_pending is not null)
                throw new InvalidOperationException("Голосовое подтверждение уже запрошено.");
            _pending = answer;
            _cancellation = cancellationToken;
        }

        try { return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
        finally
        {
            lock (_sync)
            {
                _pending = null;
                _cancellation = default;
            }
        }
    }

    public bool TryAccept(string normalizedSpeech)
    {
        if (normalizedSpeech is not ("да" or "нет"))
            return false;
        lock (_sync)
            return !_cancellation.IsCancellationRequested && _pending?.TrySetResult(normalizedSpeech == "да") == true;
    }
}
