using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>
/// The service's end of the pipe to the lock screens. Only SYSTEM on this PC can connect. Each connection
/// gets its session's text every second, which also tells the lock screen that the service is alive.
/// </summary>
/// <param name="onPin">Answers a PIN. It must not throw.</param>
internal sealed class CoverPipe(Func<PinAttempt, PinReply> onPin, LogFile log)
{
    // Administrators are left out too. Remote clients are refused by the pipe mode.
    private const string SystemOnly = "O:SYD:P(A;;GA;;;SY)";
    private const uint BufferSize = LineReader.LongestLine;
    private static readonly TimeSpan SendInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SendLimit = TimeSpan.FromSeconds(10);

    // Older text means the enforcer is stuck. Sending nothing lets the lock screen give up after 2 minutes.
    private static readonly TimeSpan LongestAge = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<uint, (CoverView View, long At)> _views = [];
    private int _instances;

    public void Show(uint sessionId, CoverView view) => _views[sessionId] = (view, TimeProvider.System.GetTimestamp());

    /// <summary>Accepts lock screens until stopped, trying again every second if the pipe cannot be created.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? listening = null;
            try
            {
                while (true)
                {
                    // Always one waiting, so that the name never becomes free for someone else to take.
                    listening ??= Create();
                    log.WriteChanged("Pipe", "ready");
                    await listening.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    NamedPipeServerStream connected = listening;
                    listening = null;
                    _ = ServeAsync(connected, stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                log.WriteChanged("Pipe", $"not ready: {e.Message}");
            }
            finally
            {
                if (listening is not null) Close(listening);
            }
            await Task.Delay(SendInterval, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(stop);
        try
        {
            if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle, out uint session)) throw LastError("GetNamedPipeClientSessionId");
            log.Write($"Session {session}: lock screen connected.");

            using var writing = new SemaphoreSlim(1);
            Task sending = SendViewsAsync(pipe, session, writing, ended.Token);
            Task reading = AnswerPinsAsync(pipe, writing, ended.Token);
            await Task.WhenAny(sending, reading).ConfigureAwait(false);
            await ended.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(sending, reading).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            log.Write($"Lock screen connection failed: {e.Message}");
        }
        finally
        {
            log.Write("A lock screen disconnected.");
            Close(pipe);
        }
    }

    private async Task SendViewsAsync(NamedPipeServerStream pipe, uint session, SemaphoreSlim writing, CancellationToken stop)
    {
        while (true)
        {
            if (_views.TryGetValue(session, out var latest) && TimeProvider.System.GetElapsedTime(latest.At) < LongestAge)
                await SendAsync(pipe, new(latest.View, null), writing, stop).ConfigureAwait(false);
            await Task.Delay(SendInterval, stop).ConfigureAwait(false);
        }
    }

    private async Task AnswerPinsAsync(NamedPipeServerStream pipe, SemaphoreSlim writing, CancellationToken stop)
    {
        var lines = new LineReader(pipe);
        while (await lines.ReadAsync(stop).ConfigureAwait(false) is { } line)
            await SendAsync(pipe, new(null, onPin(CoverMessages.Read<PinAttempt>(line))), writing, stop).ConfigureAwait(false);
    }

    private static async Task SendAsync(NamedPipeServerStream pipe, ServiceMessage message, SemaphoreSlim writing, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(SendLimit); // A stuck lock screen does not read.
        await writing.WaitAsync(limit.Token).ConfigureAwait(false);
        try
        {
            await pipe.WriteAsync(CoverMessages.Line(message), limit.Token).ConfigureAwait(false);
        }
        finally
        {
            writing.Release();
        }
    }

    private NamedPipeServerStream Create()
    {
        // The first instance fails if someone else has the name; the others belong to it.
        bool first = Volatile.Read(ref _instances) == 0;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(SystemOnly, SDDL_REVISION_1, out IntPtr descriptor, IntPtr.Zero))
            throw LastError("ConvertStringSecurityDescriptorToSecurityDescriptor");
        try
        {
            var security = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = descriptor };
            SafePipeHandle handle = CreateNamedPipe($@"\\.\pipe\{CoverMessages.PipeName}",
                PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | (first ? FILE_FLAG_FIRST_PIPE_INSTANCE : 0),
                PIPE_REJECT_REMOTE_CLIENTS, PIPE_UNLIMITED_INSTANCES, BufferSize, BufferSize, 0, ref security);
            if (handle.IsInvalid)
            {
                var error = LastError("CreateNamedPipe");
                handle.Dispose();
                throw error;
            }
            Interlocked.Increment(ref _instances);
            return new(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    private void Close(NamedPipeServerStream pipe)
    {
        // Counted first: a name wrongly thought free only means a failed try and another a second later.
        Interlocked.Decrement(ref _instances);
        pipe.Dispose();
    }
}
