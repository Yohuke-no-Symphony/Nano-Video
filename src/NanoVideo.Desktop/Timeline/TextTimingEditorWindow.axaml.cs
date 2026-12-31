using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TextTimingEditorWindow : Window
{
    public TextTimingEditorWindow()
    {
        InitializeComponent();
        WindowHeader.Attach(this);
    }

    public TextTimingEditorWindow(TextTimingViewModel source) : this()
    {
        var playback = source.Playback;
        var editor = playback.Editor;
        var id = source.Clip.Id;
        var selection = new TextSelectionModel(editor, id);
        var viewport = selection.Timing;
        viewport.Bind(id, source.Viewport.Range.Duration);
        viewport.Range = source.Viewport.Range;
        viewport.Link = source.Viewport.Link;
        viewport.Snap = source.Viewport.Snap;
        viewport.ShowWaveform = source.Viewport.ShowWaveform;
        viewport.AudioTrack = source.Viewport.AudioTrack;
        Refresh();
        editor.LayoutChanged += Refresh;
        Closed += (_, _) => editor.LayoutChanged -= Refresh;

        void Refresh()
        {
            var clip = selection.Clips.SingleOrDefault().Clip;
            if (clip?.Text is null)
            {
                Close();
                return;
            }
            var previous = Editor.DataContext as TextTimingViewModel;
            if (ReferenceEquals(clip, previous?.Clip))
            {
                return;
            }
            var model = new TextTimingViewModel(clip, selection.Edit, playback, viewport,
                editor.HasRemovedCues(clip.Text), true);
            model.Select(previous?.Start ?? source.Start, previous?.End ?? source.End);
            model.RangeSelected += Editor.ShowRange;
            Editor.DataContext = model;
            Editor.ShowRange(model.Start, model.End);
        }
    }
}
