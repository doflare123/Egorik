using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Egorik.Infrastructure.Speech;

internal sealed class TinyAsrDecoder : ILocalDecoder
{
    private nint _models;
    private nint _session;
    private readonly byte[] _error = new byte[512];
    private readonly TinyAsrTranscript _transcript = new();
    private float[] _pcm = [];

    public TinyAsrDecoder(string directory)
    {
        CheckRuntime();
        _models = tinyasr_load_file(Path.Combine(directory, TinyAsrVoiceModelService.Asr),
            Path.Combine(directory, TinyAsrVoiceModelService.Vad), _error, (nuint)_error.Length);
        if (_models == 0)
        {
            throw NativeError();
        }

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

    internal static void CheckRuntime()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            !File.Exists(Path.Combine(AppContext.BaseDirectory, Library)) || tinyasr_version() != 10)
        {
            throw new InvalidOperationException("Нужна библиотека TinyASR v10 для Windows x64. Выполни scripts/Build-TinyAsr.ps1 и пересобери приложение.");
        }
    }

    public (string? Final, string Partial) Push(byte[] buffer, int count)
    {
        ObjectDisposedException.ThrowIf(_session == 0, this);
        var samples = MemoryMarshal.Cast<byte, short>(buffer.AsSpan(0, count));
        if (_pcm.Length < samples.Length)
        {
            _pcm = new float[samples.Length];
        }

        for (var i = 0; i < samples.Length; i++)
        {
            _pcm[i] = samples[i] / 32768f;
        }

        var events = tinyasr_session_push(_session, _pcm, (nuint)samples.Length);
        return _transcript.Apply(Marshal.PtrToStringUTF8(events) ?? throw NativeError());
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(_models == 0, this);
        tinyasr_session_free(_session);
        _session = 0;
        _transcript.Reset();
        _session = tinyasr_session_new(_models, "ru", 0, 4, 0, _error, (nuint)_error.Length);
        if (_session == 0)
        {
            throw NativeError();
        }
    }

    public void Dispose()
    {
        tinyasr_session_free(_session);
        _session = 0;
        tinyasr_free(_models);
        _models = 0;
    }

    private InvalidDataException NativeError() =>
        new("TinyASR: " + Encoding.UTF8.GetString(_error).Split('\0')[0]);

    private const string Library = "tinyasr.dll";

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    private static extern uint tinyasr_version();

    [DllImport(Library)]
    private static extern nint tinyasr_load_file([MarshalAs(UnmanagedType.LPUTF8Str)] string asr,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string vad, [Out] byte[] error, nuint length);

    [DllImport(Library)]
    private static extern nint tinyasr_session_new(nint models, [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
        nint clock, uint beam, int lowCpu, [Out] byte[] error, nuint length);

    [DllImport(Library)]
    private static extern nint tinyasr_session_push(nint session, float[] pcm, nuint length);

    [DllImport(Library)]
    private static extern void tinyasr_session_free(nint session);

    [DllImport(Library)]
    private static extern void tinyasr_free(nint models);
}

internal sealed class TinyAsrTranscript
{
    private string _partial = string.Empty;

    public void Reset() => _partial = string.Empty;

    public (string? Final, string Partial) Apply(string json)
    {
        if (json == "[]")
        {
            return (null, _partial);
        }

        using var document = JsonDocument.Parse(json);
        string? final = null;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            switch (item.GetProperty("type").GetString())
            {
                case "commit":
                    final = $"{final} {Words(item, "words")}".Trim();
                    _partial = string.Empty;
                    break;
                case "partial":
                    _partial = $"{Words(item, "open")} {Words(item, "tail")}".Trim();
                    break;
                case "eou":
                    break; // Pause probabilities alone never finalize words.
                default:
                    throw new InvalidDataException("Неизвестное событие TinyASR.");
            }
        }

        return (final, _partial);
    }

    private static string Words(JsonElement item, string key) =>
        string.Join(' ', item.GetProperty(key).EnumerateArray().Select(word => word.GetProperty("text").GetString()));
}
