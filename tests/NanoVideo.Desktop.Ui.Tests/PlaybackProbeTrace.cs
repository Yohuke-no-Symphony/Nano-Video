using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Ui.Tests;

// Keep UI observations in memory. Only the opt-in trace retains every attempt, including
// the first second and the context before and after each gap. File I/O starts after playback.
internal sealed class PlaybackProbeTrace : IDisposable
{
    private readonly StudioController studio;
    private readonly List<PlaybackPulse> pulses;
    private readonly List<(long Posted, long Received)> dispatches;
    private readonly Timer heartbeat;
    private int pending;
    private volatile bool closed;

    internal PlaybackProbeTrace(StudioController studio, int seconds)
    {
        this.studio = studio;
        pulses = new((seconds + 2) * 180);
        dispatches = new((seconds + 2) * 20);
        studio.PlaybackObserved += pulses.Add;
        heartbeat = new(ObserveDispatcher, null, 50, 50);
    }

    private void ObserveDispatcher(object? state)
    {
        // Distinguish a missing animation callback from a stalled UI dispatcher. Never queue a burst of probes.
        if (closed || Interlocked.Exchange(ref pending, 1) != 0)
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
            "pauseMsAtRequest,fullCollections,divisor,simplified");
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
                $"{frame.CollectionsAtRequest},{render.OutputDivisor},{render.Simplified}"));
        }
        using var ticks = new StreamWriter(path + ".ticks.csv");
        ticks.WriteLine("session,generation,wakeMs,selectedMs,source,positionSeconds,due,next,pending,inFlight,active," +
            "queued,playedAudioFrames,queuedAudioFrames,audioEmptyTransitions,pauseMs");
        foreach (var pulse in pulses)
        {
            ticks.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{pulse.Session},{pulse.Generation},{At(pulse.Wake)},{At(pulse.Selected)},{pulse.Source},{pulse.Position}," +
                $"{pulse.Due},{pulse.Next},{pulse.Pending},{pulse.InFlight},{pulse.Active},{pulse.Queued}," +
                $"{pulse.Audio?.Played},{pulse.Audio?.Queued},{pulse.Audio?.EmptyTransitions},{pulse.GcPause.TotalMilliseconds:F4}"));
        }
    }

    public void Dispose()
    {
        if (!closed)
        {
            closed = true;
            heartbeat.Dispose();
            studio.PlaybackObserved -= pulses.Add;
        }
    }
}
