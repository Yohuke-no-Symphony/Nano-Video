using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Music;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MusicEditorTests : IDisposable
{
    private const int RATE = AudioMix.SAMPLE_RATE;
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-music-");

    [AvaloniaFact]
    public void InstanceDriversProtectOnlyTheControllerInTheAddressedComposition()
    {
        var controller = new MusicController(Guid.NewGuid(), "Shared") { Beats = BeatMap.Manual(120, 0, 4) };
        var unrelated = controller with { Id = Guid.NewGuid() };
        var target = new PropertyReference(Guid.NewGuid(), "Opacity");
        var source = new TimelineDocument(Guid.NewGuid(), "Source", "Source.nvtimeline", 80, 60, new(30))
        {
            Sequence = new() { Controllers = [controller, unrelated] }
        };
        var other = source with { Id = Guid.NewGuid(), Path = "Other.nvtimeline" };
        var inner = new Clip(Guid.NewGuid(), "In", ClipKind.Composition, 0, 1) { CompositionId = source.Id };
        var alternate = inner with { Id = Guid.NewGuid(), Start = 1, CompositionId = other.Id };
        var middle = source with
        {
            Id = Guid.NewGuid(), Path = "Middle.nvtimeline",
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Elements", TrackKind.Standard) { Clips = [inner, alternate] }] }
        };
        var pulse = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace)
        {
            ControllerId = controller.Id, Output = nameof(MusicOutput.Pulse)
        };
        var direct = inner with
        {
            Id = Guid.NewGuid(), PropertyOverrides = [new(new(target)) { Drivers = [pulse] }]
        };
        var deep = inner with
        {
            Id = Guid.NewGuid(), Start = 1, CompositionId = middle.Id,
            PropertyOverrides =
            [
                new(new(target, inner.Id))
                {
                    EditedDrivers = [pulse with { Id = Guid.NewGuid(), Enabled = false }],
                    LocalDrivers = [pulse with { Id = Guid.NewGuid() }]
                },
                new(new(target, alternate.Id)) { LocalDrivers = [pulse with { ControllerId = unrelated.Id }] },
                new(new(target, Guid.NewGuid())) { Drivers = [pulse with { ControllerId = unrelated.Id }] }
            ]
        };
        var parent = source with
        {
            Id = Guid.NewGuid(), Path = "Parent.nvtimeline",
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Instances", TrackKind.Standard) { Clips = [direct, deep] }] }
        };
        var file = FileFor(source.Sequence);
        file = file with { Document = file.Document with { TimelineId = source.Id, Timelines = [source, other, middle, parent] } };
        using var editor = new MusicEditorViewModel(file, controller.Id);
        Assert.Equal(3, editor.Selected!.References);
        Assert.False(editor.CanRemove);
        editor.Remove();
        Assert.Equal(2, editor.Controllers.Length);
        editor.Selected = editor.Rows.Single(r => r.Value.Id == unrelated.Id);
        Assert.True(editor.CanRemove);
        editor.Remove();
        Assert.Equal(controller, Assert.Single(editor.Controllers));
        editor.Undo();
        Assert.Equal(2, editor.Controllers.Length);
    }

    [AvaloniaFact]
    public async Task EventScoreInitiallyShowsAllTracksEvenWithALegacyChannel()
    {
        var notes = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, Path.Combine(root.FullName, "事件谱.nvasset"));
        await File.WriteAllTextAsync(notes.Path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":4,"TrackNames":["Pulse"],"Notes":[{"Start":0.25,"End":1.2,"Track":0,"Pitch":60,"Velocity":0.472440945}],"BarCount":2}}""", TestContext.Current.CancellationToken);
        var controller = new MusicController(Guid.NewGuid(), "事件脉冲") { AssetId = notes.Id, MidiChannel = 4 };
        using var editor = new MusicEditorViewModel(FileFor(new() { Controllers = [controller] }, notes));
        var window = new MusicEditorWindow(editor);
        try
        {
            window.Show();
            await editor.Pending;
            await WaitAsync(window);
            var tracks = window.FindControl<ComboBox>("MidiTracks")!;
            Assert.Equal(2, tracks.ItemCount);
            Assert.Equal(0, tracks.SelectedIndex);
            Assert.Equal(UiLanguage.Get("MusicAll"), tracks.SelectedItem);
            Assert.False(window.FindControl<ComboBox>("MidiChannels")!.IsEffectivelyEnabled);
            Assert.Null(editor.Current!.MidiTrack);
            Assert.False(editor.CanUndo);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SwitchingToAnEventScoreClearsAnIncompatibleChannelAndUndoRestoresTheMidiSource()
    {
        var midi = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, Path.Combine(root.FullName, "pulse.mid"));
        var score = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, Path.Combine(root.FullName, "pulse.nvasset"));
        using (var output = File.Create(midi.Path))
        {
            output.Write("MThd"u8);
            output.Write([0, 0, 0, 6, 0, 0, 0, 1, 0, 96]);
            output.Write("MTrk"u8);
            output.Write([0, 0, 0, 12, 0, 0x91, 60, 127, 96, 0x81, 60, 0, 0, 0xff, 0x2f, 0]);
        }
        await File.WriteAllTextAsync(score.Path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":2,"TrackNames":["Pulse"],"Notes":[{"Start":0.25,"End":1.2,"Track":0,"Pitch":60,"Velocity":0.472440945}],"BarCount":1}}""", TestContext.Current.CancellationToken);
        var controller = new MusicController(Guid.NewGuid(), "Pulse") { AssetId = midi.Id };
        using var editor = new MusicEditorViewModel(FileFor(new() { Controllers = [controller] }, midi, score));
        await editor.Pending;
        Assert.True(editor.HasChannels);
        Assert.NotNull(editor.Preview?.Score);
        editor.ChannelIndex = 2;
        Assert.Equal(2, editor.Current!.MidiChannel);
        editor.Origin = editor.Origins.Single(choice => choice.AssetId == score.Id);
        await editor.Pending;
        Assert.False(editor.HasChannels);
        Assert.Null(editor.Current!.MidiChannel);
        Assert.Equal(0, editor.ChannelIndex);
        editor.Undo();
        await editor.Pending;
        Assert.True(editor.HasChannels);
        Assert.Equal(midi.Id, editor.Asset!.Id);
        Assert.Equal(2, editor.ChannelIndex);
    }

    [AvaloniaFact]
    public void ReferencedSourcesCannotBeRemovedAndLocalUndoDoesNotTouchTheDocument()
    {
        var first = new MusicController(Guid.NewGuid(), "共享参数") { Beats = BeatMap.Manual(120, .5, 5) };
        var second = new MusicController(Guid.NewGuid(), "未绑定");
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add)
        {
            Enabled = false, ControllerId = first.Id, Output = "Pulse"
        };
        var component = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid()) { Music = new() { ["Drive"] = driver } };
        var row = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Components = [component],
            Effects = [new(Guid.NewGuid(), Guid.NewGuid()) { Drivers = new() { ["Gain"] = [driver] } }]
        };
        var file = FileFor(new() { Tracks = [row], Controllers = [first, second] });
        using var editor = new MusicEditorViewModel(file, first.Id);
        Assert.Equal(2, editor.Selected!.References);
        Assert.False(editor.CanRemove);
        editor.Remove();
        Assert.Equal(2, editor.Rows.Length);
        editor.Name = "编辑";
        editor.Name = "编辑中";
        editor.Undo();
        Assert.Equal(first.Name, editor.Name);
        editor.Redo();
        Assert.Equal("编辑中", editor.Name);
        editor.Selected = editor.Rows[1];
        editor.Remove();
        Assert.Single(editor.Controllers);
        editor.Undo();
        Assert.Equal(second.Id, editor.Current!.Id);
        editor.Create();
        Assert.Equal(3, editor.Controllers.Length);
        Assert.Equal(3, editor.Controllers.Select(item => item.Id).Distinct().Count());
        editor.Name = "";
        Assert.False(editor.CanSave);
        editor.Name = "手动";
        Assert.True(editor.CanSave);
        Assert.Equal([first, second], file.Document.Sequence.Controllers);
    }

    [AvaloniaFact]
    public void DraggingTheFirstBeatShiftsTheGridWhileLocalEditsAndUndoKeepOtherBeatsFixed()
    {
        var manual = new MusicController(Guid.NewGuid(), "目标") { Beats = BeatMap.Manual(120, .5, 4) };
        using var editor = new MusicEditorViewModel(FileFor(new() { Controllers = [manual] }));
        var window = new MusicEditorWindow(editor);
        try
        {
            window.Show();
            Capture(window, "manual");
            var lane = window.FindControl<MusicBeatLane>("Lane")!;
            Point At(double time) => lane.TranslatePoint(new(lane.Bounds.Width * time / editor.Duration, 42), window)!.Value;
            void Drag(double start, double end)
            {
                window.MouseMove(At(start));
                window.MouseDown(At(start), MouseButton.Left);
                window.MouseMove(At(end));
                window.MouseUp(At(end), MouseButton.Left);
            }
            Drag(.5, .25);
            Assert.Equal(.25, editor.Beats.FirstBeatSeconds, 5);
            Assert.Equal(.75, editor.Beats.Points[1], 5);
            Drag(.75, .875);
            Assert.Equal(.875, editor.Beats.Points[1], 5);
            Assert.Equal(1.25, editor.Beats.Points[2], 5);
            Click(window, "UndoEdit");
            Assert.Equal(.75, editor.Beats.Points[1], 5);
            Assert.Equal(4, editor.Duration);
            Click(window, "HalfTempo");
            Assert.Equal(60, editor.Beats.Bpm);
            Click(window, "DoubleTempo");
            Assert.Equal(120, editor.Beats.Bpm);
            var before = editor.Beats.Points.Length;
            editor.Seek(.375);
            editor.AddBeat();
            Assert.True(editor.OnBeat);
            Assert.Equal(before + 1, editor.Beats.Points.Length);
            editor.RemoveBeat();
            Assert.Equal(before, editor.Beats.Points.Length);
            window.MouseWheel(At(2), new Vector(0, 2));
            Assert.True(editor.Range.Span < editor.Duration);
            Assert.Equal(2, editor.Range.At(.5), 5);
            Assert.Equal(.5, manual.Beats.FirstBeatSeconds, 5);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TrackSourcesKeepSeparateCorrectionsAndChangingSelectionCancelsStaleLoadsAndAnalysis()
    {
        var a = Wave("节拍", false);
        var b = Wave("空白", true);
        var track = new Track(Guid.NewGuid(), "配乐", TrackKind.Standard)
        {
            Clips =
            [
                new(Guid.NewGuid(), "A", ClipKind.Audio, 0, 4) { AssetId = a.Id },
                new(Guid.NewGuid(), "B", ClipKind.Audio, 4, 3) { AssetId = b.Id },
                new(Guid.NewGuid(), "C", ClipKind.Audio, 7, 2) { AssetId = a.Id }
            ]
        };
        var controller = new MusicController(Guid.NewGuid(), "配乐") { TrackId = track.Id };
        var file = FileFor(new() { Controllers = [controller], Tracks = [track] }, a, b);
        using var editor = new MusicEditorViewModel(file);
        var first = editor.Pending;
        var importedA = editor.Assets.Single(asset => asset.Id == a.Id);
        var importedB = editor.Assets.Single(asset => asset.Id == b.Id);
        editor.Asset = importedB;
        await Task.WhenAll(first, editor.Pending);
        Assert.Equal(b.Id, editor.Preview!.Asset.Id);
        Assert.Equal(2, editor.Assets.Length);
        await editor.DetectAsync();
        Assert.Equal(UiLanguage.Get("MusicNoBeats"), editor.Status);
        editor.Bpm = 105;
        editor.FirstSeconds = .5;
        editor.Generate();
        Assert.Equal(105, editor.Beats.Bpm);
        editor.Asset = importedA;
        await editor.Pending;
        Assert.Empty(editor.Beats.Points);
        var running = editor.DetectAsync();
        editor.CancelOperation();
        await running;
        Assert.False(editor.Busy);
        Assert.Empty(editor.Beats.Points);
        await editor.DetectAsync();
        Assert.True(editor.Beats.IsReliable, editor.Status);
        Assert.Equal(120, editor.Beats.Bpm, 1);
        Assert.Equal(.25, editor.Beats.FirstBeatSeconds, 3);
        editor.MoveBeat(1, .8);
        Assert.Equal(.8, editor.Current!.AssetBeats[a.Id].Points[1], 6);
        Assert.Equal(105, editor.Current.AssetBeats[b.Id].Bpm);
        Assert.Null(editor.Current.Beats);
        Assert.Empty(controller.AssetBeats);
        editor.Asset = importedB;
        await editor.Pending;
        Assert.Equal(105, editor.Beats.Bpm);
        editor.Asset = importedA;
        await editor.Pending;
        Assert.Equal(.8, editor.Beats.Points[1].TotalSeconds);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(root.FullName, "Caches", "Audio"), "*.f32").Length);
    }

    [AvaloniaTheory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public async Task MusicDialogRendersARealWaveformAndTheMidiGridAndReleasesThePlayer(string language)
    {
        var previous = UiLanguage.Current;
        UiLanguage.Use(language, initialize: true);
        var audio = Wave("同步鼓点", false);
        var midi = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, Path.Combine(root.FullName, "音符.nvasset"));
        await File.WriteAllTextAsync(midi.Path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":4,"TrackNames":["Pulse"],"Notes":[{"Start":0.25,"End":1.2,"Track":0,"Pitch":60,"Velocity":0.472440945},{"Start":1,"End":1.5,"Track":0,"Pitch":67,"Velocity":0.677165354},{"Start":2,"End":3.25,"Track":0,"Pitch":64,"Velocity":1.0}],"BarCount":2}}""", TestContext.Current.CancellationToken);
        var lowConfidence = BeatMap.Manual(120, .25, 8) with { Confidence = .42 };
        var controller = new MusicController(Guid.NewGuid(), "节拍") { AssetId = audio.Id, Beats = lowConfidence };
        using var model = new MusicEditorViewModel(FileFor(new() { Controllers = [controller] }, audio, midi));
        var window = new MusicEditorWindow(model) { Width = 860, Height = 510 };
        try
        {
            window.Show();
            await model.Pending;
            Assert.True(model.Weak);
            Assert.Equal(UiLanguage.Format("MusicWeak", .42), model.Status);
            Assert.True(model.CanPlay);
            await WaitAsync(window);
            Capture(window, "audio-" + language);
            Assert.Equal(model.Name, window.FindControl<TextBox>("SourceName")!.Text);
            Assert.True(window.FindControl<Button>("DetectTempo")!.IsEnabled);
            var origin = window.FindControl<ComboBox>("OriginList")!;
            origin.SelectedItem = model.Origins.Single(choice => choice.AssetId == midi.Id);
            await model.Pending;
            Assert.Equal(midi.Id, model.Asset!.Id);
            Assert.True(model.Midi);
            Assert.False(model.Audio);
            Assert.Equal(120, model.Beats.Bpm);
            Assert.True(model.CanPlay);
            Assert.False(model.CanDetect);
            Assert.False(window.FindControl<ComboBox>("MidiChannels")!.IsEffectivelyEnabled);
            model.ChannelIndex = 2;
            model.PitchIndex = 68;
            model.TrackIndex = 1;
            Assert.Null(model.Current!.MidiChannel);
            Assert.Equal(67, model.Current.Pitch);
            Assert.Equal(0, model.Current.MidiTrack);
            Assert.Equal(1, window.FindControl<ComboBox>("MidiTracks")!.SelectedIndex);
            Capture(window, "midi-" + language);
        }
        finally
        {
            window.Close();
            UiLanguage.Use(previous, initialize: true);
        }
        Assert.Null(model.Preview);
    }

    [AvaloniaFact]
    public async Task MetronomeAndOriginalAreSampleAccurateAcrossBlockBoundariesWithoutChangingTheCache()
    {
        var asset = Wave("试听", false);
        using var pcm = await new TimelineAnalysisStore(root.FullName).OpenAsync(asset.Path, TestContext.Current.CancellationToken);
        var map = new BeatMap(120, [1000d / RATE, .25]);
        var mix = new MusicAudition(pcm, map);
        var continuous = new float[RATE];
        mix.Read(0, continuous);
        var block = new float[1792];
        mix.Read(1035, block);
        Assert.Equal(continuous.AsSpan(2070, block.Length).ToArray(), block);
        Assert.Equal(.32f, continuous[2000], 5);
        var source = new float[RATE];
        pcm.ReadSamples(0, source);
        Assert.Equal(0, source[2000]);
        Assert.NotEqual(0, source[RATE / 2]);
        Assert.Equal(source[RATE / 2] + .32f, continuous[RATE / 2], 4);
        new MusicAudition(pcm, null).Read(0, continuous);
        Assert.Equal(source, continuous);
        new MusicAudition(null, map).Read(0, continuous);
        Assert.Equal(.32f, continuous[RATE / 2], 5);
    }

    private ProjectFile FileFor(TimelineSequence sequence, params ProjectAsset[] assets) =>
        FixtureMedia.Stage(new(Path.Combine(root.FullName, "编辑.nvproj"),
            ProjectDocument.CreateDefault("节拍校正") with { Assets = assets, Sequence = sequence }));

    private ProjectAsset Wave(string name, bool silent)
    {
        var path = Path.Combine(root.FullName, name + ".wav");
        SourceTestAudio.Write(path, 8 * RATE, i =>
        {
            var offset = (i + RATE / 4) % (RATE / 2);
            var value = silent ? 0 : (short)(15000 * Math.Exp(-offset / 800d) * Math.Cos(offset * .14));
            return ((short)value, (short)value);
        });
        return new(Guid.NewGuid(), AssetKind.Audio, path);
    }

    private static void Click(Window window, string name)
    {
        window.UpdateLayout();
        var button = window.FindControl<Button>(name)!;
        var center = button.TranslatePoint(new(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseMove(center);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
    }

    private static async Task WaitAsync(Window window)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        wait.CancelAfter(TimeSpan.FromSeconds(15));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        while (window.FindControl<SourceScope>("Scope")!.IsLoading)
        {
            await Task.Delay(10, wait.Token);
        }
    }

    private static void Capture(Window window, string name)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("NANOVIDEO_MUSIC_CAPTURE") is { } output)
        {
            Directory.CreateDirectory(output);
            frame.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    public void Dispose() => root.Delete(true);
}
