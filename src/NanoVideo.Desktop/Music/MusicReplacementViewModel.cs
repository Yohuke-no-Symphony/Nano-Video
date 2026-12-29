using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Music;

internal sealed partial class MusicReplacementViewModel : ObservableObject, IDisposable
{
    private readonly ProjectFile file;
    private readonly MusicReplacementPlan plan;
    private readonly BeatFollowTargets targets;
    private CancellationTokenSource? operation;
    private SourceMediaInfo? media;
    private SourceSelection? source;
    private BeatMap? beats;
    private BeatMap? previousBeats;
    private double previousOffset;
    private string warning = "";
    private bool disposed;

    [ObservableProperty]
    private MusicReplacementChoice? selected;

    [ObservableProperty]
    private bool updateMaster;

    [ObservableProperty]
    private string status = "";

    [ObservableProperty]
    private string length = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private ProjectDocument? result;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReplaceOnly))]
    private ProjectDocument? songOnly;

    [ObservableProperty]
    private string[] moves = [];

    public MusicReplacementViewModel(ProjectFile file, Guid clipId, SourceSelection? monitor,
        BeatFollowTargets? targets = null)
    {
        this.file = file;
        this.targets = targets ?? BeatFollowTargets.Empty;
        plan = new(file.Document, clipId);
        Choices = MusicReplacementChoice.Create(file.Document, plan.PreviousId, monitor);
        var target = plan.Target;
        Title = UiLanguage.Format("ReplaceMusicTarget", target.Name, target.Start, target.End, target.Speed);
        Toggles = plan.Inputs.Where(item => item.Route == MusicInputRoute.Direct)
            .Select(item => new MusicReplacementToggle(item, plan.SuggestedMaster, Refresh)).ToArray();
        Automatic = plan.Inputs.Where(item => item.Route == MusicInputRoute.Track).Select(item => item.Label).ToArray();
        Independent = plan.Inputs.Where(item => item.Route is MusicInputRoute.Independent or MusicInputRoute.Nested)
            .Select(item => item.Label).ToArray();
        UpdateMaster = plan.SuggestedMaster;
        Selected = Choices.FirstOrDefault();
        if (Selected is null)
        {
            Status = UiLanguage.Get("ReplaceMusicNoSource");
        }
    }

    public string Title { get; }
    public MusicReplacementChoice[] Choices { get; }
    public MusicReplacementToggle[] Toggles { get; }
    public string[] Automatic { get; }
    public string[] Independent { get; }
    public string[] Bakes => plan.Bakes;
    public bool HasAutomatic => Automatic.Length > 0;
    public bool HasDirect => Toggles.Length > 0;
    public bool HasIndependent => Independent.Length > 0;
    public bool HasBakes => Bakes.Length > 0;
    public bool CanSave => Result != null && !disposed;
    public bool HasTargets => !targets.IsEmpty;
    public bool CanReplaceOnly => SongOnly != null && !disposed;
    public string AcceptText => UiLanguage.Get(HasTargets ? "BeatFollowAccept" : "ReplaceMusic");
    public Task Pending { get; private set; } = Task.CompletedTask;

    public void UseSongOnly() => Result = SongOnly;

    partial void OnUpdateMasterChanged(bool value) => Refresh();

    partial void OnSelectedChanged(MusicReplacementChoice? value)
    {
        operation?.Cancel();
        source = null;
        media = null;
        beats = null;
        Result = null;
        SongOnly = null;
        Moves = [];
        warning = "";
        Length = "";
        if (value != null && !disposed)
        {
            Pending = InspectAsync(value);
        }
    }

    private async Task InspectAsync(MusicReplacementChoice choice)
    {
        using var stop = new CancellationTokenSource();
        operation = stop;
        var token = stop.Token;
        try
        {
            Status = UiLanguage.Get("MusicOpening");
            var info = await SourceMediaInfo.ReadAsync(file, choice.Asset, token);
            token.ThrowIfCancellationRequested();
            var range = choice.Range ?? new SourceSelection(choice.Asset.Id, 0, info.Duration, SourceStreams.AudioOnly);
            if (!info.HasAudio || !range.Accepts(choice.Asset, info.Duration))
            {
                Status = UiLanguage.Get("SequenceInvalidMedia");
                return;
            }
            var available = plan.Available(range);
            Length = UiLanguage.Format("ReplaceMusicLength", range.In, range.Out, available, plan.Target.Duration);
            if (available + 1e-8 >= plan.Target.Duration && (HasDirect || HasAutomatic || HasTargets))
            {
                Status = UiLanguage.Get("MusicAnalyzing");
                var detected = await ReadBeatsAsync(choice.Asset, token);
                token.ThrowIfCancellationRequested();
                beats = detected;
                if (HasTargets && previousBeats is null)
                {
                    await InspectPreviousAsync(token);
                    token.ThrowIfCancellationRequested();
                }
            }
            source = range;
            media = info;
            Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                Status = ex.Message;
            }
        }
        finally
        {
            if (operation == stop)
            {
                operation = null;
            }
        }
    }

    private async Task InspectPreviousAsync(CancellationToken token)
    {
        var old = file.Document.Assets.FirstOrDefault(asset => asset.Id == plan.PreviousId);
        if (old == null)
        {
            return;
        }
        try
        {
            var offset = old.Kind == AssetKind.Video
                ? (await SourceMediaInfo.ReadAsync(file, old, token)).AudioOffsetSeconds : 0;
            var detected = await ReadBeatsAsync(old, token);
            token.ThrowIfCancellationRequested();
            previousOffset = offset;
            previousBeats = detected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            token.ThrowIfCancellationRequested();
            warning = ex.Message;
        }
    }

    private async Task<BeatMap?> ReadBeatsAsync(ProjectAsset asset, CancellationToken token)
    {
        if (plan.ExistingBeats(asset.Id) is { } saved)
        {
            return saved;
        }
        try
        {
            var path = AssetCatalog.Resolve(file, asset);
            return await new BeatAnalysisStore(file.DirectoryPath).AnalyzeAsync(path, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            token.ThrowIfCancellationRequested();
            warning = ex.Message;
            return null;
        }
    }

    private void Refresh()
    {
        if (source is null || media is null || disposed)
        {
            return;
        }
        SongOnly = null;
        var changes = new List<BeatFollowMove>();
        try
        {
            var follow = Toggles.Where(item => item.Follow).Select(item => item.Input).ToHashSet();
            SongOnly = plan.Replace(source, media.Duration, beats, UpdateMaster, follow);
            Result = HasTargets ? plan.Follow(SongOnly, targets, previousBeats, beats, previousOffset,
                media.AudioOffsetSeconds, changes) : SongOnly;
            Status = warning.Length > 0 ? warning : beats is { IsReliable: false }
                ? UiLanguage.Get("ReplaceMusicWeak") : "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            Result = null;
            Status = ex.Message;
        }
        finally
        {
            Moves = changes.Select(item => UiLanguage.Format("BeatFollowMove", item.Name, item.Before, item.After)).ToArray();
        }
    }

    public void Dispose()
    {
        disposed = true;
        operation?.Cancel();
    }
}
