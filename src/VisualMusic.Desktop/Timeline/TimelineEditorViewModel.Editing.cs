using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Timeline;

namespace VisualMusic.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private Transition[] copiedTransitions = [];

    public static TrackKind TrackType(AssetKind kind) => kind switch
    {
        AssetKind.Audio => TrackKind.Audio,
        AssetKind.Midi => TrackKind.Midi,
        _ => TrackKind.Visual
    };

    public static string TrackName(TrackKind kind) => UiLanguage.Get("Sequence" + kind);

    public bool AcceptsMedia(Guid? target, AssetKind kind) => target is null ||
        Sequence.Tracks.Any(t => t.Id == target && t.Kind == TrackType(kind) && !TimelineProperties.IsLocked(Sequence, t));

    public ProjectDocument PlaceMedia(ProjectDocument source, Guid? target, double time,
        IReadOnlyList<(ProjectAsset Asset, double Duration)> items)
    {
        var next = source.Sequence;
        var master = source.MasterId;
        var destinations = new Dictionary<TrackKind, (Guid Id, double Time)>();
        foreach (var (asset, duration) in items)
        {
            var kind = TrackType(asset.Kind);
            if (!destinations.TryGetValue(kind, out var destination))
            {
                if (target is { } id)
                {
                    destination = (id, time);
                }
                else
                {
                    var track = NewTrack(next, kind, null);
                    if (kind == TrackKind.Audio && master.HasValue && master != asset.Id)
                    {
                        track = track with { Muted = true };
                    }
                    next = TimelineProperties.AddTrack(next, track);
                    destination = (track.Id, time);
                }
            }
            var clipKind = asset.Kind switch
            {
                AssetKind.Audio => ClipKind.Audio,
                AssetKind.Midi => ClipKind.Midi,
                AssetKind.Video => ClipKind.Video,
                _ => ClipKind.Image
            };
            var clip = new Clip(Guid.NewGuid(), asset.Name, clipKind, destination.Time, duration)
            {
                AssetId = asset.Id, SourceDuration = asset.Kind == AssetKind.Image ? null : duration
            };
            next = TimelineEdit.Insert(next, destination.Id, clip, Ripple);
            if (kind == TrackKind.Audio)
            {
                master ??= asset.Id;
            }
            destinations[kind] = (destination.Id, clip.End);
        }
        return source with { Sequence = next, MasterId = master };
    }

    public void PlaceGraph(GraphAsset graph, Guid? trackId, double time, AssetTreeDrop data)
    {
        var track = Sequence.Tracks.FirstOrDefault(t => t.Id == trackId);
        if (trackId.HasValue && (track is null || TimelineProperties.IsLocked(Sequence, track)))
        {
            return;
        }
        var instance = new EffectInstance(Guid.NewGuid(), graph.Id);
        switch (graph.Kind)
        {
            case GraphKind.Generator:
                var visual = track ?? NewTrack(Sequence, TrackKind.Visual, null);
                var duration = Math.Max(Frame, End > time ? End - time : 5);
                var clip = new Clip(Guid.NewGuid(), graph.Name, ClipKind.Effect, time, duration) { Generator = instance };
                Commit(s =>
                {
                    if (track is null)
                    {
                        s = TimelineEdit.MoveTrack(TimelineProperties.AddTrack(s, visual), visual.Id, null, 0);
                    }
                    return TimelineEdit.Insert(s, visual.Id, clip, Ripple);
                });
                if (Sequence.Tracks.Any(t => t.Id == visual.Id && t.Clips.Contains(clip)))
                {
                    Select(new(visual.Id, clip.Id, instance.Id));
                }
                break;
            case GraphKind.Filter when track is not null && (track.Kind == TrackKind.Group && !data.ClipId.HasValue ||
                track.Kind == TrackKind.Visual && track.Clips.Any(c => c.Id == data.ClipId)):
                var hostId = data.ClipId ?? track.Id;
                Commit(s => TimelineProperties.ChangeEffects(s, hostId, effects => [.. effects, instance]));
                Reveal(track);
                Select(new(track.Id, data.ClipId, instance.Id));
                break;
            case GraphKind.Transition when track is { Kind: TrackKind.Visual } && data.LeftId is { } left &&
                data.RightId is { } right && track.Clips.Any(c => c.Id == left) && track.Clips.Any(c => c.Id == right):
                var existing = track.Transitions.FirstOrDefault(t => t.LeftId == left && t.RightId == right);
                var shortest = track.Clips.Where(c => c.Id == left || c.Id == right).Min(c => c.Duration);
                var length = existing?.Duration ?? Math.Min(1, shortest / 2);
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

    public void AddMarker(MarkerKind kind, double time)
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

    public double SnapTime(double time, double tolerance, bool bypass, Guid? except = null)
    {
        if (!Snap || bypass)
        {
            return Math.Max(0, time);
        }
        var result = time;
        void Check(double value)
        {
            var delta = Math.Abs(time - value);
            if (delta < tolerance)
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
        return Math.Max(0, result);
    }

    public void Delete()
    {
        var selection = Selection;
        var track = Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId);
        if (selection.MarkerId is { } marker)
        {
            Commit(s => s.Tracks.SelectMany(TimelineProperties.Instances).Any(e => e.Bindings.ContainsValue(marker))
                ? throw new InvalidOperationException(UiLanguage.Translate("标记正被特效引用"))
                : s with { Markers = s.Markers.Where(m => m.Id != marker).ToArray() });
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
            Commit(s => TimelineProperties.ChangeEffects(s, selection.ClipId ?? track.Id,
                effects => effects.Where(e => e.Id != effect).ToArray()));
        }
        else if (selectedClips.Count > 0)
        {
            Commit(s => TimelineEdit.Delete(s, selectedClips.ToArray(), Ripple));
        }
        else if (track is not null)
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
        var sources = ClipTracks();
        var first = Array.FindIndex(sources, t => t.Clips.Any(c => selectedClips.Contains(c.Id)));
        var last = Array.FindLastIndex(sources, t => t.Clips.Any(c => selectedClips.Contains(c.Id)));
        if (first >= 0)
        {
            var rows = sources[first..(last + 1)];
            copied = rows.Select(t => t.Clips.Where(c => selectedClips.Contains(c.Id)).ToArray()).ToArray();
            copiedTransitions = rows.SelectMany(t => t.Transitions)
                .Where(t => selectedClips.Contains(t.LeftId) && selectedClips.Contains(t.RightId)).ToArray();
        }
    }

    public void Paste()
    {
        var tracks = ClipTracks();
        var index = Array.FindIndex(tracks, t => t.Id == Selection.TrackId);
        if (copied.Length == 0 || index < 0)
        {
            return;
        }
        Commit(snapshot =>
        {
            if (index + copied.Length > tracks.Length)
            {
                throw new InvalidOperationException(UiLanguage.Translate("目标轨道数量不足"));
            }
            var rows = copied.Select((clips, offset) => (tracks[index + offset].Id, clips));
            return TimelineEdit.Paste(snapshot, rows, copiedTransitions, pasteAt ?? Now, Ripple);
        });
    }

    public void Move(Clip clip, Guid source, Guid target, double time)
    {
        if (selectedClips.Count <= 1)
        {
            Commit(s => TimelineEdit.Move(s, clip.Id, target, time, Ripple));
            if (Sequence.Tracks.Any(t => t.Id == target && t.Clips.Any(c => c.Id == clip.Id)))
            {
                Select(new(target, clip.Id));
            }
            return;
        }
        var tracks = ClipTracks();
        var from = Array.FindIndex(tracks, t => t.Id == source);
        var to = Array.FindIndex(tracks, t => t.Id == target);
        if (from < 0 || to < 0)
        {
            return;
        }
        var original = Sequence;
        Commit(snapshot =>
        {
            var destinations = new Dictionary<Guid, Guid>();
            for (var i = 0; i < tracks.Length; i++)
            {
                foreach (var selected in tracks[i].Clips.Where(c => selectedClips.Contains(c.Id)))
                {
                    var destination = i + to - from;
                    if (destination < 0 || destination >= tracks.Length)
                    {
                        throw new InvalidOperationException(UiLanguage.Translate("目标轨道数量不足"));
                    }
                    destinations.Add(selected.Id, tracks[destination].Id);
                }
            }
            return TimelineEdit.Move(snapshot, destinations, time - clip.Start, Ripple);
        });
        if (!ReferenceEquals(original, Sequence))
        {
            pasteAt = null;
            Selection = new(target, clip.Id);
            SelectionChanged?.Invoke();
        }
    }

    public TimelineRow? Channel(TimelineSelection selection) =>
        rows.FirstOrDefault(r => r.Selection == (selection with { KeyTime = null }) && r.Property is not null);

    public double ChannelValue(TimelineRow row)
    {
        if (row.Effect is { } effect)
        {
            var port = Graph(effect.GraphId) is { } asset ? Parameters(asset).FirstOrDefault(p => p.Id == row.Property) : null;
            return effect.Parameters.GetValueOrDefault(row.Property!, port?.DefaultValue ?? 0);
        }
        if (row.Property == nameof(Clip.Volume))
        {
            return row.Clip?.Volume ?? row.Track.Volume;
        }
        return TransformChannels.Value(row.Clip?.Transform ?? row.Track.Transform, row.Property!);
    }

    public void AddKey(TimelineRow row, double time)
    {
        var local = Math.Clamp(time - row.Start, 0, row.Duration(End));
        var old = row.Curve?.Keys.FirstOrDefault(k => Math.Abs(k.Time - local) < 1e-7);
        if (old is not null)
        {
            Select(row.Selection with { KeyTime = old.Time });
            return;
        }
        EditKey(row, local, new(local, row.Curve?.Evaluate(local) ?? ChannelValue(row)));
    }

    public void EditKey(TimelineRow row, double oldTime, Keyframe? next)
    {
        AnimationCurve[] Change(AnimationCurve[] curves) =>
            TimelineProperties.SetKey(curves, row.Property!, oldTime, next);
        Commit(s => row.Effect is { } effect
            ? TimelineProperties.ChangeEffect(s, effect.Id, e => e with { Curves = Change(e.Curves) })
            : row.Clip is { } clip
                ? TimelineProperties.ChangeClip(s, clip.Id, c => c with { Curves = Change(c.Curves) })
                : TimelineProperties.ChangeTrack(s, row.Track.Id, t => t with { Curves = Change(t.Curves) }));
        Select(row.Selection with { KeyTime = next?.Time });
    }
}
