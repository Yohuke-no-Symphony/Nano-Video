using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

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
    private long previousWrite;
    private readonly List<long> writeIntervals = [];

    internal long ModulesLoaded { get; set; }
    internal long RequestRead { get; set; }
    internal long Restored { get; set; }
    internal long LoadStarted { get; set; }
    internal object? PipelineLoad { get; set; }
    internal long AudioStarted { get; set; }
    internal long OpenStarted { get; set; }
    internal long FramesStarted { get; set; }
    internal long TransferStarted { get; set; }
    internal bool? TransferPrepared { get; set; }
    internal TimeSpan Transfer { get; set; }
    internal TimeSpan Device { get; set; }
    private long firstFrame;
    private long firstStart;
    private long firstEvaluated;
    private long firstDrawn;
    internal long? FirstPacketTimestamp { get; set; }
    internal TimeSpan Load { get; set; }
    internal TimeSpan Audio { get; set; }
    internal TimeSpan Open { get; set; }
    internal TimeSpan Frames { get; set; }
    internal TimeSpan Mux { get; set; }
    internal TimeSpan Verify { get; set; }
    internal string Encoder { get; set; } = "";
    internal long GpuFrames { get; set; }
    internal bool QueueConversion { get; set; }
    internal string? GpuAdapter { get; set; }
    private long gpuVideoFrames;
    private long cpuVideoFrames;
    private long shaderInputBytes;
    private long shaderOutputBytes;
    private string? gpuFallbackReason;
    internal string? GpuFallbackReason
    {
        get => gpuFallbackReason;
        set => Interlocked.CompareExchange(ref gpuFallbackReason, value, null);
    }
    internal TimeSpan GpuCompose { get; set; }
    internal ExportBufferPlan? ActivePlan { get; set; }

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

    internal void IncludeTransfers(int gpuVideo, int cpuVideo, long inputs, long outputs, string? reason)
    {
        Interlocked.Add(ref gpuVideoFrames, gpuVideo);
        Interlocked.Add(ref cpuVideoFrames, cpuVideo);
        Interlocked.Add(ref shaderInputBytes, inputs);
        Interlocked.Add(ref shaderOutputBytes, outputs);
        GpuFallbackReason = reason;
    }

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

    internal void Rendered(long start, long evaluated, bool first = false)
    {
        // Concurrent renderers can report from different threads. Their durations overlap.
        var drawn = Stopwatch.GetTimestamp();
        if (first)
        {
            firstStart = start;
            firstEvaluated = evaluated;
            firstDrawn = drawn;
        }
        Interlocked.Add(ref evaluationTicks, evaluated - start);
        Interlocked.Add(ref drawTicks, drawn - evaluated);
    }

    internal void Rasterized(long start) => Interlocked.Add(ref rasterTicks, Stopwatch.GetTimestamp() - start);

    internal void ConvertedAlpha(long start) => Interlocked.Add(ref alphaTicks, Stopwatch.GetTimestamp() - start);

    internal void Written(long start)
    {
        var finished = Stopwatch.GetTimestamp();
        writeTicks += finished - start;
        if (previousWrite != 0)
        {
            writeIntervals.Add(finished - previousWrite);
        }
        else
        {
            firstFrame = start;
        }
        previousWrite = finished;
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

    private double IntervalMilliseconds(double percentile)
    {
        if (writeIntervals.Count == 0)
        {
            return 0;
        }
        var index = (int)Math.Ceiling(writeIntervals.Count * percentile) - 1;
        return Stopwatch.GetElapsedTime(0, writeIntervals[index]).TotalMilliseconds;
    }

    internal JsonObject? Measure(ExportBufferPlan plan)
    {
        double? At(long timestamp) => timestamp == 0 ? null : Stopwatch.GetElapsedTime(started, timestamp).TotalMilliseconds;

        plan = ActivePlan ?? plan;
        try
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            using var process = Process.GetCurrentProcess();
            var peak = process.PeakWorkingSet64;
            writeIntervals.Sort();
            var sample = new
            {
                profileVersion = 2, workerStarted = started, modulesLoadedMs = At(ModulesLoaded), requestReadMs = At(RequestRead),
                restoredMs = At(Restored), loadStartMs = At(LoadStarted), deviceMs = Device.TotalMilliseconds,
                transferStartMs = At(TransferStarted), transferPrepared = TransferPrepared, transferPrepareMs = Transfer.TotalMilliseconds,
                pipelineLoad = PipelineLoad, audioStartMs = At(AudioStarted), encoderOpenStartMs = At(OpenStarted), framesStartMs = At(FramesStarted),
                firstFrameStartMs = At(firstStart), firstEvaluateMs = At(firstEvaluated) - At(firstStart),
                firstDrawMs = At(firstDrawn) - At(firstEvaluated), firstDrawToSubmitMs = At(firstFrame) - At(firstDrawn),
                afterLoadToSubmitMs = At(firstFrame) - At(LoadStarted) - Load.TotalMilliseconds,
                workerFirstFrameSubmittedMs = At(firstFrame), workerFirstPacketMs = At(FirstPacketTimestamp ?? 0),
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
                writeIntervalP50Ms = IntervalMilliseconds(.50), writeIntervalP95Ms = IntervalMilliseconds(.95),
                muxMs = Mux.TotalMilliseconds, verifyMs = Verify.TotalMilliseconds,
                writtenFrames, parallelism = plan.Parallelism, rasterParallelism = plan.RasterParallelism,
                bufferCount = plan.BufferCount,
                gpuQueueConversion = QueueConversion, gpuRingSize = GpuFrames == 0 ? 0 : plan.BufferCount + (QueueConversion ? 1 : 0),
                paddingBytes = plan.PaddingBytes, encoder = Encoder,
                gpuFrames = GpuFrames, gpuVideoFrames, cpuVideoFrames, gpuAdapter = GpuAdapter,
                gpuComposeMs = GpuCompose.TotalMilliseconds, gpuFallbackReason = GpuFallbackReason,
                sharedInputBytes = shaderInputBytes, sharedOutputBytes = shaderOutputBytes,
                peakWorkingSetBytes = peak > 0 ? peak : Math.Max(sampledPeak, process.WorkingSet64),
                peakWorkingSetSampled = peak == 0
            };
            return JsonSerializer.SerializeToNode(sample)?.AsObject();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException
            or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    internal void Save(ExportBufferPlan plan)
    {
        if (Measure(plan) is { } sample)
        {
            Save(Guid.NewGuid(), sample);
        }
    }

    internal void Save(Guid jobId, JsonObject sample)
    {
        try
        {
            var path = Path.Combine(directory, $"export-{jobId:N}.json");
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
