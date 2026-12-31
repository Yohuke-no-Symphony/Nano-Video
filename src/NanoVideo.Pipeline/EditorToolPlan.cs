using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

/// <summary>Preview of a tool operation awaiting confirmation. Only the snapshot returned by Apply can enter edit history.</summary>
internal sealed partial class EditorToolPlan
{
    private readonly ProjectEditPlan plan;
    private readonly JsonElement proposal;

    private EditorToolPlan(ProjectDocument document, long revision, JsonElement changes)
    {
        proposal = changes;
        plan = ProjectEditPlan.Preview(document, revision, document.TimelineId, input => Build(input, revision, Changes));
    }

    public ProjectDocument Before => plan.Before;
    public ProjectDocument After => plan.After;
    public EditorChangeSet Changes => proposal.Deserialize<EditorChangeSet>()!;

    public static EditorToolPlan Preview(ProjectDocument document, long revision, EditorChangeSet changes)
    {
        if (changes is null || !changes.IsValidFor(EditorSnapshot.From(document, revision)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptEditorToolResult"));
        }
        return new(document, revision, JsonSerializer.SerializeToElement(changes));
    }

    public ProjectDocument Apply(ProjectDocument live, long revision) => plan.Apply(live, revision);

    // A transient frame needs to share unchanged resources with its live pipeline. Only the host's immutable
    // edits run here. The separate review and commit path still freezes and rechecks every proposal.
    internal static ProjectDocument PreviewVisuals(ProjectDocument document, long revision, EditorChangeSet changes) =>
        ProjectEditPlan.ValidateAndComplete(document, Build(document, revision, changes), document.TimelineId);

    private static ProjectDocument Build(ProjectDocument document, long revision, EditorChangeSet changes)
    {
        if (changes is null || !changes.IsValidFor(EditorSnapshot.From(document, revision)))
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
            // Match manual layer creation. Add the batch above existing tracks and retain the tool's relative order and automatic queue.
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
        foreach (var edit in changes.BlackboardEdits)
        {
            sequence = EditBlackboard(document with { Sequence = sequence }, edit);
        }
        if (changes.TextChanges.Length > 0 || changes.TimingChanges.Length > 0)
        {
            var timing = changes.TimingChanges.ToDictionary(edit => edit.ClipId, edit => edit.Timing);
            var replacements = changes.TextChanges.ToDictionary(edit => edit.ClipId, edit => edit.Text);
            foreach (var track in sequence.Tracks)
            {
                if (!track.Clips.Any(clip => replacements.ContainsKey(clip.Id) || timing.ContainsKey(clip.Id)))
                {
                    continue;
                }
                RequireEditable(sequence, track);
                var clips = track.Clips.Select(clip =>
                {
                    replacements.Remove(clip.Id, out var value);
                    timing.Remove(clip.Id, out var cues);
                    if (value is null && cues is null)
                    {
                        return clip;
                    }
                    if (clip.Kind != ClipKind.Text || clip.Text is not { } text ||
                        sequence.Blackboard.Bound(new(clip.Id, nameof(TextLayer.Content))) is not null)
                    {
                        throw Invalid(clip.Id);
                    }
                    var next = value is null || text.Content == value ? text : TextStyles.Replace(text, value);
                    if (cues is not null && !next.Timing.SequenceEqual(cues))
                    {
                        next = next with { Timing = cues };
                        if (!TextTiming.Valid(next))
                        {
                            throw new InvalidOperationException(LanguageCatalog.Get("TextTimingConflict"));
                        }
                    }
                    return next == text ? clip : clip with { Text = next };
                }).ToArray();
                if (!track.Clips.SequenceEqual(clips))
                {
                    sequence = TimelineProperties.ChangeTrack(sequence, track.Id, old => old with { Clips = clips });
                }
            }
            if (replacements.Count != 0 || timing.Count != 0)
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));
            }
        }
        sequence = Bind(document with { Sequence = sequence }, changes);
        if (sequence == document.Sequence)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ScriptEditorToolNoChanges"));
        }
        return document with { Sequence = sequence };
    }

    private static void CheckIdentities(TimelineSequence sequence, EditorChangeSet changes)
    {
        var reserved = ProjectReferences.Effects(sequence).Select(effect => effect.Id)
            .Concat(sequence.Tracks.SelectMany(track => track.Transitions).Select(transition => transition.Id))
            .Concat(ProjectReferences.Drivers(sequence).Select(driver => driver.Id))
            .Concat(ProjectReferences.Components(sequence).Select(component => component.Id)).ToHashSet();
        foreach (var id in changes.AddTracks.Select(add => add.Id).Concat(changes.AddClips.Select(add => add.Clip.Id))
            .Concat(changes.Bindings.Select(add => add.Driver.Id))
            .Concat(changes.BlackboardEdits.Where(edit => edit.Operation == EditorBlackboardOperation.Add)
                .Select(edit => edit.VariableId)))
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
            CheckStyle(TextStyles.Resolve(text, document.Resources), true);
            foreach (var run in text.Runs)
            {
                if (run is not { Style: not null, Fields: not null } || run.Start < 0 || run.Start >= run.End ||
                    run.End > text.Content.Length || run.Fields.Any(string.IsNullOrWhiteSpace))
                {
                    throw Invalid(clip.Id);
                }
                CheckStyle(run.Style, run.Fields.Contains(nameof(TextStyle.FontAssetId)));
            }
        }
        if (clip.Transform.Opacity is < 0 or > 1 ||
            clip.Box is { } box && (box.Width <= 0 || box.Height <= 0 || !Enum.IsDefined(box.Fit)) ||
            clip.Shape is { } shape && !Enum.IsDefined(shape.Kind) ||
            clip.Mask is { } mask && (!Enum.IsDefined(mask.Kind) || mask.Points is null || mask.Width <= 0 || mask.Height <= 0))
        {
            throw Invalid(clip.Id);
        }

        void CheckStyle(TextStyle style, bool checkFont)
        {
            if (style.Family is null || style.FontSize <= 0 || style.LineHeight <= 0 || !Enum.IsDefined(style.Alignment))
            {
                throw Invalid(clip.Id);
            }
            if (!checkFont || style.FontAssetId is not { } font)
            {
                return;
            }
            var resource = document.Resources.FirstOrDefault(resource => resource.Id == font);
            if (resource is null ? DefaultFonts.Describe(font) is null : resource.Missing || !resource.IsFont)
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
