using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace QuickPDF;

internal sealed class OpenRequestChannel : IDisposable
{
    private const int MaxPayload = 2 * 1024 * 1024;
    private readonly string pipeName;
    private readonly Mutex mutex;
    private readonly CancellationTokenSource shutdown = new();
    private bool ownsMutex;

    public OpenRequestChannel()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        pipeName = $"QuickPDF.Open.{process.SessionId}.{identity.User?.Value ?? Environment.UserName}";
        mutex = new Mutex(initiallyOwned: true, $@"Local\{pipeName}", out ownsMutex);
    }

    public bool TakeOwnership()
    {
        if (!ownsMutex)
        {
            try { ownsMutex = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { ownsMutex = true; }
        }
        return ownsMutex;
    }

    public async Task<bool> Forward(string[] paths)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(paths);
        if (body.Length > MaxPayload)
            return false;
        byte[] header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(header, timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(body, timeout.Token).ConfigureAwait(false);
            await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
            await pipe.ReadExactlyAsync(header.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
            return header[0] == 1;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            Trace.TraceError(ex.ToString());
            return false;
        }
    }

    public async Task Listen(Action<string[]> receive)
    {
        var token = shutdown.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    byte[] header = new byte[sizeof(int)];
                    await pipe.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                    int length = BinaryPrimitives.ReadInt32LittleEndian(header);
                    if (length is < 2 or > MaxPayload)
                        continue;
                    byte[] body = new byte[length];
                    await pipe.ReadExactlyAsync(body, timeout.Token).ConfigureAwait(false);
                    if (JsonSerializer.Deserialize<string[]>(body) is { } paths)
                    {
                        receive(paths);
                        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token).ConfigureAwait(false);
                        await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException)
                {
                    if (!token.IsCancellationRequested)
                        Trace.TraceError(ex.ToString());
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError(ex.ToString());
        }
    }

    public void Dispose()
    {
        shutdown.Cancel();
        shutdown.Dispose();
        if (ownsMutex)
            mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
