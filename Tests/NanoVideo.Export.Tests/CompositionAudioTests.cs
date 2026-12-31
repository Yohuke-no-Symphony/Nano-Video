using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Media.Tests;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class CompositionAudioTests
{
    private static TimelineDocument Timeline(string name, TimelineBlackboard board, params Clip[] clips) =>
        new(Guid.NewGuid(), name, "", 64, 64, new(30))
        {
            Sequence = new()
            {
                Blackboard = board, Tracks = [new(Guid.NewGuid(), name, TrackKind.Standard) { Clips = clips }]
            }
        };

    [Fact]
    public async Task BoundVolumeCurvesFollowEachInstancesClockThroughTrimmedClipsAndTracks()
    {
        using var audio = new AudioFixture(8);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, audio.Path);
        var voice = new Clip(Guid.NewGuid(), "Voice", ClipKind.Audio, 1.875, 5)
        {
            AssetId = asset.Id, SourceIn = .25, Curves = [new(nameof(Clip.Volume), [new(0, .01)])]
        };
        var gain = new TimelineVariable(Guid.NewGuid(), "Gain", BlackboardKind.Number, new() { Value = .1 });
        var bus = gain with { Id = Guid.NewGuid(), Name = "Bus" };
        var source = Timeline("Source", new(), voice) with { Range = new(1, 5) };
        source = source with
        {
            Sequence = source.Sequence with
            {
                Blackboard = new()
                {
                    Variables = [gain, bus],
                    Bindings =
                    [
                        new(gain.Id, new(new(voice.Id, nameof(Clip.Volume)))),
                        new(bus.Id, new(new(source.Sequence.Tracks[0].Id, nameof(Track.Volume))))
                    ]
                }
            }
        };
        var busCurve = new AnimationCurve(TimelineBlackboard.Key(bus.Id),
        [
            new(0, .25) { Interpolation = InterpolationKind.Cubic, OutTangent = .7 },
            new(2.5, 1) { InTangent = .3 }
        ]);
        var child = new Clip(Guid.NewGuid(), "Child", ClipKind.Composition, .75, 3.25)
        {
            CompositionId = source.Id, SourceIn = .5, Speed = .5,
            Curves = [busCurve, new(TimelineBlackboard.Key(gain.Id), [new(0, .01)])]
        };
        var level = gain with { Id = Guid.NewGuid(), Name = "Level" };
        var alpha = gain with { Id = Guid.NewGuid(), Name = "Alpha" };
        var intermediate = Timeline("Intermediate", new()
        {
            Variables = [level, alpha],
            Bindings =
            [
                new(level.Id, new(new(child.Id, TimelineBlackboard.Key(gain.Id)))),
                new(level.Id, new(new(child.Id, nameof(Clip.Volume)))),
                new(alpha.Id, new(new(child.Id, nameof(ClipTransform.Opacity))))
            ]
        }, child) with { Range = new(1, 4) };
        var curve = new AnimationCurve(TimelineBlackboard.Key(level.Id), [new(0, .25), new(1, 1)]);
        var animated = new Clip(Guid.NewGuid(), "Animated", ClipKind.Composition, .5, 1)
        {
            CompositionId = intermediate.Id, SourceIn = .25, Speed = 2, Curves = [curve]
        };
        var constant = animated with
        {
            Id = Guid.NewGuid(), Name = "Constant", Start = 1.5, Curves = [],
            BlackboardInputs = new() { [level.Id] = new() { Value = .75 } }
        };
        var main = Timeline("Master", new(), animated, constant);
        var document = new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Sequence = main.Sequence,
            Timelines = [main, intermediate, source], Assets = [asset]
        };
        var inputs = TimelineBlackboardEditor.InputFields(document, animated);
        Assert.True(inputs[0].Animatable);
        Assert.False(inputs[0].Drivable);
        Assert.True(inputs[1].Drivable);
        var file = ProjectStore.Open(FixtureMedia.Create(audio.DirectoryPath, document).Path);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var stereo = new float[2];
        foreach (var instance in new[] { constant, animated })
        {
            pipeline.Mix.Read((long)(instance.Start * AudioMix.SAMPLE_RATE) + 9, stereo);
            Assert.Equal(0, stereo[0]);
            foreach (var relative in new[] { .75, .25, .5 })
            {
                // The two playback rates cancel. Each source sample starts .125 s after the instance clock.
                var sample = (long)(relative * AudioMix.SAMPLE_RATE) + 9;
                var local = (double)sample / AudioMix.SAMPLE_RATE;
                var input = instance == animated ? curve.Evaluate(local) : .75;
                var volume = input * input * busCurve.Evaluate(.5 + 2 * local);
                var sourceSample = (short)(16384 * Math.Sin(Math.Tau * 937.5 * (.125 + local))) / 32768d;
                pipeline.Mix.Read((long)(instance.Start * AudioMix.SAMPLE_RATE) + sample, stereo);
                Assert.Equal(sourceSample * volume, stereo[0], 5);
                Assert.Equal(stereo[0], stereo[1]);
            }
        }
        var sequence = file.Document.Sequence;
        var track = sequence.Tracks[0];
        ProjectDocument ChangeCurves(params AnimationCurve[] curves) => file.Document with
        {
            Sequence = sequence with
            {
                Tracks = [track with { Clips = [track.Clips[0] with { Curves = curves }, track.Clips[1]] }]
            }
        };
        Assert.True(pipeline.TryUpdateVisuals(ChangeCurves(track.Clips[0].Curves[0],
            new(TimelineBlackboard.Key(alpha.Id), [new(0, .5)]))));
        Assert.False(pipeline.TryUpdateVisuals(ChangeCurves()));
        var output = Path.Combine(audio.DirectoryPath, "nested.mp4");
        await VideoExport.RunAsync(file, output, default);
        using var exported = await AudioSource.LoadAsync(output);
        foreach (var time in new[] { .75, 1.25, 1.75, 2.25 })
        {
            var expected = pipeline.Mix.Analyze(time, 1).Energy;
            Assert.InRange(exported.Analyze(time).Energy, expected - .01, expected + .01);
        }
    }
}
