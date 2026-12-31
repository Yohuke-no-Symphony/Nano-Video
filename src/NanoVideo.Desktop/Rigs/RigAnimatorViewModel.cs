using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Diagnostics;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel : ObservableObject, IEditorHistory, IDisposable
{
    private readonly Func<ProjectDocument> project;
    private readonly Func<Guid, SKImage> loadImage;
    private readonly Action<ProjectResource> save;
    private readonly Action<string, Guid> invoke;
    private readonly EditorFeedback feedback;
    private readonly EditorFeedback blendFeedback;
    private readonly Dictionary<Guid, SKImage> textures = [];
    private readonly Stack<RigMotionDraft> undo = [];
    private readonly Stack<RigMotionDraft> redo = [];
    private ProjectResource source;
    private ProjectDocument document;
    private RigMotionDraft baseline;
    private RigPlayback? playback;
    private ProjectResource? boundRig;
    private RigPlaybackSession? preview;
    private RigMotionDraft? gesture;
    private RigInstance instance;
    private bool refreshing;
    private bool saving;
    private bool conflict;
    private double previewTime;

    public RigAnimatorViewModel(ProjectResource resource, Func<ProjectDocument> project, Func<Guid, SKImage> loadImage,
        Action<ProjectResource> save, Action<string, Guid> invoke, Action<string, string>? log = null)
    {
        source = resource;
        this.project = project;
        this.loadImage = loadImage;
        this.save = save;
        this.invoke = invoke;
        feedback = new(log);
        blendFeedback = new(log);
        document = project();
        Draft = baseline = RigMotionDraft.Read(resource);
        instance = new(Draft.RigId) { AnimationId = Draft.Id };
        Update(refreshDependencies: true);
        UiLanguage.Changed += RefreshLanguage;
    }

    public RigMotionDraft Draft { get; private set; }
    public bool IsController => Draft.Controller is not null;
    public bool Dirty => Draft != baseline;
    public bool CanSave => Dirty && !conflict && Frame is not null && (!HasDuration || CanChangeDuration);
    public bool CanAssign => !Dirty && !conflict && Frame is not null;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool IsDisposed { get; private set; }
    public bool ShowFileExtensions
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(RigName));
                OnPropertyChanged(nameof(DraftName));
                OnPropertyChanged(nameof(ChildNames));
                OnPropertyChanged(nameof(ChildIndex));
                OnPropertyChanged(nameof(Monitor));
                Redraw?.Invoke();
            }
        }
    } = true;
    public string RigName => boundRig is null ? Draft.RigId.ToString() : AssetNames.Display(boundRig, ShowFileExtensions);
    private string MotionName(Guid id) => available.FirstOrDefault(a => a.Id == id) is { } resource
        ? AssetNames.Display(resource, ShowFileExtensions) : UiLanguage.Get("Missing");
    public string Status => feedback.Status;
    public RigBinding? Binding => playback?.Binding;
    public RigFrame? Frame { get; private set; }
    public IReadOnlyDictionary<Guid, SKImage> Textures => textures;
    public event Action? Redraw;

    public bool HasDuration => Duration > 0;
    public bool CanChangeDuration
    {
        get
        {
            if (baseline.Animation?.Duration != 0)
            {
                return true;
            }
            // A base pose must remain static while a timeline, including a suspended rig, uses it.
            RefreshBindings();
            return !boundAsPose;
        }
    }

    public double Duration
    {
        get => Draft.Duration;
        set
        {
            if (!refreshing && value >= 0 && double.IsFinite(value) && Duration != value)
            {
                if (value == 0 && (IsController || Draft.Animation!.Curves.Any(c => c.Keys.Any(k => k.Time != 0))) ||
                    value > 0 && !CanChangeDuration)
                {
                    OnPropertyChanged(nameof(ActionDuration));
                    return;
                }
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
            Update(refreshDependencies: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            feedback.Report("Error", ex.Message);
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
            if (BindingInputs(next) != BindingInputs(document))
            {
                document = next;
                if (IsController)
                {
                    OnPropertyChanged(nameof(CanRemoveParameter));
                }
                else if (baseline.Animation?.Duration == 0)
                {
                    OnPropertyChanged(nameof(CanChangeDuration));
                    OnPropertyChanged(nameof(CanSave));
                }
            }
            return;
        }
        if (force)
        {
            bindingInputs = null;
        }
        var reloadImages = force || next.Assets != document.Assets;
        document = next;
        var current = document.Resources.FirstOrDefault(r => r.Id == source.Id && !r.Missing);
        conflict = current is null || current.Source != source.Source;
        if (current is not null && (current.Path != source.Path || current.Origin != source.Origin || current.SubAsset != source.SubAsset))
        {
            // Follow renames without accepting a conflicting source as the new draft baseline.
            source = source with { Path = current.Path, Origin = current.Origin, SubAsset = current.SubAsset };
        }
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
                Update(sourceError: ex.Message);
                return;
            }
        }
        if (reloadImages)
        {
            ClearTextures();
        }
        Update(refreshDependencies: true);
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
                RefreshChannels(playback.Binding);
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

    private void Update(bool refreshDependencies = false, string? sourceError = null)
    {
        if (refreshing)
        {
            return;
        }
        refreshing = true;
        string? issue = null;
        try
        {
            previewTime = Math.Clamp(previewTime, 0, Duration);
            preview?.Dispose();
            preview = null;
            var previousBinding = playback?.Binding;
            playback = null;
            Frame = null;
            if (refreshDependencies)
            {
                LoadMasks();
            }
            RigPlayback? built = null;
            try
            {
                built = BuildPlayback(previousBinding);
            }
            finally
            {
                // Keep the picker and state list usable even if the current motion cannot play.
                if (refreshDependencies && IsController)
                {
                    available = RigMotionDraft.Available(document, Draft.RigId, built?.Animator).ToArray();
                }
                RefreshLayers();
            }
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
            issue = ex.Message;
        }
        finally
        {
            feedback.SetIssue(sourceError ?? (conflict ? UiLanguage.Get("RigAnimator.Conflict") : issue));
            OnPropertyChanged(string.Empty);
            NotifyLayerSelection();
            NotifyKey();
            refreshing = false;
            Redraw?.Invoke();
        }
    }

    private RigPlayback BuildPlayback(RigBinding? previousBinding)
    {
        var rig = document.Resources.FirstOrDefault(r => r.Id == Draft.RigId) ?? throw RigBinding.Invalid(Draft.RigId);
        // Saving a child motion changes the container revision, but leaves the rig's binding intact.
        var binding = previousBinding is not null && !rig.Missing && rig.Extension == ".nvrig" &&
            boundRig?.Id == rig.Id && boundRig.Source == rig.Source
            ? previousBinding : new RigBinding(RigResources.Read<RigAsset>(rig));
        boundRig = rig;
        RefreshChannels(binding);
        instance = PreviewInstance();
        if (Draft.Animation is { } action)
        {
            return new RigPlayback(binding, instance, action, document.FrameRate);
        }
        foreach (var layer in Draft.Controller!.Layers)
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
        var candidate = document;
        if (Dirty || conflict)
        {
            var resource = source with { Source = Draft.Write(source.Source) };
            var changes = MaskChanges(document).Append(resource).ToDictionary(r => r.Id);
            candidate = document with { Resources = document.Resources.Select(r => changes.GetValueOrDefault(r.Id, r)).ToArray() };
        }
        return new RigPlayback(candidate, instance, binding);
    }

    private void Sample()
    {
        if (preview is not null)
        {
            Frame = preview.Evaluate(previewTime);
            OnPropertyChanged(nameof(Monitor));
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
