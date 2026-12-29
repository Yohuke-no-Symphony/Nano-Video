using System;
using System.Linq;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

namespace NanoVideo.ProjectScripts;

[EditorTool("潮汐来信/生成章节标题")]
public sealed class Chapters
{
    public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
    {
        var changes = new EditorChangeSet(snapshot.Revision, snapshot.TimelineId);
        var chapters = snapshot.Markers.Where(m => m.Kind == MarkerKind.Chapter).OrderBy(m => m.Start).ToArray();
        if (chapters.Length == 0)
        {
            Debug.LogWarning("当前合成没有章节标记。");
            return changes;
        }

        var track = new EditorTrackAddition(Guid.NewGuid(), "章节标题");
        var titles = new EditorClipAddition[chapters.Length];
        for (var i = 0; i < chapters.Length; i++)
        {
            var chapter = chapters[i];
            var duration = i + 1 == chapters.Length ? 2 : Math.Min(2, chapters[i + 1].Start - chapter.Start);
            var fade = Math.Min(.3, duration * .35);
            var x = snapshot.Width > snapshot.Height ? -snapshot.Width * .30 : 0;
            var y = snapshot.Height * .385;
            var position = new Vector2(x, y);
            titles[i] = new(track.Id, new Clip(Guid.NewGuid(), chapter.Name, ClipKind.Text, chapter.Start, duration)
            {
                Box = new(snapshot.Width * .36, 110),
                Text = new($"{i + 1:D2}    /    {chapter.Name}")
                {
                    FontSize = Math.Min(snapshot.Width, snapshot.Height) * .032,
                    Color = 0xFFFFEAC3, Tracking = 3, ShrinkToFit = true
                },
                Transform = new() { Position = position },
                Curves =
                [
                    new(nameof(ClipTransform.Opacity),
                    [
                        new(0, 0) { Interpolation = InterpolationKind.Smooth },
                        new(fade, 1), new(duration - fade, 1), new(duration, 0)
                    ]),
                    new(nameof(ClipTransform.Position),
                    [
                        new(0, new Vector2(x, y + 14)) { InterpolationY = InterpolationKind.Smooth },
                        new(fade, position)
                    ])
                ]
            });
        }
        return changes with { AddTracks = [track], AddClips = titles };
    }
}
