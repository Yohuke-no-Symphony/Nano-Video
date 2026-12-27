using System.Diagnostics;

namespace VisualMusic.Desktop.Rendering;

internal sealed class PreviewBenchmarkMemory : IDisposable
{
    private const int SAMPLE_INTERVAL_MS = 100;
    private readonly Lock sync = new();
    private readonly Timer timer;
    private long sampledPeak;

    public PreviewBenchmarkMemory()
    {
        timer = new(_ => Sample(), null, 0, SAMPLE_INTERVAL_MS);
    }

    private void Sample()
    {
        var bytes = Environment.WorkingSet;
        lock (sync)
        {
            sampledPeak = Math.Max(sampledPeak, bytes);
        }
    }

    public object Report()
    {
        Sample();
        using var process = Process.GetCurrentProcess();
        var peak = process.PeakWorkingSet64;
        lock (sync)
        {
            return new
            {
                processPeakWorkingSetBytes = Math.Max(peak, sampledPeak),
                source = peak >= sampledPeak ? "OS peak working set" : "Sampled working set",
                intervalMs = SAMPLE_INTERVAL_MS
            };
        }
    }

    public void Dispose() => timer.Dispose();
}
