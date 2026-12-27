using System.Diagnostics;
using System.Globalization;

namespace CatCursor.WinUI;

internal enum PreviewFrameResult { GpuSubmitted, BitmapUpdated, Busy, Skipped }

/// <summary>Optional local diagnostics. A GPU submission is a successful Composition EndDraw.</summary>
internal sealed class PreviewMetrics : IDisposable
{
    private readonly StreamWriter log;
    private readonly string errorPath;
    private readonly string phasePath;
    private long bucketStarted = Stopwatch.GetTimestamp();
    private long lastSubmitted;
    private int callbacks;
    private int submitted;
    private int bitmaps;
    private int busy;
    private int intervals;
    private int fast;
    private int medium;
    private int slow;
    private int late;
    private double elapsedTotal;
    private double intervalTotal;
    private double intervalHigh;
    private bool failed;

    private PreviewMetrics(string path)
    {
        errorPath = path + ".errors.log";
        phasePath = path + ".startup.csv";
        log = new StreamWriter(File.Open(path, FileMode.Create, FileAccess.Write, FileShare.Read));
        log.WriteLine("elapsed_ms,target_fps,width,height,callbacks,submitted_fps,gpu_submitted,bitmap_updates,gpu_busy,draw_ms_avg,interval_count,interval_ms_avg,interval_ms_max,interval_le5ms,interval_le10ms,interval_le20ms,interval_over20ms");
        log.Flush();
    }

    internal void ReportPhase(string phase, double durationMs)
    {
        try
        {
            File.AppendAllText(phasePath, string.Create(CultureInfo.InvariantCulture, $"{phase},{durationMs:F3}\n"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
        }
    }

    internal void ReportFailure(Exception error)
    {
        try { File.AppendAllText(errorPath, error + Environment.NewLine); }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(logError);
        }
    }

    internal static PreviewMetrics? Open()
    {
        string? path = Environment.GetEnvironmentVariable("CAT_CURSOR_WINUI_PREVIEW_METRICS");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try { return new PreviewMetrics(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Debug.WriteLine(error);
            return null;
        }
    }

    internal void Record(long now, PreviewFrameResult result, double elapsedMs, int fps, int width, int height)
    {
        if (failed)
            return;

        callbacks++;
        if (result == PreviewFrameResult.Busy)
            busy++;
        if (result is PreviewFrameResult.GpuSubmitted or PreviewFrameResult.BitmapUpdated)
        {
            if (result == PreviewFrameResult.GpuSubmitted)
                submitted++;
            else
                bitmaps++;
            elapsedTotal += elapsedMs;
            if (lastSubmitted != 0)
            {
                double interval = Stopwatch.GetElapsedTime(lastSubmitted, now).TotalMilliseconds;
                intervalTotal += interval;
                intervalHigh = Math.Max(intervalHigh, interval);
                intervals++;
                if (interval <= 5) fast++;
                else if (interval <= 10) medium++;
                else if (interval <= 20) slow++;
                else late++;
            }
            lastSubmitted = now;
        }

        double elapsed = Stopwatch.GetElapsedTime(bucketStarted, now).TotalMilliseconds;
        if (elapsed < 1000)
            return;

        int drawn = submitted + bitmaps;
        double drawAverage = drawn == 0 ? 0 : elapsedTotal / drawn;
        double intervalAverage = intervals == 0 ? 0 : intervalTotal / intervals;
        try
        {
            log.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{elapsed:F2},{fps},{width},{height},{callbacks},{drawn * 1000d / elapsed:F2},{submitted},{bitmaps},{busy},{drawAverage:F3},{intervals},{intervalAverage:F3},{intervalHigh:F3},{fast},{medium},{slow},{late}"));
            log.Flush();
        }
        catch (IOException error)
        {
            failed = true;
            Debug.WriteLine(error);
        }
        Reset(now);
    }

    internal void Pause()
    {
        lastSubmitted = 0;
        Reset(Stopwatch.GetTimestamp());
    }

    private void Reset(long timestamp)
    {
        bucketStarted = timestamp;
        callbacks = submitted = bitmaps = busy = intervals = fast = medium = slow = late = 0;
        elapsedTotal = intervalTotal = intervalHigh = 0;
    }

    public void Dispose() => log.Dispose();
}
