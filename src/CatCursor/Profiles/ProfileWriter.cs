namespace CatCursor.WinUI;

// Only acknowledge the exact snapshot written, even if a newer edit arrived during I/O.
internal sealed class ProfileWriter
{
    private readonly SemaphoreSlim writer = new(1, 1);
    private PreviewSettings? pending;

    internal void Update(PreviewSettings value) => Volatile.Write(ref pending, value);

    internal async Task<bool> FlushAsync()
    {
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(150 * attempt).ConfigureAwait(false);
                var snapshot = Volatile.Read(ref pending);
                if (snapshot is null)
                    return true;
                if (await Task.Run(snapshot.TrySave).ConfigureAwait(false))
                {
                    Interlocked.CompareExchange(ref pending, null, snapshot);
                    // A more recent snapshot has its own timer, or a queued close.
                    return true;
                }
            }
            return false;
        }
        finally { writer.Release(); }
    }
}
