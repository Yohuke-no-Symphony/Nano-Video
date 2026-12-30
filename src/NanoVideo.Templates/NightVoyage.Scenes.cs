using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public static partial class NightVoyage
{
    private static TimelineDocument Intro(Guid styleId)
    {
        var title = new Clip(Guid.NewGuid(), story.Heading, ClipKind.Text, 0, DURATION)
        {
            Text = new(Name) { StyleId = styleId, ShrinkToFit = true },
            Box = new(900, 250)
        };
        var english = new Clip(Guid.NewGuid(), story.Subheading, ClipKind.Text, 0, DURATION)
        {
            Text = new(story.Subtitle) { FontAssetId = DefaultFonts.SansId, FontSize = 28, Tracking = 9, Color = 0xFFF2E9D1 },
            Box = new(910, 74), Transform = new() { Position = new(0, 145) }
        };
        var album = new Clip(Guid.NewGuid(), story.Series, ClipKind.Text, 0, DURATION)
        {
            Text = new(story.Collection) { FontSize = 26, Tracking = 12, Color = 0xFFFFDA97, FontAssetId = DefaultFonts.SerifId },
            Box = new(360, 70), Transform = new() { Position = new(0, -147) }
        };
        Track Line(int side)
        {
            var stroke = new Clip(Guid.NewGuid(), story.Line, ClipKind.Shape, 0, DURATION)
            {
                Shape = new() { Fill = 0xCCFFE4AD }, Box = new(105, 1.5),
                Transform = new() { Position = new(side * 164, -147) },
                Curves = [Motion(nameof(ClipTransform.Scale), new(.68, 1), new(1, 1), 1.4)]
            };
            return Layer(stroke);
        }
        return new(Guid.NewGuid(), story.Intro, Root + "/" + story.Intro + ".nvtimeline", 920, 480, rate)
        {
            Sequence = new()
            {
                Tracks = [Layer(title), Layer(english), Layer(album), Line(-1), Line(1)],
                Parameters = [Publish(title, nameof(TextLayer.Content)), Publish(english, nameof(TextLayer.Content))]
            }
        };
    }

    private static TimelineDocument Scene(bool rain, TimelineDocument intro, ProjectAsset background, ProjectAsset sound,
        ProjectAsset boat, ProjectAsset stars, Guid graph, Guid? pulse, Guid? material)
    {
        var name = rain ? story.SecondTitle : Name;
        var controller = new MusicController(Guid.NewGuid(), rain ? story.Rain : story.Tide)
        {
            AssetId = sound.Id, Beats = BeatMap.Manual(120, 0, DURATION)
        };
        var title = new Clip(Guid.NewGuid(), story.Intro, ClipKind.Composition, 0, DURATION)
        {
            CompositionId = intro.Id,
            IncludeAudio = false,
            Box = new(intro.Width, intro.Height),
            Transform = new() { Position = new(-464, -295) },
            PropertyOverrides = rain ?
            [
                new(intro.Sequence.Parameters[0].Address) { Text = name },
                new(intro.Sequence.Parameters[1].Address) { Text = story.SecondSubtitle }
            ] : []
        };
        var art = new Clip(Guid.NewGuid(), story.Background, ClipKind.Image, 0, DURATION)
        {
            AssetId = background.Id,
            Box = new(WIDTH, HEIGHT, ImageFit.Cover),
            Curves = [Motion(nameof(ClipTransform.Scale), new(1, 1), new(1.05, 1.05), DURATION)]
        };
        var light = Lights(stars.Id, controller.Id, graph, pulse, material);
        var boatLayer = Sail(new(Guid.NewGuid(), story.Sail, ClipKind.Image, 0, DURATION)
        {
            AssetId = boat.Id
        }, false);
        var signal = new Clip(Guid.NewGuid(), sound.Name, ClipKind.Audio, 0, DURATION)
        {
            AssetId = sound.Id, SourceDuration = DURATION
        };
        var chapters = rain ? story.SecondChapters : story.Chapters;
        return new(Guid.NewGuid(), name, $"{Root}/{name}.nvtimeline", WIDTH, HEIGHT, rate)
        {
            MasterId = sound.Id,
            Sequence = new()
            {
                Tracks = rain
                    ? [Layer(title), Layer(light), Layer(art), Layer(signal)]
                    : [Layer(title), Layer(boatLayer), Layer(light), Layer(art), Layer(signal)],
                Parameters = [Publish(art, nameof(Clip.AssetId))],
                Markers = chapters.Select((text, index) =>
                    new TimelineMarker(Guid.NewGuid(), text, index * 2, MarkerKind.Chapter)
                    {
                        Color = rain ? 0xFFFF9C91 : 0xFF8EDBCB
                    }).ToArray(),
                Controllers = [controller]
            }
        };
    }

    private static Clip Lights(Guid artwork, Guid controller, Guid graph, Guid? pulse, Guid? material)
    {
        var effects = new List<EffectInstance> { new(Guid.NewGuid(), graph) };
        var music = new PropertyDriver(Guid.NewGuid(), DriverOperation.Multiply)
        {
            ControllerId = controller, Output = nameof(MusicOutput.Rms),
            Mapping = new()
            {
                InputMax = .029, OutputMin = new(pulse.HasValue ? 0 : .62), OutputMax = new(1),
                Attack = .024, Release = .35
            }
        };
        var driver = music;
        var components = new List<ScriptComponent>();
        if (pulse is { } script && material is { } glow)
        {
            var component = new ScriptComponent(Guid.NewGuid(), script)
            {
                Parameters = new() { ["gain"] = new(.38) },
                Music = new() { ["energy"] = music with { Operation = DriverOperation.Replace } }
            };
            components.Add(component);
            effects.Add(new(Guid.NewGuid(), Guid.Empty) { Material = new(glow) });
            driver = new(Guid.NewGuid(), DriverOperation.Multiply) { ControllerId = component.Id, Output = "light" };
        }
        return new(Guid.NewGuid(), story.Stars, ClipKind.Image, 0, DURATION)
        {
            AssetId = artwork,
            Box = new(2050, 1200, ImageFit.Cover),
            Effects = [.. effects],
            Components = [.. components],
            Curves = [Motion(nameof(ClipTransform.Position), new(-38, 36), new(37, -42), DURATION)],
            Drivers = new() { [nameof(ClipTransform.Opacity)] = [driver] }
        };
    }

    private static Clip Sail(Clip clip, bool vertical)
    {
        var start = vertical ? new Vector2(-125, 499) : new Vector2(96, 250);
        var end = vertical ? new Vector2(51, 509) : new Vector2(313, 265);
        return clip with
        {
            Box = new(328, 262),
            Transform = new() { Position = start },
            Curves =
            [
                Motion(nameof(ClipTransform.Position), start, end, DURATION),
                new(nameof(ClipTransform.Rotation), Enumerable.Range(0, 13).Select(i => new Keyframe(i * 2, i % 2 == 0 ? -2 : 2)
                    { Interpolation = InterpolationKind.Smooth }).ToArray())
            ]
        };
    }

    private static ProjectDocument Portrait(ProjectDocument branch)
    {
        var wide = branch.Assets.Single(a => a.Name == story.Sea).Id;
        var tall = branch.Assets.Single(a => a.Name == story.VerticalSea).Id;
        var sail = branch.Assets.Single(a => a.Name == story.Sail + ".png").Id;
        Clip Adapt(Clip clip) => clip.Kind switch
        {
            ClipKind.Composition => clip with { Transform = new() { Position = new(0, -588) } },
            ClipKind.Image when clip.AssetId == wide => clip with { AssetId = tall, Box = new(HEIGHT, WIDTH, ImageFit.Cover) },
            ClipKind.Image when clip.AssetId == sail => Sail(clip, true),
            ClipKind.Image => clip with { Box = new(1200, 2050, ImageFit.Cover) },
            _ => clip
        };
        var tracks = branch.Sequence.Tracks.Select(t => t with { Clips = t.Clips.Select(Adapt).ToArray() });
        var meteors = new Track(Guid.NewGuid(), story.ShootingStars, TrackKind.Standard)
        {
            Clips = Enumerable.Range(0, 4).Select(i => new Clip(Guid.NewGuid(), story.Meteor, ClipKind.Shape, i * 6 + .5, .95)
            {
                Shape = new() { Fill = 0xD6FFF1D4 },
                Box = new(130, 1.4),
                Transform = new() { Rotation = -24 },
                Curves =
                [
                    Motion(nameof(ClipTransform.Position), new(345, -550), new(-84, -355), .95),
                    new(nameof(ClipTransform.Opacity), [new(0, 0), new(.28, 1), new(.95, 0)])
                ]
            }).ToArray()
        };
        return branch with { Width = HEIGHT, Height = WIDTH, Sequence = branch.Sequence with { Tracks = [meteors, .. tracks] } };
    }

    private static Track Layer(Clip clip) => new(Guid.NewGuid(), clip.Name, TrackKind.Standard) { Clips = [clip] };

    private static CompositionParameter Publish(Clip clip, string property) =>
        new(Guid.NewGuid(), clip.Name, new(new(clip.Id, property)));

    private static AnimationCurve Motion(string property, Vector2 start, Vector2 end, double duration) =>
        new(property,
        [
            new(0, start) { Interpolation = InterpolationKind.Smooth, InterpolationY = InterpolationKind.Smooth },
            new(duration, end)
        ]);
}
