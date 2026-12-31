using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media.Tests;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class ComponentSourceTests
{
    [Fact]
    public void SourcesHaveContentFiltersAndKeepLegacyObjectContracts()
    {
        var sound = new Clip(Guid.NewGuid(), "Audio", ClipKind.Audio, 0, 2);
        var lyrics = new Clip(Guid.NewGuid(), "Lyrics", ClipKind.Text, 0, 2) { Text = new("A") };
        var audio = Row(sound);
        var text = Row(lyrics);
        var movie = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/movie.mp4");
        var project = new ProjectDocument("Sources", 64, 64, new(24))
        {
            Assets = [movie], Sequence = new() { Tracks = [audio, text] }
        };
        Assert.True(ComponentObjects.Accepts(ComponentObjectKind.AudioSource, project, audio.Id));
        Assert.True(ComponentObjects.Accepts(ComponentObjectKind.AudioSource, project, sound.Id));
        Assert.True(ComponentObjects.Accepts(ComponentObjectKind.AudioSource, project, movie.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.AudioSource, movie with { ImportSettings = new() { VideoAudio = false } }));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.AudioSource, project, text.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.AudioSource, audio with { Kind = TrackKind.Group }));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.Audio, project, sound.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.Texture, project, lyrics.Id));
        Assert.True(ComponentObjects.Accepts(ComponentObjectKind.ImageSource, project, lyrics.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.ImageSource, project, sound.Id));
        Assert.True(ComponentObjects.Accepts(ComponentObjectKind.TextTiming, project, lyrics.Id));
        Assert.True(ComponentObjects.Accepts(ComponentObjectKind.TextTiming, project, text.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.TextTiming, project, movie.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.TextTrack, project, lyrics.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.TextClip, project, text.Id));
        Assert.False(ComponentObjects.Accepts(ComponentObjectKind.MidiSource, project, movie.Id));
    }

    [Fact]
    public void BlackboardDefaultsKeepProjectMediaAndExcludeLocalObjects()
    {
        var movie = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/movie.mp4");
        var clip = new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, 2) { AssetId = movie.Id };
        var track = Row(clip);
        var project = new ProjectDocument("Sources", 64, 64, new(24))
        {
            Assets = [movie], Sequence = new() { Tracks = [track] }
        };
        var port = new ScriptPort("source", "Sound", "Object", false, "Sound") { ObjectKind = ComponentObjectKind.AudioSource };
        var component = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid());
        foreach (var id in new[] { clip.Id, track.Id, Guid.NewGuid() })
        {
            var local = component with { Objects = new() { [port.Id] = id } };
            var field = Assert.IsType<CompositionField>(ComponentBlackboard.Field(local, port, project));
            Assert.Equal(AssetKind.Audio, field.AssetKind);
            Assert.Equal(AssetKind.Video, field.AlternativeAssetKind);
            Assert.Null(TimelineBlackboardEditor.Create(field, "Sound").DefaultValue.AssetId);
        }
        var source = component with { Objects = new() { [port.Id] = movie.Id } };
        var media = Assert.IsType<CompositionField>(ComponentBlackboard.Field(source, port, project));
        var variable = TimelineBlackboardEditor.Create(media, "Sound");
        Assert.Equal(movie.Id, variable.DefaultValue.AssetId);
        Assert.Equal(AssetKind.Video, variable.AssetKind);
        Assert.True(media.Accepts(AssetKind.Audio));
        Assert.True(TimelineBlackboardEditor.Compatible(variable, media));
    }

    [Fact]
    public async Task ReopenedAndFrozenWorkerSampleOriginalObjectsAtEverySimulationStep()
    {
        using var audio = new AudioFixture();
        var sound = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, audio.Path);
        var path = Path.Combine(audio.DirectoryPath, "picture.png");
        using (var bitmap = new SKBitmap(9, 5))
        {
            bitmap.Erase(SKColors.Blue);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
        }
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, path);
        var soundClip = new Clip(Guid.NewGuid(), "Cut", ClipKind.Audio, .5, .75)
        {
            AssetId = sound.Id, SourceIn = .25, Speed = 2
        };
        var lyrics = new Clip(Guid.NewGuid(), "Words", ClipKind.Text, .5, .75) { Text = new("A") };
        var row = Row(soundClip);
        var text = Row(lyrics) with { Visible = false };
        const string SOURCE = """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Test/SourceClock")]
            [SimulationRate(4)]
            public sealed class SourceClock : IStatefulComponent
            {
                [Input("track", "Track", ObjectKind = ComponentObjectKind.AudioSource)]
                public Guid Track { get; set; }
                [Input("cut", "Cut", ObjectKind = ComponentObjectKind.AudioSource)]
                public Guid Cut { get; set; }
                [Input("raw", "Raw", ObjectKind = ComponentObjectKind.AudioSource)]
                public Guid Raw { get; set; }
                [Input("image", "Image", ObjectKind = ComponentObjectKind.ImageSource)]
                public Guid Image { get; set; }
                [Input("layer", "Layer", ObjectKind = ComponentObjectKind.ImageSource)]
                public Guid Layer { get; set; }
                [Input("text", "Text", ObjectKind = ComponentObjectKind.TextTiming)]
                public Guid Text { get; set; }
                [Input("word", "Word", ObjectKind = ComponentObjectKind.TextTiming)]
                public Guid Word { get; set; }
                [Input("invalid", "Invalid", ObjectKind = ComponentObjectKind.MidiSource)]
                public Guid Invalid { get; set; }
                [Output("sum", "Sum")]
                public double Sum { get; private set; }

                private double total;

                public void Initialize(FrameContext frame, ComponentInputs inputs) => total = 0;

                public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds)
                {
                    var sound = inputs.GetAudioSource("track");
                    var cut = inputs.GetAudioSource("cut");
                    var text = inputs.GetTextTiming("text");
                    var layer = inputs.GetImageSource("layer");
                    if (sound == null)
                    {
                        if (cut != null || text != null || layer != null || inputs.GetTextTiming("word") != null)
                        {
                            throw new InvalidOperationException("Unexpected signal during a gap");
                        }
                        return;
                    }
                    var active = sound.Sources[0];
                    if (sound.ObjectId != Track || active.ClipId != Cut || active.AssetId != Raw ||
                        active.TrackId != Track || cut.ObjectId != Cut || active.SourceTime != cut.Time ||
                        active.Speed != 2 || text.ClipId != Word || inputs.GetTextTiming("word").ClipId != Word ||
                        layer.ObjectId != Text || layer.Sources[0].ClipId != Word || layer.Sources[0].AssetId != null ||
                        sound.Audio.Waveform.Length == 0 || sound.Audio.Spectrum.Length == 0)
                    {
                        throw new InvalidOperationException("Incorrect clip clock or binding");
                    }
                    total += active.SourceTime.TotalSeconds;
                }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    var image = inputs.GetImageSource("image").Sources[0];
                    var raw = inputs.GetAudioSource("raw");
                    if (image.ClipId != null || image.AssetId != Image || image.Media.Width != 9 ||
                        raw.Time.TotalSeconds != frame.SourceSeconds || raw.Sources[0].AssetId != Raw ||
                        inputs.GetMediaSource("invalid") != null || Invalid != Image || inputs.GetMidiSource("image") != null)
                    {
                        throw new InvalidOperationException("Unexpected direct source");
                    }
                    Sum = total;
                }

                public byte[] CaptureState() => BitConverter.GetBytes(total);
                public void RestoreState(ReadOnlySpan<byte> state) => total = BitConverter.ToDouble(state);
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "SourceClock", SOURCE, []) { Path = "Assets/SourceClock.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Objects = new()
            {
                ["track"] = row.Id, ["cut"] = soundClip.Id, ["raw"] = sound.Id, ["image"] = image.Id,
                ["text"] = text.Id, ["word"] = lyrics.Id, ["layer"] = text.Id, ["invalid"] = image.Id
            }
        };
        var document = Document(script, component, [sound, image], row, text);
        var file = ProjectStore.Open(FixtureMedia.Create(audio.DirectoryPath, document).Path);
        using var frozen = await VersionExport.FreezeAsync(file, true);
        Assert.Contains(frozen.File.Document.Assets, asset => asset.Id == image.Id);
        foreach (var input in new[] { file, frozen.File })
        {
            using var pipeline = await FramePipeline.LoadAsync(input, default, true);
            var logs = new List<ScriptLog>();
            pipeline.ScriptLogged += logs.Add;
            foreach (var (index, expected) in new[] { (30, 2.25), (6, 0), (18, 1), (24, 2.25), (30, 2.25) })
            {
                Assert.Equal(expected, await Read(pipeline, input.Document, component.Id, index, "sum"), 7);
            }
            Assert.Single(logs, item => item.ComponentId == component.Id && item.Level == "Warning");
        }
    }

    [Fact]
    public async Task OverlapsMixBeforeAnalysisAndMergeNotesWithExclusiveEnds()
    {
        using var fixture = new AudioFixture();
        var asset = FixtureMedia.Import(fixture.DirectoryPath, fixture.Path);
        var first = new Clip(Guid.NewGuid(), "Sound", ClipKind.Audio, .25, .5) { AssetId = asset.Id, Muted = true };
        var sounds = Row(first, first with { Id = Guid.NewGuid(), Start = .5, SourceIn = .258 });
        var path = Path.Combine(fixture.DirectoryPath, "events.nvasset");
        await File.WriteAllTextAsync(path, """
            {"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":2,"TrackNames":["test"],"Notes":[
                {"Start":0,"End":0.5,"Track":0,"Pitch":48,"Velocity":0.5},
                {"Start":1,"End":1.5,"Track":0,"Pitch":72,"Velocity":0.5}],"BarCount":1}}
            """);
        var score = FixtureMedia.Import(fixture.DirectoryPath, path);
        var a = new Clip(Guid.NewGuid(), "Notes", ClipKind.Midi, .25, .5) { AssetId = score.Id };
        var notes = Row(a, a with { Id = Guid.NewGuid(), Start = .5, SourceIn = 1 });
        const string SOURCE = """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Test/MixProbe")]
            public sealed class MixProbe
            {
                [Input("audio", "Audio", ObjectKind = ComponentObjectKind.AudioSource)]
                public Guid Audio { get; set; }
                [Input("midi", "Midi", ObjectKind = ComponentObjectKind.MidiSource)]
                public Guid Midi { get; set; }
                [Output("energy", "Energy")]
                public double Energy { get; private set; }
                [Output("pitch", "Pitch")]
                public double Pitch { get; private set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    var notes = inputs.GetMidiSource("midi");
                    var sound = inputs.GetAudioSource("audio");
                    Energy = sound == null ? -1 : sound.Audio.Energy;
                    Pitch = 0;
                    if (notes != null)
                    {
                        if (notes.Sources.Length != sound.Sources.Length || notes.Time != sound.Time)
                        {
                            throw new InvalidOperationException("Unaligned sources");
                        }
                        foreach (var note in notes.Notes)
                        {
                            Pitch += note.Pitch;
                        }
                    }
                }
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "MixProbe", SOURCE, []) { Path = "Assets/MixProbe.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Objects = new() { ["audio"] = sounds.Id, ["midi"] = notes.Id }
        };
        var document = Document(script, component, [asset, score], sounds, notes);
        var file = new ProjectFile(Path.Combine(fixture.DirectoryPath, "Test.nvproj"), document);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        Assert.Equal(-1, await Read(pipeline, document, component.Id, 0, "energy"));
        Assert.InRange(await Read(pipeline, document, component.Id, 9, "energy"), .3, .4);
        Assert.InRange(await Read(pipeline, document, component.Id, 15, "energy"), 0, .001);
        Assert.Equal(48, await Read(pipeline, document, component.Id, 6, "pitch"));
        Assert.Equal(120, await Read(pipeline, document, component.Id, 12, "pitch"));
        Assert.Equal(72, await Read(pipeline, document, component.Id, 18, "pitch"));
        Assert.Equal(0, await Read(pipeline, document, component.Id, 24, "pitch"));
        var moved = notes with { Clips = [a, notes.Clips[1] with { Start = .75 }] };
        Assert.False(pipeline.TryUpdateVisuals(document with
        {
            Sequence = document.Sequence with { Tracks = [document.Sequence.Tracks[0], sounds, moved] }
        }, draft: true));
    }

    private static Track Row(params Clip[] clips) =>
        new(Guid.NewGuid(), clips[0].Name, TrackKind.Standard) { Clips = clips };

    private static ProjectDocument Document(ScriptAsset script, ScriptComponent component, ProjectAsset[] assets,
        params Track[] tracks)
    {
        var owner = new Clip(Guid.NewGuid(), "Owner", ClipKind.Shape, 0, 2) { Shape = new(), Components = [component] };
        return new("Sources", 64, 64, new(24))
        {
            Scripts = [script], Assets = assets, Sequence = new() { Tracks = [Row(owner), .. tracks] }
        };
    }

    private static async Task<double> Read(FramePipeline pipeline, ProjectDocument document, Guid id, int frame, string key)
    {
        await pipeline.EvaluateAsync(new(frame, document.FrameRate), default);
        return Assert.IsType<ComponentFrame>(pipeline.PropertyInputs(document).Latest).Read(id, key)!.Value.Scalar;
    }
}
