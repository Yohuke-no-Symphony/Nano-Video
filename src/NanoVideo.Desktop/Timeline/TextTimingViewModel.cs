using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TextTimingViewModel : ObservableObject
{
    private readonly Action<Func<TextLayer, TextLayer>> edit;
    private readonly int[] boundaries;
    private int start;
    private int end;
    private int caret;
    private int anchor = -1;

    public TextTimingViewModel(Clip clip, Action<Func<TextLayer, TextLayer>> edit, PlaybackViewModel playback,
        TextTimingViewport viewport, bool removed = false, bool expanded = false)
    {
        Clip = clip;
        this.edit = edit;
        Playback = playback;
        Viewport = viewport;
        Removed = removed;
        Expanded = expanded;
        boundaries = [.. StringInfo.ParseCombiningCharacters(Content), Content.Length];
        var duration = Math.Max((clip.LocalDuration ?? clip.Duration + clip.LocalOffset) * clip.Speed,
            Layer.Timing.LastOrDefault()?.EndSeconds ?? 0);
        viewport.Bind(clip.Id, duration);
        AudioTracks = playback.Editor.Sequence.Tracks.Where(playback.Editor.CanShowAudio).ToArray();
        if ((uint)viewport.AudioTrack >= (uint)AudioTracks.Length)
        {
            viewport.AudioTrack = 0;
        }
        cues = Layer.Timing;
    }

    public Clip Clip { get; }
    public PlaybackViewModel Playback { get; }
    public TextTimingViewport Viewport { get; }
    public Track[] AudioTracks { get; }
    public string[] AudioNames => AudioTracks.Select(track => track.Name).ToArray();
    public bool HasAudio => AudioTracks.Length > 0;
    public bool Expanded { get; }
    public bool Removed { get; }
    public TextLayer Layer => Clip.Text!;
    public string Content => Layer.Content;
    public VideoTime Playhead => (Playback.Editor.Now - Clip.Start + Clip.LocalOffset) * Clip.Speed;
    public VideoTime Duration => To - From;
    public string DurationText => Duration.Format();
    public int MaximumMotion => Math.Max(0, Layer.CueMotions.Length - 1);
    public bool HasError => Error is not null;
    public int Start => start;
    public int End => end;
    public event Action<int, int>? RangeSelected;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SetCommand))] private bool active;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SplitCommand))] private bool canSplit;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ClearCommand))] private bool canClear;
    [ObservableProperty] private bool multiple;
    [ObservableProperty] private string selected = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Duration), nameof(DurationText))] private VideoTime from;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Duration), nameof(DurationText))] private VideoTime to;
    [ObservableProperty] private double motion;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string? error;
    [ObservableProperty] private TextCue[] cues;

    public void Select(int a, int b)
    {
        var left = Math.Clamp(Math.Min(a, b), 0, Content.Length);
        var right = Math.Clamp(Math.Max(a, b), 0, Content.Length);
        caret = b;
        if (left != right)
        {
            var first = Array.BinarySearch(boundaries, left);
            var last = Array.BinarySearch(boundaries, right);
            left = boundaries[first < 0 ? ~first - 1 : first];
            right = boundaries[last < 0 ? ~last : last];
        }
        var hits = Layer.Timing.Where(c => a == b ? c.Start <= a && a < c.End : c.Start < right && c.End > left).ToArray();
        start = Math.Min(left, hits.FirstOrDefault()?.Start ?? left);
        end = Math.Max(right, hits.LastOrDefault()?.End ?? right);
        anchor = hits.Length == 0 ? -1 : Array.IndexOf(Layer.Timing, hits[0]);
        Active = start < end;
        CanClear = hits.Length > 0;
        Multiple = hits.Length > 1;
        CanSplit = a == b && CanClear && start < caret && caret < end && Array.BinarySearch(boundaries, caret) >= 0;
        Error = null;
        Selected = Content[start..end];
        Motion = hits.FirstOrDefault()?.Motion ?? 0;
        From = hits.FirstOrDefault()?.StartSeconds ?? Layer.Timing.LastOrDefault(c => c.End <= start)?.EndSeconds ?? 0;
        To = hits.LastOrDefault()?.EndSeconds ?? Layer.Timing.FirstOrDefault(c => c.Start >= end)?.StartSeconds ??
            Viewport.Range.Duration;
        OnPropertyChanged(nameof(Start));
    }

    public void SelectCue(int index, bool extend)
    {
        var origin = extend && anchor >= 0 ? anchor : index;
        var first = Cues[Math.Min(index, origin)];
        var last = Cues[Math.Max(index, origin)];
        Select(first.Start, last.End);
        anchor = origin;
        RangeSelected?.Invoke(start, end);
    }

    public VideoTime TimelineSeconds(VideoTime seconds) => Clip.Start - Clip.LocalOffset + seconds / Clip.Speed;

    public void Zoom(double factor, VideoTime? seconds = null)
    {
        var range = Viewport.Range;
        Viewport.Range = range.Zoom(factor, seconds ?? Math.Clamp(Playhead, range.Start, range.At(1)));
    }

    [RelayCommand]
    private void Fit() => Viewport.Range = new(Viewport.Range.Duration, 0, Viewport.Range.Duration);

    [RelayCommand]
    private void ZoomIn() => Zoom(1.5);

    [RelayCommand]
    private void ZoomOut() => Zoom(1 / 1.5);

    [RelayCommand(CanExecute = nameof(Active))]
    private void Set() => Apply(layer =>
    {
        var next = TextTiming.Set(layer, start, end, From, To);
        var index = Array.FindIndex(next.Timing, item => item.Start == start);
        var group = (int)Math.Clamp(Math.Round(Motion), 0, MaximumMotion);
        if (next.Timing[index].Motion == group)
        {
            return next;
        }
        TextCue[] timing = [.. next.Timing];
        timing[index] = timing[index] with { Motion = group };
        return next with { Timing = timing };
    });

    [RelayCommand(CanExecute = nameof(CanSplit))]
    private void Split() => Apply(layer => TextTiming.Split(layer, caret));

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear() => Apply(layer => layer with { Timing = layer.Timing.Where(c => c.End <= start || c.Start >= end).ToArray() });

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void AddMotion() => Apply(layer =>
    {
        var groups = layer.CueMotions.Length == 0 ? new AnimationCurve[][] { [] } : layer.CueMotions;
        var copy = groups[(int)Math.Clamp(Motion, 0, groups.Length - 1)];
        return layer with
        {
            CueMotions = [.. groups, [.. copy]],
            Timing = layer.Timing.Select(c => IsSelected(c) ? c with { Motion = groups.Length } : c).ToArray()
        };
    });

    public bool IsSelected(TextCue cue) => cue.Start >= start && cue.End <= end;

    public void PreviewDrag(int index, TimelineGesture mode, VideoTime delta, VideoTime tolerance)
    {
        TextCue[] next = [.. Layer.Timing];
        var cue = next[index];
        var previous = index == 0 ? null : next[index - 1];
        var following = index + 1 == next.Length ? null : next[index + 1];
        var head = Playhead;
        VideoTime Snap(double value) => Viewport.Snap && Math.Abs(head - value) <= tolerance ? head : value;
        switch (mode)
        {
            case TimelineGesture.Left:
                var left = Viewport.Link && previous?.EndSeconds == cue.StartSeconds;
                double minimum = left ? Math.BitIncrement(previous!.StartSeconds) : previous?.EndSeconds ?? 0;
                var from = Math.Clamp(Snap(cue.StartSeconds + delta), minimum, Math.BitDecrement(cue.EndSeconds));
                next[index] = cue with { StartSeconds = from };
                if (left)
                {
                    next[index - 1] = previous! with { EndSeconds = from };
                }
                break;
            case TimelineGesture.Right:
                var right = Viewport.Link && following?.StartSeconds == cue.EndSeconds;
                double maximum = right ? Math.BitDecrement(following!.EndSeconds) : following?.StartSeconds ?? Viewport.Range.Duration;
                var to = Math.Clamp(Snap(cue.EndSeconds + delta), Math.BitIncrement(cue.StartSeconds), maximum);
                next[index] = cue with { EndSeconds = to };
                if (right)
                {
                    next[index + 1] = following! with { StartSeconds = to };
                }
                break;
            case TimelineGesture.Move:
                var first = Array.FindIndex(next, IsSelected);
                var last = Array.FindLastIndex(next, IsSelected);
                if (first < 0)
                {
                    return;
                }
                var low = first == 0 ? 0 : next[first - 1].EndSeconds;
                double high = last + 1 == next.Length ? Viewport.Range.Duration : next[last + 1].StartSeconds;
                var leading = next[first].StartSeconds;
                var trailing = next[last].EndSeconds;
                var edge = Math.Abs(leading + delta - head) < Math.Abs(trailing + delta - head) ? leading : trailing;
                delta = Math.Clamp(Snap(edge + delta) - edge, low - leading, high - trailing);
                for (var i = first; i <= last; i++)
                {
                    next[i] = next[i] with
                    {
                        StartSeconds = Math.Max(low, next[i].StartSeconds + delta),
                        EndSeconds = Math.Min(high, next[i].EndSeconds + delta)
                    };
                }
                break;
        }
        Cues = next;
        From = next.First(IsSelected).StartSeconds;
        To = next.Last(IsSelected).EndSeconds;
    }

    public void FinishDrag(bool commit)
    {
        var next = Cues;
        Cues = Layer.Timing;
        if (!commit || next.SequenceEqual(Cues))
        {
            Select(start, end);
            return;
        }
        Apply(layer => layer with { Timing = next });
    }

    private void Apply(Func<TextLayer, TextLayer> change)
    {
        var original = Layer;
        try
        {
            Error = null;
            var next = change(original);
            if (!TextTiming.Valid(next))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("TextTimingConflict"));
            }
            if (next != original)
            {
                edit(layer => ReferenceEquals(layer, original) ? next : layer);
            }
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
        }
    }
}
