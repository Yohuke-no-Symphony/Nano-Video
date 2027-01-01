using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class PropertyFrameTests
{
    private const string ROTATION = nameof(ClipTransform.Rotation);
    private const string POSITION = nameof(ClipTransform.Position);
    private const string OPACITY = nameof(ClipTransform.Opacity);

    [Fact]
    public void OrderedOperationsKeepEveryStepAndDoNotModifyManualKeys()
    {
        var curve = new AnimationCurve(ROTATION, [new(0, 0), new(2, 20)]);
        var ignored = Add(99) with { Enabled = false, Source = new(Guid.NewGuid(), "missing") };
        PropertyDriver[] drivers =
        [
            Add(2),
            new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 },
            new(Guid.NewGuid(), DriverOperation.Blend) { Value = 22, Weight = .25 },
            new(Guid.NewGuid(), DriverOperation.Replace) { Value = 8 },
            ignored,
            Add(7),
            new(Guid.NewGuid(), DriverOperation.Clamp) { Minimum = 0, Maximum = 12 },
            new(Guid.NewGuid(), DriverOperation.Multiply) { Value = 1.5 }
        ];
        var track = PictureTrack() with { Curves = [curve], Drivers = new() { [ROTATION] = drivers } };
        var sequence = Sequence(track);
        PropertyFrame.Validate(sequence);
        var frame = new PropertyFrame(sequence, 1);
        var result = frame.Evaluate(new(track.Id, ROTATION));
        Assert.Equal(10, result.Base.Scalar);
        Assert.Equal([12d, 6, 10, 8, 8, 15, 12, 18], result.Steps.Select(step => step.Value.Scalar));
        Assert.Equal(drivers, result.Steps.Select(step => step.Driver));
        Assert.False(result.Steps[4].Applied);
        Assert.Null(result.Steps[4].Input);
        Assert.Equal(18, result.Value.Scalar);
        Assert.Equal(18, frame.Transform(track.Id).Rotation);
        Assert.Same(result, frame.Evaluate(new(track.Id, ROTATION)));

        var reordered = track with { Drivers = new() { [ROTATION] = [drivers[1], drivers[0]] } };
        var changed = new PropertyFrame(Sequence(reordered), 1);
        Assert.Equal(7, changed.Transform(track.Id).Rotation);
        Assert.Same(curve, Assert.Single(track.Curves));
        Assert.Equal(10, curve.Evaluate(1));
        Assert.Equal(18, frame.Transform(track.Id).Rotation);
    }

    [Fact]
    public void VectorAndColorOperationsUseAllChannelsAndOnlyBroadcastScalars()
    {
        var material = new MaterialInstance(Guid.NewGuid());
        material.SetVector("Tint", .25f, .5f, .75f, 1f);
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = material,
            Drivers = new()
            {
                ["Tint"] =
                [
                    new(Guid.NewGuid(), DriverOperation.Multiply) { Value = new(2, .5, 2, 1) },
                    new(Guid.NewGuid(), DriverOperation.Clamp) { Minimum = 0, Maximum = new(1, 1, .9, 1) }
                ]
            }
        };
        var shot = new Clip(Guid.NewGuid(), "选段", ClipKind.Video, 10, 6)
        {
            SourceIn = 35, Speed = 2, LocalOffset = 2, Effects = [effect],
            Curves = [new(POSITION, [new(0, new Vector2(0, 2)), new(4, new Vector2(20, 10))])],
            Drivers = new()
            {
                [POSITION] = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = 2 }, Add(new(1, -1))],
                [OPACITY] = [Add(0) with { Source = new(effect.Id, "Tint"), Channel = 1 }],
                [nameof(Clip.Focus)] = [new(Guid.NewGuid(), DriverOperation.Replace) { Value = new(.2, .9) }]
            },
            Transform = new() { Opacity = .25 }
        };
        var frame = new PropertyFrame(Sequence(PictureTrack() with { Clips = [shot] }), 12);
        Assert.Equal(new Vector2(10, 6), frame.Evaluate(new(shot.Id, POSITION)).Base.Vector);
        Assert.Equal(new Vector2(21, 11), frame.Transform(shot.Id).Position);
        Assert.Equal(.5, frame.Transform(shot.Id).Opacity);
        Assert.Equal(new Vector2(.2, .9), frame.Read(shot.Id, nameof(Clip.Focus)).Vector);
        Assert.Equal(new[] { .5f, .25f, .9f, 1 }, frame.Read(effect.Id, "Tint").ToFloats());
        Assert.Equal(new[] { .25f, .5f, .75f, 1 }, material.Values["Tint"]);
        Assert.Equal(new PropertyValue(1, 2, 3), PropertyValue.From([1, 2, 3]));
        Assert.Equal(3, frame.Read(effect.Id, "rgb", new(1, 2, 3)).Count);
    }

    [Fact]
    public void OneGraphOnTwoObjectsUsesTheirOwnTimeDefaultsAndInstanceValues()
    {
        var track = PictureTrack() with { Curves = [new(ROTATION, [new(0, 0), new(20, 40)])] };
        var graph = Guid.NewGuid();
        var addAngle = Add(0) with { Source = new(track.Id, ROTATION) };
        var first = new EffectInstance(Guid.NewGuid(), graph)
        {
            Start = .5,
            Parameters = new() { ["Gain"] = 100 },
            Curves = [new("Gain", [new(0, 2), new(4, 10)])],
            Drivers = new() { ["Gain"] = [addAngle] }
        };
        var second = new EffectInstance(Guid.NewGuid(), graph)
        {
            Drivers = new() { ["Gain"] = [Add(0) with { Source = new(first.Id, "Gain") }] }
        };
        var clip = new Clip(Guid.NewGuid(), "镜头", ClipKind.Image, 10, 5) { Effects = [first] };
        var sequence = Sequence(track with { Effects = [second], Clips = [clip] });
        var count = 0;
        PropertyValue? Defaults(PropertyReference target)
        {
            count++;
            Assert.Equal(new(second.Id, "Gain"), target);
            return 4;
        }

        var frame = new PropertyFrame(sequence, 12.5, Defaults);
        Assert.Equal(35, frame.Read(second.Id, "Gain").Scalar);
        Assert.Equal(31, frame.Read(first.Id, "Gain").Scalar);
        Assert.Equal(6, frame.Evaluate(new(first.Id, "Gain")).Base.Scalar);
        Assert.Equal(35, frame.Read(second.Id, "Gain").Scalar);
        Assert.Equal(1, count);
        var instance = new PropertyFrame(sequence, 12.5, _ => 15);
        Assert.Equal(46, instance.Read(second.Id, "Gain").Scalar);
        Assert.Equal(35, frame.Read(second.Id, "Gain").Scalar);
        var earlier = new PropertyFrame(sequence, 10.5);
        Assert.Equal(23, earlier.Read(first.Id, "Gain").Scalar);
    }

    [Fact]
    public void ControllerMappingUsesLocalBypassIntervalsAndDoesNotAccumulateStateAcrossSeeks()
    {
        var controller = Guid.NewGuid();
        var live = Add(0) with
        {
            ControllerId = controller, Output = "Energy", Bypass = [new(2, 3)],
            Mapping = new()
            {
                InputMin = -1, InputMax = 1, OutputMin = new(0, -1), OutputMax = new(100, 1),
                Curve = [new(0, 0), new(.5, .25), new(1, 1)], Attack = .05, Release = .2
            }
        };
        var clip = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 10, 6)
        {
            Transform = new() { Position = new(10, 10) }, Drivers = new() { [POSITION] = [live] }
        };
        var json = JsonSerializer.Serialize(Sequence(PictureTrack() with { Clips = [clip] }));
        var sequence = JsonSerializer.Deserialize<TimelineSequence>(json)!;
        PropertyFrame.Validate(sequence);
        var samples = new List<double>();
        PropertyValue? Sample(DriverSignal request)
        {
            Assert.Equal(new(clip.Id, POSITION), request.Target);
            Assert.Equal(live.Id, request.Driver.Id);
            Assert.Equal(controller, request.Driver.ControllerId);
            Assert.Equal("Energy", request.Driver.Output);
            Assert.Equal(.05, request.Driver.Mapping!.Attack.TotalSeconds);
            Assert.Equal(.2, request.Driver.Mapping.Release.TotalSeconds);
            Assert.Equal(request.Time - 10, request.LocalTime);
            samples.Add(request.Time);
            return 0;
        }

        foreach (var time in new[] { 13, 12, 11, 12.99, 13 })
        {
            var frame = new PropertyFrame(sequence, time, signal: Sample);
            var step = Assert.Single(frame.Evaluate(new(clip.Id, POSITION)).Steps);
            var bypass = time is >= 12 and < 13;
            Assert.Equal(!bypass, step.Applied);
            Assert.Equal(bypass ? new Vector2(10, 10) : new Vector2(35, 9.5), frame.Transform(clip.Id).Position);
        }
        Assert.Equal([13d, 11, 13], samples);
    }

    [Fact]
    public void TrackGeneratorAndTransitionEffectsSampleFromTheirOwnStarts()
    {
        EffectInstance Ramp(double start) => new(Guid.NewGuid(), Guid.NewGuid())
        {
            Start = start, Curves = [new("Gain", [new(0, 0), new(10, 10)])],
            Drivers = new() { ["Gain"] = [Add(1)] }
        };
        var trackEffect = Ramp(1);
        var generator = Ramp(.5);
        var transition = Ramp(.1);
        var left = new Clip(Guid.NewGuid(), "生成器", ClipKind.Effect, 3, 3) { Generator = generator };
        var right = new Clip(Guid.NewGuid(), "图片", ClipKind.Image, 5, 3);
        var track = PictureTrack() with
        {
            Clips = [left, right], Effects = [trackEffect], Transitions = [new(Guid.NewGuid(), left.Id, right.Id, 1, transition)]
        };
        var frame = new PropertyFrame(Sequence(track), 5.5);
        Assert.Equal(5.5, frame.Read(trackEffect.Id, "Gain").Scalar, 8);
        Assert.Equal(3, frame.Read(generator.Id, "Gain").Scalar, 8);
        Assert.Equal(1.4, frame.Read(transition.Id, "Gain").Scalar, 8);
    }

    [Fact]
    public void CycleReportsTheWholePathAndEditPreviewRecoversOtherProperties()
    {
        var track = PictureTrack() with { Transform = new() { Rotation = 5 } };
        var shot = new Clip(Guid.NewGuid(), "远山", ClipKind.Image, 0, 6);
        var back = Add(0) with { Source = new(track.Id, ROTATION) };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Parameters = new() { ["Gain"] = 20 }, Drivers = new() { ["Gain"] = [back] }
        };
        shot = shot with
        {
            Effects = [effect],
            Drivers = new() { [POSITION] = [Add(0) with { Source = new(effect.Id, "Gain") }] }
        };
        track = track with
        {
            Clips = [shot],
            Drivers = new()
            {
                [ROTATION] = [Add(0) with { Source = new(shot.Id, POSITION), Channel = 0 }],
                [POSITION] = [Add(new(10, 30))]
            }
        };
        var sequence = Sequence(track);
        var frame = new PropertyFrame(sequence, 1);
        var expected = Assert.Throws<InvalidDataException>(() => PropertyFrame.Validate(sequence));
        var runtime = Assert.Throws<InvalidDataException>(() => frame.Read(track.Id, ROTATION));
        Assert.Equal(expected.Message, runtime.Message);
        var labels = runtime.Message.Split(" → ");
        Assert.Equal(4, labels.Length);
        Assert.Contains($"{track.Id}).Rotation", labels[0]);
        Assert.Contains($"{shot.Id}).Position", labels[1]);
        Assert.Contains($"{effect.Id}).Gain", labels[2]);
        Assert.Contains($"{track.Id}).Rotation", labels[3]);
        Assert.False(frame.TryTransform(track.Id, out var preview, out var reason));
        Assert.Equal(runtime.Message, reason);
        Assert.Equal(5, preview.Rotation);
        Assert.Equal(new Vector2(10, 30), preview.Position);
        Assert.Equal(preview.Position, frame.Read(track.Id, POSITION).Vector);
        var repaired = effect with { Drivers = new() { ["Gain"] = [back with { Enabled = false }] } };
        var fixedSequence = Sequence(track with { Clips = [shot with { Effects = [repaired] }] });
        PropertyFrame.Validate(fixedSequence);
        Assert.Equal(25, new PropertyFrame(fixedSequence, 1).Transform(track.Id).Rotation);
    }

    [Fact]
    public void MissingInputsAndBadChannelShapesDoNotReplaceTheManualValue()
    {
        var missing = Guid.NewGuid();
        var track = PictureTrack() with
        {
            Volume = .5, Transform = new() { Rotation = 12 },
            Drivers = new()
            {
                [ROTATION] = [Add(1), Add(0) with { Source = new(missing, ROTATION) }],
                [POSITION] = [Add(new(1, 2, 3))],
                [nameof(Track.Volume)] = [Add(0) with { ControllerId = missing, Output = "力度" }],
                [OPACITY] = [Add(0) with { Channel = 3 }]
            }
        };
        var frame = new PropertyFrame(Sequence(track), 0);
        Assert.False(frame.TryRead(track.Id, ROTATION, out var angle, out var reason));
        Assert.Contains(missing.ToString(), reason);
        Assert.Equal(12, angle.Scalar);
        Assert.False(frame.TryRead(track.Id, POSITION, out var pair, out _));
        Assert.Equal(new Vector2(0, 0), pair.Vector);
        Assert.False(frame.TryRead(track.Id, nameof(Track.Volume), out var volume, out var output));
        Assert.Contains("力度", output);
        Assert.Equal(.5, volume.Scalar);
        Assert.False(frame.TryRead(track.Id, OPACITY, out var opacity, out _));
        Assert.Equal(1, opacity.Scalar);
        Assert.False(frame.TryRead(missing, "amount", out var amount, out _, 42));
        Assert.Equal(42, amount.Scalar);
    }

    [Fact]
    public void LongChainsAndSharedDependenciesAreEvaluatedOncePerFrameWithoutRecursion()
    {
        const int LENGTH = 4096;
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid());
        var controller = Guid.NewGuid();
        for (var index = 0; index < LENGTH; index++)
        {
            var key = $"p{index}";
            effect.Parameters[key] = 1;
            effect.Drivers[key] = index == LENGTH - 1
                ? [Add(0) with { ControllerId = controller, Output = "Value" }]
                : [Add(0) with { Source = new(effect.Id, $"p{index + 1}") }];
        }
        var sequence = Sequence(PictureTrack() with { Effects = [effect] });
        PropertyFrame.Validate(sequence);
        var calls = 0;
        var frame = new PropertyFrame(sequence, 0, signal: _ => ++calls);
        Assert.Equal(LENGTH + 1, frame.Read(effect.Id, "p0").Scalar);
        Assert.Equal(LENGTH, frame.Read(effect.Id, "p1").Scalar);
        Assert.Equal(1, calls);
    }

    private static TimelineSequence Sequence(Track track) => new() { Tracks = [track] };
    private static Track PictureTrack() => new(Guid.NewGuid(), "主画面", TrackKind.Standard);
    private static PropertyDriver Add(PropertyValue value) => new(Guid.NewGuid(), DriverOperation.Add) { Value = value };
}
