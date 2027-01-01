using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    internal Func<ScriptComponentRules>? ComponentRules { get; set; }
    private Transition[] copiedTransitions = [];
    private TimelineBlackboard? copiedBoard;
    private readonly Dictionary<TimelineDocument, VideoTime> compositionDurations = [];

    public static string TrackName(TrackKind kind) => UiLanguage.Get("Sequence" + kind);

    public bool AcceptsMedia(Guid? target, AssetKind kind) => Enum.IsDefined(kind) && (target is null ||
        Sequence.Tracks.Any(t => t.Id == target && t.Kind == TrackKind.Standard && !TimelineProperties.IsLocked(Sequence, t)));

    public ProjectDocument PlaceMedia(ProjectDocument source, Guid? target, VideoTime time,
        IReadOnlyList<(ProjectAsset Asset, VideoTime Duration)> items, IReadOnlySet<Guid>? silentVideos = null,
        SourceSelection? selection = null, SourcePlacement mode = SourcePlacement.Place)
    {
        var sourceEdit = selection is not null || mode != SourcePlacement.Place;
        if (sourceEdit && (items.Count != 1 || selection is not null && !selection.Accepts(items[0].Asset, items[0].Duration)))
        {
            throw new InvalidOperationException(UiLanguage.Get("SequenceInvalidClipTarget"));
        }
        if (items.Count == 0)
        {
            return source;
        }
        var next = source.Sequence;
        if (target is null)
        {
            var track = NewTrack(next, TrackKind.Standard, null);
            next = TimelineEdit.MoveTrack(TimelineProperties.AddTrack(next, track), track.Id, null, 0);
            target = track.Id;
        }
        var clips = new List<Clip>(items.Count);
        foreach (var (asset, duration) in items)
        {
            var silent = silentVideos?.Contains(asset.Id) == true;
            if (selection?.Streams == SourceStreams.AudioOnly && silent)
            {
                throw new InvalidOperationException(UiLanguage.Get("SequenceNoOriginalAudio"));
            }
            var kind = asset.Kind switch
            {
                AssetKind.Audio => ClipKind.Audio,
                AssetKind.Midi => ClipKind.Midi,
                AssetKind.Video when selection?.Streams == SourceStreams.AudioOnly => ClipKind.Audio,
                AssetKind.Video => ClipKind.Video,
                AssetKind.Image => ClipKind.Image,
                _ => throw new ArgumentOutOfRangeException(nameof(items))
            };
            var clip = new Clip(Guid.NewGuid(), asset.Name, kind, time, selection?.Duration ?? duration)
            {
                AssetId = asset.Id, SourceIn = selection?.In ?? 0,
                SourceDuration = asset.Kind == AssetKind.Image ? null : duration,
                IncludeAudio = !silent && selection?.Streams != SourceStreams.VideoOnly
            };
            clips.Add(clip);
            time = clip.End;
        }
        next = sourceEdit
            ? TimelineEdit.PlaceSource(next, target.Value, clips[0], mode, source.FrameRate)
            : TimelineEdit.InsertRange(next, target.Value, clips, Ripple, Overwrite);
        return source with { Sequence = next };
    }

    public void ToggleSyncLock(Guid trackId) =>
        Commit(sequence => TimelineProperties.ChangeTrack(sequence, trackId, track =>
            track.Kind == TrackKind.Standard ? track with { SyncLock = !track.SyncLock } : track));

    public VideoTime CompositionDuration(TimelineDocument composition)
    {
        if (!compositionDurations.TryGetValue(composition, out var duration))
        {
            duration = composition.Range.Duration(new TimelineEngine(composition.Sequence).Duration);
            compositionDurations.Add(composition, duration);
        }
        return duration;
    }

    public bool PlaceComposition(TimelineDocument composition, Track? target, VideoTime time)
    {
        var track = target ?? NewTrack(Sequence, TrackKind.Standard, null);
        var id = Guid.NewGuid();
        Commit(snapshot =>
        {
            var duration = CompositionDuration(composition);
            var clip = new Clip(id, composition.Name, ClipKind.Composition, time, duration)
            {
                CompositionId = composition.Id, SourceDuration = duration
            };
            if (target is null)
            {
                snapshot = TimelineEdit.MoveTrack(TimelineProperties.AddTrack(snapshot, track), track.Id, null, 0);
            }
            var edited = TimelineEdit.Insert(snapshot, track.Id, clip, Ripple, Overwrite);
            CompositionGraph.Validate(document with { Sequence = edited });
            return edited;
        });
        var selection = new TimelineSelection(track.Id, id);
        if (!HasSelection(selection))
        {
            return false;
        }
        Select(selection);
        return true;
    }

    public VideoTime GeneratorDuration(VideoTime time) => Math.Max(Frame, End > time ? End - time : 5);

    public void PlaceGraph(GraphAsset graph, Guid? trackId, VideoTime time, AssetTreeDrop data, EffectInstance? resolved = null)
    {
        var track = Sequence.Tracks.FirstOrDefault(t => t.Id == trackId);
        if (trackId.HasValue && (track is null || TimelineProperties.IsLocked(Sequence, track)))
        {
            return;
        }
        if (!graph.HasTimelineOutput)
        {
            return;
        }
        var instance = resolved ?? LayerEffectApplication.Create(document, graph);
        switch (graph.Kind)
        {
            case GraphKind.Vfx when data.ClipId is null:
            case GraphKind.Generator:
                var visual = track ?? NewTrack(Sequence, TrackKind.Standard, null);
                var duration = GeneratorDuration(time);
                var clip = graph.Kind == GraphKind.Vfx
                    ? new Clip(Guid.NewGuid(), graph.Name, ClipKind.Empty, time, duration)
                    {
                        Effects = [ComponentCatalog.Get(EffectRole.VisualEffect).Create(instance.Id, graph.Id)]
                    }
                    : new Clip(Guid.NewGuid(), graph.Name, ClipKind.Effect, time, duration) { Generator = instance };
                Commit(s =>
                {
                    if (track is null)
                    {
                        s = TimelineEdit.MoveTrack(TimelineProperties.AddTrack(s, visual), visual.Id, null, 0);
                    }
                    return TimelineEdit.Insert(s, visual.Id, clip, Ripple, Overwrite);
                });
                if (Sequence.Tracks.Any(t => t.Id == visual.Id && t.Clips.Contains(clip)))
                {
                    Select(new(visual.Id, clip.Id, instance.Id));
                }
                break;
            case GraphKind.Filter when track is not null && (track.Kind == TrackKind.Group && graph.Definition == null && !data.ClipId.HasValue ||
                track.Kind == TrackKind.Standard && track.Clips.Any(c => c.Id == data.ClipId && c.HasPicture)):
                var hostId = data.ClipId ?? track.Id;
                Commit(s => graph.Definition == null ? TimelineProperties.ChangeEffects(s, hostId, effects => [.. effects, instance]) :
                    LayerEffectApplication.Attach(document with { Sequence = s }, hostId, instance));
                if (!TimelineProperties.Instances(Sequence.Tracks.Single(item => item.Id == track.Id)).Contains(instance))
                {
                    return;
                }
                Reveal(track);
                Select(new(track.Id, data.ClipId, instance.Id));
                break;
            case GraphKind.Vfx or GraphKind.Script or GraphKind.Property or GraphKind.Shader
                when track is { Kind: TrackKind.Standard } && data.ClipId is { } host &&
                    track.Clips.Any(item => item.Id == host):
                var descriptor = ComponentCatalog.Get(ComponentCatalog.RoleFor(graph.Kind));
                var component = descriptor.Create(instance.Id, graph.Id);
                Commit(s => ClipComponents.Attach(s, host, component));
                if (HasSelection(new(track.Id, host, component.Id)))
                {
                    Select(new(track.Id, host, component.Id));
                }
                break;
            case GraphKind.Transition when track is { Kind: TrackKind.Standard } && data.Edge is { } role &&
                data.ClipId is { } target && track.Clips.Any(c => c.Id == target && c.HasPicture):
                Commit(s => ClipComponents.SetEdge(s, target, role, graph.Id));
                if (ClipComponents.GetClip(Sequence, target).Effects.SingleOrDefault(e => e.Role == role) is { } edge)
                {
                    Select(new(track.Id, target, edge.Id));
                }
                break;
            case GraphKind.Transition when track is { Kind: TrackKind.Standard } && data.LeftId is { } left &&
                data.RightId is { } right && track.Clips.Any(c => c.Id == left && c.HasPicture) &&
                track.Clips.Any(c => c.Id == right && c.HasPicture):
                var existing = track.Transitions.FirstOrDefault(t => t.LeftId == left && t.RightId == right);
                var shortest = track.Clips.Where(c => c.Id == left || c.Id == right).Min(c => c.Duration);
                var length = existing?.Duration ?? Math.Min(document.Defaults.TransitionSeconds, shortest / 2);
                Commit(s => TimelineEdit.SetTransition(s, left, right, length, instance, Ripple));
                if (Sequence.Tracks.FirstOrDefault(t => t.Id == track.Id)?.Transitions
                    .FirstOrDefault(t => t.Effect.Id == instance.Id) is { } placed)
                {
                    Select(new(track.Id, right, placed.Effect.Id, placed.Id));
                }
                break;
        }
    }

    private static Track NewTrack(TimelineSequence sequence, TrackKind kind, Guid? group) =>
        new(Guid.NewGuid(), $"{TrackName(kind)} {sequence.Tracks.Count(t => t.Kind == kind) + 1}", kind)
        {
            ParentId = group
        };

    public void AddTrack(TrackKind kind, Guid? parent = null)
    {
        var track = NewTrack(Sequence, kind, parent);
        if (parent.HasValue)
        {
            closedGroups.Remove(parent.Value);
        }
        Commit(s => TimelineProperties.AddTrack(s, track));
        if (Sequence.Tracks.Contains(track))
        {
            Select(new(track.Id));
        }
    }

    public void Reveal(Track track)
    {
        foreach (var item in Sequence.Hierarchy(track))
        {
            closedGroups.Remove(item.Id);
        }
        if (track.Kind != TrackKind.Group)
        {
            expanded.Add(track.Id);
        }
        Rebuild();
    }

    public void AddMarker(MarkerKind kind, VideoTime time)
    {
        var marker = new TimelineMarker(Guid.NewGuid(), $"{UiLanguage.Get("Marker" + kind)} {Sequence.Markers.Length + 1}",
            Math.Max(0, time), kind)
        {
            Duration = kind == MarkerKind.Region ? 1 : 0,
            Color = kind switch
            {
                MarkerKind.Chapter => 0xFFFFCA7E,
                MarkerKind.Region => 0xFF9FAEF5,
                _ => 0xFF73D8C1
            }
        };
        Commit(s => TimelineProperties.SetMarker(s, marker));
        if (Sequence.Markers.Contains(marker))
        {
            Select(new(MarkerId: marker.Id));
        }
    }

    public VideoTime SnapTime(VideoTime time, VideoTime tolerance, bool bypass, Guid? except = null) =>
        Math.Max(0, !Snap || bypass ? time : ClosestPoint(time, tolerance, except, 0) ?? time);

    internal VideoTime SnapComposition(VideoTime start, VideoTime duration, VideoTime alignment, VideoTime tolerance,
        bool bypass, Guid? except, out double? aligned)
    {
        start = Math.Max(0, start);
        aligned = null;
        if (!Snap || bypass)
        {
            return start;
        }
        var result = start;
        var distance = double.PositiveInfinity;
        double? point = null;
        void Consider(double offset, bool marker)
        {
            if (ClosestPoint(start + offset, tolerance, except, offset) is not { } target)
            {
                return;
            }
            var delta = Math.Abs(target - offset - start);
            if (delta + 1e-10 < distance)
            {
                result = target - offset;
                point = marker ? target : null;
                distance = delta;
            }
        }
        // Test the interior point first so equidistant edges do not displace it.
        Consider(alignment, true);
        Consider(0, false);
        Consider(duration, false);
        aligned = point;
        return result;
    }

    private VideoTime? ClosestPoint(VideoTime time, VideoTime tolerance, Guid? except, VideoTime minimum)
    {
        VideoTime? result = null;
        void Check(VideoTime value)
        {
            var delta = Math.Abs(time - value);
            if (value >= minimum && delta < tolerance)
            {
                tolerance = delta;
                result = value;
            }
        }
        Check(Now);
        var low = 0;
        var high = snapPoints.Length;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (snapPoints[mid].Time < time - tolerance)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }
        for (var i = low; i < snapPoints.Length && snapPoints[i].Time <= time + tolerance; i++)
        {
            var (point, id) = snapPoints[i];
            if (id != except && (!except.HasValue || !selectedClips.Contains(id)))
            {
                Check(point);
            }
        }
        return result;
    }

    public void Split(VideoTime time)
    {
        var targets = Sequence.Tracks.SelectMany(track => track.Clips
            .Where(clip => (selectedClips.Count > 0 ? selectedClips.Contains(clip.Id) : track.Id == Selection.TrackId)
                && clip.Start < time && clip.End > time)
            .Select(clip => (Track: track.Id, Clip: clip.Id))).ToArray();
        if (targets.Length == 0)
        {
            return;
        }
        var original = Sequence;
        Commit(snapshot =>
        {
            foreach (var target in targets)
            {
                snapshot = TimelineEdit.Split(snapshot, target.Clip, time);
            }
            return snapshot;
        });
        if (!ReferenceEquals(original, Sequence))
        {
            var ids = targets.Select(t => t.Track).ToHashSet();
            var more = false;
            foreach (var track in Sequence.Tracks.Where(t => ids.Contains(t.Id)))
            {
                var part = track.Clips.First(c => c.Start == time);
                Select(new(track.Id, part.Id), more);
                more = true;
            }
        }
    }

    public void Delete()
    {
        if (selectedKeys.Count > 0)
        {
            var before = Sequence;
            Commit(s => KeyframeBatch.Delete(s, selectedKeys.Select(key => key.Address), End));
            if (before != Sequence)
            {
                ClearSelection();
            }
            return;
        }
        var selection = Selection;
        var track = Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId);
        if (selection.MarkerId is { } marker)
        {
            Commit(s => TimelineProperties.RemoveMarker(s, marker));
        }
        else if (selection.Property is not null)
        {
            if (selection.KeyTime is { } time && Channel(selection) is { } row)
            {
                EditKey(row, time, null);
            }
            return;
        }
        else if (track?.Transitions.FirstOrDefault(t => t.Id == selection.TransitionId) is { } transition)
        {
            Commit(s => TimelineEdit.SetTransition(s, transition.LeftId, transition.RightId, 0, transition.Effect, Ripple));
        }
        else if (track is not null && selection.EffectId is { } effect &&
            !track.Clips.Any(c => c.Generator?.Id == effect))
        {
            Commit(s => ClipComponents.Remove(s, selection.ClipId ?? track.Id, effect, ComponentRules?.Invoke()));
        }
        else if (selectedClips.Count > 0)
        {
            Commit(s => TimelineEdit.Delete(s, selectedClips.ToArray(), Ripple));
        }
        else if (track is not null && selection.ClipId is null && selection.EffectId is null)
        {
            Commit(s => TimelineProperties.RemoveTrack(s, track.Id));
        }
        if (!HasSelection(selection))
        {
            Select(default);
        }
    }

    private Track[] ClipTracks()
    {
        var children = Sequence.Tracks.ToLookup(t => t.ParentId);
        var tracks = new List<Track>();
        void Visit(Guid? parent)
        {
            foreach (var track in children[parent])
            {
                if (track.Kind == TrackKind.Group)
                {
                    Visit(track.Id);
                }
                else
                {
                    tracks.Add(track);
                }
            }
        }
        Visit(null);
        return [.. tracks];
    }

    public void Copy()
    {
        if (selectedKeys.Count > 0)
        {
            CopySelectedKeys();
            return;
        }
        var sources = ClipTracks();
        var first = Array.FindIndex(sources, t => t.Clips.Any(c => selectedClips.Contains(c.Id)));
        var last = Array.FindLastIndex(sources, t => t.Clips.Any(c => selectedClips.Contains(c.Id)));
        if (first >= 0)
        {
            copiedKeys = [];
            var rows = sources[first..(last + 1)];
            copiedBoard = Sequence.Blackboard;
            copied = rows.Select(t => t.Clips.Where(c => selectedClips.Contains(c.Id)).ToArray()).ToArray();
            copiedTransitions = rows.SelectMany(t => t.Transitions)
                .Where(t => selectedClips.Contains(t.LeftId) && selectedClips.Contains(t.RightId)).ToArray();
        }
    }

    public void Paste() => Paste(false);

    public void Paste(bool linked) => PasteAt(pasteTrack, Now, linked);

    public void PasteAt(Guid? trackId, VideoTime time, bool linked = false)
    {
        if (copiedKeys.Length > 0)
        {
            PasteKeys(time);
            return;
        }
        var tracks = ClipTracks();
        var index = Array.FindIndex(tracks, t => t.Id == trackId);
        if (copied.Length == 0 || index < 0)
        {
            return;
        }
        CommitProject(project =>
        {
            if (index + copied.Length > tracks.Length)
            {
                throw new InvalidOperationException(UiLanguage.Get("SequenceFewTracks"));
            }
            var rows = copied.Select((clips, offset) => (tracks[index + offset].Id, clips));
            var sequence = TimelineEdit.Paste(project.Sequence, rows, copiedTransitions, time, out var ids,
                Ripple, Overwrite, copiedBoard);
            var updated = project with { Sequence = sequence };
            if (!linked)
            {
                return CompositionGraph.CloneAssets(updated, ids);
            }
            CompositionGraph.Validate(updated);
            var sources = ProjectReferences.Sequences(updated).SelectMany(timeline => timeline.Tracks
                .SelectMany(track => track.Clips.Select(clip => (Clip: clip, Sequence: timeline, Track: track))))
                .ToDictionary(item => item.Clip.Id);
            var originals = copied.SelectMany(clips => clips).ToArray();
            for (var i = 0; i < ids.Length; i++)
            {
                var original = originals[i];
                if (!sources.TryGetValue(original.Id, out var source))
                {
                    throw new InvalidOperationException(UiLanguage.Get("SequenceMissingClip"));
                }
                if (original.Kind == ClipKind.Composition || !original.HasPicture)
                {
                    continue;
                }
                if (TimelineProperties.IsLocked(source.Sequence, source.Track))
                {
                    throw new InvalidOperationException(UiLanguage.Get("SequenceTrackLocked"));
                }
                foreach (var kind in Enum.GetValues<ClipLinkKind>())
                {
                    updated = ClipLinks.Connect(updated, ids[i], original.Id, kind, keepCopiedDrivers: true);
                }
            }
            return updated;
        });
    }

    public void Move(Clip clip, Guid source, Guid target, VideoTime time)
    {
        var original = Sequence;
        Commit(snapshot => MoveSelection(snapshot, clip, source, target, time));
        if (!ReferenceEquals(original, Sequence))
        {
            if (selectedClips.Count <= 1)
            {
                Select(new(target, clip.Id));
                return;
            }
            ActivateSelection(new(target, clip.Id));
        }
    }

    public TimelineSequence MoveSelection(TimelineSequence snapshot, Clip clip, Guid source, Guid target, VideoTime time)
    {
        if (selectedClips.Count <= 1)
        {
            return TimelineEdit.Move(snapshot, clip.Id, target, time, Ripple, Overwrite);
        }
        var tracks = ClipTracks();
        var from = Array.FindIndex(tracks, t => t.Id == source);
        var to = Array.FindIndex(tracks, t => t.Id == target);
        if (from < 0 || to < 0)
        {
            throw new InvalidOperationException(UiLanguage.Get("SequenceFewTracks"));
        }
        var destinations = new Dictionary<Guid, Guid>();
        for (var i = 0; i < tracks.Length; i++)
        {
            foreach (var selected in tracks[i].Clips.Where(c => selectedClips.Contains(c.Id)))
            {
                var destination = i + to - from;
                if (destination < 0 || destination >= tracks.Length)
                {
                    throw new InvalidOperationException(UiLanguage.Get("SequenceFewTracks"));
                }
                destinations.Add(selected.Id, tracks[destination].Id);
            }
        }
        return TimelineEdit.Move(snapshot, destinations, time - clip.Start, Ripple, Overwrite);
    }

    public TimelineRow? Channel(TimelineSelection selection) =>
        rows.FirstOrDefault(r => r.Selection == (selection with { KeyTime = null }) && r.Property is not null);

    public double ChannelValue(TimelineRow row)
    {
        if (row.Input?.Value is { Count: 1 } initial)
        {
            return initial.Scalar;
        }
        if (row.Effect is { } effect)
        {
            if (!TryGraphInput(effect, row.Property, out _))
            {
                return effect.Parameters.GetValueOrDefault(row.Property!, row.DefaultValue);
            }
            var port = Graph(effect.GraphId) is { } asset ? Parameters(asset).FirstOrDefault(p => p.Id == row.Property) : null;
            return effect.Parameters.GetValueOrDefault(row.Property!, port?.DefaultValue ?? 0);
        }
        if (row.Property == nameof(Clip.Volume))
        {
            return row.Clip?.Volume ?? row.Track.Volume;
        }
        if (row.Clip is { } clip && LayerChannels.Supports(row.Property!))
        {
            return RigValue(clip, row.Property!)?.Scalar ?? LayerChannels.Value(clip, row.Property!);
        }
        return TransformChannels.Value(row.Clip?.Transform ?? row.Track.Transform, row.Property!);
    }

    public void AddKey(TimelineRow row, VideoTime time)
    {
        var local = Math.Clamp(time - row.Start, 0, row.Duration(End));
        var old = row.Curve?.KeyAt(local);
        if (old is not null)
        {
            Select(row.Selection with { KeyTime = old.Time });
            return;
        }
        if (VectorChannel(row) is { } vector)
        {
            SetVectorKey(row, local, row.Curve?.EvaluateValue(local) ?? vector);
            return;
        }
        EditKey(row, local, new(local, row.Curve?.Evaluate(local) ?? ChannelValue(row)));
    }

    public void EditKey(TimelineRow row, VideoTime oldTime, Keyframe? next)
    {
        var before = Sequence;
        if (row.Curve?.KeyAt(oldTime) == next)
        {
            return;
        }
        AnimationCurve[] Change(AnimationCurve[] curves) =>
            TimelineProperties.SetKey(curves, row.Property!, oldTime, next);
        Commit(s => row.Effect is { } effect
            ? TimelineProperties.ChangeEffect(s, effect.Id, e => e with { Curves = Change(e.Curves) })
            : row.Clip is { } clip
                ? TimelineProperties.ChangeClip(s, clip.Id, c => c with { Curves = Change(c.Curves) })
                : TimelineProperties.ChangeTrack(s, row.Track.Id, t => t with { Curves = Change(t.Curves) }));
        if (!previewingField && before != Sequence)
        {
            Select(row.Selection with { KeyTime = next?.Time });
        }
    }
}
