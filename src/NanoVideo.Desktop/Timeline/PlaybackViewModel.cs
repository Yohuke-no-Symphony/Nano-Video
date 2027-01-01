using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class PlaybackViewModel : ObservableObject
{
    public TimelineEditorViewModel Editor { get; }
    public PreviewAudioViewModel Audio { get; } = new();

    public PlaybackViewModel()
    {
        Editor = new(this);
    }

    public event Action? ToggleRequested;
    public event Action? ImportRequested;
    public event Action? RetryPreviewRequested;
    public event Action? BeatSourceChanged;
    public event Action<VideoTime>? SeekRequested;
    public event Action<VideoTime>? PauseAtFrameRequested;
    public event Action? ScrubStarted;
    public event Action? ScrubFinished;
    public event Action? QualityChanged;
    public event Action<PreviewQuality>? QualityRequested;
    public event Action<int>? PreviewFrameRateRequested;
    public event Action? PreviewFrameRateChanged;

    private int previewFrameRate;

    public int PreviewFrameRate
    {
        get => previewFrameRate;
        set
        {
            if (SetProperty(ref previewFrameRate, PreviewFrameRates.Normalize(value)))
            {
                PreviewFrameRateChanged?.Invoke();
            }
        }
    }

    public void SelectPreviewFrameRate(int value)
    {
        var rate = PreviewFrameRates.Normalize(value);
        if (rate == PreviewFrameRate)
        {
            return;
        }
        if (PreviewFrameRateRequested is { } request)
        {
            request(rate);
        }
        else
        {
            PreviewFrameRate = rate;
        }
    }

    [ObservableProperty]
    private PreviewQuality quality = PreviewQuality.Full;

    [ObservableProperty]
    private bool transparencyGrid;

    [ObservableProperty]
    private bool simplifiedPreview;

    [ObservableProperty]
    private bool showingSimplified;

    [ObservableProperty]
    private bool rebuildingFrame;

    internal bool ShouldSimplify(bool scrubbing) => SimplifiedPreview && (Playing || scrubbing);

    partial void OnSimplifiedPreviewChanged(bool value) => QualityChanged?.Invoke();

    public void SelectQuality(PreviewQuality value)
    {
        if (value == Quality)
        {
            return;
        }
        if (QualityRequested is { } request)
        {
            request(value);
        }
        else
        {
            Quality = value;
        }
    }

    [ObservableProperty]
    private int previewDivisor = 1;

    partial void OnQualityChanged(PreviewQuality value) => QualityChanged?.Invoke();

    [ObservableProperty]
    private bool canPlay;

    [ObservableProperty]
    private bool playing;

    public string Status
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    [ObservableProperty]
    private string beat = "";

    private Guid? beatTrackId;
    private Guid timelineId;
    private Track[] beatTracks = [];

    public Guid? BeatTrackId => beatTrackId;
    public IReadOnlyList<Track> BeatTracks => beatTracks;

    public void SelectBeatTrack(Guid? id)
    {
        if (id.HasValue && !beatTracks.Any(track => track.Id == id))
        {
            return;
        }
        if (SetProperty(ref beatTrackId, id, nameof(BeatTrackId)))
        {
            BeatSourceChanged?.Invoke();
        }
    }

    private TaskRowViewModel? analysis;
    private TaskRowViewModel? previewTask;

    public TaskRowViewModel? PreviewTask
    {
        get => previewTask;
        private set => SetProperty(ref previewTask, value);
    }

    public void SetAnalysis(TaskRowViewModel? task, bool showInPreview = false)
    {
        if (analysis is not null)
        {
            analysis.PropertyChanged -= RefreshAnalysis;
        }
        analysis = task;
        PreviewTask = showInPreview ? task : null;
        if (task is not null)
        {
            task.PropertyChanged += RefreshAnalysis;
            UpdateAnalysisStatus(task);
        }
        else
        {
            Status = "";
        }
    }

    private void RefreshAnalysis(object? sender, PropertyChangedEventArgs args)
    {
        if (analysis is { } task)
        {
            UpdateAnalysisStatus(task);
        }
    }

    private void UpdateAnalysisStatus(TaskRowViewModel task) =>
        Status = task.IsIndeterminate ? task.Stage : $"{task.Stage}  {task.Percentage}";

    [ObservableProperty]
    private bool canRetryPreview;

    public void RetryPreview() => RetryPreviewRequested?.Invoke();

    private (string? Key, string Text) previewHint = ("SequenceEmpty", "");

    public bool HasPreviewDetails => previewHint.Text.Length > 0;

    public string EmptyPreview
    {
        get => previewHint.Key is { } key ? UiLanguage.Get(key) : previewHint.Text;
        set => SetProperty(ref previewHint, (null, value));
    }

    public void SetPreviewHint(string? key) => SetProperty(ref previewHint, (key, ""), nameof(EmptyPreview));

    [ObservableProperty]
    private TimelineRange range;

    [ObservableProperty]
    private VideoTime position;

    [ObservableProperty]
    private string dimensions = "";

    [ObservableProperty]
    private bool hasTimeline;

    private FrameRate rate = new(60);

    public FrameRate Rate
    {
        get => rate;
        private set => SetProperty(ref rate, value);
    }

    public double AspectRatio { get; private set; } = 16d / 9;
    public int CanvasWidth { get; private set; } = 1920;
    public int CanvasHeight { get; private set; } = 1080;

    public void Configure(ProjectDocument document, VideoTime duration, bool reset = false,
        IEnumerable<Track>? beatSources = null)
    {
        var choices = beatSources?.ToArray() ?? [];
        if (reset || timelineId != document.TimelineId || !choices.Any(track => track.Id == beatTrackId))
        {
            SetProperty(ref beatTrackId, null, nameof(BeatTrackId));
            Beat = "";
        }
        timelineId = document.TimelineId;
        SetProperty(ref beatTracks, choices, nameof(BeatTracks));
        HasTimeline = document.TimelineId != Guid.Empty;
        Rate = document.FrameRate;
        CanvasWidth = document.Width;
        CanvasHeight = document.Height;
        AspectRatio = (double)document.Width / document.Height;
        Dimensions = $"{document.Width} × {document.Height}";
        CanPlay = !reset && duration > 0;
        var contentDuration = duration;
        if (!document.Range.End.HasValue)
        {
            foreach (var track in document.Sequence.Tracks)
            {
                if (track.Clips.Length > 0)
                {
                    contentDuration = Math.Max(contentDuration, track.Clips[^1].End - document.Range.Start);
                }
            }
        }
        if (reset || Range.Duration != duration)
        {
            Position = 0;
        }
        if (reset || Range.Duration != duration || Range.ContentDuration != contentDuration)
        {
            Range = new TimelineRange(duration, 0, 0) { ContentDuration = contentDuration }.Fit();
        }
    }

    public void SetPosition(VideoTime time)
    {
        Position = Math.Clamp(time, 0, Range.Duration);
        if (Position < Range.Start || Position > Range.Start + Range.Span)
        {
            Range = Range.Pan(Position - Range.Start - Range.Span * .1);
        }
    }

    public void Step(int direction)
    {
        if (Playing && PauseAtFrameRequested is { } pause)
        {
            // Step once from the source frame in the active window. The next clock callback must preserve that position.
            var cadence = PreviewCadence.Create(Rate, PreviewFrameRate, Editor.Origin, Range.Duration);
            var visible = cadence.SourceFrame(cadence.SlotAt(Position));
            var target = (visible + direction) * (double)Rate.Denominator / Rate.Numerator;
            pause(Math.Clamp(target, 0, Range.Duration));
            return;
        }
        var fps = (double)Rate.Numerator / Rate.Denominator;
        var frame = Math.Floor(Math.BitIncrement(Position * fps));
        Seek((frame + direction) / fps);
    }

    public void Zoom(double factor, double? anchor = null)
    {
        Range = Range.Zoom(factor, anchor ?? Math.Clamp(Position, Range.Start, Range.Start + Range.Span));
    }

    public void GoToStart() => Seek(0);
    public void GoToEnd() => Seek(Range.Duration);
    public void StepBackward() => Step(-1);
    public void StepForward() => Step(1);
    public void ZoomIn() => Zoom(2);
    public void ZoomOut() => Zoom(.5);
    public void SplitAtCursor() => Editor.Split(Editor.Now);
    public void InsertTextLayer() => Editor.InsertLayer(ClipKind.Text);
    public void InsertShapeLayer() => Editor.InsertLayer(ClipKind.Shape);
    public void Fit() => Range = Range.Fit();
    public void Seek(VideoTime time) => SeekRequested?.Invoke(Math.Clamp(time, 0, Range.Duration));
    public void Toggle() => ToggleRequested?.Invoke();
    public void Import() => ImportRequested?.Invoke();
    public void BeginScrub() => ScrubStarted?.Invoke();
    public void EndScrub() => ScrubFinished?.Invoke();
}
