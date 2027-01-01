using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelinePanelTests
{
    [AvaloniaFact]
    public void ClipDragUsesTheRulerScaleAndCommitsOnceWithoutChangingMarkers()
    {
        var model = new PlaybackViewModel();
        var clip = new Clip(Guid.NewGuid(), "远山", ClipKind.Image, 32, 5) { AssetId = Guid.NewGuid() };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var marker = new TimelineMarker(Guid.NewGuid(), "第二节", 42, MarkerKind.Chapter);
        var document = ProjectDocument.CreateDefault("时间线") with
        {
            Sequence = new() { Tracks = [track], Markers = [marker] }
        };
        model.Configure(document, 100);
        model.SeekRequested += model.SetPosition;
        var panel = new TimelinePanel(model);
        var edits = new List<ProjectDocument>();
        model.Editor.Edited += edits.Add;
        model.Editor.Show(document);
        var window = new Window { Width = 850, Height = 230, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var cursor = panel.GetVisualDescendants().OfType<TimelineCursor>().Single();
            Assert.Equal(At(window, ruler, 0).X, At(window, cursor, 0).X);
            Click(window, AtTime(window, ruler, model.Range, 50));
            Assert.Equal(50, model.Position, 5);
            var span = model.Range.Span;
            Click(window, At(window, Find(panel, "TimelineZoomIn"), .5));
            Assert.Equal(100, model.Range.Duration);
            Assert.Equal(span / 2, model.Range.Span, 6);
            Assert.Equal(25, model.Range.Start, 6);
            var y = board.TranslatePoint(new Point(0, 19), window)!.Value.Y;
            var x = AtTime(window, ruler, model.Range, 35).X;
            Drag(window, new(x, y), new(AtTime(window, ruler, model.Range, 40).X, y));
            var change = Assert.Single(edits);
            Assert.Equal(37, change.Sequence.Tracks.Single().Clips.Single().Start, 1);
            Assert.Equal(marker, Assert.Single(change.Sequence.Markers));
            model.Editor.Show(document with { Sequence = new() { Tracks = [track with { Locked = true }] } });
            Drag(window, new(x, y), new(x + 80, y));
            Assert.Single(edits);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DropOnEmptyTimelineCreatesIndependentCopiesAndRespectsLocks()
    {
        var model = new PlaybackViewModel();
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/sky.png");
        var document = ProjectDocument.CreateDefault("空白") with { Assets = [asset] };
        var editor = model.Editor;
        editor.Show(document);
        var first = editor.PlaceMedia(document, null, 3, [(asset, 5)]);
        var track = Assert.Single(first.Sequence.Tracks);
        Assert.Equal(3, Assert.Single(track.Clips).Start);
        var second = editor.PlaceMedia(first, track.Id, 8, [(asset, 5)]);
        var clips = second.Sequence.Tracks.Single().Clips;
        Assert.Equal(2, clips.Length);
        Assert.NotEqual(clips[0].Id, clips[1].Id);
        Assert.All(clips, c => Assert.Equal(asset.Id, c.AssetId));
        Assert.Single(second.Assets);
        editor.Show(first with { Sequence = new() { Tracks = [track with { Locked = true }] } });
        Assert.False(editor.AcceptsMedia(track.Id, asset.Kind));
        editor.Show(first);
        Assert.True(editor.AcceptsMedia(track.Id, AssetKind.Audio));
        Assert.True(editor.AcceptsMedia(track.Id, AssetKind.Midi));
        Assert.True(editor.AcceptsMedia(track.Id, AssetKind.Video));
    }

    [AvaloniaFact]
    public async Task FailedFileDropDoesNotRegisterAssetsOrLeaveMediaCopies()
    {
        var directory = Directory.CreateTempSubdirectory("nano-drop-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new StudioHost(directory.FullName));
        var row = new Track(Guid.NewGuid(), "标题", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "标题", ClipKind.Text, 5, 2) { Text = new("标题") }]
        };
        var project = ProjectDocument.CreateDefault("拖入") with { Sequence = new() { Tracks = [row] } };
        var file = ProjectCreationService.Create(directory.FullName, project);
        studio.Attach(file);
        try
        {
            window.Show();
            var image = Path.Combine(directory.FullName, "cover.png");
            File.WriteAllText(image, "test");
            var snapshot = studio.Document;
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                studio.PlaceAsync(row.Id, 2, new(null, null, [image])));
            Assert.Same(snapshot, studio.Document);
            Assert.Empty(Directory.GetFiles(file.DirectoryPath, "cover.png", SearchOption.AllDirectories));
            Assert.True(File.Exists(image));
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void MixedDropAndOverwriteAreExplicitAndSplitDoesNotShiftOtherClips()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        Assert.False(editor.Snap);
        Assert.False(editor.Ripple);
        Assert.False(editor.Overwrite);
        var items = new (ProjectAsset, VideoTime)[]
        {
            (new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/poster.png"), 5d),
            (new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/song.wav"), 6d),
            (new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/score.mid"), 7d),
            (new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/program.mp4"), 10d)
        };
        var document = ProjectDocument.CreateDefault("节目") with { Assets = items.Select(i => i.Item1).ToArray() };
        var mixed = editor.PlaceMedia(document, null, 1, items);
        var track = Assert.Single(mixed.Sequence.Tracks);
        Assert.Equal([1d, 6d, 12d, 19d], track.Clips.Select(c => c.Start));
        Assert.True(track.Clips[3].HasSound);
        editor.Show(mixed);
        editor.Edited += editor.Show;
        editor.Select(new(track.Id, track.Clips[0].Id));
        editor.Move(track.Clips[0], track.Id, track.Id, 5);
        Assert.Same(mixed, editor.Document);
        editor.Ripple = true;
        editor.Overwrite = true;
        Assert.False(editor.Ripple);
        editor.Move(track.Clips[0], track.Id, track.Id, 5);
        var changed = Assert.Single(editor.Sequence.Tracks);
        Assert.Equal(10, changed.Clips[1].Start);
        Assert.Equal(4, changed.Clips[1].SourceIn);
        editor.Select(new(track.Id, track.Clips[1].Id));
        editor.Split(11);
        var clipped = Assert.Single(editor.Sequence.Tracks);
        Assert.Equal([5d, 10d, 11d, 12d, 19d], clipped.Clips.Select(c => c.Start));
        Assert.Equal(5, clipped.Clips[2].SourceIn);
        editor.Ripple = true;
        Assert.False(editor.Overwrite);
    }

    [AvaloniaFact]
    public void TimelineAssetDropHonoursChildRangeAndTheTwoPasteModes()
    {
        var title = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 8) { Text = new("过场") };
        var row = new Track(Guid.NewGuid(), "内容", TrackKind.Standard) { Clips = [title] };
        var child = TimelineFiles.Prepare(new("", ProjectDocument.CreateDefault("子合成"))).Document with
        {
            Sequence = new() { Tracks = [row] }, Range = new(2, 6)
        };
        var project = TimelineFiles.Create(child, "节目");
        var editor = new PlaybackViewModel().Editor;
        editor.Show(project);
        editor.Edited += editor.Show;
        editor.Drop(null, 1, new(null, null, [], CompositionId: child.TimelineId));
        var track = Assert.Single(editor.Sequence.Tracks);
        var clip = Assert.Single(track.Clips);
        Assert.Equal(child.TimelineId, clip.CompositionId);
        Assert.Equal(4, clip.Duration);
        Assert.Equal(0, clip.SourceIn);
        editor.Copy();
        editor.PasteAt(track.Id, 5, true);
        editor.PasteAt(track.Id, 9);
        var clips = Assert.Single(editor.Sequence.Tracks).Clips;
        Assert.Equal(3, clips.Length);
        Assert.Equal(clip.CompositionId, clips[1].CompositionId);
        Assert.NotEqual(clip.CompositionId, clips[2].CompositionId);
        Assert.Equal(3, editor.Document.Timelines.Length);
        var snapshot = editor.Document;
        editor.Drop(null, 0, new(null, null, [], CompositionId: project.TimelineId));
        Assert.Same(snapshot, editor.Document);
    }

    [AvaloniaFact]
    public void LinkedPasteJoinsVisualChannelsWhileOrdinaryPasteKeepsTheOriginalIndependent()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        var title = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 2) { Text = new("原文") };
        var track = new Track(Guid.NewGuid(), "文字", TrackKind.Standard) { Clips = [title] };
        var project = ProjectDocument.CreateDefault("标题") with { Sequence = new() { Tracks = [track] } };
        editor.Show(project);
        editor.Edited += next => editor.Show(ClipLinks.Propagate(editor.Document, next));
        editor.Select(new(track.Id, title.Id));
        editor.Copy();
        editor.PasteAt(track.Id, 2, true);
        var linked = editor.Sequence.Tracks[0].Clips;
        Assert.Equal(2, linked.Length);
        Assert.NotNull(linked[0].StyleLink);
        Assert.Equal(linked[0].StyleLink, linked[1].StyleLink);
        Assert.Equal(linked[0].AnimationLink, linked[1].AnimationLink);
        Assert.Equal(linked[0].EffectsLink, linked[1].EffectsLink);
        editor.Select(new(track.Id, title.Id));
        editor.Copy();
        editor.PasteAt(track.Id, 4);
        Assert.Null(editor.Sequence.Tracks[0].Clips[2].StyleLink);
        editor.ChangeText(linked[1].Id, "其他文案");
        editor.SetChannel(new(track, 0, 0, false, linked[0], Property: "FontSize"), 100, false);
        var clips = editor.Sequence.Tracks[0].Clips;
        Assert.Equal(100, clips[1].Text!.FontSize);
        Assert.Equal("其他文案", clips[1].Text!.Content);
        Assert.Equal("原文", clips[0].Text!.Content);
        Assert.Equal(title.Text.FontSize, clips[2].Text!.FontSize);
    }

    [AvaloniaFact]
    public void ToolbarAndPointerRejectOverlapUntilOverwriteIsExplicitlyEnabled()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        var first = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 2) { Text = new("标题") };
        var second = new Clip(Guid.NewGuid(), "声音", ClipKind.Audio, 3, 6);
        var track = new Track(Guid.NewGuid(), "混合轨道", TrackKind.Standard) { Clips = [first, second] };
        var project = ProjectDocument.CreateDefault("拖动") with { Sequence = new() { Tracks = [track] } };
        model.Configure(project, 10);
        editor.Show(project);
        var edits = 0;
        editor.Edited += next =>
        {
            edits++;
            editor.Show(next);
        };
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 900, Height = 300, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            Point InRow(double time) => new(AtTime(window, ruler, editor.Range, time).X,
                board.TranslatePoint(new Point(0, 20), window)!.Value.Y);
            Drag(window, InRow(1), InRow(5));
            Assert.Equal(0, edits);
            Assert.Same(project, editor.Document);
            Click(window, At(window, Find(panel, "TimelineOverwrite"), .5));
            Assert.True(editor.Overwrite);
            Drag(window, InRow(1), InRow(5));
            Assert.Equal(1, edits);
            var clips = editor.Sequence.Tracks[0].Clips;
            Assert.Equal(3, clips.Length);
            Assert.Equal(4, clips[1].Start, 6);
            Assert.Equal(6, clips[2].Start, 6);
            Assert.Equal(3, clips[2].SourceIn, 6);
            model.SetPosition(5);
            Click(window, At(window, Find(panel, "TimelineSplit"), .5));
            Assert.Equal(2, edits);
            Assert.Equal(4, editor.Sequence.Tracks[0].Clips.Length);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ExpandingEffectRowsAndFilteringTracksNeverEditsTheProject()
    {
        var graph = new GraphAsset(Guid.NewGuid(), "滤镜", new([], [])) { Kind = GraphKind.Filter };
        var instance = new EffectInstance(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 0, 10) { Effects = [instance] };
        var visual = new Track(Guid.NewGuid(), "背景", TrackKind.Standard) { Clips = [clip] };
        var audio = new Track(Guid.NewGuid(), "音乐", TrackKind.Standard);
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        editor.Edited += _ => Assert.Fail("折叠、展开、筛选不应写入工程。");
        editor.Show(ProjectDocument.CreateDefault("排序") with
        {
            Sequence = new() { Tracks = [visual, audio] }, Graphs = [graph]
        });
        Assert.Equal(2, editor.Rows.Count);
        editor.ToggleExpanded(visual.Id);
        Assert.Contains(editor.Rows, row => row.Effect?.Id == instance.Id);
        editor.Filter(visual.Id);
        Assert.DoesNotContain(editor.Rows, row => row.Track.Id == audio.Id);
        editor.ToggleExpanded(visual.Id);
        Assert.Single(editor.Rows);
        editor.Filter(visual.Id);
        Assert.Equal(2, editor.Rows.Count);
    }

    [AvaloniaTheory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Escape)]
    [InlineData(Key.Tab)]
    public void PreviewTextEditorBindsOnlyToTheActiveDraft(Key key)
    {
        var model = new PlaybackViewModel();
        var clip = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 5) { Text = new("原标题") };
        var track = new Track(Guid.NewGuid(), "文字", TrackKind.Standard) { Clips = [clip] };
        var project = ProjectDocument.CreateDefault("预览") with { Sequence = new() { Tracks = [track] } };
        model.Configure(project, 5);
        model.Editor.Show(project);
        model.Editor.Edited += model.Editor.Show;
        var edits = new List<ProjectDocument>();
        model.Editor.Edited += edits.Add;
        var view = new SkiaFrameView();
        var preview = new PreviewPanel(model, view);
        var window = new Window { Width = 660, Height = 402, Content = preview };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var editor = preview.GetVisualDescendants().OfType<CanvasTextEditor>().Single();
            var input = Assert.IsType<TextBox>(editor.Content);
            Assert.Same(model, preview.DataContext);
            Assert.Null(input.DataContext);

            var center = At(window, view, .5);
            Click(window, center);
            Click(window, center);
            using var editing = window.CaptureRenderedFrame();
            var draft = Assert.IsType<TextDraft>(input.DataContext);
            Assert.Equal(clip.Id, draft.Id);
            Assert.Equal("原标题", input.Text);
            Assert.True(input.IsFocused);
            window.KeyTextInput("新标题");
            Assert.Equal("新标题", draft.Content);
            window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(editor.IsVisible);
            Assert.Null(input.DataContext);
            Assert.Equal(key == Key.Escape ? 0 : 1, edits.Count);
            Assert.Equal(key == Key.Escape ? "原标题" : "新标题", model.Editor.Sequence.Tracks.Single().Clips.Single().Text!.Content);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PreviewDragInvertsParentTransformAndWritesAnimatedLocalKeys()
    {
        var model = new PlaybackViewModel();
        var parent = new Track(Guid.NewGuid(), "组", TrackKind.Group)
        {
            Transform = new() { ScaleX = 2, ScaleY = 2, Rotation = 90 }
        };
        var clip = new Clip(Guid.NewGuid(), "选中图像", ClipKind.Image, 4, 8)
        {
            Curves = [new("Position", [new(0, new Vector2()), new(4, new Vector2())])]
        };
        var track = new Track(Guid.NewGuid(), "图片", TrackKind.Standard) { ParentId = parent.Id, Clips = [clip] };
        var project = ProjectDocument.CreateDefault("拖动") with { Sequence = new() { Tracks = [parent, track] } };
        model.Configure(project, 12);
        model.SetPosition(6);
        model.Editor.Show(project);
        model.Editor.Select(new(track.Id, clip.Id));
        var edits = new List<ProjectDocument>();
        model.Editor.Edited += edits.Add;
        var view = new SkiaFrameView();
        var preview = new PreviewPanel(model, view);
        var window = new Window { Width = 660, Height = 402, Content = preview };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var start = At(window, view, .5);
            var scale = Math.Min(view.Bounds.Width / project.Width, view.Bounds.Height / project.Height);
            Drag(window, start, new(start.X + 40 * scale, start.Y));
            var updated = Assert.Single(edits).Sequence.Tracks.Last().Clips.Single();
            Assert.Equal(0, updated.Transform.Y);
            var key = Assert.Single(updated.Curves).Keys.Single(k => k.Time == 2);
            Assert.Equal(-20, key.Vector.Y, 4);
            Assert.Equal(0, key.Vector.X, 4);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CutTransitionUsesSharedPresetButKeepsIndependentParameters()
    {
        var editor = new PlaybackViewModel().Editor;
        var left = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 0, 3);
        var right = new Clip(Guid.NewGuid(), "B", ClipKind.Image, 3, 3);
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [left, right] };
        var document = ProjectDocument.CreateDefault("转场") with { Sequence = new() { Tracks = [track] } };
        editor.Show(document);
        editor.Edited += editor.Show;
        var graph = TransitionPresets.All.First();
        editor.PlaceGraph(graph, track.Id, 3, new(null, graph.Id, [], LeftId: left.Id, RightId: right.Id));
        var applied = editor.Sequence.Tracks.Single();
        var transition = Assert.Single(applied.Transitions);
        Assert.Equal(2, applied.Clips.Last().Start);
        Assert.Equal(5, applied.Clips.Last().End);
        Assert.Equal(graph.Id, transition.Effect.GraphId);
        Assert.DoesNotContain(TimelineEditorViewModel.Parameters(graph), p =>
            graph.Graph.Nodes.Single(n => n.Id.ToString("N") == p.Id).Settings.GetValueOrDefault("Role") == "Progress");
        var port = TimelineEditorViewModel.Parameters(graph).First();
        var row = new TimelineRow(applied, 0, 0, false, applied.Clips.Last(), transition.Effect, port.Id, port.Name, transition);
        editor.SetChannel(row, 1.5, false);
        Assert.Equal(1.5, editor.Sequence.Tracks.Single().Transitions.Single().Effect.Parameters[port.Id]);
        Assert.Empty(transition.Effect.Parameters);
        editor.Delete();
        Assert.Empty(editor.Sequence.Tracks.Single().Transitions);
        Assert.Equal(3, editor.Sequence.Tracks.Single().Clips.Last().Start);
    }

    [AvaloniaTheory]
    [InlineData(.05)]
    [InlineData(.5)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void TransitionKeepsItsTooltipAndFullHitAreaAtEveryScale(double duration)
    {
        var model = new PlaybackViewModel();
        var graph = TransitionPresets.All.First() with { Id = Guid.NewGuid(), Name = "夜幕溶解" };
        var left = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 0, 10 + duration / 2);
        var right = new Clip(Guid.NewGuid(), "B", ClipKind.Image, 10 - duration / 2, 10 + duration / 2);
        var cut = new Transition(Guid.NewGuid(), left.Id, right.Id, duration, new(Guid.NewGuid(), graph.Id));
        var track = new Track(Guid.NewGuid(), "曲绘", TrackKind.Standard) { Clips = [left, right], Transitions = [cut] };
        var document = ProjectDocument.CreateDefault("转场") with
        {
            Graphs = [graph], Sequence = new() { Tracks = [track] }
        };
        model.Configure(document, 20);
        model.Editor.Show(document);
        model.Editor.Edited += model.Editor.Show;
        var board = new TimelineBoard(model.Editor);
        var window = new Window { Width = TimelineBoard.HEADER + 640, Height = 100, Content = board };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var scale = (board.Bounds.Width - TimelineBoard.HEADER) / model.Range.Span;
            var middle = new Point(TimelineBoard.HEADER + 10 * scale, 19);
            window.MouseMove(middle);
            Assert.Equal($"夜幕溶解 · {TimelineRange.Format(duration)}", ToolTip.GetTip(board));
            Click(window, middle.WithY(5));
            Assert.Equal(cut.Id, model.Editor.Selection.TransitionId);
            Click(window, middle.WithX(middle.X + duration * scale / 2 + 12));
            Assert.Null(ToolTip.GetTip(board));
            Assert.Null(model.Editor.Selection.TransitionId);
            Assert.Equal(right.Id, model.Editor.Selection.ClipId);
            model.Editor.Snap = false;
            Drag(window, middle, middle.WithX(middle.X - scale / 2));
            var updated = Assert.Single(model.Editor.Sequence.Tracks.Single().Transitions);
            Assert.Equal(duration + .5, updated.Duration, 6);
            Assert.Same(updated, model.Editor.TransitionInto(right.Id));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void KeyboardPasteDeleteAndMarkerDragRespectRippleAndLocks()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        editor.Ripple = true;
        var a = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 1, 2);
        var b = new Clip(Guid.NewGuid(), "B", ClipKind.Image, 5, 2);
        var track = new Track(Guid.NewGuid(), "素材", TrackKind.Standard) { Clips = [a, b] };
        var project = ProjectDocument.CreateDefault("剪辑") with { Sequence = new() { Tracks = [track] } };
        model.Configure(project, 10);
        model.SeekRequested += model.SetPosition;
        editor.Show(project);
        editor.Edited += editor.Show;
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 880, Height = 280, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var markers = panel.GetVisualDescendants().OfType<MarkerStrip>().Single();
            Point AtMarker(double time) => AtTime(window, markers, editor.Range, time);
            Point AtBoard(double time) => new(AtMarker(time).X,
                board.TranslatePoint(new Point(0, 17), window)!.Value.Y);
            Click(window, AtBoard(2));
            window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, null);
            model.SetPosition(3.5);
            Click(window, AtBoard(4.7));
            Assert.Equal(default, editor.Selection);
            Assert.Equal(3.5, model.Position.TotalSeconds);
            window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
            Assert.Equal(3, editor.Sequence.Tracks.Single().Clips.Length);
            Assert.Equal(7, editor.Sequence.Tracks.Single().Clips.Last().Start);
            Click(window, AtBoard(4.3));
            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Assert.Equal([a, b], editor.Sequence.Tracks.Single().Clips);
            window.KeyPress(Key.M, RawInputModifiers.None, PhysicalKey.M, null);
            var marker = Assert.Single(editor.Sequence.Markers);
            Assert.Equal(3.5, marker.Start, 6);
            editor.Snap = false;
            var origin = AtMarker(3.5);
            Drag(window, origin, origin + new Vector(1, 0));
            Assert.Equal(marker, Assert.Single(editor.Sequence.Markers));
            editor.Snap = true;
            Drag(window, AtMarker(3.5), AtMarker(6.3));
            Assert.Equal(6.3, Assert.Single(editor.Sequence.Markers).Start, 6);
            editor.AddMarker(MarkerKind.Region, 8);
            Drag(window, AtMarker(9), AtMarker(9.7));
            Assert.Equal(1.7, editor.Sequence.Markers.Last().Duration, 6);
            editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Locked = true }));
            var snapshot = editor.Sequence;
            var rejections = new List<string>();
            editor.EditRejected += rejections.Add;
            Click(window, AtBoard(2));
            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Assert.Same(snapshot, editor.Sequence);
            Assert.NotEmpty(Assert.Single(rejections));
            Assert.Empty(model.Status);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void GroupTransformsExpandIndependentlyAndEffectRowsFollowCompositionOrder()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        var root = new Track(Guid.NewGuid(), "组", TrackKind.Group);
        var graph = TransformGraph.Create(ProjectDocument.CreateDefault("图"));
        _ = EffectGraphs.Compile<Action>(graph, [graph]);
        var first = new EffectInstance(Guid.NewGuid(), graph.Id);
        var second = new EffectInstance(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "片段", ClipKind.Image, 2, 5) { Effects = [first, second] };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { ParentId = root.Id, Clips = [clip] };
        var document = ProjectDocument.CreateDefault("分组") with
        {
            Graphs = [graph], Sequence = new() { Tracks = [root, track] }
        };
        model.Configure(document, 10);
        editor.Show(document);
        editor.Edited += editor.Show;
        var transform = editor.Rows.Single(r => r.Track == root && !r.IsTrack);
        editor.ToggleChannels(transform);
        Assert.False(editor.GroupClosed(root.Id));
        Assert.Contains(editor.Rows, r => r.Track.Id == root.Id && r.Property == "Position");
        Assert.Contains(editor.Rows, r => r.Track.Id == track.Id);
        editor.ToggleChannels(transform);
        editor.ToggleExpanded(track.Id);
        Assert.Equal([second, first], editor.Rows.Select(r => r.Effect).OfType<EffectInstance>());
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 900, Height = 404, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var ruler = panel.GetVisualDescendants().OfType<TimelineRuler>().Single();
            Point InRow(TimelineRow row, double t) => new(AtTime(window, ruler, editor.Range, t).X,
                board.TranslatePoint(new Point(0, row.Top + row.Height * .5), window)!.Value.Y);
            TimelineRow Effect(EffectInstance effect) => editor.Rows.Single(r => r.Effect?.Id == effect.Id && r.Property is null);
            Drag(window, InRow(Effect(second), 4), InRow(Effect(first), 4));
            Assert.Equal([second, first], editor.Sequence.Tracks.Last().Clips.Single().Effects);
            Drag(window, InRow(Effect(first), 2), InRow(Effect(first), 3));
            var cropped = Effect(first).Effect!;
            Assert.Equal(1, cropped.Start, 6);
            Assert.Equal(4, cropped.Duration!.Value, 6);
            editor.ToggleChannels(Effect(first));
            var channel = editor.Rows.First(r => r.Effect?.Id == first.Id && r.Property is not null);
            editor.AddKey(channel, 4);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var expanded = window.CaptureRenderedFrame();
            Assert.NotNull(expanded);
            var key = editor.Channel(editor.Selection)!;
            Drag(window, InRow(key, 4), InRow(key, 5));
            var result = editor.Channel(editor.Selection)!;
            Assert.Equal(2, Assert.Single(result.Curve!.Keys).Time, 6);
            Assert.Empty(Effect(second).Effect!.Curves);
            editor.ToggleExpanded(root.Id);
            Assert.Single(editor.Rows);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void EffectHeadersSeparateSelectionExpansionBypassAndKeyframes()
    {
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        var graph = TransformGraph.Create(ProjectDocument.CreateDefault("图"));
        var fx = new EffectInstance(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "曲绘", ClipKind.Image, 0, 10) { Effects = [fx] };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("特效行") with
        {
            Graphs = [graph], Sequence = new() { Tracks = [track] }
        };
        model.Configure(document, 10);
        model.SetPosition(3);
        editor.Show(document);
        editor.Edited += editor.Show;
        editor.ToggleExpanded(track.Id);
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 860, Height = 410, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var board = panel.GetVisualDescendants().OfType<TimelineBoard>().Single();
            TimelineRow Effect() => editor.Rows.Single(row => row.Effect?.Id == fx.Id && row.Property is null);
            void Header(TimelineRow row, double x) => Click(window,
                board.TranslatePoint(new Point(x, row.Top + row.Height / 2), window)!.Value);
            Header(Effect(), 90);
            Assert.Equal(fx.Id, editor.Selection.EffectId);
            Assert.False(editor.ChannelsOpen(Effect()));
            Header(Effect(), TimelineBoard.HEADER - 14);
            Assert.False(Effect().Effect!.Enabled);
            Header(Effect(), TimelineBoard.HEADER - 14);
            Assert.True(Effect().Effect!.Enabled);
            Header(Effect(), 25);
            var channel = editor.Rows.First(row => row.Property is not null);
            var collapsed = channel.Height;
            Header(channel, TimelineBoard.HEADER - 14);
            var animated = editor.Channel(editor.Selection)!;
            Assert.True(animated.Height > collapsed);
            Assert.Equal(3, Assert.Single(animated.Curve!.Keys).Time);
            Header(animated, TimelineBoard.HEADER - 14);
            Assert.Null(editor.Channel(editor.Selection)!.Curve);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DroppingGeneratorInBlankSpaceMakesAVisibleLayerAboveTheCover()
    {
        var model = new PlaybackViewModel();
        var cover = new Clip(Guid.NewGuid(), "曲绘", ClipKind.Image, 0, 12);
        var track = new Track(Guid.NewGuid(), "背景", TrackKind.Standard) { Clips = [cover] };
        var graph = EffectGraphs.Create(GraphKind.Generator, "频谱");
        var filter = EffectGraphs.Create(GraphKind.Filter, "渐变");
        var document = ProjectDocument.CreateDefault("叠加") with
        {
            Graphs = [graph, filter], Sequence = new() { Tracks = [track] }
        };
        var editor = model.Editor;
        editor.Show(document);
        editor.Edited += editor.Show;
        editor.PlaceGraph(graph, null, 2, new(null, graph.Id, []));
        var top = editor.Sequence.Tracks.First();
        var effect = Assert.Single(top.Clips);
        Assert.Equal(ClipKind.Effect, effect.Kind);
        Assert.Equal(graph.Id, effect.Generator?.GraphId);
        Assert.Equal(12, effect.End);
        Assert.Equal(track, editor.Sequence.Tracks.Last());
        editor.PlaceGraph(filter, track.Id, 2, new(null, filter.Id, [], cover.Id));
        Assert.Equal(filter.Id, Assert.Single(editor.Sequence.Tracks.Last().Clips.Single().Effects).GraphId);
        Assert.Empty(top.Clips.Single().Effects);
        editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Locked = true }));
        var original = editor.Sequence;
        editor.PlaceGraph(filter, track.Id, 2, new(null, filter.Id, [], cover.Id));
        Assert.Same(original, editor.Sequence);
    }

    [AvaloniaFact]
    public void PreviewZoomChangesTheActualSkiaViewAndResetRestoresFit()
    {
        var model = new PlaybackViewModel();
        model.Configure(ProjectDocument.CreateDefault("预览"), 120);
        var view = new SkiaFrameView();
        var preview = new PreviewPanel(model, view);
        var window = new Window { Width = 430, Height = 210, Content = preview };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Click(window, At(window, Find(preview, "PreviewZoomIn"), .5));
            Assert.True(Assert.IsType<MatrixTransform>(view.RenderTransform).Matrix.M11 > 1);
            var center = At(window, view, .5);
            var end = center + new Vector(0, 12);
            window.MouseDown(center, MouseButton.Middle);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Middle);
            Assert.Equal(12, Assert.IsType<MatrixTransform>(view.RenderTransform).Matrix.M32, 5);
            Click(window, At(window, Find(preview, "PreviewFit"), .5));
            Assert.Equal(Matrix.Identity, Assert.IsType<MatrixTransform>(view.RenderTransform).Matrix);
            window.MouseWheel(At(window, view, .42), new(0, 1));
            Assert.True(Assert.IsType<MatrixTransform>(view.RenderTransform).Matrix.M22 > 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void BothWorkbenchSizesExposeThePreviewAndTimelineControls()
    {
        var folder = Directory.CreateTempSubdirectory();
        var window = new StudioHost(folder.FullName).Create();
        try
        {
            window.Show();
            foreach (var size in new[] { new Size(740, 480), new Size(1340, 820) })
            {
                window.Width = size.Width;
                window.Height = size.Height;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("NANOVIDEO_TIMELINE_CAPTURE") is { } folderPath)
                {
                    frame.Save(Path.Combine(folderPath, $"timeline-{size.Width}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                }
                var timeline = window.GetVisualDescendants().OfType<TimelinePanel>().Single();
                var preview = window.GetVisualDescendants().OfType<PreviewPanel>().Single();
                Assert.True(preview.Bounds.Height > 34 && timeline.Bounds.Height > 34);
                foreach (var button in new[] { Find(timeline, "TimelinePlay"), Find(timeline, "TimelineZoomIn"),
                             Find(preview, "PreviewPlay"), Find(preview, "PreviewFit") })
                {
                    var bar = button.GetVisualAncestors().OfType<TransportBar>().Single();
                    var left = button.TranslatePoint(default, bar)!.Value.X;
                    Assert.InRange(left, 0, bar.Bounds.Width - button.Bounds.Width);
                    Assert.True(button.IsEffectivelyVisible && button.Bounds.Width > 0);
                }
            }
        }
        finally
        {
            window.Close();
            folder.Delete(true);
        }
    }

    [Fact]
    public void FrameStepAndTimecodeSupportFractionalRatesAndHours()
    {
        var model = new PlaybackViewModel();
        model.Configure(new("纵向", 1080, 1920, new(30000, 1001)), 5400);
        model.SeekRequested += model.SetPosition;
        model.SetPosition(1001);
        model.Step(1);
        Assert.Equal(30001d * 1001 / 30000, model.Position, 8);
        model.Step(-1);
        Assert.Equal(1001, model.Position, 8);
        Assert.Equal("01:05:01.125", TimelineRange.Format(3901.125));
    }

    private static Button Find(Control parent, string name) =>
        parent.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);

    private static Point At(Window window, Control view, double fraction) =>
        view.TranslatePoint(new(view.Bounds.Width * fraction, view.Bounds.Height / 2), window)!.Value;

    private static Point AtTime(Window window, Control view, TimelineRange range, double time) =>
        At(window, view, (time - range.Start) / range.Span);

    private static void Click(Window window, Point p)
    {
        window.MouseMove(p);
        window.MouseDown(p, MouseButton.Left);
        window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
