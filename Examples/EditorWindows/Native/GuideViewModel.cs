using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Extensions;

namespace Guides;

public sealed class GuideViewModel : ObservableObject, IDisposable
{
    private readonly DesktopEditorContext context;
    private bool selectedOnly;

    public GuideViewModel(DesktopEditorContext context)
    {
        this.context = context;
        selectedOnly = context.LocalState == "selected";
        context.Changed += Refresh;
        Refresh();
    }

    public bool SelectedOnly
    {
        get => selectedOnly;
        set
        {
            if (SetProperty(ref selectedOnly, value))
            {
                context.LocalState = value ? "selected" : null;
                Refresh();
            }
        }
    }

    public string Title { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public string[] Clips { get; private set; } = [];

    private void Refresh()
    {
        var timeline = context.Snapshot();
        var selected = context.Selection().ClipIds.ToHashSet();
        var clips = timeline.Clips.Where(clip => !SelectedOnly || selected.Contains(clip.Id)).ToArray();
        Title = timeline.TimelineName;
        Summary = $"Clips  {clips.Length}     ·     Total duration  {clips.Sum(clip => clip.Duration):0.00} s";
        Clips = clips.OrderBy(clip => clip.Start).Select(clip =>
            $"{clip.Start:0.00} – {clip.Start + clip.Duration:0.00} s     {clip.Name}").ToArray();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Clips));
    }

    public void Dispose() => context.Changed -= Refresh;
}
