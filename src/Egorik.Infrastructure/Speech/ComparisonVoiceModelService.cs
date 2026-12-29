using Egorik.Core.Configuration;
using Egorik.Infrastructure.Persistence;

namespace Egorik.Infrastructure.Speech;

public sealed class ComparisonVoiceModelService(
    VoskVoiceModelService vosk,
    TinyAsrVoiceModelService tiny,
    ApplicationDataPaths paths,
    IAssistantSettingsService settings) : ILocalVoiceModel
{
    public string DisplayName => "Vosk + TinyASR";
    public bool LogsTranscripts => true;
    public bool IsInstalled => vosk.IsInstalled && tiny.IsInstalled;
    public string ModelDirectory => Path.Combine(paths.RootDirectory, "models");
    public int DownloadMegabytes => (vosk.IsInstalled ? 0 : vosk.DownloadMegabytes) +
                                    (tiny.IsInstalled ? 0 : tiny.DownloadMegabytes);

    public async ValueTask DownloadAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var total = DownloadMegabytes;
        var first = vosk.IsInstalled ? 0 : vosk.DownloadMegabytes;
        if (!vosk.IsInstalled)
        {
            await vosk.DownloadAsync(new Progress<double>(p => progress?.Report(p * first / total)), cancellationToken);
        }

        if (!tiny.IsInstalled)
        {
            await tiny.DownloadAsync(new Progress<double>(p => progress?.Report((first + p * tiny.DownloadMegabytes) / total)), cancellationToken);
        }

        progress?.Report(1);
    }

    ILocalDecoder ILocalVoiceModel.Open()
    {
        var log = new RecognitionComparisonLog(paths, () => settings.Current.AssistantName);
        var primary = ((ILocalVoiceModel)vosk).Open();
        try
        {
            return new ComparisonDecoder(primary, ((ILocalVoiceModel)tiny).Open(), log);
        }
        catch
        {
            primary.Dispose();
            throw;
        }
    }
}

internal sealed class ComparisonDecoder(ILocalDecoder vosk, ILocalDecoder tiny, RecognitionComparisonLog log) : ILocalDecoder
{
    public (string? Final, string Partial) Push(byte[] buffer, int count)
    {
        // NAudio reuses its buffers. Join both readers before returning, including on failure.
        var secondary = Task.Run(() => Decode(tiny, buffer, count));
        RecognitionSample primary;
        RecognitionSample shadow;
        try
        {
            primary = Decode(vosk, buffer, count);
        }
        finally
        {
            shadow = secondary.GetAwaiter().GetResult();
        }

        log.Observe(count, primary, shadow);
        return (primary.Final, primary.Partial);
    }

    private static RecognitionSample Decode(ILocalDecoder decoder, byte[] buffer, int count)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var (final, partial) = decoder.Push(buffer, count);
        return new RecognitionSample(final, partial, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    public void Pause() => log.Flush("pause");

    public void Reset()
    {
        log.Flush("reset");
        vosk.Reset();
        tiny.Reset();
    }

    public void Dispose()
    {
        try
        {
            log.Flush("stop");
        }
        finally
        {
            try { tiny.Dispose(); }
            finally { vosk.Dispose(); }
        }
    }
}

internal readonly record struct RecognitionSample(string? Final, string Partial, double ProcessingMs);
