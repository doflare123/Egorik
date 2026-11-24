using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Egorik.Infrastructure.Platform;

public sealed class ZapretRecoveryServer
{
    public async Task RunAsync(Func<CancellationToken, Task<bool?>> ask, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not { } user)
            return;
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        acl.SetOwner(user);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var pipe = NamedPipeServerStreamAcl.Create($"Egorik.ZapretHub.v1.{user.Value}", PipeDirection.InOut,
                    1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, acl);
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                await ReplyAsync(pipe, ask, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (cancellationToken.IsCancellationRequested)
                    return;
                Trace.TraceWarning("ZapretHub: {0}", error.Message);
                try { await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
            }
        }
    }

    private static async Task ReplyAsync(NamedPipeServerStream pipe, Func<CancellationToken, Task<bool?>> ask,
        CancellationToken cancellationToken)
    {
        using var exchange = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        exchange.CancelAfter(TimeSpan.FromSeconds(33));
        Task<int>? disconnect = null;
        try
        {
            byte[] response = new byte[17];
            await pipe.ReadExactlyAsync(response.AsMemory(0, 16), exchange.Token).ConfigureAwait(false);
            disconnect = pipe.ReadAsync(new byte[1], exchange.Token).AsTask();
            if (disconnect.IsCompleted)
                return;

            Task<bool?> answer = ask(exchange.Token);
            if (await Task.WhenAny(answer, disconnect).ConfigureAwait(false) == disconnect)
            {
                await exchange.CancelAsync().ConfigureAwait(false);
                await answer.ConfigureAwait(false);
                return;
            }

            response[16] = await answer.ConfigureAwait(false) switch { true => 2, false => 1, null => 0 };
            if (!disconnect.IsCompleted)
                await pipe.WriteAsync(response, exchange.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (exchange.IsCancellationRequested) { }
        catch (EndOfStreamException) { }
        finally
        {
            if (disconnect is not null)
            {
                await exchange.CancelAsync().ConfigureAwait(false);
                try { await disconnect.ConfigureAwait(false); }
                catch (OperationCanceledException) when (exchange.IsCancellationRequested) { }
                catch (IOException) { }
            }
        }
    }
}
