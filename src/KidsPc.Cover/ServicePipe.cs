using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using KidsPc.Core;
using static KidsPc.Cover.NativeMethods;
using static KidsPc.Cover.Win32Error;

namespace KidsPc.Cover;

/// <summary>The lock screen's end of the pipe to the service. Connects again whenever it is lost.</summary>
/// <param name="onView">Called for every view the service sends, one a second. Not on the UI thread.</param>
internal sealed class ServicePipe(Action<CoverView> onView)
{
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReplyLimit = TimeSpan.FromSeconds(10);

    private volatile NamedPipeClientStream? _connected;
    private volatile TaskCompletionSource<PinReply>? _awaited;

    /// <summary>Runs until the process ends. Never throws.</summary>
    public async Task RunAsync()
    {
        while (true)
        {
            try
            {
                await ListenAsync().ConfigureAwait(false);
                CoverLog.WriteChanged("Service", "closed the pipe");
            }
            catch (Exception ex)
            {
                CoverLog.WriteChanged("Service", $"no contact: {ex.Message}");
            }
            await Task.Delay(RetryInterval).ConfigureAwait(false);
        }
    }

    /// <summary>Sends one PIN and waits for the answer. Never throws: any failure is "try again".</summary>
    public async Task<PinReply> TryPinAsync(PinAttempt attempt)
    {
        var awaited = new TaskCompletionSource<PinReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            NamedPipeClientStream pipe = _connected ?? throw new IOException("There is no connection to the service.");
            _awaited = awaited;
            using var limit = new CancellationTokenSource(ReplyLimit);
            await pipe.WriteAsync(CoverMessages.Line(attempt), limit.Token).ConfigureAwait(false);
            return await awaited.Task.WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CoverLog.Write($"A PIN got no answer: {ex.Message}");
            return new(PinOutcome.TryAgain, null);
        }
        finally
        {
            _awaited = null;
        }
    }

    private async Task ListenAsync()
    {
        // Identification keeps a false server from acting as SYSTEM; the default would allow it.
        using var pipe = new NamedPipeClientStream(".", CoverMessages.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(ConnectLimit, CancellationToken.None).ConfigureAwait(false);
        CheckServer(pipe);

        _connected = pipe;
        try
        {
            CoverLog.WriteChanged("Service", "connected");
            var lines = new LineReader(pipe);
            while (await lines.ReadAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
            {
                var message = CoverMessages.Read<ServiceMessage>(line);
                if (message.View is { } view) onView(view);
                if (message.Reply is { } reply) _awaited?.TrySetResult(reply);
            }
        }
        finally
        {
            _connected = null;
            _awaited?.TrySetException(new IOException("The service closed the pipe."));
        }
    }

    /// <summary>
    /// Anyone could have created a pipe of this name first, to catch the PIN. Only SYSTEM can create one that
    /// SYSTEM owns, and only services run in session 0.
    /// </summary>
    private static void CheckServer(NamedPipeClientStream pipe)
    {
        IdentityReference? owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        if (owner is not SecurityIdentifier sid || !sid.IsWellKnown(WellKnownSidType.LocalSystemSid))
            throw new UnauthorizedAccessException($"The pipe belongs to {owner?.Value ?? "nobody"}, not to the service.");
        if (!GetNamedPipeServerSessionId(pipe.SafePipeHandle, out uint session)) throw LastError("GetNamedPipeServerSessionId");
        if (session != 0) throw new UnauthorizedAccessException($"The pipe's server is in session {session}, not 0.");
    }
}
