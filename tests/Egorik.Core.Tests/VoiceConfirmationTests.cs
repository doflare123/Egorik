using Egorik.Core.Speech;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class VoiceConfirmationTests
{
    [TestMethod]
    [DataRow("да", true)]
    [DataRow("нет", false)]
    public async Task AnActiveQuestionAcceptsExactlyOneExplicitAnswer(string phrase, bool expected)
    {
        var confirmation = new VoiceConfirmation();
        Assert.IsFalse(confirmation.TryAccept(phrase));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        Task<bool> answer = confirmation.WaitAsync(deadline.Token);
        Assert.IsFalse(confirmation.TryAccept("да нет"));
        Assert.IsFalse(confirmation.TryAccept("ответь на звонок"));
        Assert.IsTrue(confirmation.TryAccept(phrase));
        Assert.AreEqual(expected, await answer);
        Assert.IsFalse(confirmation.TryAccept(phrase));
    }

    [TestMethod]
    public async Task AClosedRequestCannotConsumeSpeechAndTheNextQuestionCanBeAnswered()
    {
        var confirmation = new VoiceConfirmation();
        using var cancellation = new CancellationTokenSource();
        Task<bool> closed = confirmation.WaitAsync(cancellation.Token);
        cancellation.Cancel();
        Assert.IsFalse(confirmation.TryAccept("да"));
        try { await closed; Assert.Fail("Ожидание должно прекратиться после отмены."); }
        catch (OperationCanceledException) { }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        Task<bool> next = confirmation.WaitAsync(deadline.Token);
        Assert.IsTrue(confirmation.TryAccept("нет"));
        Assert.IsFalse(await next);
    }
}
