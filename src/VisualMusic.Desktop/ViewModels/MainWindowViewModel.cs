using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(ProjectDocument project)
    {
        this.project = project;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(CanvasSizeText))]
    [NotifyPropertyChangedFor(nameof(FrameRateText))]
    private ProjectDocument project;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool modified;

    [ObservableProperty]
    private string? scriptProjectError;

    public string WindowTitle => $"{Project.Name}{(Modified ? " *" : "")} — Visual Music";

    public string CanvasSizeText => $"{Project.Width} × {Project.Height}";

    public string FrameRateText => $"{(decimal)Project.FrameRate.Numerator / Project.FrameRate.Denominator:0.###} fps";
}
