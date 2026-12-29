using Egorik.Core.Speech;
using Egorik.Infrastructure.Persistence;
using Egorik.Infrastructure.Speech;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class TinyAsrTests
{
    [TestMethod]
    public void PauseAndSilenceDoNotConfirmHypothesis()
    {
        var transcript = new TinyAsrTranscript();
        var result = transcript.Apply("""[{"type":"partial","open":[{"text":"Егорик,"}],"tail":[{"text":"открой"}]}]""");
        Assert.IsNull(result.Final);
        Assert.AreEqual("Егорик, открой", result.Partial);
        Assert.AreEqual(result, transcript.Apply("[]"));
        Assert.AreEqual(result, transcript.Apply("""[{"type":"eou","p":0.99}]"""));
        transcript.Reset();
        Assert.AreEqual(string.Empty, transcript.Apply("[]").Partial);
    }

    [TestMethod]
    public void CommittedPrefixWaitsForFollowingWordsAndIsNotRepeated()
    {
        var transcript = new TinyAsrTranscript();
        var buffer = new SpeechPhraseBuffer();
        var first = transcript.Apply("""
            [{"type":"commit","words":[{"text":"Егорик,"}]},
             {"type":"commit","words":[{"text":"открой"}]},
             {"type":"partial","open":[],"tail":[{"text":"бра"}]}]
            """);
        buffer.AddFinal(first.Final!, TimeSpan.Zero);
        buffer.UpdatePartial(first.Partial, TimeSpan.Zero);
        Assert.IsNull(buffer.TakeReadyPhrase(TimeSpan.FromSeconds(2)));
        var last = transcript.Apply("""[{"type":"commit","words":[{"text":"браузер."}]}]""");
        Assert.AreEqual(string.Empty, last.Partial);
        buffer.AddFinal(last.Final!, TimeSpan.FromSeconds(2));
        var phrase = buffer.TakeReadyPhrase(TimeSpan.FromSeconds(4));
        Assert.AreEqual("Егорик, открой браузер.", phrase);
        Assert.AreEqual("открой браузер", WakePhraseParser.Parse(phrase!, "Егорик").Command);
        Assert.IsNull(transcript.Apply("[]").Final);
        Assert.IsNull(buffer.TakeReadyPhrase(TimeSpan.FromSeconds(6)));
    }

    [TestMethod]
    public async Task ModelRequiresBothFilesAndRespectsCancellation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var client = new HttpClient();
            var model = new TinyAsrVoiceModelService(new ApplicationDataPaths(root.FullName), client);
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
                model.DownloadAsync(cancellationToken: new CancellationToken(true)).AsTask());
            Assert.IsFalse(Directory.Exists(model.ModelDirectory));
            Directory.CreateDirectory(model.ModelDirectory);
            File.WriteAllText(Path.Combine(model.ModelDirectory, TinyAsrVoiceModelService.Asr), "test");
            Assert.IsFalse(model.IsInstalled);
            File.WriteAllText(Path.Combine(model.ModelDirectory, TinyAsrVoiceModelService.Vad), "test");
            Assert.IsTrue(model.IsInstalled);
            await model.DownloadAsync();
        }
        finally
        {
            root.Delete(true);
        }
    }
}
