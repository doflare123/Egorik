using System.Text.Json;
using Egorik.Core.Speech;
using Vosk;

namespace Egorik.Infrastructure.Speech;

public interface ILocalVoiceModel : IVoiceModelService
{
    internal ILocalDecoder Open();
}

internal interface ILocalDecoder : IDisposable
{
    // Null means no new final result. An empty final clears a withdrawn hypothesis.
    (string? Final, string Partial) Push(byte[] buffer, int count);
    void Reset();
    void Pause() { }
}

internal sealed class VoskDecoder : ILocalDecoder
{
    private readonly Model _model;
    private VoskRecognizer? _recognizer;

    public VoskDecoder(string directory)
    {
        Vosk.Vosk.SetLogLevel(-1);
        _model = new Model(directory);
        try
        {
            Reset();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public (string? Final, string Partial) Push(byte[] buffer, int count)
    {
        var recognizer = _recognizer ?? throw new ObjectDisposedException(nameof(VoskDecoder));
        var final = recognizer.AcceptWaveform(buffer, count);
        using var document = JsonDocument.Parse(final ? recognizer.Result() : recognizer.PartialResult());
        var text = document.RootElement.TryGetProperty(final ? "text" : "partial", out var value)
            ? value.GetString() ?? string.Empty
            : string.Empty;
        return final ? (text, string.Empty) : (null, text);
    }

    public void Reset()
    {
        _recognizer?.Dispose();
        _recognizer = null;
        _recognizer = new VoskRecognizer(_model, 16000);
        _recognizer.SetWords(false);
    }

    public void Dispose()
    {
        _recognizer?.Dispose();
        _model.Dispose();
    }
}
