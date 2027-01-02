using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

// Keep UI observations in memory. Only the opt-in trace retains every attempt, including
// the first second and the context before and after each gap. CSV output starts after playback.
internal sealed class PlaybackProbeTrace : IDisposable
{
    private readonly StudioController studio;
    private readonly List<PlaybackPulse> pulses;
    private readonly List<(long Posted, long Received)> dispatches;
    private readonly Dictionary<long, long> tickEnds = [];
    private readonly Timer heartbeat;
    private readonly PlaybackProbePresentation presentation;
    private readonly bool alertOnDelay = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_DISPATCH_ALERT") == "1";
    private int pending;
    private long lastDisplay;
    private long alerted;
    private volatile bool closed;

    internal PlaybackProbeTrace(StudioController studio, int seconds, GpuRenderSession? session)
    {
        this.studio = studio;
        pulses = new((seconds + 2) * 180);
        dispatches = new((seconds + 2) * 20);
        studio.PlaybackObserved += RecordPulse;
        studio.PlaybackTickCompleted += RecordEnd;
        presentation = new(studio, session, seconds);
        heartbeat = new(ObserveDispatcher, null, 50, 50);
    }

    private void RecordEnd(long wake, long end) => tickEnds[wake] = end;

    private void RecordPulse(PlaybackPulse pulse)
    {
        pulses.Add(pulse);
        if (alertOnDelay && pulse.Source == "display")
        {
            Volatile.Write(ref lastDisplay, pulse.Selected);
        }
    }

    private void ObserveDispatcher(object? state)
    {
        if (closed)
        {
            return;
        }
        presentation.Sample();
        // A missing animation pulse can coincide with either a blocked dispatcher or responsive fallback ticks.
        var display = Volatile.Read(ref lastDisplay);
        if (display != 0 && Stopwatch.GetElapsedTime(display).TotalMilliseconds >= 200 &&
            Volatile.Read(ref lastDisplay) == display && Interlocked.Exchange(ref alerted, display) != display)
        {
            Console.Error.WriteLine($"Dispatch delay {Environment.ProcessId} {DateTimeOffset.UtcNow:O}");
        }
        // Keep at most one dispatcher probe outstanding.
        if (Interlocked.Exchange(ref pending, 1) != 0)
        {
            return;
        }
        var posted = Stopwatch.GetTimestamp();
        Dispatcher.UIThread.Post(() =>
        {
            if (!closed)
            {
                dispatches.Add((posted, Stopwatch.GetTimestamp()));
            }
            Volatile.Write(ref pending, 0);
        });
    }

    internal static long? WorkerMemory(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited ? null : process.WorkingSet64;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // The component session can close before an asynchronous sample is read.
            return null;
        }
    }

    internal void Write(string directory, PreviewQuality quality, string phase, IEnumerable<PreviewSample> frames,
        long start, int cadence)
    {
        var prefix = cadence == 60 ? $"{quality}" : $"{quality}-{cadence}fps";
        var path = Path.Combine(directory, $"{prefix}-{phase}");
        presentation.Write(path, start);
        double? At(long ticks) => ticks == 0 ? null : Math.Round(Stopwatch.GetElapsedTime(start, ticks).TotalMilliseconds, 3);
        using var dispatch = new StreamWriter(path + ".dispatch.csv");
        dispatch.WriteLine("postedMs,receivedMs,latencyMs");
        foreach (var (posted, received) in dispatches)
        {
            var latency = Stopwatch.GetElapsedTime(posted, received).TotalMilliseconds;
            dispatch.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{At(posted)},{At(received)},{latency:F3}"));
        }
        using var attempts = new StreamWriter(path + ".attempts.csv");
        attempts.WriteLine("session,generation,slot,attempt,index,status,discardedMs,requestedMs,startedMs,workerMs," +
            "preparedMs,dispatchedMs,gpuReadyMs,submittedMs,firstDrawMs,completedMs,lastDrawMs,draws,leadSlots," +
            "submittedSeconds,firstSelectedSeconds,drawnSeconds,videoMs,scriptMs,shaderMs,simulationMs,replayedFrames," +
            "pauseMsAtRequest,fullCollections,divisor,simplified,background,refillTargetMs,refillWakeMs,publicationStartedMs,texture");
        var attempt = 0;
        foreach (var frame in frames)
        {
            var status = frame.Completed == 0 ? frame.DiscardReason ?? "unfinished" :
                PlaybackWindow.Status(frame.Slot, cadence, frame.AudioSeconds);
            var render = frame.Render;
            attempts.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{frame.Session},{frame.Generation},{frame.Slot},{++attempt},{frame.Index},{status},{At(frame.Discarded)}," +
                $"{At(frame.Requested)},{At(frame.Started)},{At(frame.WorkerStarted)},{At(frame.Prepared)},{At(frame.Dispatched)}," +
                $"{At(frame.GpuReady)},{At(frame.Submitted)},{At(frame.DrawStarted)},{At(frame.Completed)},{At(frame.LastDrawStarted)}," +
                $"{frame.Draws},{frame.PrefetchLead},{frame.SubmittedAtSeconds},{frame.FirstSelectionSeconds},{frame.AudioSeconds}," +
                $"{render.Video.TotalMilliseconds:F4},{render.Script.TotalMilliseconds:F4},{render.Shader.TotalMilliseconds:F4}," +
                $"{render.Simulation.TotalMilliseconds:F4},{render.ReplayedFrames},{frame.PausedAtRequest.TotalMilliseconds:F4}," +
                $"{frame.CollectionsAtRequest},{render.OutputDivisor},{render.Simplified},{frame.Background}," +
                $"{At(frame.RefillTarget)},{At(frame.RefillWake)},{At(frame.PublicationStarted)},{frame.TextureId}"));
        }
        using var ticks = new StreamWriter(path + ".ticks.csv");
        ticks.WriteLine("session,generation,wakeMs,selectedMs,source,positionSeconds,due,next,pending,inFlight,active," +
            "queued,playedAudioFrames,queuedAudioFrames,audioEmptyTransitions,pauseMs,tickEndMs");
        foreach (var pulse in pulses)
        {
            ticks.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{pulse.Session},{pulse.Generation},{At(pulse.Wake)},{At(pulse.Selected)},{pulse.Source},{pulse.Position}," +
                $"{pulse.Due},{pulse.Next},{pulse.Pending},{pulse.InFlight},{pulse.Active},{pulse.Queued}," +
                $"{pulse.Audio?.Played},{pulse.Audio?.Queued},{pulse.Audio?.EmptyTransitions},{pulse.GcPause.TotalMilliseconds:F4}," +
                $"{At(tickEnds.GetValueOrDefault(pulse.Wake))}"));
        }
    }

    public void Dispose()
    {
        if (!closed)
        {
            closed = true;
            heartbeat.Dispose();
            presentation.Dispose();
            studio.PlaybackObserved -= RecordPulse;
            studio.PlaybackTickCompleted -= RecordEnd;
        }
    }
}
