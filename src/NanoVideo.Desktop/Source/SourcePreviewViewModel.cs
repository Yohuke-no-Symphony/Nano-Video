using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourcePreviewViewModel : ObservableObject, IDisposable
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / 60) };
    private readonly string? localDirectory;
    private CancellationTokenSource? session;
    private string? stateFile;
    private (long Size, long Modified) mediaRevision;
    private int requested;
    private Task? rendering;
    private ProjectAsset? opening;
    private SourceSelection? currentRange;
    private long stepRequest;
    private bool disposed;

    public SourcePreviewViewModel(string? localDirectory = null)
    {
        this.localDirectory = localDirectory;
        timer.Tick += Tick;
        UiLanguage.Changed += RefreshText;
    }

    public event Action? Starting;
    public event Action<VideoFrame?>? FrameReady;
    public event Action? SourceChanged;
    public event Action? RangeChanged;
    public event Action? PlayheadChanged;
    public event Action<ProjectAsset, string, string, string?>? Feedback;

    public SourcePlayer? Player { get; private set; }
    public ProjectAsset? Asset => opening ?? Player?.Asset;
    public VideoTime Duration => Player?.DurationSeconds ?? 0;
    public bool HasSource => Player is not null;
    public bool Empty => !HasSource && !Loading;
    public string Name => Asset?.Name ?? UiLanguage.Get("Panel.Source");
    public bool HasPicture => Player?.Asset.Kind is AssetKind.Image or AssetKind.Video;
    public bool HasScope => Player?.HasAudio == true || Player?.Score is not null;
    public bool HasAudio => Player?.HasAudio == true;
    public bool IsVideo => Player?.Asset.Kind == AssetKind.Video;
    public bool IsImage => Player?.Asset.Kind == AssetKind.Image;
    public bool MultipleStreams => IsVideo && HasAudio;
    public string PlayIcon => Playing ? "Pause" : "Play";
    public bool HasSubclips => Subclips.Length > 0;
    public bool HasNamed => Active is not null;
    public VideoTime Position { get; private set; }
    public VideoTime VisibleStart { get; private set; }
    public VideoTime VisibleEnd { get; private set; }
    public NamedSubclip? Unavailable { get; private set; }
    public bool HasUnavailable => Unavailable is not null;
    public SourceSelection? Selection => HasUnavailable ? null : currentRange;
    public bool CanUseRange => Selection is not null;
    public bool Marked => Selection is { } selection && (selection.In > 0 || selection.Out < Duration);
    public bool VideoOnly => Selection?.Streams == SourceStreams.VideoOnly;
    public bool AudioOnly => Selection?.Streams == SourceStreams.AudioOnly;
    public bool Both => !AudioOnly && !VideoOnly;
    public string CurrentTime => Format(Position);
    public string Length => Format(Selection?.Duration ?? 0);
    public string MarkText => Selection is { } item
        ? UiLanguage.Format("SourceRange", Format(item.In), Format(item.Out), Length) : "";
    public string StateText => Player is { } source
        ? source.Width > 0 ? $"{source.Width} × {source.Height}" : Format(source.DurationSeconds) : "";
    public string ZoomLabel => Scale == 0 ? UiLanguage.Get("SourceFit") : $"{Scale * 100:0.#}%";
    public string StreamIcon => Player is { } player
        ? AssetIcons.Media(player.Asset, Selection?.Streams ?? SourceStreams.All) : "File";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Empty))]
    private bool loading;

    public string Error { get; private set => SetProperty(ref field, value); } = "";

    internal void ReportFailure(ProjectAsset asset, string message, string? stack = null)
    {
        // Playback and waveform failures must not replace the reason for a disabled selection.
        if (!HasUnavailable)
        {
            Error = message;
        }
        Feedback?.Invoke(asset, "Error", message, stack);
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayIcon))]
    private bool playing;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSubclips))]
    private NamedSubclip[] subclips = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNamed))]
    private NamedSubclip? active;

    [ObservableProperty]
    private bool spectrum;

    [ObservableProperty]
    private bool muted;

    [ObservableProperty]
    private bool checker = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZoomLabel))]
    private double scale;

    [ObservableProperty]
    private string target = "";

    [ObservableProperty]
    private bool canInsert;

    // The file in Assets can change on disk without changing the asset record.
    private static (long Size, long Modified) Revision(ProjectFile file, ProjectAsset asset)
    {
        var info = new FileInfo(AssetCatalog.ResolvePlayback(file, asset));
        return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : (-1, 0);
    }

    internal bool MediaChanged(ProjectFile file, ProjectAsset asset) =>
        Player is not null && mediaRevision != Revision(file, asset);

    public async Task OpenAsync(ProjectFile file, ProjectAsset asset, HardwareMode mode, NamedSubclip? item = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var revision = Revision(file, asset);
        // Transient previews must not read or overwrite the source monitor's playhead and marked range.
        var location = localDirectory is null ? null : SourceViewState.Location(localDirectory, file, asset.Id);
        if (Player is { } existing && existing.Asset == asset && mediaRevision == revision && stateFile == location)
        {
            Pause();
            UpdateSubclips(file.Document);
            if (item is not null)
            {
                Select(item);
            }
            else
            {
                ResumeRange();
            }
            return;
        }
        Clear();
        if (revision.Size < 0)
        {
            ReportFailure(asset, $"{asset.Name} · {UiLanguage.Get("Missing")}");
            return;
        }
        Loading = true;
        opening = asset;
        OnPropertyChanged(nameof(Name));
        var lifetime = session = new();
        var token = lifetime.Token;
        try
        {
            var player = await SourcePlayer.OpenAsync(file, asset, mode, token);
            if (token.IsCancellationRequested)
            {
                player.Dispose();
                return;
            }
            if (!double.IsFinite(player.DurationSeconds) || player.DurationSeconds <= 0)
            {
                player.Dispose();
                throw new InvalidDataException(UiLanguage.Get("SequenceInvalidMedia"));
            }
            Player = player;
            mediaRevision = revision;
            opening = null;
            stateFile = location;
            var state = SourceViewState.Read(stateFile, player);
            Scale = state.Scale;
            Spectrum = state.Spectrum;
            VisibleStart = state.Start;
            VisibleEnd = state.End;
            currentRange = state.Selection;
            Position = state.Position;
            UpdateSubclips(file.Document);
            RefreshSource();
            if (item is not null)
            {
                Select(item);
                if (HasUnavailable)
                {
                    Seek(state.Position);
                }
            }
            else
            {
                Seek(state.Position);
            }
            if (rendering is { } task)
            {
                await task;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                ReportFailure(asset, ex.Message, ex.StackTrace);
            }
        }
        finally
        {
            if (lifetime == session)
            {
                Loading = false;
            }
        }
    }

    public void UpdateSubclips(ProjectDocument document)
    {
        if (Asset is not { } asset)
        {
            return;
        }
        var items = document.Subclips.Where(i => i.Selection.AssetId == asset.Id).ToArray();
        if (!items.SequenceEqual(Subclips))
        {
            var id = Active?.Id;
            Subclips = items;
            Active = items.FirstOrDefault(i => i.Id == id);
            if (Unavailable is { } stale && items.FirstOrDefault(i => i.Id == stale.Id) is { } replacement && stale != replacement)
            {
                Select(replacement);
            }
        }
    }

    public void Select(NamedSubclip item)
    {
        if (Player is not { } player || item.Selection.AssetId != player.Asset.Id)
        {
            return;
        }
        Pause();
        if (SubclipEntry.UnavailableReason(item, player.Asset, Duration, HasAudio, false) is { } reason)
        {
            var changed = Unavailable != item;
            Active = null;
            Unavailable = item;
            Error = UiLanguage.Format("SourceRangeUnavailable", item.Name, UiLanguage.Get(reason));
            RefreshSelection();
            if (changed)
            {
                Feedback?.Invoke(player.Asset, "Warning", Error, null);
            }
            return;
        }
        Error = "";
        Active = item;
        ChangeSelection(item.Selection);
        SetView(0, Duration);
        Seek(item.Selection.In);
    }

    public void ResumeRange()
    {
        if (Unavailable is not null && currentRange is { } range)
        {
            ChangeSelection(range);
        }
    }

    public void MarkIn(VideoTime? at = null)
    {
        if (Selection is { } range)
        {
            var time = Boundary(at ?? Position);
            if (time < Duration)
            {
                ChangeSelection(range with { In = time, Out = time < range.Out ? range.Out : Duration });
            }
        }
    }

    public void MarkOut(VideoTime? at = null)
    {
        if (Selection is { } range)
        {
            var time = Boundary(at ?? Position);
            if (time > 0)
            {
                ChangeSelection(range with { In = time > range.In ? range.In : 0, Out = time });
            }
        }
    }

    public void ClearMarks()
    {
        Active = null;
        if (Asset is { } asset && HasSource)
        {
            ChangeSelection(new(asset.Id, 0, Duration));
            SetView(0, Duration);
        }
    }

    public void Streams(SourceStreams streams)
    {
        if (Selection is { } range && MultipleStreams)
        {
            ChangeSelection(range with { Streams = streams });
        }
    }

    private VideoTime Boundary(VideoTime time)
    {
        if (Player?.Asset.Kind == AssetKind.Audio)
        {
            time = Math.Round(time * AudioMix.SAMPLE_RATE) / AudioMix.SAMPLE_RATE;
        }
        return Math.Clamp(time, 0, Duration);
    }

    private void ChangeSelection(SourceSelection selection)
    {
        if (Selection != selection)
        {
            if (Unavailable is not null)
            {
                Unavailable = null;
                Error = "";
            }
            currentRange = selection;
            if (Active?.Selection != selection)
            {
                Active = null;
            }
            RefreshSelection();
        }
    }

    public void SetView(VideoTime start, VideoTime end)
    {
        if (Duration <= 0 || !double.IsFinite(start) || !double.IsFinite(end) || end <= start)
        {
            return;
        }
        var length = Math.Min(Duration, Math.Max(1d / AudioMix.SAMPLE_RATE, end - start));
        VisibleStart = Math.Clamp(start, 0, Duration - length);
        VisibleEnd = VisibleStart + length;
        RangeChanged?.Invoke();
        PlayheadChanged?.Invoke();
    }

    public void ZoomRange()
    {
        if (Selection is { } range)
        {
            if (VisibleStart == 0 && VisibleEnd == Duration)
            {
                SetView(range.In, range.Out);
            }
            else
            {
                SetView(0, Duration);
            }
        }
    }

    partial void OnSpectrumChanged(bool value) => RangeChanged?.Invoke();

    private void RefreshSource()
    {
        foreach (var key in new[] { nameof(HasSource), nameof(Empty), nameof(Name), nameof(HasPicture),
            nameof(HasScope), nameof(HasAudio), nameof(IsImage), nameof(IsVideo), nameof(MultipleStreams), nameof(StateText) })
        {
            OnPropertyChanged(key);
        }
        SourceChanged?.Invoke();
        RangeChanged?.Invoke();
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        foreach (var key in new[] { nameof(Selection), nameof(CanUseRange), nameof(HasUnavailable), nameof(Marked), nameof(VideoOnly), nameof(AudioOnly), nameof(Both),
            nameof(StreamIcon), nameof(Length), nameof(MarkText) })
        {
            OnPropertyChanged(key);
        }
        PlayheadChanged?.Invoke();
    }

    private void RefreshText()
    {
        if (Unavailable is { } item)
        {
            Select(item);
        }
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(MarkText));
        OnPropertyChanged(nameof(ZoomLabel));
    }

    private string Format(VideoTime seconds) =>
        TimelineRange.Format(seconds, microseconds: Asset?.Kind == AssetKind.Audio);
}
