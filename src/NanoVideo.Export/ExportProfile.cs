using System.Diagnostics;
using System.Text.Json;

namespace NanoVideo.Export;

internal sealed class ExportProfile(string directory)
{
    private readonly long started = Stopwatch.GetTimestamp();
    private long evaluationTicks;
    private long drawTicks;
    private long rasterTicks;
    private long alphaTicks;
    private long writeTicks;
    private long writtenFrames;
    private long sampledPeak;

    internal TimeSpan Load { get; set; }
    internal TimeSpan Audio { get; set; }
    internal TimeSpan Open { get; set; }
    internal TimeSpan Frames { get; set; }
    internal TimeSpan Mux { get; set; }
    internal TimeSpan Verify { get; set; }
    internal string Encoder { get; set; } = "";

    internal static ExportProfile? OpenForWorker()
    {
        var path = Environment.GetEnvironmentVariable("NANOVIDEO_EXPORT_PROFILE");
        return path is not null && Path.IsPathFullyQualified(path) && Directory.Exists(path) ? new(path) : null;
    }

    private long videoTicks;
    private long scriptTicks;
    private long simulationTicks;
    private long shaderTicks;
    private long uploaded;
    private long readback;
    private long fenceTicks;

    internal void IncludeStages(TimeSpan video, TimeSpan script, TimeSpan simulation, TimeSpan shader,
        long uploadedBytes, long readbackBytes, TimeSpan fence)
    {
        Interlocked.Add(ref videoTicks, video.Ticks);
        Interlocked.Add(ref scriptTicks, script.Ticks);
        Interlocked.Add(ref simulationTicks, simulation.Ticks);
        Interlocked.Add(ref shaderTicks, shader.Ticks);
        Interlocked.Add(ref uploaded, uploadedBytes);
        Interlocked.Add(ref readback, readbackBytes);
        Interlocked.Add(ref fenceTicks, fence.Ticks);
    }

    internal void Rendered(long start, long evaluated)
    {
        // Concurrent renderers can report from different threads. Their durations overlap.
        Interlocked.Add(ref evaluationTicks, evaluated - start);
        Interlocked.Add(ref drawTicks, Stopwatch.GetTimestamp() - evaluated);
    }

    internal void Rasterized(long start) => Interlocked.Add(ref rasterTicks, Stopwatch.GetTimestamp() - start);

    internal void ConvertedAlpha(long start) => Interlocked.Add(ref alphaTicks, Stopwatch.GetTimestamp() - start);

    internal void Written(long start)
    {
        writeTicks += Stopwatch.GetTimestamp() - start;
        writtenFrames++;
        if ((writtenFrames - 1) % 24 == 0)
        {
            try
            {
                using var process = Process.GetCurrentProcess();
                sampledPeak = Math.Max(sampledPeak, process.WorkingSet64);
            }
            catch (Exception error) when (error is NotSupportedException or System.ComponentModel.Win32Exception)
            {
                // Process metrics may not be available on all hosts.
            }
        }
    }

    internal void Save(ExportBufferPlan plan)
    {
        try
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            using var process = Process.GetCurrentProcess();
            var peak = process.PeakWorkingSet64;
            var sample = new
            {
                workerMs = elapsed.TotalMilliseconds, workerFps = writtenFrames / elapsed.TotalSeconds,
                framesFps = Frames > TimeSpan.Zero ? writtenFrames / Frames.TotalSeconds : 0,
                loadMs = Load.TotalMilliseconds, audioMs = Audio.TotalMilliseconds,
                encoderOpenMs = Open.TotalMilliseconds, framesMs = Frames.TotalMilliseconds,
                evaluateMs = Stopwatch.GetElapsedTime(0, evaluationTicks).TotalMilliseconds,
                drawMs = Stopwatch.GetElapsedTime(0, drawTicks).TotalMilliseconds,
                rasterMs = Stopwatch.GetElapsedTime(0, rasterTicks).TotalMilliseconds,
                videoMs = TimeSpan.FromTicks(videoTicks).TotalMilliseconds,
                scriptMs = TimeSpan.FromTicks(scriptTicks).TotalMilliseconds,
                simulationMs = TimeSpan.FromTicks(simulationTicks).TotalMilliseconds,
                shaderMs = TimeSpan.FromTicks(shaderTicks).TotalMilliseconds,
                uploadedBytes = uploaded, readbackBytes = readback, fenceMs = TimeSpan.FromTicks(fenceTicks).TotalMilliseconds,
                alphaMs = Stopwatch.GetElapsedTime(0, alphaTicks).TotalMilliseconds,
                writeMs = Stopwatch.GetElapsedTime(0, writeTicks).TotalMilliseconds,
                muxMs = Mux.TotalMilliseconds, verifyMs = Verify.TotalMilliseconds,
                writtenFrames, parallelism = plan.Parallelism, rasterParallelism = plan.RasterParallelism,
                bufferCount = plan.BufferCount,
                paddingBytes = plan.PaddingBytes, encoder = Encoder,
                peakWorkingSetBytes = peak > 0 ? peak : Math.Max(sampledPeak, process.WorkingSet64),
                peakWorkingSetSampled = peak == 0
            };
            var path = Path.Combine(directory, $"export-{Guid.NewGuid():N}.json");
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(output, sample);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException
            or System.ComponentModel.Win32Exception)
        {
            // Diagnostics must never prevent a verified video from being delivered.
        }
    }
}
