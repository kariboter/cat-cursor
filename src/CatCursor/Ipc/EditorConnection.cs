using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace CatCursor.WinUI;

internal sealed class EditorConnection
{
    private const int ConnectTimeoutMilliseconds = 3500;
    private static readonly TimeSpan ClosingTimeout = TimeSpan.FromMilliseconds(1250);
    private static readonly Encoding PipeEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly object gate = new();
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly Queue<Outgoing> commands = new();
    private readonly Task worker;
    private PreviewSettings? pendingSettings;
    private bool closing;
    private bool finished;

    internal EditorConnection(string session, Action<string> receive)
    {
        if (!Guid.TryParseExact(session, "N", out _))
            throw new ArgumentException("Invalid editor session.", nameof(session));

        worker = Task.Run(() => RunAsync("CatCursor.Editor." + session, receive));
    }

    internal void UpdateSettings(PreviewSettings settings)
    {
        lock (gate)
        {
            if (closing || finished)
                return;

            pendingSettings = settings;
            NotifyWriter();
        }
    }

    internal void SetEnabled(bool enabled)
    {
        lock (gate)
        {
            if (closing || finished)
                return;

            QueuePendingSettings();
            commands.Enqueue(new(enabled ? "on" : "off"));
            NotifyWriter();
        }
    }

    internal Task CloseAsync()
    {
        lock (gate)
        {
            if (!closing && !finished)
            {
                closing = true;
                QueuePendingSettings();
                commands.Enqueue(new("closing"));
                stop.CancelAfter(ClosingTimeout);
                NotifyWriter();
            }
        }
        return worker;
    }

    internal void Abort()
    {
        lock (gate)
        {
            if (finished)
                return;

            closing = true;
            stop.Cancel();
        }
    }

    private void QueuePendingSettings()
    {
        if (pendingSettings is not { } settings)
            return;

        commands.Enqueue(new("settings", settings));
        pendingSettings = null;
    }

    private void NotifyWriter()
    {
        if (wake.CurrentCount == 0)
            wake.Release();
    }

    private bool TryTake(out Outgoing outgoing)
    {
        lock (gate)
        {
            if (commands.TryDequeue(out outgoing))
                return true;
            if (pendingSettings is not { } settings)
                return false;

            outgoing = new("settings", settings);
            pendingSettings = null;
            return true;
        }
    }

    private async Task RunAsync(string pipeName, Action<string> receive)
    {
        CancellationToken cancellation = stop.Token;
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(ConnectTimeoutMilliseconds, cancellation).ConfigureAwait(false);
            using var reader = new StreamReader(pipe, PipeEncoding, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
            using var writer = new StreamWriter(pipe, PipeEncoding, bufferSize: 4096, leaveOpen: true);
            Task reading = ReadAsync(reader, receive, cancellation);
            Task writing = WriteAsync(writer, cancellation);
            Task completed = await Task.WhenAny(reading, writing).ConfigureAwait(false);
            stop.Cancel();
            // A stopped write can leave buffered data. Disconnect before disposing the writer.
            if (completed != writing || !writing.IsCompletedSuccessfully)
                pipe.Dispose();
            await Task.WhenAll(reading, writing).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
        {
            Debug.WriteLine(error);
        }
        finally
        {
            bool notify;
            lock (gate)
            {
                notify = !closing;
                finished = true;
                pendingSettings = null;
                commands.Clear();
                wake.Dispose();
                stop.Dispose();
            }
            if (notify)
                receive("exit");
        }
    }

    private static async Task ReadAsync(StreamReader reader, Action<string> receive, CancellationToken cancellation)
    {
        while (await reader.ReadLineAsync(cancellation).ConfigureAwait(false) is { } line)
            receive(line);
    }

    private async Task WriteAsync(StreamWriter writer, CancellationToken cancellation)
    {
        while (true)
        {
            await wake.WaitAsync(cancellation).ConfigureAwait(false);
            while (TryTake(out Outgoing outgoing))
            {
                string line = outgoing.Settings is { } settings ? "settings " + JsonSerializer.Serialize(settings) : outgoing.Command;
                await writer.WriteLineAsync(line.AsMemory(), cancellation).ConfigureAwait(false);
                await writer.FlushAsync(cancellation).ConfigureAwait(false);
                if (outgoing.Command == "closing")
                    return;
            }
        }
    }

    private readonly record struct Outgoing(string Command, PreviewSettings? Settings = null);
}
