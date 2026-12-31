using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(ProjectDocument project)
    {
        this.project = project;
    }

    public QuickActionViewModel SaveAction { get; } = new();
    public QuickActionViewModel UndoAction { get; } = new();
    public QuickActionViewModel RedoAction { get; } = new();
    public QuickActionViewModel ExportAction { get; } = new();

    internal QuickActionViewModel? QuickAction(string id) => id switch
    {
        "Save" => SaveAction,
        "Undo" => UndoAction,
        "Redo" => RedoAction,
        "Export" => ExportAction,
        _ => null
    };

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

    public string WindowTitle => $"{Project.Name}{(Modified ? " *" : "")} — NanoVideo";

    public string CanvasSizeText => $"{Project.Width} × {Project.Height}";

    public string FrameRateText => $"{(decimal)Project.FrameRate.Numerator / Project.FrameRate.Denominator:0.###} fps";
}
