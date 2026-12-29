using NanoVideo.Desktop.Music;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task ManageMusicAsync(Guid? id = null, Avalonia.Controls.Window? owner = null)
    {
        if (File is not { } file)
        {
            return;
        }
        SourceMonitor.Pause();
        if (player.IsPlaying)
        {
            player.Pause();
            playbackTimer.Stop();
            transport.Playing = false;
            UpdatePosition(player.PositionSeconds - Document.Range.Start);
        }
        using var editor = new MusicEditorViewModel(file, id);
        var dialog = new MusicEditorWindow(editor);
        if (await dialog.ShowDialog<bool>(owner ?? Window) && File == file && editor.CanSave)
        {
            var controllers = editor.Controllers;
            if (!file.Document.Sequence.Controllers.SequenceEqual(controllers))
            {
                SequenceEditor.Commit(sequence => sequence with { Controllers = controllers });
            }
        }
    }
}
