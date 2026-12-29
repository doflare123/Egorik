using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Egorik.Core.Speech;
using Egorik.Infrastructure.Persistence;

namespace Egorik.Infrastructure.Speech;

internal sealed class RecognitionComparisonLog(ApplicationDataPaths paths, Func<string> assistantName)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Cyrillic, UnicodeRanges.GeneralPunctuation)
    };

    private readonly Guid _session = Guid.NewGuid();
    private readonly string _directory = Path.Combine(paths.RootDirectory, "logs", "asr");
    private readonly EngineWindow _vosk = new();
    private readonly EngineWindow _tiny = new();
    private long _bytes;
    private long AudioMs => _bytes / 32; // 16 kHz, mono PCM16
    private long? _firstTextMs;
    private long _lastChangeMs;
    private long _windowStartMs;
    private int _sequence;

    public void Observe(int bytes, RecognitionSample vosk, RecognitionSample tiny)
    {
        _bytes += bytes;
        var changed = _vosk.Update(vosk, AudioMs) | _tiny.Update(tiny, AudioMs);
        if (changed)
        {
            _firstTextMs ??= AudioMs;
            _lastChangeMs = AudioMs;
        }

        if (_firstTextMs is null)
        {
            return;
        }

        if (AudioMs - _firstTextMs >= 30000)
        {
            Flush("limit");
        }
        else if (AudioMs - _lastChangeMs >= 1600 && !_vosk.Pending && !_tiny.Pending)
        {
            Flush("silence");
        }
    }

    public void Flush(string reason)
    {
        try
        {
            if (_firstTextMs is null)
            {
                return;
            }

            var name = assistantName();
            var vosk = _vosk.Snapshot(name);
            var tinyAsr = _tiny.Snapshot(name);
            var timestamp = DateTimeOffset.UtcNow;
            var line = JsonSerializer.Serialize(new
            {
                timestamp,
                session = _session,
                sequence = ++_sequence,
                reason,
                windowStartMs = _windowStartMs,
                windowEndMs = AudioMs,
                vosk,
                tinyAsr,
                sameText = vosk.Normalized.Length > 0 && vosk.Normalized == tinyAsr.Normalized
            }, Options);
            Directory.CreateDirectory(_directory);
            File.AppendAllText(Path.Combine(_directory, $"comparison-{timestamp:yyyy-MM-dd}.jsonl"), line + Environment.NewLine);
        }
        finally
        {
            _firstTextMs = null;
            _windowStartMs = AudioMs;
            _vosk.Clear();
            _tiny.Clear();
        }
    }

    private sealed class EngineWindow
    {
        private string _final = string.Empty;
        private string _partial = string.Empty;
        private long? _firstTextMs;
        private long? _lastFinalMs;
        private double _processingMs;

        public bool Pending => _partial.Length > 0;

        public bool Update(RecognitionSample sample, long audioMs)
        {
            _processingMs += sample.ProcessingMs;
            var changed = sample.Partial != _partial;
            _partial = sample.Partial;
            if (!string.IsNullOrWhiteSpace(sample.Final))
            {
                _final = $"{_final} {sample.Final}".Trim();
                _lastFinalMs = audioMs;
                changed = true;
            }

            if (changed)
            {
                _firstTextMs ??= audioMs;
            }

            return changed;
        }

        public Result Snapshot(string name)
        {
            var match = WakePhraseParser.Parse(_final, name);
            return new Result(_final, _partial, match.RecognizedText, match.Kind.ToString(), match.IsApproximate,
                match.Command, _firstTextMs, _lastFinalMs, Math.Round(_processingMs, 2));
        }

        public void Clear()
        {
            _final = _partial = string.Empty;
            _firstTextMs = _lastFinalMs = null;
            _processingMs = 0;
        }
    }

    private sealed record Result(string Text, string PendingText, string Normalized, string Wake, bool Approximate,
        string Command, long? FirstTextMs, long? LastFinalMs, double ProcessingMs);
}
