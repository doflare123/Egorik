using System.Text.Json;
using Egorik.Infrastructure.Persistence;
using Egorik.Infrastructure.Speech;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class RecognitionComparisonTests
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    [TestCleanup]
    public void Cleanup() => _root.Delete(true);

    private RecognitionComparisonLog CreateLog() => new(new ApplicationDataPaths(_root.FullName), () => "Егорик");

    private JsonElement[] Records() => File.ReadAllLines(_root.GetFiles("*.jsonl", SearchOption.AllDirectories).Single().FullName)
        .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();

    [TestMethod]
    public void BothReceiveSameBufferAndOnlyVoskCanIssueCommands()
    {
        var vosk = new Stub(null, "привет");
        var tiny = new Stub("Егорик, открой браузер.", "");
        using (var decoder = new ComparisonDecoder(vosk, tiny, CreateLog()))
        {
            var bytes = new byte[2560];
            var result = decoder.Push(bytes, 1280);
            Assert.AreSame(bytes, vosk.Buffer);
            Assert.AreSame(bytes, tiny.Buffer);
            Assert.AreEqual(1280, tiny.Count);
            Assert.AreEqual(1280, vosk.Count);
            Assert.IsNull(result.Final);
            Assert.AreEqual("привет", result.Partial);
            decoder.Pause();
            decoder.Reset();
            Assert.AreEqual(1, vosk.Resets);
            Assert.AreEqual(1, tiny.Resets);
        }

        Assert.IsTrue(vosk.Disposed && tiny.Disposed);
        var row = Records().Single();
        Assert.AreEqual("pause", row.GetProperty("reason").GetString());
        Assert.AreEqual(40, row.GetProperty("windowEndMs").GetInt32());
        Assert.AreEqual("привет", row.GetProperty("vosk").GetProperty("pendingText").GetString());
        Assert.AreEqual("открой браузер", row.GetProperty("tinyAsr").GetProperty("command").GetString());
        Assert.IsFalse(row.GetProperty("sameText").GetBoolean());
    }

    [TestMethod]
    public void DelayedAndSplitFinalsArePairedAndSilentWindowsAreSkipped()
    {
        var log = CreateLog();
        var quiet = new RecognitionSample(null, "", 0);
        log.Observe(32000, quiet, quiet);
        log.Observe(32000, new("егорик открой браузер", "", 4), new("Егорик,", "открой", 5));
        log.Observe(64000, quiet, new(null, "открой", 2));
        Assert.IsEmpty(_root.GetFiles("*", SearchOption.AllDirectories));
        log.Observe(32000, quiet, new("открой браузер.", "", 3));
        log.Observe(51200, quiet, quiet);
        log.Observe(64000, quiet, quiet);
        log.Flush("stop");
        var row = Records().Single();
        Assert.IsTrue(row.GetProperty("sameText").GetBoolean());
        Assert.AreEqual(2000, row.GetProperty("vosk").GetProperty("lastFinalMs").GetInt32());
        Assert.AreEqual(5000, row.GetProperty("tinyAsr").GetProperty("lastFinalMs").GetInt32());
        Assert.AreEqual(10, row.GetProperty("tinyAsr").GetProperty("processingMs").GetInt32());
    }

    [TestMethod]
    public void MissesInEitherDirectionRemainSeparateAcrossReset()
    {
        var log = CreateLog();
        var quiet = new RecognitionSample(null, "", 0);
        log.Observe(2560, new("егорик", "", 0), quiet);
        log.Flush("reset");
        log.Observe(2560, quiet, new("Музыка.", "", 0));
        log.Flush("stop");
        var rows = Records();
        Assert.HasCount(2, rows);
        Assert.AreEqual("", rows[0].GetProperty("tinyAsr").GetProperty("text").GetString());
        Assert.AreEqual("", rows[1].GetProperty("vosk").GetProperty("text").GetString());
        Assert.AreEqual(2, rows[1].GetProperty("sequence").GetInt32());
    }

    private sealed class Stub(string? final, string partial) : ILocalDecoder
    {
        public byte[]? Buffer { get; private set; }
        public int Count { get; private set; }
        public int Resets { get; private set; }
        public bool Disposed { get; private set; }

        public (string? Final, string Partial) Push(byte[] buffer, int count)
        {
            Buffer = buffer;
            Count = count;
            return (final, partial);
        }

        public void Reset() => Resets++;
        public void Dispose() => Disposed = true;
    }
}
