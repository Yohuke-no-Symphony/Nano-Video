using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>解析工程内的预合成依赖和逐实例字段。原始时间线始终保留默认值。</summary>
public static class CompositionGraph
{
    /// <summary>返回可放入活动时间线的合成，排除自身和所有直接或间接引用它的上级合成。</summary>
    public static TimelineDocument[] Candidates(ProjectDocument document)
    {
        var parents = document.Timelines.Where(t => t.Id != document.TimelineId)
            .SelectMany(t => t.Sequence.Tracks.SelectMany(track => track.Clips)
                .Where(c => c.Kind == ClipKind.Composition && c.CompositionId.HasValue)
                .Select(c => (Child: c.CompositionId!.Value, Parent: t.Id)))
            .ToLookup(edge => edge.Child, edge => edge.Parent);
        var ancestors = new HashSet<Guid>();
        var pending = new Queue<Guid>();
        pending.Enqueue(document.TimelineId);
        while (pending.TryDequeue(out var id))
        {
            if (ancestors.Add(id))
            {
                foreach (var parent in parents[id])
                {
                    pending.Enqueue(parent);
                }
            }
        }
        return document.Timelines.Where(t => !ancestors.Contains(t.Id)).ToArray();
    }

    /// <summary>核对引用完整性和循环，包含当前时间线尚未保存的编辑。</summary>
    public static void Validate(ProjectDocument document)
    {
        var timelines = document.Timelines.ToDictionary(t => t.Id);
        var done = new HashSet<Guid>();
        var active = new HashSet<Guid>();
        var path = new List<string>();
        void Visit(Guid id, string name, TimelineSequence sequence)
        {
            if (done.Contains(id))
            {
                return;
            }
            if (!active.Add(id))
            {
                throw new InvalidDataException(LanguageCatalog.Format("CompositionCircularReference",
                    string.Join(" → ", path.Append(name))));
            }
            path.Add(name);
            foreach (var clip in sequence.Tracks.SelectMany(t => t.Clips).Where(c => c.Kind == ClipKind.Composition))
            {
                if (clip.CompositionId is not { } child || !timelines.TryGetValue(child, out var timeline))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("CompositionMissingReference",
                        string.Join(" → ", path.Append(clip.Name))));
                }
                if (clip.Speed <= 0 || !double.IsFinite(clip.Speed))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("CompositionSpeedInvalid", clip.Name));
                }
                Visit(child, timeline.Name, timeline.Sequence);
            }
            active.Remove(id);
            path.RemoveAt(path.Count - 1);
            done.Add(id);
        }
        Visit(document.TimelineId, document.TimelineName, document.Sequence);
        foreach (var timeline in document.Timelines)
        {
            Visit(timeline.Id, timeline.Name, timeline.Sequence);
        }
    }

    /// <summary>获取当前实例的子合成快照，保留源时间线及同源的其他实例。</summary>
    public static ProjectDocument Resolve(ProjectDocument document, Clip instance)
    {
        if (instance.Kind != ClipKind.Composition || instance.CompositionId is not { } id)
        {
            throw new InvalidDataException(LanguageCatalog.Format("CompositionMissingTimeline", instance.Name));
        }
        var result = TimelineFiles.Activate(document, id);
        if (instance.TextOverrides.Count == 0 && instance.ImageOverrides.Count == 0)
        {
            return CompositionProperties.Resolve(result, instance.PropertyOverrides);
        }
        Clip Apply(Clip field)
        {
            if (string.IsNullOrWhiteSpace(field.FieldName))
            {
                return field;
            }
            if (field.Text is { } text && instance.TextOverrides.TryGetValue(field.Id, out var content))
            {
                return field with { Text = TextStyles.Replace(text, content) };
            }
            if (field.Kind == ClipKind.Image && instance.ImageOverrides.TryGetValue(field.Id, out var image))
            {
                if (!document.Assets.Any(a => a.Id == image && a.Kind == AssetKind.Image))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("CompositionMissingImage",
                        instance.Name, field.FieldName));
                }
                return field with { AssetId = image };
            }
            return field;
        }
        var legacy = result with
        {
            Sequence = result.Sequence with
            {
                Tracks = result.Sequence.Tracks.Select(track => track with { Clips = track.Clips.Select(Apply).ToArray() }).ToArray()
            }
        };
        return CompositionProperties.Resolve(legacy, instance.PropertyOverrides);
    }

    /// <summary>为刚粘贴的片段生成一份相互独立的可编辑资源集合，保留粘贴位置和片段标识。</summary>
    public static ProjectDocument CloneAssets(ProjectDocument document, Guid[] clipIds)
    {
        var selected = clipIds.ToHashSet();
        var clips = document.Sequence.Tracks.SelectMany(t => t.Clips).Where(c => selected.Contains(c.Id)).ToArray();
        if (clips.Length == 0)
        {
            return document;
        }
        var transitions = document.Sequence.Tracks.SelectMany(t => t.Transitions)
            .Where(t => selected.Contains(t.LeftId) && selected.Contains(t.RightId)).ToArray();
        var source = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "", TrackKind.Standard) { Clips = clips, Transitions = transitions }]
        };
        var copied = CompositionCopy.Duplicate(document, source, true, out var copy);
        var replacements = copy.Tracks.Single().Clips.ToDictionary(c => c.Id);
        var cuts = copy.Tracks.Single().Transitions.ToDictionary(t => t.Id);
        var result = copied with
        {
            Sequence = document.Sequence with
            {
                Tracks = document.Sequence.Tracks.Select(track => track with
                {
                    Clips = track.Clips.Select(clip => replacements.GetValueOrDefault(clip.Id, clip)).ToArray(),
                    Transitions = track.Transitions.Select(t => cuts.GetValueOrDefault(t.Id, t)).ToArray()
                }).ToArray()
            }
        };
        Validate(result);
        return result;
    }

    /// <summary>折算子合成内有效声音的时钟和音量层级，交给与普通片段相同的混音器。</summary>
    public static ProjectDocument MixDocument(ProjectDocument document)
    {
        if (!document.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.Kind == ClipKind.Composition))
        {
            return document;
        }
        Validate(document);
        return CompositionAudio.Flatten(document);
    }
}
