using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class ShaderPlayback(ComponentHistory<ShaderPlayback, ShaderCheckpoint> checkpoints) : IDisposable
{
    private readonly Dictionary<ShaderCall, ShaderHistory> histories = [];
    private readonly Dictionary<ShaderCall, int> invocations = [];
    private readonly List<Action> pending = [];
    private long? last;
    private FramePreview? revision;
    private GpuRenderSession? renderSession;
    private FrameRate? rate;
    private double phase;
    private bool simplified;
    private bool transparent;
    private long checkpointBytes;
    private long scrubSeconds = 2;
    private long? landingCheckpoint;

    internal FrameContext? Context { get; private set; }
    internal Action<SKCanvas>? Picture { get; private set; }
    internal SKPicture? Recorded { get; private set; }
    internal CompositionFrameResults? Results { get; private set; }
    internal int RestoredCheckpoints { get; private set; }

    public void Prepare(FramePreview? snapshot, FrameContext mapped, bool reduced, bool alpha)
    {
        var fraction = mapped.TimeSeconds - mapped.FrameIndex * (double)mapped.FrameRate.Denominator / mapped.FrameRate.Numerator;
        if (!ReferenceEquals(renderSession, GpuRenderSession.Current))
        {
            // Material history is independent of the presentation context, recorded GPU images are not.
            ForgetPicture();
            renderSession = GpuRenderSession.Current;
        }
        if (!ReferenceEquals(revision, snapshot) || rate != mapped.FrameRate || Math.Abs(fraction - phase) > 1e-8 ||
            simplified != reduced || transparent != alpha)
        {
            Clear();
            revision = snapshot;
            rate = mapped.FrameRate;
            phase = fraction;
            simplified = reduced;
            transparent = alpha;
        }
    }

    public long Seek(long target)
    {
        if (last == target - 1)
        {
            return target;
        }
        // Find returns a borrowed snapshot. Prevent other precompositions from evicting it during restoration.
        lock (checkpoints)
        {
            return Restore(target);
        }
    }

    private long Restore(long target)
    {
        var saved = checkpoints.Find(this, target - 1);
        var checkpoint = saved?.Tick ?? -1;
        if (last is { } frame && frame < target && frame >= checkpoint)
        {
            return frame + 1;
        }
        if (saved is not { } snapshotAt)
        {
            DiscardLive();
            return Math.Min(target, 0);
        }
        // Restoring a matching history before releasing its live storage lets it reuse the existing device pool.
        ClearFrame();
        var entries = snapshotAt.State.Entries;
        foreach (var key in histories.Keys.Where(key => !entries.ContainsKey(key)).ToArray())
        {
            histories[key].Dispose();
            histories.Remove(key);
        }
        foreach (var (key, snapshot) in entries)
        {
            if (!histories.TryGetValue(key, out var history))
            {
                history = new();
                histories.Add(key, history);
            }
            history.Restore(snapshot);
        }
        RestoredCheckpoints++;
        return snapshotAt.Tick + 1;
    }

    public Action<SKCanvas> Bind(ShaderCall call, long frame, Action<SKCanvas?, ShaderHistory?> run)
    {
        var invocation = invocations.GetValueOrDefault(call);
        invocations[call] = invocation + 1;
        var key = call with { Invocation = invocation };
        if (!histories.TryGetValue(key, out var history))
        {
            history = new();
            histories.Add(key, history);
        }
        else if (history.FrameIndex is { } previous && previous != frame - 1)
        {
            history.Reset();
        }

        var rendered = false;
        pending.Add(() =>
        {
            if (!rendered)
            {
                run(null, history);
            }
        });
        return canvas =>
        {
            run(canvas, history);
            rendered = true;
        };
    }

    public void Complete(long index, CancellationToken token, long? scrubTarget = null)
    {
        // Read inputs only when a downstream stage needs pixels. Traverse in reverse to avoid advancing upstream stages already drawn.
        for (var i = pending.Count - 1; i >= 0; --i)
        {
            token.ThrowIfCancellationRequested();
            pending[i]();
        }
        token.ThrowIfCancellationRequested();
        pending.Clear();
        invocations.Clear();
        foreach (var key in histories.Where(item => item.Value.FrameIndex != index).Select(pair => pair.Key).ToArray())
        {
            histories[key].Dispose();
            histories.Remove(key);
        }
        last = index;
        var interval = (long)Math.Ceiling((double)rate!.Numerator / rate.Denominator);
        var nearTarget = false;
        var continuation = false;
        if (scrubTarget is { } target)
        {
            // A long sweep followed by a reversal must not evict all the checkpoints at its far end.
            // Keep the regular second boundaries and distribute the remaining snapshots over the sweep.
            var distance = target - index;
            var seconds = distance / interval + 1;
            if (checkpointBytes > 0 && seconds > scrubSeconds && seconds <= checkpoints.ByteBudget / checkpointBytes)
            {
                scrubSeconds = seconds;
            }
            // Long sweeps can reserve one extra landing slot if each second still has
            // room for a boundary and an intermediate point plus the final boundary.
            var reserve = scrubSeconds > 2 && checkpointBytes > 0 &&
                checkpoints.ByteBudget / checkpointBytes >= 2 * scrubSeconds + 2;
            var gridBudget = checkpoints.ByteBudget - (reserve ? checkpointBytes : 0);
            var stride = ScrubStride(interval, checkpointBytes, gridBudget, scrubSeconds, index / interval);
            nearTarget = seconds <= scrubSeconds && index % interval % stride == 0;
            // Use a spare slot for an expensive revisit. A snapshot of the visible target
            // cannot draw that same frame again, but the preceding completed step can.
            continuation = reserve && distance == 1 && target % interval != 0 &&
                stride > 1 && index % interval % stride >= (stride + 1) / 2;
        }
        if (histories.Count == 0 || index % interval != 0 && !nearTarget && !continuation)
        {
            return;
        }
        lock (checkpoints)
        {
            if (!checkpoints.Contains(this, index))
            {
                if (continuation && (checkpoints.ByteBudget - checkpoints.RetainedBytes < checkpointBytes ||
                    landingCheckpoint is { } previous && checkpoints.Contains(this, previous)))
                {
                    return;
                }
                var checkpoint = new ShaderCheckpoint(histories);
                checkpointBytes = checkpoint.ByteCount;
                if (continuation)
                {
                    if (checkpoints.ByteBudget - checkpoints.RetainedBytes < checkpointBytes)
                    {
                        checkpoint.Dispose();
                        return;
                    }
                    landingCheckpoint = index;
                }
                checkpoints.Remember(this, index, checkpoint, checkpoint.ByteCount);
            }
        }
    }

    internal static long ScrubStride(long interval, long bytes, long budget, long sweepSeconds = 2, long second = 0)
    {
        // Use at most half the budget per second so a direction reversal can cross a second boundary.
        // Large feedback buffers need wider spacing than small ones under the same tree-wide budget.
        var slots = bytes > 0 ? budget / bytes : 0;
        var available = sweepSeconds > 2 ? slots - 1 : slots;
        var count = available / sweepSeconds;
        // Spread the remainder over the sweep rather than leaving whole texture slots idle.
        // Anchor by timeline second, so reversing over the same stretch never adds a second grid.
        if (sweepSeconds > 2 && second % sweepSeconds >= sweepSeconds - available % sweepSeconds)
        {
            count++;
        }
        count = Math.Clamp(count, 1, 10);
        return (interval + count - 1) / count;
    }

    public void Publish(FrameContext context, Action<SKCanvas> picture, CompositionFrameResults? results, SKPicture? recorded = null)
    {
        Recorded?.Dispose();
        Recorded = recorded;
        Context = context;
        Picture = picture;
        Results = results;
    }

    public void DiscardLive()
    {
        foreach (var history in histories.Values)
        {
            history.Dispose();
        }
        histories.Clear();
        ClearFrame();
    }

    private void ClearFrame()
    {
        pending.Clear();
        invocations.Clear();
        last = null;
        ForgetPicture();
    }

    public void ForgetPicture()
    {
        Context = null;
        Results = null;
        Picture = null;
        Recorded?.Dispose();
        Recorded = null;
    }

    private void Clear()
    {
        DiscardLive();
        scrubSeconds = 2;
        landingCheckpoint = null;
        checkpointBytes = 0;
        lock (checkpoints)
        {
            checkpoints.Clear(this);
        }
    }

    public void Dispose() => Clear();
}
