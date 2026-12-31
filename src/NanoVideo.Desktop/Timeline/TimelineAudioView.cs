using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineAudioView
{
    private static readonly ImmutablePen pending = new(0xFF729097, 1, new ImmutableDashStyle([2, 2], 0));
    private static readonly ImmutablePen failed = new(0xFFF29279, 1.5, new ImmutableDashStyle([2, 2], 0));
    private readonly TimelineAudioLibrary library;
    private readonly TimelineEditorViewModel editor;
    private readonly Dictionary<Guid, (TimelineAudioSession Session, double Offset)> sources = [];
    private readonly Dictionary<TimelineAudioSession, Dictionary<TimelineTileKey, double>> requests = [];
    private readonly Action refresh;

    public TimelineAudioView(TimelineAudioLibrary library, TimelineEditorViewModel editor, Guid scopeId, Action refresh)
    {
        this.library = library;
        this.editor = editor;
        this.refresh = refresh;
        ScopeId = scopeId;
        editor.AudioView = this;
        editor.AudioViewChanged += UpdateModes;
        editor.CanRetryAudio = id => Sessions(id).Any(session => session.Failed);
        editor.RetryAudio = id =>
        {
            foreach (var session in Sessions(id).Where(s => s.Failed))
            {
                session.Retry();
            }
            refresh();
        };
    }

    public Guid ScopeId { get; }

    public void Show(ProjectFile file, FramePipeline pipeline)
    {
        sources.Clear();
        var assets = file.Document.Assets.ToDictionary(a => a.Id);
        foreach (var clip in editor.Sequence.Tracks.SelectMany(t => t.Clips))
        {
            if (!clip.HasSound || clip.Kind == ClipKind.Composition || clip.AssetId is not { } id ||
                sources.ContainsKey(id) || pipeline.AudioContentHash(id) is not { } hash ||
                !assets.TryGetValue(id, out var asset))
            {
                continue;
            }
            var session = library.Acquire(this, file.DirectoryPath, AssetCatalog.ResolvePlayback(file, asset), hash, asset.ImportSettings);
            sources.Add(id, (session, pipeline.AudioOffset(id)));
            requests.TryAdd(session, []);
        }
        RemoveUnused();
        UpdateModes();
    }

    public void Clear()
    {
        sources.Clear();
        RemoveUnused();
    }

    private void RemoveUnused()
    {
        var active = sources.Values.Select(value => value.Session).ToHashSet();
        foreach (var session in requests.Keys.Where(s => !active.Contains(s)).ToArray())
        {
            session.Detach(this);
            requests.Remove(session);
        }
    }

    private IEnumerable<TimelineAudioSession> Sessions(Guid id) =>
        Sessions(editor.Sequence.Tracks.FirstOrDefault(t => t.Id == id));

    private IEnumerable<TimelineAudioSession> Sessions(Track? track)
    {
        if (track is null)
        {
            yield break;
        }
        foreach (var clip in track.Clips)
        {
            if (clip.HasSound && clip.AssetId is { } asset && sources.TryGetValue(asset, out var input))
            {
                yield return input.Session;
            }
        }
    }

    private void UpdateModes()
    {
        foreach (var track in editor.Sequence.Tracks)
        {
            if (editor.AudioMode(track.Id) != TimelineAudioMode.Waveform)
            {
                foreach (var session in Sessions(track))
                {
                    session.RequireSpectrum();
                }
            }
        }
    }

    public event Action? Refreshed;

    public void Refresh()
    {
        refresh();
        Refreshed?.Invoke();
    }

    public void BeginFrame()
    {
        foreach (var set in requests.Values)
        {
            set.Clear();
        }
    }

    public IEnumerable<KeyValuePair<TimelineTileKey, double>> Missing(TimelineAudioSession session) => requests[session];

    public void Fulfilled(TimelineAudioSession session, TimelineTileKey key) => requests[session].Remove(key);

    private void Request(TimelineAudioSession session, TimelineTileKey key, double distance)
    {
        var queue = requests[session];
        if (!queue.TryGetValue(key, out var previous) || previous > distance)
        {
            queue[key] = distance;
            session.Schedule();
        }
    }

    public void Draw(DrawingContext context, Clip clip, Guid id, TimelineRow row, TimelineRange range, double width)
        => Draw(context, clip, id, range, width, row.Height - 25, editor.AudioMode(row.Track.Id));

    public void Draw(DrawingContext context, Clip clip, Guid id, TimelineRange range, double width,
        double height, TimelineAudioMode mode)
    {
        if (!sources.TryGetValue(id, out var input) || width <= 0 || range.Span <= 0)
        {
            return;
        }
        var session = input.Session;
        var split = mode == TimelineAudioMode.Split;
        var waveHeight = split ? Math.Max(7, height * .28) : height;
        if (session.SampleCount == 0)
        {
            context.DrawLine(session.Failed ? failed : pending, new(0, height / 2), new(width, height / 2));
            return;
        }

        var rate = AudioMix.SAMPLE_RATE * clip.Speed;
        var samplesPerPixel = range.Span * rate / width;
        var origin = (clip.SourceTime(range.Start) - input.Offset) * AudioMix.SAMPLE_RATE;
        double X(long sample) => (sample - origin) / samplesPerPixel;
        var first = Math.Max(0, (long)Math.Floor((clip.SourceTime(Math.Max(clip.Start, range.Start)) - input.Offset)
            * AudioMix.SAMPLE_RATE));
        var end = Math.Min(session.SampleCount, (long)Math.Ceiling((clip.SourceTime(Math.Min(clip.End,
            range.Start + range.Span)) - input.Offset) * AudioMix.SAMPLE_RATE));
        if (end <= first)
        {
            return;
        }
        if (mode != TimelineAudioMode.Waveform)
        {
            var y = split ? waveHeight + 1 : 0;
            DrawLayer(true, y, height - y);
        }
        if (mode != TimelineAudioMode.Spectrum)
        {
            DrawLayer(false, 0, waveHeight);
        }

        void DrawLayer(bool spectrum, double y, double h)
        {
            var from = Math.Max(0, X(first));
            var until = Math.Min(width, X(end));
            if (until <= from || h <= 0)
            {
                return;
            }
            using var bounds = context.PushClip(new Rect(from, y, until - from, h));
            var shift = spectrum ? h * Math.Log(clip.Speed, 1000) : 0;
            var key = TimelineTileKey.At(first, samplesPerPixel, spectrum);
            var focus = Math.Clamp((clip.SourceTime(editor.Now) - input.Offset) * AudioMix.SAMPLE_RATE, first, end);
            var prior = key with { Start = key.Start - key.Length };
            if (prior.Start >= 0 && library.Find(session, prior) is null)
            {
                Request(session, prior, double.PositiveInfinity);
            }
            for (; key.Start < end; key = key with { Start = key.Start + key.Length })
            {
                var x = X(key.Start);
                if (library.Find(session, key) is not { } tile)
                {
                    Request(session, key, Math.Abs(key.Start + key.Length * .5 - focus) / samplesPerPixel);
                    context.DrawLine(session.Failed ? failed : pending, new(Math.Max(0, x), y + h * .5),
                        new(Math.Min(width, X(key.Start + key.Length)), y + h * .5));
                    continue;
                }
                var rect = new Rect(x, y - shift, key.Step * (double)tile.Width / samplesPerPixel, h);
                if (spectrum)
                {
                    tile.DrawSpectrum(context, rect, from, until);
                }
                else
                {
                    tile.DrawWave(context, rect, mode == TimelineAudioMode.Overlay, from, until);
                }
            }
            if (key.Start < session.SampleCount && library.Find(session, key) is null)
            {
                Request(session, key, double.PositiveInfinity);
            }
        }
    }
}
