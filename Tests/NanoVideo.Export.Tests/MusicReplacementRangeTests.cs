using System.Globalization;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class MusicReplacementRangeTests
{
    [Fact]
    public async Task MovingTheSelectedSourceToZeroMatchesTheFullRangeInPreviewMixAndSavedExport()
    {
        const int RATE = AudioMix.SAMPLE_RATE;
        var root = Directory.CreateTempSubdirectory("nv-replace-range-");
        try
        {
            var path = Path.Combine(root.FullName, "calibration.wav");
            await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
                "aevalsrc=if(between(t\\,60.25\\,60.28)+between(t\\,62\\,62.01)\\,0.75\\,0):d=85:s=48000", path);
            var prior = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, Path.Combine(root.FullName, "old.wav"), true);
            await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:d=24", prior.Path);
            var next = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, path, true);
            var controller = new MusicController(Guid.NewGuid(), "Track") { AssetId = prior.Id };
            var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace)
            {
                ControllerId = controller.Id, Output = nameof(MusicOutput.Peak)
            };
            var clip = new Clip(Guid.NewGuid(), "Audio", ClipKind.Audio, 0, 24) { AssetId = prior.Id };
            var music = new Track(Guid.NewGuid(), "Audio", TrackKind.Standard) { Clips = [clip] };
            var card = new Clip(Guid.NewGuid(), "Meter", ClipKind.Shape, 0, 24)
            {
                Shape = new() { Fill = 0xFFFF0000 },
                Drivers = new() { ["Opacity"] = [driver] }
            };
            var picture = new Track(Guid.NewGuid(), "Picture", TrackKind.Standard) { Clips = [card] };
            var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Range", 64, 48, new(24))
            {
                MasterId = prior.Id, Assets = [prior, next],
                Sequence = new()
                {
                    Controllers = [controller],
                    Tracks = [music, picture],
                    Markers = [new(Guid.NewGuid(), "Start", 0, MarkerKind.Chapter),
                        new(Guid.NewGuid(), "Hit", .25, MarkerKind.Chapter)]
                }
            });
            var plan = new MusicReplacementPlan(project.Document, clip.Id);
            var selected = plan.Replace(new(next.Id, 60, 84), 85, null, true, plan.Inputs.ToHashSet());
            using var old = await FramePipeline.LoadAsync(project, default);
            Assert.False(old.TryUpdateVisuals(selected));
            ProjectStore.Save(project with { Document = selected });
            var reopened = ProjectStore.Open(project.Path);
            var document = reopened.Document;
            var track = document.Sequence.Tracks[0];
            var audio = Assert.Single(track.Clips);
            Assert.Equal(62, audio.SourceTime(2));
            var full = document with
            {
                Range = new(60, 84),
                Sequence = document.Sequence with
                {
                    Tracks = [track with { Clips = [audio with { Duration = 85, SourceIn = 0 }] },
                        picture with { Clips = [card with { Start = 60 }] }]
                }
            };
            using var cut = await FramePipeline.LoadAsync(reopened, default);
            using var reference = await FramePipeline.LoadAsync(reopened with { Document = full }, default);
            Assert.Equal(24, cut.Duration);
            Assert.Equal(24, reference.Duration);
            var target = new PropertyReference(card.Id, "Opacity");
            foreach (var frame in new[] { 0, 6, 12, 48 })
            {
                var time = frame / 24d;
                var current = cut.PropertyInputs(document).At(time).Evaluate(target).Value.X;
                var original = reference.PropertyInputs(full).At(time + 60).Evaluate(target).Value.X;
                Assert.Equal(original, current, 6);
                if (frame is 6 or 48)
                {
                    Assert.True(current > .4, $"Frame {frame} peak {current}");
                }
                else
                {
                    Assert.Equal(0, current, 6);
                }
                Assert.Equal(await Pixel(reference, frame), await Pixel(cut, frame));
            }
            var first = new float[2 * RATE * 3];
            var second = new float[first.Length];
            cut.Mix.Read(0, first);
            reference.Mix.Read(60L * RATE, second);
            Assert.Equal(second, first);
            Assert.Equal(RATE / 4, Array.FindIndex(first, sample => sample > .25) / 2);
            Assert.True(first[4 * RATE] > .25);

            var output = Path.Combine(root.FullName, "replacement.mp4");
            await VideoExport.RunAsync(reopened, output, default);
            using var metadata = await ExportTools.ProbeAsync(output);
            var chapters = metadata.RootElement.GetProperty("chapters").EnumerateArray().ToArray();
            Assert.Equal("Hit", chapters[1].GetProperty("tags").GetProperty("title").GetString());
            Assert.Equal(.25, double.Parse(chapters[1].GetProperty("start_time").GetString()!, CultureInfo.InvariantCulture), 3);
            var wave = Path.Combine(root.FullName, "export.raw");
            await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output, "-map", "0:a:0",
                "-ac", "1", "-ar", "48000", "-f", "s16le", "-t", "0.5", wave);
            var samples = File.ReadAllBytes(wave);
            var peak = Enumerable.Range(0, samples.Length / 2).First(i => BitConverter.ToInt16(samples, i * 2) > 6000);
            Assert.InRange(peak, RATE / 4 - 2, RATE / 4 + 2);

            static async Task<SKColor> Pixel(FramePipeline pipeline, long frame)
            {
                var draw = await pipeline.EvaluateAsync(new(frame, new(24)), default);
                using var bitmap = new SKBitmap(64, 48);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.GetPixel(32, 24);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
