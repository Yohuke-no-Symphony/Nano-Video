using NanoVideo.Desktop.Music;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task ReplaceMusicAsync(Guid clipId)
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
        var project = ProjectId;
        var revision = Revision;
        using var model = new MusicReplacementViewModel(file, clipId, SourceMonitor.Selection, SequenceEditor.BeatTargets);
        var window = new MusicReplacementWindow(model);
        if (!await window.ShowDialog<bool>(Window) || model.Result is not { } result)
        {
            return;
        }
        if (project != ProjectId || revision != Revision || closing || File != file || Document != file.Document)
        {
            throw new InvalidOperationException(UiLanguage.Get("ReplaceMusicStale"));
        }
        Edit(result, null, timelineAction: "ReplaceMusic");
        SequenceEditor.ClearBeatTargets();
    }
}
