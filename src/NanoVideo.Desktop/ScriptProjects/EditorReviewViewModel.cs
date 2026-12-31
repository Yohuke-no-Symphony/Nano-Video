using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed partial class EditorReviewViewModel : ObservableObject, IAsyncDisposable
{
    private readonly ProjectFile candidate;
    private readonly Action<ScriptLog> log;
    private readonly bool trusted;
    private readonly CancellationTokenSource lifetime = new();
    private DesignPreview? preview;
    private Task? drawing;
    private long requested;

    public EditorReviewViewModel(ProjectFile project, EditorToolPlan plan, string tool, VideoTime time, bool trusted,
        Action<ScriptLog> log)
    {
        candidate = project with { Document = plan.After };
        this.log = log;
        this.trusted = trusted;
        var changes = plan.Changes;
        Title = tool;
        var summary = new List<string> { project.Document.TimelineName };
        void Add(string key, int count)
        {
            if (count > 0)
            {
                summary.Add(UiLanguage.Format(key, count));
            }
        }
        Add("EditorToolChanged", changes.AddTracks.Length);
        Add("EditorAddedClips", changes.AddClips.Length);
        Add("EditorEditedText", changes.TextChanges.Length + changes.TimingChanges.Length);
        Add("EditorAddedBindings", changes.Bindings.Length);
        Add("EditorBlackboardChanged", changes.BlackboardEdits.Length);
        Add("EditorToolKeys", changes.AddClips.Sum(item => item.Clip.Curves.Sum(curve => curve.Keys.Length)));
        Summary = string.Join("  ·  ", summary);
        Items = EditorProposal.List(project.Document, changes).ToArray();
        var rate = project.Document.FrameRate;
        FrameDuration = (double)rate.Denominator / rate.Numerator;
        var duration = candidate.Document.Sequence.Tracks.SelectMany(track => track.Clips)
            .Select(clip => clip.End).DefaultIfEmpty(0).Max();
        Minimum = candidate.Document.Range.Start;
        var endFrame = Math.Ceiling(((candidate.Document.Range.End ?? duration) - Minimum) / FrameDuration);
        Maximum = Minimum + Math.Max(0, endFrame - 1) * FrameDuration;
        seconds = Math.Clamp(time, Minimum, Maximum);
        selected = Items.FirstOrDefault(row => row.Start.HasValue) ?? Items.FirstOrDefault();
        if (selected?.Start is { } start)
        {
            seconds = DisplayTime(start, selected.Duration);
        }
    }

    public string Title { get; }
    public string Summary { get; }
    public EditorProposal[] Items { get; }
    public double Minimum { get; }
    public double Maximum { get; }
    public double FrameDuration { get; }
    public long Frame => Math.Max(0, (long)Math.Floor(Math.BitIncrement((Seconds - Minimum) / FrameDuration)));
    public string Position => UiLanguage.Format("EditorToolPosition", Seconds, Frame);

    [ObservableProperty]
    private EditorProposal? selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Position))]
    private double seconds;

    [ObservableProperty]
    private Bitmap? image;

    [ObservableProperty]
    private string? error;

    [ObservableProperty]
    private bool loading = true;

    private double DisplayTime(double start, double duration) =>
        Math.Clamp(start + Math.Min(.5, duration / 2), Minimum, Maximum);

    partial void OnSelectedChanged(EditorProposal? value)
    {
        if (value?.Start is { } start)
        {
            Seconds = DisplayTime(start, value.Duration);
        }
    }

    partial void OnSecondsChanged(double value) => RequestFrame();

    internal void RequestFrame()
    {
        if (lifetime.IsCancellationRequested)
        {
            return;
        }
        requested++;
        if (drawing is null || drawing.IsCompleted)
        {
            drawing = DrawLatestAsync(lifetime.Token);
        }
    }

    private async Task DrawLatestAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var ticket = requested;
            var time = Frame * FrameDuration;
            try
            {
                preview ??= await Task.Run(() => DesignPreview.OpenAsync(candidate, candidate.Document.TimelineId,
                    trusted, token, log), token);
                if (ticket != requested)
                {
                    continue;
                }
                var next = await Task.Run(() => preview.DrawAsync(time, token), token);
                if (ticket != requested || token.IsCancellationRequested)
                {
                    next.Dispose();
                    continue;
                }
                var previous = Image;
                Image = next;
                previous?.Dispose();
                Error = null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                Error = exception.Message;
                var previous = Image;
                Image = null;
                previous?.Dispose();
            }
            Loading = false;
            if (ticket == requested)
            {
                return;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync();
        if (drawing is not null)
        {
            await drawing;
        }
        preview?.Dispose();
        Image?.Dispose();
        lifetime.Dispose();
    }
}
