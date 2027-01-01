using Avalonia.Threading;
using NanoVideo.Application.Tasks;
using NanoVideo.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

// Coalesce subscriptions and viewport requests on the UI thread. Run one cancellable batch per source.
internal sealed class TimelineAudioSession(TimelineAudioLibrary library, IStudioTaskService tasks,
    string directory, string path, string hash, MediaImportSettings? settings = null)
{
    private readonly HashSet<TimelineAudioView> subscribers = [];
    private readonly TimelineAnalysisStore store = new(directory, settings);
    private TimelineAudioSource? source;
    private long sampleCount;
    private StudioTaskHandle? running;
    private bool queued;
    private bool spectrumRequested;
    private int waveCursor;
    private int spectrumCursor;
    private volatile bool disposed;

    public string Directory => directory;
    public string Hash => hash;
    public bool Disposed => disposed;
    public long SampleCount => sampleCount;
    public bool Failed { get; private set; }

    public void Attach(TimelineAudioView view)
    {
        subscribers.Add(view);
        Schedule();
    }

    public void Detach(TimelineAudioView view)
    {
        subscribers.Remove(view);
        if (subscribers.Count == 0)
        {
            disposed = true;
            library.Release(this);
            if (running is null)
            {
                source?.Dispose();
            }
            else
            {
                running.RequestCancel();
            }
        }
    }

    public void Retry()
    {
        Failed = false;
        Schedule();
    }

    public void RequireSpectrum()
    {
        if (!spectrumRequested)
        {
            spectrumRequested = true;
            Schedule();
        }
    }

    public void Schedule()
    {
        if (!queued && running is null && !disposed && !Failed)
        {
            queued = true;
            Dispatcher.UIThread.Post(RunBatch, DispatcherPriority.Background);
        }
    }

    private async void RunBatch()
    {
        queued = false;
        if (disposed || Failed || running is not null)
        {
            return;
        }
        var wanted = subscribers.SelectMany(view => view.Missing(this))
            .OrderBy(pair => pair.Value).Select(pair => pair.Key)
            .Where(key => library.Find(this, key) is null).Distinct().Take(8).ToArray();
        var spectrum = wanted.Length > 0 ? wanted[0].Spectrum :
            source is not null && waveCursor >= source.BlockCount;
        if (wanted.Length == 0 && spectrum && (!spectrumRequested || spectrumCursor >= source!.BlockCount))
        {
            return;
        }
        var owner = subscribers.First();
        var cursor = spectrum ? spectrumCursor : waveCursor;
        var ready = new List<TimelineAudioTile>();
        var opening = sampleCount == 0;
        try
        {
            var gradient = WorkbenchTheme.Spectrum;
            var name = spectrum ? "TimelineAudioSpectrumTask" : "TimelineAudioWaveformTask";
            running = tasks.Submit(new StudioTask(name, context => Task.Run(async () =>
            {
                var token = context.CancellationToken;
                var audio = source ??= await store.OpenAsync(path, hash, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (opening)
                {
                    return;
                }
                if (wanted.Length > 0)
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var key in wanted)
                    {
                        token.ThrowIfCancellationRequested();
                        ready.Add(await PrepareAsync(audio, key, gradient, token).ConfigureAwait(false));
                        if (timer.ElapsedMilliseconds >= 32)
                        {
                            break;
                        }
                    }
                    return;
                }
                var limit = Math.Min(audio.BlockCount, cursor + 64);
                var batch = System.Diagnostics.Stopwatch.StartNew();
                for (; cursor < limit; cursor++)
                {
                    token.ThrowIfCancellationRequested();
                    if (!audio.HasBlock(cursor, spectrum))
                    {
                        await library.ReadAsync(this, audio, cursor, spectrum, token).ConfigureAwait(false);
                    }
                    if (batch.ElapsedMilliseconds >= 70 || cursor + 1 == limit)
                    {
                        context.ReportProgress(new(null, cursor + 1, audio.BlockCount));
                        cursor++;
                        break;
                    }
                }
            }, context.CancellationToken), Path.GetFileName(path), keepHistory: false) { ScopeId = owner.ScopeId });
            await running.Completion;
            if (disposed)
            {
                return;
            }
            sampleCount = source!.SampleCount;
            if (spectrum)
            {
                spectrumCursor = cursor;
            }
            else
            {
                waveCursor = cursor;
            }
            foreach (var tile in ready)
            {
                library.Publish(this, tile);
                foreach (var view in subscribers)
                {
                    view.Fulfilled(this, tile.Key);
                }
            }
        }
        catch (OperationCanceledException) when (!subscribers.Contains(owner))
        {
            // If another window still holds the source, transfer the next batch to a remaining subscriber.
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Timeline audio: {0}", error.Message);
            Failed = true;
        }
        finally
        {
            running = null;
            if (disposed)
            {
                source?.Dispose();
            }
            else
            {
                if (opening || Failed || ready.Count > 0)
                {
                    foreach (var view in subscribers)
                    {
                        view.Refresh();
                    }
                }
                Schedule();
            }
        }
    }

    private async Task<TimelineAudioTile> PrepareAsync(TimelineAudioSource audio, TimelineTileKey key,
        SpectrumGradient gradient, CancellationToken token)
    {
        var tile = new TimelineAudioTile(key, audio.SampleCount);
        if (key.Step < TimelineAudioBlock.HOP)
        {
            tile.ReadFine(audio);
            return tile;
        }
        var end = Math.Min(audio.SampleCount, key.Start + key.Length);
        for (var i = (int)(key.Start / TimelineAudioSource.BLOCK_SAMPLES);
             (long)i * TimelineAudioSource.BLOCK_SAMPLES < end; i++)
        {
            token.ThrowIfCancellationRequested();
            var block = await library.ReadAsync(this, audio, i, key.Spectrum, token).ConfigureAwait(false);
            tile.Merge(block);
        }
        if (key.Spectrum)
        {
            tile.Colorize(gradient);
        }
        return tile;
    }
}
