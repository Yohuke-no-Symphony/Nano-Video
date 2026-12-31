using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private string[] channels = [];
    private int channelIndex;
    private AnimationCurve? listed;
    private double[] times = [];

    public string[] ChannelNames { get; private set; } = [];
    public string[] KeyNames { get; private set; } = [];
    public string[] InterpolationNames => Enum.GetNames<InterpolationKind>().Select(t => UiLanguage.Get("Interpolation" + t)).ToArray();
    public string? Channel => channels.ElementAtOrDefault(channelIndex);
    private AnimationCurve? Curve => Draft.Animation?.Curves.FirstOrDefault(c => c.Property == Channel);
    public bool IsVector => RigChannels.IsVector(Channel!);
    public bool HasKey => KeyIndex >= 0;
    public double KeyX { get; set; }
    public double KeyY { get; set; }
    public int InterpolationIndex { get; set; }

    public void SelectChannel(string property) => ChannelIndex = Array.IndexOf(channels, property);

    public int ChannelIndex
    {
        get => channels.Length > 0 ? channelIndex : -1;
        set
        {
            if (!refreshing && (uint)value < channels.Length && value != channelIndex)
            {
                channelIndex = value;
                NotifyKey();
            }
        }
    }

    public int KeyIndex
    {
        get
        {
            var index = Array.BinarySearch(times, previewTime);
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

    private void RefreshChannels()
    {
        if (Draft.Animation is not { } animation)
        {
            return;
        }
        var previous = Channel;
        var rig = RigResources.Get<RigAsset>(document, Draft.RigId);
        var names = rig.Bones.Select(b => (b.Id, b.Name))
            .Concat(rig.Constraints.Select(c => (c.Id, c.Name))).Concat(rig.Slots.Select(s => (s.Id, s.Name)))
            .ToDictionary(p => p.Id, p => p.Name);
        var keyed = animation.Curves.Select(c => c.Property).ToHashSet();
        channels = RigChannels.Defaults(rig).Keys.Union(keyed).ToArray();
        ChannelNames = channels.Select(c => (keyed.Contains(c) ? "◆  " : "") +
            $"{names.GetValueOrDefault(RigChannels.Id(c), "?")} · {UiLanguage.Get("Rig." + c[37..])}").ToArray();
        channelIndex = Math.Max(0, Array.IndexOf(channels, previous));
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
            var curve = Curve;
            if (!ReferenceEquals(listed, curve))
            {
                listed = curve;
                times = curve?.Keys.Select(k => k.Time).ToArray() ?? [];
                KeyNames = curve?.Keys.Select(k => $"{k.Time:0.###} s   ·   {k.NumericValue}").ToArray() ?? [];
                OnPropertyChanged(nameof(KeyNames));
            }
            var sample = curve?.EvaluateValue(previewTime) ?? Frame?.Values.GetValueOrDefault(channel) ?? default;
            KeyX = sample.X;
            KeyY = sample.Y;
            var index = Array.BinarySearch(times, previewTime);
            var key = curve?.Keys.ElementAtOrDefault(index >= 0 ? index : ~index - 1);
            InterpolationIndex = (int)(key?.Interpolation ?? InterpolationKind.Linear);
            OnPropertyChanged(nameof(ChannelIndex));
            OnPropertyChanged(nameof(IsVector));
            OnPropertyChanged(nameof(KeyX));
            OnPropertyChanged(nameof(KeyXInput));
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
        var key = index < 0 ? Keyframe.FromValue(previewTime, value) : keys[index].WithValue(value);
        var interpolation = (InterpolationKind)InterpolationIndex;
        key = key with { Interpolation = interpolation, InterpolationY = IsVector ? interpolation : key.InterpolationY };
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
