using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;

namespace CatCursor.WinUI;

internal sealed class EditorServer : IDisposable
{
    private readonly NamedPipeServerStream pipe;
    private readonly Channel<string> output = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal int ProcessId { get; private set; }
    internal bool Closing { get; set; }
    internal Task Finished => finished.Task;

    internal EditorServer(string token) =>
        pipe = new NamedPipeServerStream("CatCursor.Editor." + token, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    internal void Send(string message) => output.Writer.TryWrite(message);

    internal void Exit()
    {
        Send("exit");
        output.Writer.TryComplete();
    }

    internal async Task Run(Action<string> message, Action closed, int processId)
    {
        ProcessId = processId;
        using var cancellation = new CancellationTokenSource();
        try
        {
            using var process = Process.GetProcessById(processId);
            Task processExit = process.WaitForExitAsync(cancellation.Token);
            Task connected = pipe.WaitForConnectionAsync(cancellation.Token);
            if (await Task.WhenAny(connected, processExit).ConfigureAwait(false) == processExit)
                return;
            await connected.ConfigureAwait(false);

            using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            Task reading = Read(reader, message, cancellation.Token);
            Task writing = Write(writer, cancellation.Token);
            try
            {
                await Task.WhenAny(reading, writing, processExit).ConfigureAwait(false);
            }
            finally
            {
                cancellation.Cancel();
                await Task.WhenAll(reading, writing).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException or ArgumentException or InvalidOperationException)
        {
            Debug.WriteLine(error);
        }
        finally
        {
            cancellation.Cancel();
            finished.TrySetResult();
            closed();
        }
    }

    private static async Task Read(StreamReader reader, Action<string> message, CancellationToken token)
    {
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            message(line);
    }

    private async Task Write(StreamWriter writer, CancellationToken token)
    {
        await foreach (string line in output.Reader.ReadAllAsync(token).ConfigureAwait(false))
            await writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
    }

    public void Dispose()
    {
        output.Writer.TryComplete();
        pipe.Dispose();
    }
}
