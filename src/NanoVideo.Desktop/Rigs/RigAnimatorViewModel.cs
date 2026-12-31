using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel : ObservableObject, IDisposable
{
    private readonly Func<ProjectDocument> project;
    private readonly Func<Guid, SKImage> loadImage;
    private readonly Action<ProjectResource> save;
    private readonly Action<string, Guid> invoke;
    private readonly Dictionary<Guid, SKImage> textures = [];
    private readonly Stack<RigMotionDraft> undo = [];
    private readonly Stack<RigMotionDraft> redo = [];
    private ProjectResource source;
    private ProjectDocument document;
    private RigMotionDraft baseline;
    private RigPlayback? playback;
    private RigPlaybackSession? preview;
    private RigMotionDraft? gesture;
    private RigInstance instance;
    private bool refreshing;
    private bool saving;
    private bool conflict;
    private double previewTime;

    public RigAnimatorViewModel(ProjectResource resource, Func<ProjectDocument> project, Func<Guid, SKImage> loadImage,
        Action<ProjectResource> save, Action<string, Guid> invoke)
    {
        source = resource;
        this.project = project;
        this.loadImage = loadImage;
        this.save = save;
        this.invoke = invoke;
        document = project();
        Draft = baseline = RigMotionDraft.Read(resource);
        instance = new(Draft.RigId) { AnimationId = Draft.Id };
        RefreshDependencies();
        Update();
        UiLanguage.Changed += RefreshLanguage;
    }

    public RigMotionDraft Draft { get; private set; }
    public bool IsController => Draft.Controller is not null;
    public bool Dirty => Draft != baseline;
    public bool CanSave => Dirty && !conflict && Frame is not null;
    public bool CanAssign => !Dirty && !conflict && Frame is not null;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool IsDisposed { get; private set; }
    public string RigName { get; private set; } = "";
    public string Status { get; private set; } = "";
    public RigBinding? Binding => playback?.Binding;
    public RigFrame? Frame { get; private set; }
    public IReadOnlyDictionary<Guid, SKImage> Textures => textures;
    public event Action? Redraw;

    public double Duration
    {
        get => Draft.Duration;
        set
        {
            if (!refreshing && value > 0 && double.IsFinite(value) && Duration != value)
            {
                Edit(Draft.Controller is { } animator
                    ? Draft with { Controller = animator with { Duration = value } }
                    : Draft with { Animation = Draft.Animation! with { Duration = value } });
            }
        }
    }

    public bool Skeleton
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Redraw?.Invoke();
            }
        }
    }

    public double PreviewTime
    {
        get => previewTime;
        set
        {
            if (!refreshing && double.IsFinite(value) && SetProperty(ref previewTime, Math.Clamp(value, 0, Duration)))
            {
                Sample();
                NotifyKey();
            }
        }
    }

    private void Edit(RigMotionDraft next)
    {
        if (refreshing || next == Draft)
        {
            return;
        }
        if (gesture is null)
        {
            undo.Push(Draft);
            redo.Clear();
        }
        Draft = next;
        Update();
    }

    public void BeginGesture() => gesture ??= Draft;

    public void EndGesture(bool commit)
    {
        if (gesture is not { } before)
        {
            return;
        }
        gesture = null;
        if (Draft != before)
        {
            if (commit)
            {
                undo.Push(before);
                redo.Clear();
            }
            else
            {
                Draft = before;
            }
            Update();
        }
    }

    [RelayCommand]
    public void Undo()
    {
        if (undo.TryPop(out var previous))
        {
            redo.Push(Draft);
            Draft = previous;
            Update();
        }
    }

    [RelayCommand]
    public void Redo()
    {
        if (redo.TryPop(out var next))
        {
            undo.Push(Draft);
            Draft = next;
            Update();
        }
    }

    [RelayCommand]
    public void Assign()
    {
        if (CanAssign)
        {
            invoke("Apply", Draft.Id);
        }
    }

    [RelayCommand]
    public void NewAction() => invoke("NewRigAnimation", Draft.RigId);

    [RelayCommand]
    public void EditAction()
    {
        if (State is { } state && available.Any(r => r.Id == state.AnimationId))
        {
            invoke("EditMotion", state.AnimationId);
        }
    }

    [RelayCommand]
    public void Save()
    {
        if (!CanSave)
        {
            return;
        }
        try
        {
            var current = project().Resources.FirstOrDefault(r => r.Id == source.Id && !r.Missing);
            if (current is null || current.Source != source.Source)
            {
                Refresh();
                return;
            }
            saving = true;
            var controller = current with { Source = Draft.Write(current.Source) };
            var changes = MaskChanges(project()).Append(controller).ToArray();
            if (SaveTogether is { } batch)
            {
                batch(changes);
            }
            else
            {
                foreach (var change in changes)
                {
                    save(change);
                }
            }
            document = project();
            source = document.Resources.Single(r => r.Id == Draft.Id);
            baseline = Draft;
            foreach (var change in changes.Where(RigResources.IsMask))
            {
                var saved = document.Resources.Single(r => r.Id == change.Id);
                maskSources[change.Id] = (maskSources[change.Id].Initial, saved.Source);
            }
            RefreshDependencies();
            Update();
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
            OnPropertyChanged(nameof(Status));
        }
        finally
        {
            saving = false;
        }
    }

    [RelayCommand]
    public void Discard()
    {
        Draft = baseline;
        undo.Clear();
        redo.Clear();
        Refresh(force: true);
    }

    public void Refresh(bool force = false)
    {
        if (saving || IsDisposed)
        {
            return;
        }
        var next = project();
        if (!force && next.Resources == document.Resources && next.Assets == document.Assets)
        {
            return;
        }
        var reloadImages = force || next.Assets != document.Assets;
        document = next;
        var current = document.Resources.FirstOrDefault(r => r.Id == source.Id && !r.Missing);
        conflict = current is null || current.Source != source.Source;
        if (current is not null && conflict && !Dirty)
        {
            try
            {
                var loaded = RigMotionDraft.Read(current);
                reloadImages |= loaded.RigId != Draft.RigId;
                source = current;
                Draft = baseline = loaded;
                instance = new(Draft.RigId) { AnimationId = Draft.Id };
                undo.Clear();
                redo.Clear();
                conflict = false;
            }
            catch (InvalidDataException ex)
            {
                Update();
                Status = ex.Message;
                OnPropertyChanged(nameof(Status));
                return;
            }
        }
        if (reloadImages)
        {
            ClearTextures();
        }
        RefreshDependencies();
        Update();
    }

    private void RefreshDependencies()
    {
        LoadMasks();
        available = IsController ? RigMotionDraft.Available(document, Draft.RigId).ToArray() : [];
        RigName = document.Resources.FirstOrDefault(r => r.Id == Draft.RigId)?.Name ?? Draft.RigId.ToString();
    }

    private void RefreshLanguage()
    {
        if (IsController)
        {
            RefreshSelection();
        }
        else if (playback is not null)
        {
            refreshing = true;
            try
            {
                RefreshChannels();
                OnPropertyChanged(nameof(ChannelNames));
                OnPropertyChanged(nameof(ChannelIndex));
                OnPropertyChanged(nameof(InterpolationNames));
                OnPropertyChanged(nameof(InterpolationIndex));
            }
            finally
            {
                refreshing = false;
            }
        }
    }

    private void Update()
    {
        if (refreshing)
        {
            return;
        }
        refreshing = true;
        try
        {
            previewTime = Math.Clamp(previewTime, 0, Duration);
            RefreshLayers();
            preview?.Dispose();
            preview = null;
            playback = null;
            Frame = null;
            Status = "";
            RefreshChannels();
            foreach (var layer in Draft.Controller?.Layers ?? [])
            {
                if (layer.Mode != RigLayerMode.Timed)
                {
                    continue;
                }
                var end = 0d;
                var previous = -1d;
                foreach (var transition in layer.Transitions)
                {
                    if (transition.At <= previous || transition.At < end || transition.At + transition.Fade > Duration)
                    {
                        throw new InvalidDataException($"{layer.Name} · {UiLanguage.Get("RigAnimator.InvalidTime")}");
                    }
                    previous = transition.At;
                    end = previous + transition.Fade;
                }
            }
            var resource = source with { Source = Draft.Write(source.Source) };
            var changes = MaskChanges(document).Append(resource).ToDictionary(r => r.Id);
            var candidate = document with { Resources = document.Resources.Select(r => changes.GetValueOrDefault(r.Id, r)).ToArray() };
            instance = PreviewInstance();
            var built = new RigPlayback(candidate, instance);
            foreach (var id in built.Binding.Asset.Images())
            {
                if (!textures.ContainsKey(id))
                {
                    textures.Add(id, loadImage(id));
                }
            }
            playback = built;
            RefreshMask();
            preview = playback.CreateSession(instance);
            Sample();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
        finally
        {
            if (conflict)
            {
                Status = UiLanguage.Get("RigAnimator.Conflict");
            }
            OnPropertyChanged(string.Empty);
            NotifyLayerSelection();
            NotifyKey();
            refreshing = false;
            Redraw?.Invoke();
        }
    }

    private void Sample()
    {
        if (preview is not null)
        {
            Frame = preview.Evaluate(previewTime);
            OnPropertyChanged(nameof(Monitor));
            OnPropertyChanged(nameof(ActiveStates));
            Redraw?.Invoke();
        }
    }

    private void ClearTextures()
    {
        foreach (var image in textures.Values)
        {
            image.Dispose();
        }
        textures.Clear();
    }

    public void Dispose()
    {
        UiLanguage.Changed -= RefreshLanguage;
        preview?.Dispose();
        IsDisposed = true;
        ClearTextures();
    }
}
