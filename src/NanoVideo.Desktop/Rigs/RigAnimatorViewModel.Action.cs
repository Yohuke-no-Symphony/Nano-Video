using Avalonia;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private readonly HashSet<RigActionKey> selection = [];
    private (string Property, Keyframe Key)[] clipboard = [];
    private bool editingValue;
    private bool changePending;
    private bool preservingSelection;
    private VideoTime[] actionTimes = [];
    private readonly HashSet<string> stagedFields = [];

    public bool Recording { get; set => SetProperty(ref field, value); }
    public bool LoopPlayback { get; set => SetProperty(ref field, value); } = true;
    public bool SnapToFrames { get; set => SetProperty(ref field, value); } = true;
    public bool ShowCurves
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
    public double PlaybackRate { get; set => SetProperty(ref field, value); } = 1;

    private double? pendingDuration;

    public double ActionDuration
    {
        get => pendingDuration ?? Duration;
        set
        {
            if (pendingDuration is null)
            {
                Duration = value;
            }
            else
            {
                pendingDuration = value;
                OnPropertyChanged();
            }
        }
    }

    public void BeginDuration() => pendingDuration = Duration;

    public void FinishDuration(bool commit)
    {
        var duration = ActionDuration;
        pendingDuration = null;
        if (commit)
        {
            Duration = duration;
        }
        OnPropertyChanged(nameof(ActionDuration));
    }

    public RigHandles? ActionHandles(Size size)
    {
        if (playback is null || Frame is null || IsDisposed || !Recording)
        {
            return null;
        }
        var transform = PreviewMatrix(size);
        return transform.M11 <= 0 ? null : new(playback, Frame, transform);
    }

    public double PreviewZoom { get; set; } = 1;
    public Vector PreviewOffset { get; set; }

    public Matrix PreviewMatrix(Size size)
    {
        if (Binding?.Asset is not { } asset)
        {
            return default;
        }
        var scale = PreviewZoom * Math.Min((size.Width - 8) / asset.Width, (size.Height - 8) / asset.Height);
        return Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(
            (size.Width - scale * asset.Width) / 2 + PreviewOffset.X,
            (size.Height - scale * asset.Height) / 2 + PreviewOffset.Y);
    }

    public FrameRate FrameRate => document.FrameRate;
    public double FrameStep => (double)document.FrameRate.Denominator / document.FrameRate.Numerator;
    public IReadOnlySet<RigActionKey> SelectedKeys => selection;
    public string[] ActionRows { get; private set; } = [];
    public string DraftName => Assets.AssetNames.Display(source, ShowFileExtensions);
    public string ChannelLabel => ChannelNames.ElementAtOrDefault(ChannelIndex)?.Name ?? "";
    public int InterpolationYIndex { get; set => Stage(ref field, value); }
    public double InSlope { get; set => Stage(ref field, value); }
    public double OutSlope { get; set => Stage(ref field, value); }
    public double InSlopeY { get; set => Stage(ref field, value); }
    public double OutSlopeY { get; set => Stage(ref field, value); }

    public string LabelFor(string property) => ChannelNames[Array.IndexOf(channels, property)].Name;

    private void UpdateRows(RigAnimation animation)
    {
        var keyed = animation.Curves.ToDictionary(c => c.Property);
        actionTimes = animation.Curves.SelectMany(c => c.Keys).Select(k => k.Time).Distinct().Order().ToArray();
        ActionRows = channels.Where(keyed.ContainsKey).ToArray();
        selection.RemoveWhere(k => !keyed.TryGetValue(k.Property, out var c) || c.KeyAt(k.Time)?.Time != k.Time);
        OnPropertyChanged(nameof(ActionRows));
    }

    private void Stage<T>(ref T storage, T value, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (refreshing)
        {
            storage = value;
            return;
        }
        if (value is double n && !double.IsFinite(n) || value is int i && !Enum.IsDefined((InterpolationKind)i) ||
            !SetProperty(ref storage, value, property))
        {
            return;
        }
        changePending = true;
        if (property is not null)
        {
            stagedFields.Add(property);
        }
        if (property is nameof(InterpolationIndex) or nameof(InterpolationYIndex))
        {
            OnPropertyChanged(property == nameof(InterpolationIndex) ? nameof(CanOutSlope) : nameof(CanOutSlopeY));
        }
        if (Recording && !editingValue)
        {
            SetKey();
        }
        else if (Binding is { } binding && Channel is { } channel && Draft.Animation is { } animation)
        {
            PropertyValue sample = IsVector ? new(KeyX, KeyY) : new(KeyX);
            Frame = binding.Evaluate(instance.With(channel, sample), PreviewTime, null, animation);
            Redraw?.Invoke();
        }
    }

    public void BeginPoseEdit()
    {
        editingValue = true;
        changePending = false;
    }

    public void FinishPoseEdit(bool cancel)
    {
        editingValue = false;
        if (cancel)
        {
            Sample();
            NotifyKey();
        }
        else if (Recording && changePending)
        {
            SetKey();
        }
        changePending = false;
    }

    [RelayCommand]
    private void PreviewKeyVector(Point point)
    {
        if (!editingValue)
        {
            BeginPoseEdit();
        }
        KeyX = point.X;
        KeyY = point.Y;
    }

    [RelayCommand]
    private void CommitKeyVector(Point point)
    {
        PreviewKeyVector(point);
        FinishPoseEdit(false);
    }

    [RelayCommand]
    private void CancelKeyVector() => FinishPoseEdit(true);

    public VideoTime SnapTime(VideoTime time) =>
        Math.Clamp(SnapToFrames ? Math.Round(time / FrameStep) * FrameStep : time, 0, Duration);

    [RelayCommand]
    private void FrameBack() => PreviewTime = (Math.Ceiling(PreviewTime / FrameStep - 1e-8) - 1) * FrameStep;

    [RelayCommand]
    private void FrameForward() => PreviewTime = (Math.Floor(PreviewTime / FrameStep + 1e-8) + 1) * FrameStep;

    [RelayCommand]
    private void KeyBack() => PreviewTime = actionTimes.LastOrDefault(time => time < PreviewTime - 1e-8);

    [RelayCommand]
    private void KeyForward() => PreviewTime = actionTimes.FirstOrDefault(time => time > PreviewTime + 1e-8, Duration);

    public void SelectKeys(IEnumerable<RigActionKey> keys, bool additive = false, bool toggle = false)
    {
        var picked = keys.Distinct().ToArray();
        if (!additive)
        {
            selection.Clear();
        }
        foreach (var key in picked)
        {
            if (!selection.Add(key) && toggle)
            {
                selection.Remove(key);
            }
        }
        preservingSelection = true;
        try
        {
            if (picked.Length > 0 && selection.Contains(picked[0]))
            {
                SelectChannel(picked[0].Property);
                PreviewTime = picked[0].Time;
            }
        }
        finally
        {
            preservingSelection = false;
        }
        Redraw?.Invoke();
    }

    private IEnumerable<(string Property, Keyframe Key)> PickedKeys()
    {
        foreach (var curve in Draft.Animation?.Curves ?? [])
        {
            foreach (var key in curve.Keys)
            {
                if (selection.Contains(new(curve.Property, key.Time)))
                {
                    yield return (curve.Property, key);
                }
            }
        }
    }

    [RelayCommand]
    public void CopyKeys()
    {
        if (selection.Count == 0 && HasKey)
        {
            selection.Add(new(Channel!, times[KeyIndex]));
        }
        clipboard = PickedKeys().ToArray();
    }

    [RelayCommand]
    public void PasteKeys()
    {
        if (clipboard.Length > 0)
        {
            TransferKeys(clipboard, PreviewTime - clipboard.Min(k => k.Key.Time), false);
        }
    }

    [RelayCommand]
    public void DeleteSelection()
    {
        if (selection.Count == 0)
        {
            DeleteKey();
        }
        else if (Draft.Animation is { } animation)
        {
            var curves = animation.Curves.Select(c => c with
            {
                Keys = c.Keys.Where(k => !selection.Contains(new(c.Property, k.Time))).ToArray()
            }).Where(c => c.Keys.Length > 0).ToArray();
            selection.Clear();
            Edit(Draft with { Animation = animation with { Curves = curves } });
        }
    }

    public double PreviewMove(RigActionKey anchor, double delta, int axis, double change)
    {
        if (selection.Count == 0 || Draft.Animation is not { } animation || Binding is not { } binding)
        {
            return 0;
        }
        delta = Math.Clamp(delta, -selection.Min(k => k.Time), Duration - selection.Max(k => k.Time));
        var pose = instance;
        foreach (var curve in animation.Curves)
        {
            if (!selection.Contains(new(curve.Property, anchor.Time)) || curve.KeyAt(anchor.Time) is not { } key)
            {
                continue;
            }
            var value = key.NumericValue;
            if (curve.Property == anchor.Property && axis >= 0 && axis < value.Count)
            {
                value = value.WithComponent(axis, value[axis] + change);
            }
            if (value.IsValid)
            {
                pose = pose.With(curve.Property, value);
            }
        }
        Frame = binding.Evaluate(pose, anchor.Time + delta, null, animation);
        Redraw?.Invoke();
        return delta;
    }

    public void EndMovePreview() => Sample();

    public void MoveKeys(double delta, int axis = -1, double change = 0)
    {
        if (selection.Count == 0 || delta == 0 && change == 0)
        {
            return;
        }
        var picked = PickedKeys().Select(item =>
        {
            var (property, key) = item;
            if (axis >= 0 && property == Channel && axis < key.Channels)
            {
                var component = key.Component(axis);
                key = key.WithComponent(axis, component with { Value = component.Value + change });
            }
            return (property, key);
        }).ToArray();
        TransferKeys(picked, delta, true);
    }

    private void TransferKeys((string Property, Keyframe Key)[] items, double delta, bool move)
    {
        if (Draft.Animation is not { } animation || items.Length == 0 || !double.IsFinite(delta) ||
            items.Any(p => !p.Key.IsValid || !channels.Contains(p.Property)))
        {
            return;
        }
        var start = items.Min(p => p.Key.Time);
        var end = items.Max(p => p.Key.Time);
        if (end - start > Duration)
        {
            return;
        }
        delta = Math.Clamp(delta, -start, Duration - end);
        var curves = animation.Curves.ToList();
        List<RigActionKey> added = [];
        foreach (var group in items.GroupBy(item => item.Property))
        {
            var index = curves.FindIndex(c => c.Property == group.Key);
            var curve = index < 0 ? new AnimationCurve(group.Key, []) : curves[index];
            var keys = curve.Keys.Where(k => !(move && selection.Contains(new(group.Key, k.Time)))).ToList();
            foreach (var item in group)
            {
                var key = item.Key with { Time = Math.Clamp(item.Key.Time + delta, 0, Duration) };
                keys.Add(key);
                added.Add(new(group.Key, key.Time));
            }
            keys.Sort((left, right) => left.Time.CompareTo(right.Time));
            // A group edit is atomic and never overwrites another key at the destination.
            for (var i = 1; i < keys.Count; i++)
            {
                if (keys[i].Time - keys[i - 1].Time <= 1e-8)
                {
                    Status = UiLanguage.Get("SequenceDuplicateKeyframe");
                    OnPropertyChanged(nameof(Status));
                    return;
                }
            }
            if (index < 0)
            {
                curves.Add(curve with { Keys = [.. keys] });
            }
            else
            {
                curves[index] = curve with { Keys = [.. keys] };
            }
        }
        Edit(Draft with { Animation = animation with { Curves = [.. curves] } });
        SelectKeys(added);
    }
}
