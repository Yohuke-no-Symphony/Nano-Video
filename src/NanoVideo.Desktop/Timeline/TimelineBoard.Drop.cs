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
        var p = e.GetPosition(this);
        hover = Row(p);
        var track = hover?.Track;
        var time = At(p);
        guide = editor.SnapTime(time, 7 * Units, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        bool CanInsert(double duration) => track is null || editor.Overwrite || editor.Ripple ||
            !Overlaps(track, guide.Value, duration);
        if (hover?.Locked == true || p.X < HEADER)
        {
            return null;
        }
        var row = e.DataTransfer.TryGetValue(AssetTreeView.RowFormat);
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
                return duration > 0 && CanInsert(duration) ? new(null, null, [], CompositionId: row.Id) : null;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
        if (row?.Asset is { } asset)
        {
            var duration = asset.Kind == AssetKind.Image ? 5 : editor.SourceDuration(asset.Id) ?? 1e-6;
            return !row.Missing && editor.Document.Assets.Any(a => a.Id == asset.Id) &&
                editor.AcceptsMedia(track?.Id, asset.Kind) && CanInsert(duration)
                ? new(asset, null, []) : null;
        }
        if (row is { IsEffectGraph: true } or { PresetId: not null })
        {
            var graph = editor.Graph(row.PresetId ?? row.Id);
            if (graph is null)
            {
                return null;
            }
            if (graph.Kind == GraphKind.Generator && track?.Kind is null or TrackKind.Standard &&
                CanInsert(editor.GeneratorDuration(guide.Value)))
            {
                return new(null, graph.Id, []);
            }
            if (graph.Kind == GraphKind.Filter && track?.Kind == TrackKind.Group)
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
                return new(null, graph.Id, [], LeftId: pair.Left.Id, RightId: pair.Right.Id);
            }
            return null;
        }
        var paths = AssetTreeView.DroppedPaths(e);
        try
        {
            var kinds = paths.Select(AssetCatalog.Classify).ToArray();
            var minimum = kinds.Sum(kind => kind == AssetKind.Image ? 5 : 1e-6);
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

    private void Context(TimelineRow row, Clip? clip, double time)
    {
        var track = row.Track;
        var menu = new MenuFlyout();
        void Item(string title, Action action, bool allowed = true)
        {
            var item = new MenuItem { Header = title, IsEnabled = allowed };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (!row.IsTrack)
        {
            if (row.Property is not null)
            {
                var key = row.Curve?.Keys.FirstOrDefault(k => Math.Abs(k.Time + row.Start - time) <= Units * 6);
                editor.Select(row.Selection with { KeyTime = key?.Time });
                Item(UiLanguage.Get("SequenceAddKey"), () => editor.AddKey(row, time), !row.Locked);
                if (key is not null)
                {
                    Item(UiLanguage.Get("SequenceDeleteKey"), () => editor.EditKey(row, key.Time, null), !row.Locked);
                }
            }
            else
            {
                editor.Select(row.Selection);
                Item(UiLanguage.Get("SequenceExpand"), () => editor.ToggleChannels(row), row.CanExpand);
                if (row.Effect is { } effect)
                {
                    if (editor.Document.Graphs.Any(g => g.Id == effect.GraphId))
                    {
                        Item(UiLanguage.Get("SequenceEditEffect"), () => editor.Open(effect.GraphId));
                    }
                    if (row.Clip?.Generator?.Id != effect.Id)
                    {
                        Item(UiLanguage.Get("SequenceRemoveEffect"), editor.Delete, !row.Locked);
                    }
                }
            }
        }
        else if (clip is null)
        {
            editor.Select(new(track.Id), time: time);
            Item(UiLanguage.Get("SequenceRename"), () => editor.Rename(track.Id), !row.Locked);
            Item(UiLanguage.Get(track.Locked ? "SequenceUnlock" : "SequenceLock"),
                () => editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Locked = !t.Locked })));
            Item(UiLanguage.Get("SequenceFilter"), () => editor.Filter(track.Id));
            if (track.Kind == TrackKind.Group)
            {
                foreach (var kind in Enum.GetValues<TrackKind>())
                {
                    Item("＋ " + TimelineEditorViewModel.TrackName(kind), () => editor.AddTrack(kind, track.Id), !row.Locked);
                }
                Item(UiLanguage.Get("SequenceAddTransform"), () => editor.AddTransform(track.Id), !row.Locked);
            }
            else
            {
                Item(UiLanguage.Get("NewTextLayer"), () => editor.InsertLayer(ClipKind.Text, track.Id, time), !row.Locked);
                Item(UiLanguage.Get("NewShapeLayer"), () => editor.InsertLayer(ClipKind.Shape, track.Id, time), !row.Locked);
                Item(UiLanguage.Get("StringTextFlyoutPasteText"), editor.Paste, !row.Locked);
                Item(UiLanguage.Get("SequencePasteLinked"), () => editor.Paste(true), !row.Locked);
            }
            Item(UiLanguage.Get("SequenceDeleteTrack"), editor.Delete, !row.Locked && track.Clips.Length == 0 && track.Effects.Length == 0 &&
                !editor.Sequence.Tracks.Any(t => t.ParentId == track.Id));
        }
        else
        {
            if (!editor.SelectedClips.Contains(clip.Id) || editor.Selection.EffectId.HasValue)
            {
                editor.Select(new(track.Id, clip.Id), time: time);
            }
            Item(UiLanguage.Get("StringTextFlyoutCopyText"), editor.Copy);
            Item(UiLanguage.Get("StringTextFlyoutPasteText"), editor.Paste, !row.Locked);
            Item(UiLanguage.Get("SequencePasteLinked"), () => editor.Paste(true), !row.Locked);
            Item(UiLanguage.Get("SequenceSplit"), () => editor.Split(time), !row.Locked && time > clip.Start && time < clip.End);
            Item(UiLanguage.Get("SequenceDeleteClip"), editor.Delete, !row.Locked);
            if (clip.Kind == ClipKind.Video && clip.HasSound)
            {
                Item(UiLanguage.Get("SequenceExtract"), () => editor.Extract(clip.Id), !row.Locked);
            }
            if (clip.HasPicture)
            {
                Item(UiLanguage.Get("SequenceAddTransform"), () => editor.AddTransform(clip.Id), !row.Locked);
                if (CutAt(track, time) is { Left.HasPicture: true, Right.HasPicture: true } pair)
                {
                    foreach (var group in TransitionPresets.ByCategory)
                    {
                        var category = new MenuItem { Header = UiLanguage.Get(group.Key), IsEnabled = !row.Locked };
                        foreach (var graph in group)
                        {
                            var option = new MenuItem { Header = UiLanguage.Get(TransitionPresets.NameId(graph)!) };
                            option.Click += (_, _) => editor.PlaceGraph(graph, track.Id, time,
                                new(null, graph.Id, [], LeftId: pair.Left.Id, RightId: pair.Right.Id));
                            category.Items.Add(option);
                        }
                        menu.Items.Add(category);
                    }
                }
            }
        }
        menu.ShowAt(this, true);
    }
}
