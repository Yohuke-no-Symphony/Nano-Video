using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Media.Tests;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class MusicSignalsTests
{
    [Fact]
    public async Task ParallelExportMatchesSerialSpectrumAcrossBlocksAndReleaseTail()
    {
        using var input = new AudioFixture(12);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path);
        var tone = new MusicController(Guid.NewGuid(), "频带") { AssetId = asset.Id, LowHz = 850, HighHz = 1100 };
        var file = Project(input, new() { Controllers = [tone] }, asset);
        var drivers = new[]
        {
            Driver(tone, MusicOutput.Peak),
            Driver(tone, MusicOutput.Energy),
            Driver(tone, MusicOutput.BandPeak),
            Driver(tone, MusicOutput.BandRms) with { Mapping = new() { Attack = .01, Release = .3 } }
        };
        using var serial = await MusicSignals.LoadAsync(file, drivers, default);
        Directory.Delete(Path.Combine(input.DirectoryPath, "Caches", "TimelineAudio"), recursive: true);
        using var parallel = await MusicSignals.LoadAsync(file, drivers, default, parallelSpectrum: true);
        for (var i = 0; i < 12 * 48000; i += TimelineAudioBlock.HOP)
        {
            var time = i / 48000d;
            foreach (var driver in drivers)
            {
                Assert.Equal(At(serial, driver, time), At(parallel, driver, time));
            }
        }
        Assert.Empty(Directory.EnumerateFiles(input.DirectoryPath, "*.lock", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SilentRoutingDoesNotMuteAnalysisAndSamplingNeverReopensMediaOrUsesTheLastFrame()
    {
        using var input = new AudioFixture();
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path);
        var group = new Track(Guid.NewGuid(), "组", TrackKind.Group) { Muted = true };
        var clip = new Clip(Guid.NewGuid(), "时间映射", ClipKind.Audio, 1, .75)
        {
            AssetId = asset.Id,
            SourceIn = .25,
            Speed = 2,
            Muted = true
        };
        var track = new Track(Guid.NewGuid(), "静音轨", TrackKind.Standard)
        {
            ParentId = group.Id,
            Muted = true,
            Volume = 0,
            Clips = [clip, clip with { Id = Guid.NewGuid(), Start = 4 }]
        };
        var direct = new MusicController(Guid.NewGuid(), "直连") { AssetId = asset.Id };
        var routed = new MusicController(Guid.NewGuid(), "通过静音轨") { TrackId = track.Id };
        var peak = Driver(routed, MusicOutput.Peak) with
        {
            Mapping = new() { OutputMin = 10d, OutputMax = 110d }
        };
        var follower = new Track(Guid.NewGuid(), "目标", TrackKind.Standard)
        {
            Drivers = new() { [nameof(ClipTransform.Rotation)] = [peak] }
        };
        var sequence = new TimelineSequence { Tracks = [group, track, follower], Controllers = [direct, routed] };
        var file = Project(input, sequence, asset);
        var rms = Driver(direct, MusicOutput.Rms);
        var energy = Driver(direct, MusicOutput.Energy);
        var slow = rms with { Id = Guid.NewGuid(), Mapping = new() { Attack = .1, Release = .3 } };
        var fast = rms with { Id = Guid.NewGuid(), Mapping = new() { Attack = .01, Release = .01 } };
        var through = slow with { Id = Guid.NewGuid(), ControllerId = routed.Id };
        using var signals = await MusicSignals.LoadAsync(file, [rms, energy, slow, fast, through], default);
        Assert.Equal(0, At(signals, peak, .999));
        Assert.InRange(At(signals, peak, 1.125), .499, .501);
        Assert.Equal(0, At(signals, peak, 1.4));
        Assert.Equal(0, At(signals, peak, 1.75));
        Assert.Equal(0, At(signals, through, 2.5));
        Assert.Equal(At(signals, slow, .5), At(signals, through, 4.125), 10);
        Assert.Equal(At(signals, slow, 1.1), At(signals, through, 1.425), 10);
        Assert.InRange(At(signals, energy, .5), .124, .126);
        Assert.InRange(At(signals, rms, .5), .353, .354);
        Assert.True(At(signals, slow, .05) < At(signals, fast, .05));
        Assert.True(At(signals, slow, 1.1) > At(signals, fast, 1.1));
        var frame = new PropertyFrame(sequence, 1.125, signal: signals.Sample);
        Assert.InRange(frame.Transform(follower.Id).Rotation, 59.9, 60.1);
        Assert.False(Directory.Exists(Path.Combine(input.DirectoryPath, "Caches", "TimelineAudio")));
        var times = Enumerable.Range(0, 200).Select(i => i / 100d).ToArray();
        var expected = times.Select(t => At(signals, slow, t)).ToArray();
        File.Delete(FixtureMedia.Resolve(file, asset));
        Directory.Delete(Path.Combine(input.DirectoryPath, "Caches"), true);
        Parallel.ForEach(Enumerable.Range(0, times.Length).Reverse(), i =>
        {
            Assert.Equal(expected[i], At(signals, slow, times[i]));
        });
        signals.Dispose();
        Assert.Throws<ObjectDisposedException>(() => At(signals, slow, .2));
    }

    [Fact]
    public async Task IndependentBandPeakAndRmsReuseTheProjectSpectrum()
    {
        using var input = new AudioFixture();
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path);
        var tone = new MusicController(Guid.NewGuid(), "测试频带") { AssetId = asset.Id, LowHz = 850, HighHz = 1100 };
        var bass = tone with { Id = Guid.NewGuid(), LowHz = 20, HighHz = 80 };
        var peak = Driver(tone, MusicOutput.BandPeak);
        var rms = Driver(tone, MusicOutput.BandRms);
        var low = Driver(bass, MusicOutput.BandPeak);
        var file = Project(input, new() { Controllers = [tone, bass] }, asset);
        using var signals = await MusicSignals.LoadAsync(file, [peak, rms, low], default);
        Assert.InRange(At(signals, peak, .5), .2, 1);
        Assert.InRange(At(signals, low, .5), 0, .01);
        Assert.InRange(At(signals, rms, .5), .01, At(signals, peak, .5));
        Assert.Equal(0, At(signals, peak, 1.8));
        using var shared = await new TimelineAnalysisStore(input.DirectoryPath).OpenAsync(input.Path);
        Assert.False((await shared.ReadAsync(0, true)).WasBuilt);
        Assert.Single(Directory.GetFiles(Path.Combine(input.DirectoryPath, "Caches", "Audio"), "*.f32"));
    }

    [Fact]
    public async Task VideoAudioOffsetAndBeatOriginAreMappedOnceAcrossTrimsAndSpeedChanges()
    {
        using var input = new AudioFixture();
        var video = Path.Combine(input.DirectoryPath, "后置音轨.mkv");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "testsrc=size=32x16:rate=10:duration=1",
            "-itsoffset", "0.25", "-f", "lavfi", "-i", "aevalsrc=0.25|-0.5:s=48000:d=0.3",
            "-c:v", "ffv1", "-c:a", "pcm_s16le", video);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, video);
        var track = new Track(Guid.NewGuid(), "延时", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "片段", ClipKind.Video, 2, .45) { AssetId = asset.Id, SourceIn = .1, Speed = 2 }]
        };
        var source = new MusicController(Guid.NewGuid(), "音轨源") { TrackId = track.Id, Beats = BeatMap.Manual(120, 0, 1) };
        var peak = Driver(source, MusicOutput.Peak);
        var pulse = Driver(source, MusicOutput.Pulse);
        var bpm = Driver(source, MusicOutput.Bpm);
        var file = Project(input, new() { Tracks = [track], Controllers = [source] }, asset);
        using var signals = await MusicSignals.LoadAsync(file, [peak, pulse, bpm], default);
        Assert.Equal(0, At(signals, peak, 2.05));
        Assert.Equal(.5, At(signals, peak, 2.1), 5);
        Assert.Equal(0, At(signals, peak, 2.4));
        Assert.Equal(1, At(signals, pulse, 2.075), 8);
        Assert.Equal(.5, At(signals, pulse, 2.095), 8);
        Assert.Equal(240, At(signals, bpm, 2.125));
        Assert.Equal(0, At(signals, pulse, 2.45));
    }

    [Fact]
    public async Task EventScoreDoesNotLoseAllNotesToALegacyMidiChannelFilter()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "notes.nvasset");
        await File.WriteAllTextAsync(path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":2,"TrackNames":["Pulse"],"Notes":[{"Start":0.25,"End":1.2,"Track":0,"Pitch":60,"Velocity":0.472440945}],"BarCount":1}}""");
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, path);
        var legacy = new MusicController(Guid.NewGuid(), "Event score") { AssetId = asset.Id, MidiChannel = 2 };
        var filtered = legacy with { Id = Guid.NewGuid(), Pitch = 65 };
        var file = Project(input, new() { Controllers = [legacy, filtered] }, asset);
        var gate = Driver(legacy, MusicOutput.MidiGate);
        var other = Driver(filtered, MusicOutput.MidiGate);
        using var signals = await MusicSignals.LoadAsync(file, [gate, other], default);
        Assert.Equal(1, At(signals, gate, .5));
        Assert.Equal(0, At(signals, gate, 1.5));
        Assert.Equal(0, At(signals, other, .5));
    }

    [Fact]
    public async Task MidiChannelsAndVelocityFollowTheSelectedNoteAndTempoMap()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "双通道.mid");
        using (var output = File.Create(path))
        {
            output.Write("MThd"u8);
            output.Write([0, 0, 0, 6, 0, 0, 0, 1, 0, 96]);
            output.Write("MTrk"u8);
            output.Write([0, 0, 0, 35, 0, 0xff, 0x58, 4, 3, 2, 24, 8, 0, 0x90, 60, 100,
                96, 0xff, 0x51, 3, 0xf, 0x42, 0x40, 0, 0x91, 67, 64,
                96, 0x80, 60, 0, 96, 0x81, 67, 0, 96, 0xff, 0x2f, 0]);
        }
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, path);
        var all = new MusicController(Guid.NewGuid(), "全部") { AssetId = asset.Id };
        var channel = all with { Id = Guid.NewGuid(), MidiChannel = 2, Pitch = 67, MidiTrack = 0 };
        var filtered = all with { Id = Guid.NewGuid(), MidiChannel = 2, Pitch = 60 };
        var file = Project(input, new() { Controllers = [all, channel, filtered] }, asset);
        var drivers = new[] { all, channel, filtered }.SelectMany(controller =>
            Enum.GetValues<MusicOutput>().Select(output => Driver(controller, output))).ToArray();
        using var signals = await MusicSignals.LoadAsync(file, drivers, default);
        Assert.Equal(1, At(signals, Driver(all, MusicOutput.MidiChannel), .75));
        Assert.Equal(2, At(signals, Driver(all, MusicOutput.MidiChannel), 1.5));
        Assert.Equal(0, At(signals, Driver(filtered, MusicOutput.MidiGate), .75));
        Assert.Equal(0, At(signals, Driver(channel, MusicOutput.MidiGate), .49));
        Assert.Equal(1, At(signals, Driver(channel, MusicOutput.MidiGate), .5));
        Assert.Equal(67, At(signals, Driver(channel, MusicOutput.MidiPitch), .75));
        Assert.Equal(64 / 127d, At(signals, Driver(channel, MusicOutput.MidiVelocity), .75), 6);
        Assert.Equal(0, At(signals, Driver(channel, MusicOutput.MidiGate), 2.5));
        Assert.Equal(3, At(signals, Driver(channel, MusicOutput.MidiNumerator), .75));
        Assert.Equal(4, At(signals, Driver(channel, MusicOutput.MidiDenominator), .75));
        Assert.Equal(2, At(signals, Driver(channel, MusicOutput.MidiBeat), .75));
        Assert.Equal(2, At(signals, Driver(channel, MusicOutput.MidiBar), 2.5));
        Assert.Equal(120, At(signals, Driver(channel, MusicOutput.Bpm), .25));
        Assert.Equal(60, At(signals, Driver(channel, MusicOutput.Bpm), .75));
        Assert.Equal(.25, At(signals, Driver(channel, MusicOutput.BeatPhase), .75), 6);
        Assert.Equal(.75, At(signals, Driver(channel, MusicOutput.Pulse), .52), 6);
    }

    [Fact]
    public async Task ManualAndCorrectedBeatMapsRoundTripWithoutReanalysis()
    {
        using var input = new AudioFixture();
        var old = JsonSerializer.Deserialize<TimelineSequence>("""{"Tracks":[],"Markers":[]}""")!;
        Assert.Empty(old.Controllers);
        var controller = new MusicController(Guid.NewGuid(), "手动") { Beats = BeatMap.Manual(120, .2, 4).Move(2, 1.3) };
        var pulse = Driver(controller, MusicOutput.Pulse);
        var phase = Driver(controller, MusicOutput.BeatPhase);
        var track = new Track(Guid.NewGuid(), "测试", TrackKind.Standard)
        {
            Drivers = new() { [nameof(ClipTransform.Rotation)] = [pulse, phase] }
        };
        var sequence = old with { Controllers = [controller], Tracks = [track] };
        var restored = JsonSerializer.Deserialize<TimelineSequence>(JsonSerializer.Serialize(sequence))!;
        var file = Project(input, restored);
        using var signals = await MusicSignals.LoadAsync(file);
        Assert.Equal(1, At(signals, pulse, 1.3));
        Assert.Equal(0, At(signals, pulse, 1.2));
        Assert.Equal(.5, At(signals, phase, 1), 8);
        Assert.Null(signals.Sample(new(new(track.Id, "rotation"), pulse with { ControllerId = Guid.NewGuid() }, 2, 2)));
        Assert.False(Directory.Exists(Path.Combine(input.DirectoryPath, "Caches")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MusicSignals.LoadAsync(file, new CancellationToken(true)));
    }

    [Fact]
    public async Task PerAssetCorrectionsSurviveTrackSplitsAndRepeatedUseAtDifferentSpeeds()
    {
        using var input = new AudioFixture();
        var first = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path);
        var second = first with { Id = Guid.NewGuid() };
        var clip = new Clip(Guid.NewGuid(), "第一段", ClipKind.Audio, 0, 1.5) { AssetId = first.Id };
        var track = new Track(Guid.NewGuid(), "交替", TrackKind.Standard)
        {
            Clips =
            [
                clip,
                clip with { Id = Guid.NewGuid(), Start = 2, AssetId = second.Id },
                clip with { Id = Guid.NewGuid(), Start = 4, SourceIn = .25, Speed = 2, Duration = .75 }
            ]
        };
        var controller = new MusicController(Guid.NewGuid(), "分轨")
        {
            TrackId = track.Id,
            Beats = BeatMap.Manual(60, .125, 2),
            AssetBeats = new()
            {
                [first.Id] = BeatMap.Manual(120, 0, 2).Move(2, 1.125),
                [second.Id] = BeatMap.Manual(90, .25, 2)
            }
        };
        var original = new TimelineSequence { Controllers = [controller], Tracks = [track] };
        var split = TimelineEdit.Split(original, clip.Id, .875);
        var loaded = JsonSerializer.Deserialize<TimelineSequence>(JsonSerializer.Serialize(split))!;
        var pulse = Driver(controller, MusicOutput.Pulse);
        var tempo = Driver(controller, MusicOutput.Bpm);
        using var signals = await MusicSignals.LoadAsync(Project(input, loaded, first, second), [pulse, tempo], default);
        Assert.Equal(1, At(signals, pulse, 1.125));
        Assert.Equal(0, At(signals, pulse, 1));
        Assert.Equal(1, At(signals, pulse, 2.25));
        Assert.Equal(0, At(signals, pulse, 2.125));
        Assert.Equal(1, At(signals, pulse, 4.4375));
        Assert.Equal(120, At(signals, tempo, 1));
        Assert.Equal(90, At(signals, tempo, 2));
        Assert.Equal(240, At(signals, tempo, 4));
    }

    private static ProjectFile Project(AudioFixture input, TimelineSequence sequence, params ProjectAsset[] assets) =>
        FixtureMedia.Stage(new(Path.Combine(input.DirectoryPath, "分轨.nvproj"),
            ProjectDocument.CreateDefault("音乐控制器") with { Assets = assets, Sequence = sequence }));

    private static PropertyDriver Driver(MusicController controller, MusicOutput output) =>
        new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = controller.Id, Output = output.ToString() };

    private static double At(MusicSignals signals, PropertyDriver driver, double time) =>
        signals.Sample(new(new(Guid.Empty, "test"), driver, time, -100))!.Value.Scalar;
}
