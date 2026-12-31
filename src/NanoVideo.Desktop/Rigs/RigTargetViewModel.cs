using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigTargetViewModel : ObservableObject
{
    public string Title { get; }
    public Vector2 Value
    {
        get;
        set => SetProperty(ref field, value);
    }
    public RelayCommand<Point> Preview { get; }
    public RelayCommand<Point> Commit { get; }
    public RelayCommand Cancel { get; }
    public RelayCommand Key { get; }

    public RigTargetViewModel(TimelineRow row, TimelineEditorViewModel editor, string title, Vector2 value)
    {
        Title = title;
        Value = value;
        Preview = new(p => Change(p, true));
        Commit = new(p => Change(p, false));
        Cancel = new(() =>
        {
            editor.ClearRigPreview();
            editor.RestorePreview();
        });
        Key = new(() => editor.SetVectorChannel(row, Value, true));

        void Change(Point p, bool preview) =>
            editor.ChangeRig(row.Clip!, row.Property!, new(p.X, p.Y), Math.Clamp(editor.Now - row.Start, 0, row.Clip!.Duration), preview);
    }
}
