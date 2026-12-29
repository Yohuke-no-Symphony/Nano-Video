using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

/// <summary>一次工具执行的待确认预览。只有 Apply 返回的快照可进入编辑历史。</summary>
internal sealed partial class EditorToolPlan
{
    private readonly ProjectDocument original;
    private readonly long revision;
    private readonly JsonElement before;
    private readonly JsonElement after;
    private readonly JsonElement proposal;

    private EditorToolPlan(ProjectDocument document, long revision, JsonElement changes)
    {
        original = document;
        this.revision = revision;
        before = Freeze(document);
        proposal = changes;
        after = Freeze(Build(document, revision, Changes));
    }

    public ProjectDocument Before => Read(before);
    public ProjectDocument After => Read(after);
    public EditorChangeSet Changes => proposal.Deserialize<EditorChangeSet>()!;

    public static EditorToolPlan Preview(ProjectDocument document, long revision, EditorChangeSet changes)
    {
        if (changes is null || !changes.IsValidFor(EditorSnapshot.From(document, revision)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptEditorToolResult"));
        }
        return new(document, revision, JsonSerializer.SerializeToElement(changes));
    }

    public ProjectDocument Apply(ProjectDocument live, long revision)
    {
        if (!ReferenceEquals(original, live) || this.revision != revision || !JsonElement.DeepEquals(before, Freeze(live)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ScriptEditorToolStale"));
        }
        var next = Build(live, revision, Changes);
        if (!JsonElement.DeepEquals(after, Freeze(next)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ScriptEditorToolStale"));
        }
        return next;
    }

    // ProjectDocument 的文件格式忽略尚未保存的活动时间线和图。预览必须同时保留两者，
    // 且不能与原工程或确认窗口共享可变的数组和字典。
    private static JsonElement Freeze(ProjectDocument document) =>
        JsonSerializer.SerializeToElement(new { Project = document, document.Sequence, document.Graph });

    private static ProjectDocument Read(JsonElement state) => state.GetProperty("Project").Deserialize<ProjectDocument>()! with
    {
        Sequence = state.GetProperty(nameof(ProjectDocument.Sequence)).Deserialize<TimelineSequence>()!,
        Graph = state.GetProperty(nameof(ProjectDocument.Graph)).Deserialize<NodeGraph>()
    };

    private static ProjectDocument Build(ProjectDocument document, long revision, EditorChangeSet changes)
    {
        if (!changes.IsValidFor(EditorSnapshot.From(document, revision)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptEditorToolResult"));
        }
        var sequence = document.Sequence;
        CheckIdentities(sequence, changes);
        if (changes.AddTracks.Length > 0)
        {
            var tracks = changes.AddTracks.Select(add => new Track(add.Id, add.Name, add.Kind)
            {
                ParentId = add.ParentId
            }).ToArray();
            // 与手动新增图层一致。整批新轨放在原轨道上方，保留工具给出的相对顺序和自动队列。
            sequence = sequence with { Tracks = [.. tracks, .. sequence.Tracks] };
            foreach (var track in tracks)
            {
                RequireEditable(sequence, track);
            }
        }
        foreach (var group in changes.AddClips.GroupBy(add => add.TrackId))
        {
            var clips = group.Select(add => add.Clip).ToArray();
            foreach (var clip in clips)
            {
                CheckClip(document, clip);
            }
            sequence = TimelineEdit.InsertRange(sequence, group.Key, clips);
        }
        if (changes.TextChanges.Length > 0)
        {
            var replacements = changes.TextChanges.ToDictionary(edit => edit.ClipId, edit => edit.Text);
            foreach (var track in sequence.Tracks)
            {
                if (!track.Clips.Any(clip => replacements.ContainsKey(clip.Id)))
                {
                    continue;
                }
                RequireEditable(sequence, track);
                var clips = track.Clips.Select(clip =>
                {
                    if (!replacements.Remove(clip.Id, out var value))
                    {
                        return clip;
                    }
                    if (clip.Kind != ClipKind.Text || clip.Text is not { } text)
                    {
                        throw Invalid(clip.Id);
                    }
                    return text.Content == value ? clip : clip with { Text = TextStyles.Replace(text, value) };
                }).ToArray();
                if (!track.Clips.SequenceEqual(clips))
                {
                    sequence = TimelineProperties.ChangeTrack(sequence, track.Id, old => old with { Clips = clips });
                }
            }
            if (replacements.Count != 0)
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));
            }
        }
        sequence = Bind(document with { Sequence = sequence }, changes);
        if (sequence == document.Sequence)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ScriptEditorToolNoChanges"));
        }
        var result = document with { Sequence = sequence };
        PropertyFrame.Validate(sequence);
        CompositionGraph.Validate(result);
        return result;
    }

    private static void CheckIdentities(TimelineSequence sequence, EditorChangeSet changes)
    {
        var reserved = ProjectReferences.Effects(sequence).Select(effect => effect.Id)
            .Concat(sequence.Tracks.SelectMany(track => track.Transitions).Select(transition => transition.Id))
            .Concat(ProjectReferences.Drivers(sequence).Select(driver => driver.Id))
            .Concat(ProjectReferences.Components(sequence).Select(component => component.Id)).ToHashSet();
        foreach (var id in changes.AddTracks.Select(add => add.Id).Concat(changes.AddClips.Select(add => add.Clip.Id))
            .Concat(changes.Bindings.Select(add => add.Driver.Id)))
        {
            if (reserved.Contains(id))
            {
                throw Invalid(id);
            }
        }
    }

    private static void CheckClip(ProjectDocument document, Clip clip)
    {
        if (clip.AssetId is { } id)
        {
            var asset = document.Assets.FirstOrDefault(asset => asset.Id == id);
            var valid = clip.Kind switch
            {
                ClipKind.Image => asset?.Kind == AssetKind.Image,
                ClipKind.Video => asset?.Kind == AssetKind.Video,
                ClipKind.Audio => asset?.Kind is AssetKind.Audio or AssetKind.Video,
                ClipKind.Midi => asset?.Kind == AssetKind.Midi,
                _ => false
            };
            if (!valid)
            {
                throw Invalid(id);
            }
        }
        if (clip.Text is { } text)
        {
            if (text.StyleId is { } style &&
                !document.Resources.Any(resource => resource.Id == style && !resource.Missing && resource.Extension == ".nvstyle"))
            {
                throw Invalid(style);
            }
            CheckStyle(text);
            foreach (var run in text.Runs)
            {
                if (run is not { Style: not null, Fields: not null } || run.Start < 0 || run.Start >= run.End ||
                    run.End > text.Content.Length || run.Fields.Any(string.IsNullOrWhiteSpace))
                {
                    throw Invalid(clip.Id);
                }
                CheckStyle(run.Style);
            }
        }
        if (clip.Transform.Opacity is < 0 or > 1 ||
            clip.Box is { } box && (box.Width <= 0 || box.Height <= 0 || !Enum.IsDefined(box.Fit)) ||
            clip.Shape is { } shape && !Enum.IsDefined(shape.Kind) ||
            clip.Mask is { } mask && (!Enum.IsDefined(mask.Kind) || mask.Points is null || mask.Width <= 0 || mask.Height <= 0))
        {
            throw Invalid(clip.Id);
        }

        void CheckStyle(TextStyle style)
        {
            if (style.Family is null || style.FontSize <= 0 || style.LineHeight <= 0 || !Enum.IsDefined(style.Alignment))
            {
                throw Invalid(clip.Id);
            }
            if (style.FontAssetId is { } font &&
                !document.Resources.Any(resource => resource.Id == font && !resource.Missing &&
                    resource.Extension is ".ttf" or ".otf" or ".ttc" or ".otc"))
            {
                throw Invalid(font);
            }
        }
    }

    private static void RequireEditable(TimelineSequence sequence, Track track)
    {
        if (TimelineProperties.IsLocked(sequence, track))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceTrackLocked"));
        }
    }

    private static InvalidDataException Invalid(object target) =>
        new(LanguageCatalog.Format("ScriptEditorToolTarget", target));
}
