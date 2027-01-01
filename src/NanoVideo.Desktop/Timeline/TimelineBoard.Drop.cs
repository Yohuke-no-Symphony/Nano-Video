using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    private SourceSelection? sourceDrop;
    private double? compositionDropDuration;
    private double? alignmentGuide;
    private double? alignmentOffset;
    private string? resourceDropHint;

    private (Clip Left, Clip Right)? CutAt(Track track, double time)
    {
        var clips = track.Clips;
        var tolerance = 4 * Units;
        for (var i = FirstEndingAtOrAfter(clips, time - tolerance) + 1; i < clips.Length; i++)
        {
            var a = clips[i - 1];
            var b = clips[i];
            if (b.Start > time + tolerance)
            {
                break;
            }
            if (a.End >= b.Start - 1e-8)
            {
                return (a, b);
            }
        }
        return null;
    }

    private AssetTreeDrop? ResolveDrop(DragEventArgs e)
    {
        if (e.DataTransfer.Contains(TimelineObjectDrag.Format))
        {
            return null;
        }
        var p = e.GetPosition(this);
        hover = Row(p);
        var track = hover?.Track;
        var time = At(p);
        sourceDrop = null;
        alignmentGuide = alignmentOffset = compositionDropDuration = null;
        resourceDropHint = null;
        componentTarget = null;
        var rows = AssetTreeView.DraggedRows(e);
        if (!e.DataTransfer.Contains(SourceDrag.Format) && rows.Any(row => editor.IsCurrentAsset?.Invoke(row) == false))
        {
            return null;
        }
        if (rows is [{ Script: true, Missing: false } script])
        {
            guide = null;
            return ResolveComponentDrop(script, p, time);
        }
        guide = editor.SnapTime(time, 7 * Units, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        bool CanInsert(double duration) => track is null || editor.Overwrite || editor.Ripple ||
            !Overlaps(track, guide.Value, duration);
        if (hover?.Locked == true || p.X < HeaderWidth)
        {
            return null;
        }
        if (e.DataTransfer.TryGetValue(SourceDrag.Format) is { } source)
        {
            if (rows is not [{ Missing: false, Asset: { } asset }] ||
                !editor.Document.Assets.Any(current => ReferenceEquals(current, asset)) || !editor.AcceptsMedia(track?.Id, asset.Kind) ||
                !source.Accepts(asset, editor.SourceDuration(asset.Id)))
            {
                return null;
            }
            sourceDrop = source;
            return track is null || !Overlaps(track, guide.Value, source.Duration)
                ? new([asset], null, [], Source: source) : null;
        }
        if (rows.Length > 1 || rows is [{ Asset: not null }])
        {
            if (rows.Any(item => item.Missing || item.Asset is null || !editor.AcceptsMedia(track?.Id, item.Asset.Kind) ||
                !editor.Document.Assets.Contains(item.Asset)))
            {
                return null;
            }
            var media = rows.Select(item => item.Asset!).ToArray();
            var duration = media.Sum(asset => asset.Kind == AssetKind.Image ? editor.Document.Defaults.ImageSeconds : editor.SourceDuration(asset.Id) ?? 1e-6);
            return CanInsert(duration) ? new(media, null, []) : null;
        }
        var row = rows.SingleOrDefault();
        if (row is { Missing: false, Type: "Material" or "TextStyle" or "Font" } && track?.Kind == TrackKind.Standard)
        {
            var hit = hover?.Clip ?? ClipAt(track, time);
            if (hit is null || (row.Type == "Material" ? !hit.HasPicture : hit.Kind != ClipKind.Text) ||
                editor.CanApplyResource?.Invoke(row) == false)
            {
                return null;
            }
            resourceDropHint = row.Type == "TextStyle" ? UiLanguage.Get("InspectorLinkStyle") : null;
            return new(null, null, [], hit.Id, ResourceId: row.Id);
        }
        if (row is { Timeline: true })
        {
            if (row.ActiveTimeline || track?.Kind == TrackKind.Group ||
                editor.Document.Timelines.FirstOrDefault(t => t.Id == row.Id) is not { } composition)
            {
                return null;
            }
            try
            {
                var duration = editor.CompositionDuration(composition);
                compositionDropDuration = duration;
                if (editor.AlignmentPoint(composition) is { } alignment)
                {
                    alignmentOffset = alignment.Offset;
                    guide = editor.SnapComposition(time, duration, alignment.Offset, 7 * Units,
                        e.KeyModifiers.HasFlag(KeyModifiers.Alt), null, out alignmentGuide);
                }
                return duration > 0 && CanInsert(duration) ? new(null, null, [], CompositionId: row.Id) : null;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
        if (row is { IsEffectGraph: true } or { PresetId: not null })
        {
            var graph = editor.Graph(row.PresetId ?? row.Id);
            if (graph is null)
            {
                return null;
            }
            var candidate = track?.Kind == TrackKind.Standard ? hover?.Clip ?? ClipAt(track, time) : null;
            if (graph.Kind is GraphKind.Property or GraphKind.Vfx or GraphKind.Shader or GraphKind.Script &&
                candidate is not null)
            {
                return new(null, graph.Id, [], candidate.Id);
            }
            if ((graph.Kind == GraphKind.Generator || graph.Kind == GraphKind.Vfx && candidate is null) &&
                track?.Kind is null or TrackKind.Standard &&
                CanInsert(editor.GeneratorDuration(guide.Value)))
            {
                return new(null, graph.Id, []);
            }
            if (graph.Kind == GraphKind.Filter && graph.Definition == null && track?.Kind == TrackKind.Group)
            {
                return new(null, graph.Id, []);
            }
            if (track?.Kind != TrackKind.Standard)
            {
                return null;
            }
            if (graph.Kind == GraphKind.Filter && (hover?.Clip ?? ClipAt(track, time)) is { HasPicture: true } clip)
            {
                return new(null, graph.Id, [], clip.Id);
            }
            if (graph.Kind == GraphKind.Transition && CutAt(track, time) is { Left.HasPicture: true, Right.HasPicture: true } pair)
            {
                guide = pair.Right.Start;
                resourceDropHint = UiLanguage.Get("GraphTransition");
                return new(null, graph.Id, [], LeftId: pair.Left.Id, RightId: pair.Right.Id);
            }
            if (graph.Kind == GraphKind.Transition && candidate is { HasPicture: true } edge &&
                ClipComponents.EdgeAt(edge, time, 18 * Units) is { } role)
            {
                guide = role == EffectRole.Entrance ? edge.Start : edge.End;
                resourceDropHint = UiLanguage.Get(ComponentCatalog.Get(role).LabelId);
                return new(null, graph.Id, [], edge.Id, Edge: role);
            }
            return null;
        }
        var paths = AssetTreeView.DroppedPaths(e);
        try
        {
            var kinds = paths.Select(AssetCatalog.CandidateKind).ToArray();
            var minimum = kinds.Sum(kind => kind == AssetKind.Image ? editor.Document.Defaults.ImageSeconds : 1e-6);
            return kinds.Length != 0 && kinds.All(kind => editor.AcceptsMedia(track?.Id, kind)) && CanInsert(minimum)
                ? new(null, null, paths) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private void DragOver(object? sender, DragEventArgs e)
    {
        invalid = ResolveDrop(e) is null;
        e.DragEffects = invalid ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
        InvalidateVisual();
    }

    private void Drop(object? sender, DragEventArgs e)
    {
        var data = ResolveDrop(e);
        var track = hover?.Track.Id;
        var time = guide ?? 0;
        Reset();
        e.Handled = true;
        e.DragEffects = data is null ? DragDropEffects.None : DragDropEffects.Copy;
        if (data is not null)
        {
            editor.Drop(track, time, data);
        }
    }

    internal MenuFlyout CreateContextMenu(TimelineRow row, Clip? clip, double time)
    {
        var track = row.Track;
        var menu = new MenuFlyout();
        void Item(string icon, string label, Action action, bool allowed = true) =>
            menu.Items.Add(WorkbenchMenu.Item(icon, UiLanguage.Get(label), action, allowed));

        void PasteItems()
        {
            Item("Paste", "SequencePasteHere", () => editor.PasteAt(track.Id, time), !row.Locked);
            Item("Link", "SequencePasteLinked", () => editor.PasteAt(track.Id, time, true), !row.Locked);
        }

        void FollowItem() => Item(editor.FollowingSelection ? "Check" : "Waveform",
            "BeatFollowMark", editor.ToggleFollow, !row.Locked && editor.CanToggleFollow);

        if (!row.IsTrack)
        {
            if (row.Property is not null)
            {
                var key = row.Curve?.Keys.FirstOrDefault(k => Math.Abs(k.Time + row.Start - time) <= Units * 6);
                var selection = row.Selection with { KeyTime = key?.Time };
                if (!editor.SelectedKeys.Contains(selection))
                {
                    editor.Select(selection);
                }
                Item("Keyframe", "SequenceAddKey", () => editor.AddKey(row, time), !row.Locked);
                if (key is not null)
                {
                    FollowItem();
                    Item("Copy", "StringTextFlyoutCopyText", editor.Copy);
                    Item("Trash", "SequenceDeleteKey", editor.Delete, !row.Locked);
                }
                if (editor.HasCopiedKeys)
                {
                    Item("Paste", "SequencePasteHere", () => editor.PasteAt(track.Id, time), !row.Locked);
                }
            }
            else
            {
                editor.Select(row.Selection);
                Item("Expand", "SequenceExpand", () => editor.ToggleChannels(row), row.CanExpand);
                if (row.Effect is { } effect)
                {
                    if (editor.Document.Graphs.Any(g => g.Id == effect.GraphId))
                    {
                        Item("Graph", "SequenceEditEffect", () => editor.Open(effect.GraphId));
                    }
                    if (row.Clip?.Generator?.Id != effect.Id)
                    {
                        menu.Items.Add(new Separator());
                        Item("Remove", "SequenceRemoveEffect", editor.Delete, !row.Locked);
                    }
                }
            }
        }
        else if (clip is null)
        {
            editor.Select(new(track.Id));
            Item("Edit", "SequenceRename", () => editor.Rename(track.Id), !row.Locked);
            Item(track.Locked ? "Unlock" : "Lock", track.Locked ? "SequenceUnlock" : "SequenceLock",
                () => editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Locked = !t.Locked })));
            if (track.Kind == TrackKind.Standard)
            {
                Item("Link", track.SyncLock ? "SequenceSyncOff" : "SequenceSyncOn",
                    () => editor.ToggleSyncLock(track.Id), !row.Locked);
            }
            Item("FilterTrack", "SequenceFilter", () => editor.Filter(track.Id));
            if (editor.CanExtractTrack(track))
            {
                Item("Timeline", "CompositionExtract", () => editor.ExtractComposition(track.Id, []), !row.Locked);
            }
            if (editor.CanShowAudio(track))
            {
                var audio = WorkbenchMenu.Item("Waveform", UiLanguage.Get("TimelineAudioDisplay"));
                AddAudioItems(audio.Items, track.Id);
                menu.Items.Add(audio);
            }
            menu.Items.Add(new Separator());
            if (track.Kind == TrackKind.Group)
            {
                foreach (var kind in Enum.GetValues<TrackKind>())
                {
                    menu.Items.Add(TimelinePanel.NewTrackItem(editor, kind, track.Id, !row.Locked));
                }
                Item("ClipTransform", "SequenceAddTransform", () => editor.AddTransform(track.Id), !row.Locked);
            }
            else
            {
                Item("Layers", "LayerAdjustment", () => editor.InsertLayer(ClipKind.Adjustment, track.Id, time), !row.Locked);
                Item("Layers", "LayerEmpty", () => editor.InsertLayer(ClipKind.Empty, track.Id, time), !row.Locked);
                Item("TextLayer", "NewTextLayer", () => editor.InsertLayer(ClipKind.Text, track.Id, time), !row.Locked);
                Item("ShapeLayer", "NewShapeLayer", () => editor.InsertLayer(ClipKind.Shape, track.Id, time), !row.Locked);
                menu.Items.Add(new Separator());
                PasteItems();
            }
            menu.Items.Add(new Separator());
            Item("Trash", "SequenceDeleteTrack", editor.Delete, !row.Locked && track.Clips.Length == 0 &&
                track.Effects.Length == 0 && !editor.Sequence.Tracks.Any(t => t.ParentId == track.Id));
        }
        else
        {
            if (!editor.SelectedClips.Contains(clip.Id) || editor.Selection.EffectId.HasValue)
            {
                editor.Select(new(track.Id, clip.Id));
            }
            Item("Copy", "StringTextFlyoutCopyText", editor.Copy);
            PasteItems();
            var selected = editor.SelectedClips.ToArray();
            if (clip.Kind == ClipKind.Composition && selected.Length == 1)
            {
                Item("Copy", "CompositionDetach", () => editor.DetachComposition(clip.Id), !row.Locked);
            }
            if (clip.Kind != ClipKind.Midi || selected.Length > 1)
            {
                Item("Timeline", "CompositionExtract", () => editor.ExtractComposition(track.Id, selected), !row.Locked);
            }
            menu.Items.Add(new Separator());
            Item("Split", "SequenceSplit", () => editor.Split(time), !row.Locked && time > clip.Start && time < clip.End);
            if (clip.Kind == ClipKind.Video && clip.HasSound)
            {
                Item("Audio", "SequenceExtract", () => editor.Extract(clip.Id), !row.Locked);
            }
            if (clip.Kind == ClipKind.Audio && clip.AssetId.HasValue)
            {
                Item("Audio", "ReplaceMusic", () => editor.ReplaceMusic(clip.Id), !row.Locked);
            }
            FollowItem();
            if (clip.HasPicture)
            {
                Item("Effect", "LayerEffectExtract", () => editor.ExtractLayerEffect(clip.Id), !row.Locked &&
                    selected.Length == 1 && TimelineEditorViewModel.CanExtractLayerEffect(clip));
                Item("ClipTransform", "SequenceAddTransform", () => editor.AddTransform(clip.Id), !row.Locked);
                if (CutAt(track, time) is { Left.HasPicture: true, Right.HasPicture: true } pair)
                {
                    menu.Items.Add(new Separator());
                    foreach (var group in TransitionPresets.ByCategory)
                    {
                        var category = WorkbenchMenu.Item("Presets", UiLanguage.Get(group.Key), enabled: !row.Locked);
                        foreach (var graph in group)
                        {
                            var title = UiLanguage.Get(TransitionPresets.NameId(graph)!);
                            category.Items.Add(WorkbenchMenu.Item("Transition", title, () =>
                                editor.PlaceGraph(graph, track.Id, time,
                                    new(null, graph.Id, [], LeftId: pair.Left.Id, RightId: pair.Right.Id))));
                        }
                        menu.Items.Add(category);
                    }
                }
            }
            menu.Items.Add(new Separator());
            Item("Trash", "SequenceDeleteClip", editor.Delete, !row.Locked);
        }
        return menu;
    }
}
