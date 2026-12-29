using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SourcePlacementUiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectPanelCopiesNamedRangesAndBlocksRemovalUntilReferencesAreCleared(bool linked)
    {
        var directory = Directory.CreateTempSubdirectory("nv-subclip-transfer-");
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault("选段复制"));
            var path = Path.Combine(directory.FullName, "对白.wav");
            File.WriteAllBytes(path, [1, 2, 3]);
            file = AssetCatalog.Import(file, path, linked);
            var asset = Assert.Single(file.Document.Assets);
            var item = new NamedSubclip(Guid.NewGuid(), "开场", new(asset.Id, 1, 2, SourceStreams.AudioOnly));
            file = ProjectStore.Persist(file with { Document = ProjectSubclips.Add(file.Document, item) });
            var tree = new AssetTreeViewModel();
            tree.SetContext(file.Document, file);
            using var transfer = new AssetTransfer(file);
            var copy = transfer.Copy([tree.Find(asset.Id)!], AssetFolders.Root, TestContext.Current.CancellationToken);
            transfer.Accept();
            var media = Assert.Single(copy.Assets, a => a.Id != asset.Id);
            Assert.Equal(2, copy.Subclips.Length);
            Assert.Equal(item, copy.Subclips[0]);
            var duplicate = copy.Subclips[1];
            Assert.NotEqual(item.Id, duplicate.Id);
            Assert.Equal(item.Selection with { AssetId = media.Id }, duplicate.Selection);
            var removed = copy with { Assets = [asset] };
            Assert.Throws<InvalidDataException>(() => AssetRelations.CheckRemoval(copy, removed));
            AssetRelations.CheckRemoval(copy, ProjectSubclips.Remove(removed, duplicate.Id));
            var saved = ProjectStore.Persist(file with { Document = copy });
            Assert.Equal(copy.Subclips, ProjectStore.Open(saved.Path).Document.Subclips);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void SourceDragPreviewsOnlyTheMarkedRangeAndRejectsOverlapEvenInRippleOrOverwriteMode()
    {
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "山谷.mp4", true);
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Clips = [Picture(0, 40), new(Guid.NewGuid(), video.Name, ClipKind.Video, 46, 6)
            {
                AssetId = video.Id, SourceDuration = 20
            }]
        };
        var document = ProjectDocument.CreateDefault("选段拖放") with
        {
            Assets = [video], Sequence = new() { Tracks = [track] }
        };
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        model.Configure(document, 100);
        editor.Show(document);
        var requests = new List<(Guid? Target, double Time, AssetTreeDrop Data)>();
        editor.PlaceRequested += (id, time, data) => requests.Add((id, time, data));
        var board = new TimelineBoard(editor);
        var window = new Window { Width = TimelineBoard.HEADER + 1000, Height = 180, Content = board };
        var selection = new SourceSelection(video.Id, 6, 12, SourceStreams.VideoOnly);
        using var transfer = SourceDrag.CreateData(video, selection);
        double X(double time) => TimelineBoard.HEADER + editor.Range.Pixel(time, board.Bounds.Width - TimelineBoard.HEADER);
        DragDropEffects Drag(DataTransfer data, double time, bool drop = false)
        {
            var action = drop ? DragDrop.DropEvent : DragDrop.DragOverEvent;
            DragEventArgs args = new(action, data, board, new(X(time), 25), KeyModifiers.None);
            board.RaiseEvent(args);
            Assert.True(args.Handled);
            return args.DragEffects;
        }

        try
        {
            window.Show();
            using var before = Capture(window);
            Assert.Equal(DragDropEffects.Copy, Drag(transfer, 40));
            using var preview = Capture(window);
            var inside = (int)X(45);
            var outside = (int)X(47);
            Assert.NotEqual(before.GetPixel(inside, 30), preview.GetPixel(inside, 30));
            Assert.Equal(before.GetPixel(outside, 30), preview.GetPixel(outside, 30));
            Assert.Empty(requests);
            Assert.Equal(DragDropEffects.Copy, Drag(transfer, 40, true));
            var request = Assert.Single(requests);
            Assert.Equal(track.Id, request.Target);
            Assert.Equal(40, request.Time, 8);
            Assert.Equal(selection, request.Data.Source);
            Assert.Equal(SourcePlacement.Place, request.Data.Mode);
            var placed = editor.PlaceMedia(document, request.Target, request.Time, [(video, 20)],
                selection: request.Data.Source, mode: request.Data.Mode);
            var clips = placed.Sequence.Tracks.Single().Clips;
            Assert.Equal(3, clips.Length);
            Assert.Equal(46, clips[1].End, 8);
            Assert.Same(track.Clips[1], clips[2]);
            using var after = Capture(window);
            Assert.Equal(before.GetPixel(inside, 30), after.GetPixel(inside, 30));

            editor.Ripple = true;
            Assert.Equal(DragDropEffects.None, Drag(transfer, 41));
            Assert.Equal(DragDropEffects.None, Drag(transfer, 41, true));
            editor.Overwrite = true;
            Assert.Equal(DragDropEffects.None, Drag(transfer, 41, true));
            using var stale = SourceDrag.CreateData(video, selection with { AssetId = Guid.NewGuid() });
            Assert.Equal(DragDropEffects.None, Drag(stale, 40, true));
            using var beyondSource = SourceDrag.CreateData(video, selection with { In = 19, Out = 21 });
            Assert.Equal(DragDropEffects.None, Drag(beyondSource, 40, true));
            Assert.Single(requests);

            using DataTransfer whole = new();
            whole.Add(DataTransferItem.Create(AssetTreeView.RowFormat,
                new AssetTreeRow(video.Id, video.Name, null) { Asset = video }));
            Assert.Equal(DragDropEffects.Copy, Drag(whole, 41, true));
            Assert.Equal(2, requests.Count);
            Assert.Null(requests[1].Data.Source);
            Assert.Equal(video, Assert.Single(requests[1].Data.Media!));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SyncHeaderAndMenuShareOneUndoableToggleAndRespectTrackLocks()
    {
        var standard = new Track(Guid.NewGuid(), "画面", TrackKind.Standard);
        var locked = new Track(Guid.NewGuid(), "锁定", TrackKind.Standard) { Locked = true };
        var group = new Track(Guid.NewGuid(), "组", TrackKind.Group);
        var document = ProjectDocument.CreateDefault("同步") with
        {
            Sequence = new() { Tracks = [standard, locked, group] }
        };
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        model.Configure(document, 100);
        editor.Show(document);
        var edits = new List<ProjectDocument>();
        editor.Edited += edits.Add;
        editor.Edited += editor.Show;
        var board = new TimelineBoard(editor);
        var window = new Window { Width = 850, Height = 200, Content = board };
        TimelineRow Row(Track track) => editor.Rows.Single(row => row.IsTrack && row.Track.Id == track.Id);
        IEnumerable<MenuItem> Menu(Track track) => board.CreateContextMenu(Row(track), null, 0).Items.OfType<MenuItem>();
        Point Sync(Track track) => new(TimelineBoard.HEADER - 102, Row(track).Top + 19);
        void Click(Point point)
        {
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }

        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            window.MouseMove(Sync(standard));
            Assert.Equal(UiLanguage.Get("SequenceSyncOn"), ToolTip.GetTip(board));
            Click(Sync(standard));
            Assert.True(Assert.Single(edits).Sequence.Tracks[0].SyncLock);
            var off = Assert.Single(Menu(standard), item => Equals(item.Header, UiLanguage.Get("SequenceSyncOff")));
            off.Command!.Execute(null);
            Assert.False(Row(standard).Track.SyncLock);
            Assert.Equal(2, edits.Count);
            Click(Sync(locked));
            Assert.False(Row(locked).Track.SyncLock);
            var disabled = Assert.Single(Menu(locked), item => Equals(item.Header, UiLanguage.Get("SequenceSyncOn")));
            Assert.False(disabled.IsEnabled);
            Assert.DoesNotContain(Menu(group), item => Equals(item.Header, UiLanguage.Get("SequenceSyncOn")));
            Assert.Equal(2, edits.Count);
            Click(Sync(standard) + new Vector(18, 0));
            Assert.False(Row(standard).Track.Visible);
            Assert.False(Row(standard).Track.SyncLock);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void VideoStreamChoicesPreserveSourceHandlesAndDoNotCreateAnAudioMaster()
    {
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "山谷.mp4", true);
        var document = ProjectDocument.CreateDefault("音画") with { Assets = [video] };
        var editor = new PlaybackViewModel().Editor;
        editor.Show(document);
        foreach (var streams in Enum.GetValues<SourceStreams>())
        {
            var selection = new SourceSelection(video.Id, 6, 12, streams);
            var result = editor.PlaceMedia(document, null, 40, [(video, 20)], selection: selection);
            var clip = Assert.Single(Assert.Single(result.Sequence.Tracks).Clips);
            Assert.Equal(streams == SourceStreams.AudioOnly ? ClipKind.Audio : ClipKind.Video, clip.Kind);
            Assert.Equal(streams != SourceStreams.AudioOnly, clip.HasPicture);
            Assert.Equal(streams != SourceStreams.VideoOnly, clip.HasSound);
            Assert.Equal(video.Id, clip.AssetId);
            Assert.Null(result.MasterId);
            Assert.Equal(6, clip.SourceIn);
            Assert.Equal(6, clip.Duration);
            Assert.Equal(20, clip.SourceDuration);
            var extended = TimelineEdit.Resize(result.Sequence, clip.Id, 38, 10).Tracks.Single().Clips.Single();
            Assert.Equal(4, extended.SourceIn);
            Assert.Equal(14, extended.SourceTime(extended.End));
        }
        var silent = new HashSet<Guid> { video.Id };
        var noSound = editor.PlaceMedia(document, null, 40, [(video, 20)], silent, new(video.Id, 6, 12));
        Assert.False(noSound.Sequence.Tracks.Single().Clips.Single().HasSound);
        Assert.Throws<InvalidOperationException>(() => editor.PlaceMedia(document, null, 40, [(video, 20)], silent,
            new(video.Id, 6, 12, SourceStreams.AudioOnly)));
        Assert.Empty(document.Sequence.Tracks);
    }

    [AvaloniaFact]
    public void SourceInsertMovesOnlySynchronizedTracksAndRejectsMismatchedOrInvalidRanges()
    {
        var audio = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "山谷.wav", true);
        var target = new Track(Guid.NewGuid(), "同期声", TrackKind.Standard);
        var sync = new Track(Guid.NewGuid(), "同步", TrackKind.Standard) { SyncLock = true, Clips = [Picture(40, 5)] };
        var other = new Track(Guid.NewGuid(), "标题", TrackKind.Standard) { Clips = [Picture(40, 5)] };
        var document = ProjectDocument.CreateDefault("插入") with
        {
            Assets = [audio], Sequence = new() { Tracks = [target, sync, other] }
        };
        var editor = new PlaybackViewModel().Editor;
        editor.Show(document);
        editor.Overwrite = true;
        var selection = new SourceSelection(audio.Id, 6, 12, SourceStreams.AudioOnly);
        ProjectDocument Insert(SourceSelection source) => editor.PlaceMedia(document, target.Id, 40, [(audio, 20)],
            selection: source, mode: SourcePlacement.Insert);

        var result = Insert(selection);
        Assert.Equal(audio.Id, result.MasterId);
        Assert.Equal(ClipKind.Audio, result.Sequence.Tracks[0].Clips.Single().Kind);
        Assert.Equal(46, result.Sequence.Tracks[1].Clips.Single().Start);
        Assert.Same(other, result.Sequence.Tracks[2]);
        Assert.Throws<InvalidOperationException>(() => Insert(selection with { AssetId = Guid.NewGuid() }));
        Assert.Throws<InvalidOperationException>(() => Insert(selection with { Streams = SourceStreams.VideoOnly }));
        Assert.Throws<InvalidOperationException>(() => Insert(selection with { Out = 21 }));
        Assert.Throws<InvalidOperationException>(() => Insert(selection with { In = 12 }));
        Assert.Throws<InvalidOperationException>(() => Insert(selection with { In = double.NaN }));
        Assert.Throws<InvalidOperationException>(() => editor.PlaceMedia(document, target.Id, 40,
            [(audio, 20), (audio, 20)], selection: selection));
        Assert.Same(document, editor.Document);
    }

    private static Clip Picture(double start, double duration) =>
        new(Guid.NewGuid(), "图层", ClipKind.Image, start, duration) { AssetId = Guid.NewGuid() };

    private static SKBitmap Capture(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        using var bytes = new MemoryStream();
        frame!.Save(bytes, PngBitmapEncoderOptions.Default);
        bytes.Position = 0;
        return SKBitmap.Decode(bytes);
    }
}
