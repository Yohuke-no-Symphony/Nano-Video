using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigInspectorPreviewModel : ObservableObject, IRigPreview, IInspectorPlayback, IDisposable
{
    private readonly RigPlaybackSession session;
    private readonly RigPreviewProjection? projection;
    private readonly Dictionary<string, double>? weights;
    private readonly Dictionary<Guid, SKImage> textures = [];
    private readonly Stopwatch clock = new();
    private DispatcherTimer? timer;
    private double position;

    internal RigInspectorPreviewModel(ProjectFile file, ProjectResource resource, RigMotionDraft? draft,
        Guid? target, CancellationToken token)
    {
        var mask = RigResources.IsMask(resource) ? RigResources.Read<RigMask>(resource) : null;
        var pose = resource.Extension == ".nvpose" ? RigResources.Read<RigPose>(resource) : null;
        var instance = new RigInstance(draft?.RigId ?? mask?.RigId ?? pose?.RigId ?? resource.Id)
        {
            PoseId = pose?.Id, AnimationId = draft?.Id
        };
        var playback = new RigPlayback(file.Document, instance);
        if (draft is not null && target is { } id && id != draft.RigId)
        {
            projection = new(file.Document, playback.Binding, id, draft.Channels(file.Document));
        }
        Binding = projection?.Playback.Binding ?? playback.Binding;
        weights = RigMaskWeights.Resolve(mask, Binding.Asset);
        Skeleton = resource.Extension == ".nvrig";
        Duration = draft?.Duration ?? 0;
        session = playback.CreateSession(instance);
        try
        {
            Frame = Evaluate(0);
            var images = RigPreviewImages.Load(Binding.Asset, textures, imageId =>
            {
                var asset = file.Document.Assets.FirstOrDefault(a => a.Id == imageId && a.Kind == AssetKind.Image)
                    ?? throw RigBinding.Invalid(imageId);
                return SKImage.FromEncodedData(AssetCatalog.Resolve(file, asset)) ?? throw RigBinding.Invalid(asset.Name);
            }, token);
            Warning = RigPreviewImages.Warnings(projection?.Warning, images);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool IsDisposed { get; private set; }
    public RigBinding Binding { get; }
    public RigFrame Frame { get; private set; }
    public IReadOnlyDictionary<Guid, SKImage> Textures => textures;
    public double PreviewZoom { get; set; } = 1;
    public Vector PreviewOffset { get; set; }
    public bool Skeleton { get; }
    public bool HasMask => weights is not null;
    public bool ShowMask => HasMask;
    public Guid HighlightedBone => Guid.Empty;
    public double BoneWeight(Guid id) => weights is null ? 1 :
        Math.Max(weights[RigChannels.Position(id)], weights[RigChannels.Rotation(id)]);
    public event Action? Redraw;

    internal string Warning { get; }
    public bool CanPlay => !IsDisposed && Duration > 0 && projection?.HasMatches != false;
    public double Duration { get; }
    public bool IsPlaying => clock.IsRunning;
    public double Position
    {
        get => position;
        set
        {
            if (!IsDisposed && double.IsFinite(value) && value != position)
            {
                var time = Math.Clamp(value, 0, Duration);
                Frame = Evaluate(time);
                SetProperty(ref position, time);
                Redraw?.Invoke();
            }
        }
    }

    private RigFrame Evaluate(double time)
    {
        var frame = session.Evaluate(time);
        return projection?.Evaluate(frame) ?? frame;
    }

    public void TogglePlayback()
    {
        if (IsPlaying || !CanPlay)
        {
            Pause();
            return;
        }
        if (timer is null)
        {
            timer = new() { Interval = TimeSpan.FromSeconds(1d / 60) };
            timer.Tick += Advance;
        }
        if (Position >= Duration)
        {
            Position = 0;
        }
        clock.Restart();
        timer.Start();
        OnPropertyChanged(nameof(IsPlaying));
    }

    private void Advance(object? sender, EventArgs e)
    {
        if (IsPlaying)
        {
            var elapsed = clock.Elapsed.TotalSeconds;
            clock.Restart();
            Position = (Position + elapsed) % Duration;
        }
    }

    public void Pause()
    {
        if (IsPlaying)
        {
            clock.Stop();
            timer!.Stop();
            OnPropertyChanged(nameof(IsPlaying));
        }
    }

    public void Dispose()
    {
        if (!IsDisposed)
        {
            IsDisposed = true;
            Pause();
            session.Dispose();
            foreach (var texture in textures.Values)
            {
                texture.Dispose();
            }
            textures.Clear();
        }
    }
}
