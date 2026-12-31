using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private string[] channels = [];
    private int channelIndex;
    private int[]? filteredIndices;
    private AnimationCurve? listed;
    private Keyframe? previousKey;
    private VideoTime[] times = [];

    public RigActionChannel[] ChannelNames { get; private set; } = [];
    public RigActionChannel[] VisibleChannels { get; private set; } = [];
    public string ChannelFilter
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? ""))
            {
                FilterChannels();
                if (filteredIndices is [var first, ..])
                {
                    ChannelIndex = first;
                }
            }
        }
    } = "";

    public int VisibleChannelIndex
    {
        get => filteredIndices is null ? ChannelIndex : Array.IndexOf(filteredIndices, ChannelIndex);
        set
        {
            if ((uint)value < VisibleChannels.Length)
            {
                ChannelIndex = filteredIndices is null ? value : filteredIndices[value];
            }
        }
    }

    private void FilterChannels()
    {
        var filter = ChannelFilter.Trim();
        filteredIndices = filter.Length == 0 ? null : Enumerable.Range(0, channels.Length).Where(index =>
            ChannelNames[index].Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
            channels[index].AsSpan(37).Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        VisibleChannels = filteredIndices is null ? ChannelNames : filteredIndices.Select(i => ChannelNames[i]).ToArray();
        OnPropertyChanged(nameof(VisibleChannels));
        OnPropertyChanged(nameof(VisibleChannelIndex));
    }

    [RelayCommand]
    private void PreviousChannel() => VisibleChannelIndex--;

    [RelayCommand]
    private void NextChannel() => VisibleChannelIndex++;

    [RelayCommand]
    private void ClearChannelFilter() => ChannelFilter = "";
    public string[] KeyNames => listed?.Keys.Select(k => $"{k.Time:0.###} s   ·   {k.NumericValue}").ToArray() ?? [];
    public string[] InterpolationNames => Enum.GetNames<InterpolationKind>().Select(t => UiLanguage.Get("Interpolation" + t)).ToArray();
    public string? Channel => channels.ElementAtOrDefault(channelIndex);
    private AnimationCurve? Curve => Draft.Animation?.Curves.FirstOrDefault(c => c.Property == Channel);
    public bool IsVector => RigChannels.IsVector(Channel!);
    public bool HasKey => KeyIndex >= 0;
    public bool CanInSlope => previousKey?.Interpolation == InterpolationKind.Cubic;
    public bool CanInSlopeY => IsVector && previousKey?.InterpolationY == InterpolationKind.Cubic;
    public bool CanOutSlope => InterpolationIndex == (int)InterpolationKind.Cubic;
    public bool CanOutSlopeY => IsVector && InterpolationYIndex == (int)InterpolationKind.Cubic;
    public double KeyX { get; set => Stage(ref field, value); }
    public double KeyY { get; set => Stage(ref field, value); }
    public int InterpolationIndex { get; set => Stage(ref field, value); }

    public void SelectChannel(string property)
    {
        var index = Array.IndexOf(channels, property);
        if (index >= 0 && filteredIndices is not null && !filteredIndices.Contains(index))
        {
            ClearChannelFilter();
        }
        ChannelIndex = index;
    }

    public int ChannelIndex
    {
        get => channels.Length > 0 ? channelIndex : -1;
        set
        {
            if (!refreshing && (uint)value < channels.Length && value != channelIndex)
            {
                channelIndex = value;
                if (!preservingSelection)
                {
                    selection.Clear();
                }
                Sample();
                NotifyKey();
            }
        }
    }

    public int KeyIndex
    {
        get
        {
            var index = Array.BinarySearch<VideoTime>(times, previewTime);
            if (index >= 0)
            {
                return index;
            }
            index = ~index;
            if (index < times.Length && Math.Abs(times[index] - previewTime) < 1e-8)
            {
                return index;
            }
            return index > 0 && Math.Abs(times[index - 1] - previewTime) < 1e-8 ? index - 1 : -1;
        }
        set
        {
            if (!refreshing && Curve is { } curve && (uint)value < curve.Keys.Length)
            {
                PreviewTime = curve.Keys[value].Time;
            }
        }
    }

    private void RefreshChannels(RigBinding binding)
    {
        if (Draft.Animation is not { } animation)
        {
            return;
        }
        var previous = Channel;
        var rig = binding.Asset;
        var names = rig.Bones.Select(b => (b.Id, b.Name))
            .Concat(rig.Constraints.Select(c => (c.Id, c.Name))).Concat(rig.Slots.Select(s => (s.Id, s.Name)))
            .ToDictionary(p => p.Id, p => p.Name);
        var keyed = animation.Curves.Select(c => c.Property).ToHashSet();
        channels = binding.Bind.Values.Keys.Union(keyed).ToArray();
        ChannelNames = channels.Select(c => new RigActionChannel(
            $"{names.GetValueOrDefault(RigChannels.Id(c), "?")} · {UiLanguage.Get("Rig." + c[37..])}",
            c.AsSpan(37) switch
            {
                "Rotation" or "Position" => "Rig",
                "Target" or "Weight" => "RigPose",
                _ => "Image"
            }, keyed.Contains(c))).ToArray();
        channelIndex = Array.IndexOf(channels, previous);
        if (channelIndex < 0)
        {
            channelIndex = Math.Max(0, Array.FindIndex(channels, keyed.Contains));
        }
        FilterChannels();
        UpdateRows(animation);
    }

    private void NotifyKey()
    {
        if (Draft.Animation is null || Channel is not { } channel)
        {
            return;
        }
        var previous = refreshing;
        refreshing = true;
        try
        {
            stagedFields.Clear();
            var curve = Curve;
            if (!ReferenceEquals(listed, curve))
            {
                listed = curve;
                times = curve?.Keys.Select(k => k.Time).ToArray() ?? [];
                OnPropertyChanged(nameof(KeyNames));
            }
            var sample = curve?.EvaluateValue(previewTime) ?? Frame?.Values.GetValueOrDefault(channel) ?? default;
            KeyX = sample.X;
            KeyY = sample.Y;
            var index = KeyIndex;
            var preceding = index >= 0 ? index - 1 : ~Array.BinarySearch<VideoTime>(times, previewTime) - 1;
            previousKey = curve?.Keys.ElementAtOrDefault(preceding);
            var key = index >= 0 ? curve?.Keys[index] : previousKey;
            InterpolationIndex = (int)(key?.Interpolation ?? InterpolationKind.Linear);
            InterpolationYIndex = (int)(key?.InterpolationY ?? InterpolationKind.Linear);
            InSlope = key?.InTangent ?? 0;
            OutSlope = key?.OutTangent ?? 0;
            InSlopeY = key?.InTangentY ?? 0;
            OutSlopeY = key?.OutTangentY ?? 0;
            OnPropertyChanged(nameof(InterpolationYIndex));
            OnPropertyChanged(nameof(InSlope));
            OnPropertyChanged(nameof(OutSlope));
            OnPropertyChanged(nameof(InSlopeY));
            OnPropertyChanged(nameof(OutSlopeY));
            OnPropertyChanged(nameof(CanInSlope));
            OnPropertyChanged(nameof(CanInSlopeY));
            OnPropertyChanged(nameof(CanOutSlope));
            OnPropertyChanged(nameof(CanOutSlopeY));
            OnPropertyChanged(nameof(ChannelLabel));
            OnPropertyChanged(nameof(ChannelIndex));
            OnPropertyChanged(nameof(VisibleChannelIndex));
            OnPropertyChanged(nameof(IsVector));
            OnPropertyChanged(nameof(KeyX));
            OnPropertyChanged(nameof(KeyY));
            OnPropertyChanged(nameof(InterpolationIndex));
            OnPropertyChanged(nameof(KeyIndex));
            OnPropertyChanged(nameof(HasKey));
        }
        finally
        {
            refreshing = previous;
        }
    }

    [RelayCommand]
    public void SetKey()
    {
        if (Draft.Animation is not { } animation || Channel is not { } channel ||
            !double.IsFinite(KeyX) || !double.IsFinite(KeyY) || !Enum.IsDefined((InterpolationKind)InterpolationIndex))
        {
            return;
        }
        PropertyValue value = IsVector ? new(KeyX, KeyY) : new(KeyX);
        var keys = Curve?.Keys.ToList() ?? [];
        var index = KeyIndex;
        if (index < 0 && Curve is { IsVector: true } existing &&
            previewTime > existing.Keys[0].Time && previewTime < existing.Keys[^1].Time)
        {
            // Split both components at the new shared time, retaining the untouched component's shape.
            var split = existing.InsertVectorKey(previewTime);
            keys = split.Keys.ToList();
            var inserted = split.KeyAt(previewTime);
            index = keys.FindIndex(k => k.Time == inserted?.Time);
            if (index >= 0)
            {
                var sampled = keys[index];
                keys[index] = sampled.WithValue(value) with
                {
                    Interpolation = stagedFields.Contains(nameof(InterpolationIndex))
                        ? (InterpolationKind)InterpolationIndex : sampled.Interpolation,
                    InterpolationY = stagedFields.Contains(nameof(InterpolationYIndex))
                        ? (InterpolationKind)InterpolationYIndex : sampled.InterpolationY,
                    InTangent = stagedFields.Contains(nameof(InSlope)) ? InSlope : sampled.InTangent,
                    OutTangent = stagedFields.Contains(nameof(OutSlope)) ? OutSlope : sampled.OutTangent,
                    InTangentY = stagedFields.Contains(nameof(InSlopeY)) ? InSlopeY : sampled.InTangentY,
                    OutTangentY = stagedFields.Contains(nameof(OutSlopeY)) ? OutSlopeY : sampled.OutTangentY
                };
                selection.Clear();
                selection.Add(new(channel, keys[index].Time));
                SetKeys(animation, channel, [.. keys]);
                return;
            }
        }
        var key = index < 0 ? Keyframe.FromValue(previewTime, value) : keys[index].WithValue(value);
        var interpolation = (InterpolationKind)InterpolationIndex;
        key = key with
        {
            Interpolation = interpolation, InTangent = InSlope, OutTangent = OutSlope,
            InterpolationY = IsVector ? (InterpolationKind)InterpolationYIndex : key.InterpolationY,
            InTangentY = IsVector ? InSlopeY : key.InTangentY, OutTangentY = IsVector ? OutSlopeY : key.OutTangentY
        };
        if (index >= 0)
        {
            if (keys[index] == key)
            {
                return;
            }
            keys[index] = key;
        }
        else
        {
            keys.Add(key);
        }
        selection.Clear();
        selection.Add(new(channel, key.Time));
        SetKeys(animation, channel, keys.OrderBy(k => k.Time).ToArray());
    }

    [RelayCommand]
    public void DeleteKey()
    {
        if (Draft.Animation is { } animation && Curve is { } curve && KeyIndex is var index and >= 0)
        {
            SetKeys(animation, curve.Property, curve.Keys.Where((_, i) => i != index).ToArray());
        }
    }

    private void SetKeys(RigAnimation animation, string channel, Keyframe[] keys)
    {
        var curves = animation.Curves.ToList();
        var index = curves.FindIndex(c => c.Property == channel);
        if (index < 0)
        {
            curves.Add(new(channel, keys));
        }
        else if (keys.Length > 0)
        {
            curves[index] = curves[index] with { Keys = keys };
        }
        else
        {
            curves.RemoveAt(index);
        }
        Edit(Draft with { Animation = animation with { Curves = [.. curves] } });
    }
}
