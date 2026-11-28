namespace Egorik.Core.Speech;

public sealed class VoiceConfirmation
{
    private readonly Lock _sync = new();
    private TaskCompletionSource<bool>? _pending;
    private CancellationToken _cancellation;
    private Func<string, bool?>? _parseAlternative;

    public async Task<bool> WaitAsync(CancellationToken cancellationToken, Func<string, bool?>? parseAlternative = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            if (_pending is not null)
                throw new InvalidOperationException("Голосовое подтверждение уже запрошено.");
            _pending = answer;
            _cancellation = cancellationToken;
            _parseAlternative = parseAlternative;
        }

        try { return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
        finally
        {
            lock (_sync)
            {
                _pending = null;
                _cancellation = default;
                _parseAlternative = null;
            }
        }
    }

    public bool TryAccept(string normalizedSpeech)
    {
        lock (_sync)
        {
            if (_pending is null || _cancellation.IsCancellationRequested)
                return false;

            var answer = normalizedSpeech switch
            {
                "да" => true,
                "нет" => false,
                _ => _parseAlternative?.Invoke(normalizedSpeech)
            };
            return answer is bool accepted && _pending.TrySetResult(accepted);
        }
    }
}
