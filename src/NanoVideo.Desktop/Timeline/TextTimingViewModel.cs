using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TextTimingViewModel(Clip clip, Action<Func<TextLayer, TextLayer>> edit, bool removed = false) : ObservableObject
{
    private readonly int[] boundaries = [.. StringInfo.ParseCombiningCharacters(clip.Text!.Content), clip.Text.Content.Length];
    private int start;
    private int end;
    private int caret;
    private double originalFrom;
    private double originalTo;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SetCommand)), NotifyPropertyChangedFor(nameof(Visible))]
    private bool active;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SplitCommand))] private bool canSplit;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ClearCommand))] private bool canClear;
    [ObservableProperty] private string selected = "";
    [ObservableProperty] private decimal? from;
    [ObservableProperty] private decimal? to;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string? error;
    public bool HasError => Error is not null;
    public bool Removed { get; } = removed;
    public bool Visible => Active || Removed;

    public void Select(int a, int b)
    {
        var layer = clip.Text!;
        var left = Math.Clamp(Math.Min(a, b), 0, layer.Content.Length);
        var right = Math.Clamp(Math.Max(a, b), 0, layer.Content.Length);
        caret = b;
        if (left != right)
        {
            var first = Array.BinarySearch(boundaries, left);
            var last = Array.BinarySearch(boundaries, right);
            left = boundaries[first < 0 ? ~first - 1 : first];
            right = boundaries[last < 0 ? ~last : last];
        }
        var hits = layer.Timing.Where(c => a == b ? c.Start <= a && a < c.End : c.Start < right && c.End > left).ToArray();
        start = Math.Min(left, hits.FirstOrDefault()?.Start ?? left);
        end = Math.Max(right, hits.LastOrDefault()?.End ?? right);
        Active = start < end;
        CanClear = hits.Length > 0;
        CanSplit = a == b && CanClear && start < caret && caret < end && Array.BinarySearch(boundaries, caret) >= 0;
        Error = null;
        Selected = layer.Content[start..end];
        if (!Active)
        {
            return;
        }
        originalFrom = hits.FirstOrDefault()?.StartSeconds ?? layer.Timing.LastOrDefault(c => c.End <= start)?.EndSeconds ?? 0;
        originalTo = hits.LastOrDefault()?.EndSeconds ?? layer.Timing.FirstOrDefault(c => c.Start >= end)?.StartSeconds ??
            (clip.LocalDuration ?? clip.Duration) * clip.Speed;
        From = decimal.CreateSaturating(originalFrom);
        To = decimal.CreateSaturating(originalTo);
    }

    // A decimal round trip can move a shared boundary by one or more double-precision steps.
    private static double Endpoint(decimal? value, double original) =>
        value == decimal.CreateSaturating(original) ? original : (double)(value ?? -1);

    [RelayCommand(CanExecute = nameof(Active))]
    private void Set() => Apply(layer => TextTiming.Set(layer, start, end, Endpoint(From, originalFrom), Endpoint(To, originalTo)));

    [RelayCommand(CanExecute = nameof(CanSplit))]
    private void Split() => Apply(layer => TextTiming.Split(layer, caret));

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear() => Apply(layer => layer with { Timing = layer.Timing.Where(c => c.End <= start || c.Start >= end).ToArray() });

    private void Apply(Func<TextLayer, TextLayer> change)
    {
        var original = clip.Text!;
        TextLayer next;
        try
        {
            Error = null;
            // Validate before entering the editor's transaction, which handles exceptions at timeline scope.
            next = change(original);
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
            return;
        }
        if (next != original)
        {
            edit(layer => ReferenceEquals(layer, original) ? next : layer);
        }
    }
}
