using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class LocalCaseTests
{
    [LocalCaseFact]
    public async Task ComponentMigrationRetainsEditsTimingAndPixelsAcrossReopenSeekAndFrozenExport()
    {
        var root = Directory.CreateTempSubdirectory("nv-case-test-");
        try
        {
            var before = Copy(LocalCaseFactAttribute.ORIGINAL, "source");
            var copy = Copy(LocalCaseFactAttribute.PROJECT, "edited");
            var edited = ProjectStore.Open(copy.Path);
            Assert.Equal(before.Document.Timelines.Select(t => t.Id), edited.Document.Timelines.Select(t => t.Id));
            Assert.Contains(edited.Document.Timelines.SelectMany(t => t.Sequence.Tracks),
                t => t.Components.Length > 0 || t.Clips.Any(c => c.Components.Length > 0));
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            var token = timeout.Token;
            foreach (var timeline in before.Document.Timelines)
            {
                var source = before with { Document = TimelineFiles.Select(before.Document, timeline.Id) };
                var current = edited with { Document = TimelineFiles.Select(edited.Document, timeline.Id) };
                Assert.Equal(source.Document.FrameRate, current.Document.FrameRate);
                Assert.Equal(source.Document.Sequence.Tracks.Select(t => t.Id), current.Document.Sequence.Tracks.Select(t => t.Id));
                Assert.Equal(Clips(source), Clips(current));
                using var reference = await FramePipeline.LoadAsync(source, token, true);
                using var result = await FramePipeline.LoadAsync(current, token, true);
                foreach (var track in result.BeatTracks)
                {
                    _ = result.BeatAt(0, track.Id);
                }
                Assert.Equal(reference.Duration, result.Duration);
                Assert.Equal(reference.Mix.HasAudio, result.Mix.HasAudio);
                Assert.Equal(reference.Size, result.Size);
                var fps = timeline.FrameRate.Numerator / (double)timeline.FrameRate.Denominator;
                var last = (long)Math.Ceiling(reference.Duration * fps) - 1;
                var seconds = new List<VideoTime> { 0, 8, 40 };
                foreach (var track in timeline.Sequence.Tracks)
                {
                    foreach (var cut in track.Transitions)
                    {
                        var start = track.Clips.Single(c => c.Id == cut.RightId).Start;
                        seconds.AddRange([start - 1 / fps, start + cut.Duration / 2, start + cut.Duration]);
                    }
                    seconds.AddRange(track.Clips.Where(c => c.Kind == ClipKind.Text).Select(c => c.Start + c.Duration / 2));
                }
                var frames = seconds.Select(s => (long)Math.Round(s * fps)).Where(i => i >= 0 && i <= last)
                    .Append(last).Distinct().Order().ToArray();
                var originalAudio = new float[4096];
                var newAudio = new float[originalAudio.Length];
                foreach (var frame in frames.Append(frames[frames.Length / 2]).Append(0))
                {
                    var start = (long)(frame * AudioMix.SAMPLE_RATE / fps);
                    reference.Mix.Read(start, originalAudio);
                    result.Mix.Read(start, newAudio);
                    Assert.True(originalAudio.AsSpan().SequenceEqual(newAudio), $"Audio changed near frame {frame}.");
                    using var a = await DrawAsync(reference, frame, timeline.FrameRate, token);
                    using var b = await DrawAsync(result, frame, timeline.FrameRate, token);
                    Save(a, "source", timeline.Id, frame);
                    Save(b, "edited", timeline.Id, frame);
                    Assert.True(a.GetPixelSpan().SequenceEqual(b.GetPixelSpan()), $"Frame {frame} differs on timeline {timeline.Id}.");
                    using var recorded = await result.RecordPreviewAsync(new(frame, timeline.FrameRate), token, new());
                    using var bitmap = new SKBitmap(result.Size.Width, result.Size.Height);
                    using var canvas = new SKCanvas(bitmap);
                    canvas.DrawPicture(recorded);
                    Assert.True(b.GetPixelSpan().SequenceEqual(bitmap.GetPixelSpan()), $"Recorded frame {frame} changed.");
                }
                var modified = current.Document.Sequence;
                foreach (var clip in modified.Tracks.SelectMany(track => track.Clips))
                {
                    if (!clip.Drivers.TryGetValue(nameof(ClipTransform.Opacity), out var drivers))
                    {
                        continue;
                    }
                    foreach (var script in clip.Components.Where(c => drivers.Any(d => d.ControllerId == c.Id)))
                    {
                        foreach (var (port, value) in script.Parameters.Where(pair => pair.Value.Count == 1))
                        {
                            modified = ComponentEdits.Change(modified, clip.Id, script.Id,
                                item => ComponentEdits.SetParameter(item, port, new(value.Scalar * .25), null));
                        }
                    }
                }
                Assert.NotSame(current.Document.Sequence, modified);
                var adjusted = TimelineFiles.Capture(current.Document with { Sequence = modified });
                ProjectStore.Save(current with { Document = adjusted });
                var reopened = ProjectStore.Open(current.Path);
                var selected = TimelineFiles.Select(reopened.Document, timeline.Id);
                using var variation = await FramePipeline.LoadAsync(reopened with { Document = selected }, token, true);
                var at = Math.Min(last, (long)(8 * fps));
                using var originalPixels = await DrawAsync(result, at, timeline.FrameRate, token);
                using var changedPixels = await DrawAsync(variation, at, timeline.FrameRate, token);
                Assert.False(originalPixels.GetPixelSpan().SequenceEqual(changedPixels.GetPixelSpan()));
                Save(changedPixels, "variation", timeline.Id, at);
                var restored = TimelineFiles.Capture(selected with { Sequence = current.Document.Sequence });
                edited = ProjectStore.Persist(reopened with { Document = restored });

                var output = Path.Combine(root.FullName, $"{timeline.Id:N}.mp4");
                var sample = edited.Document with { Range = new(0, Math.Min(result.Duration, 6 / fps)) };
                await VideoExport.RunAsync(edited with { Document = TimelineFiles.Capture(sample) }, output, token, trusted: true);
                using var decoded = await VideoSource.OpenAsync(output, token, mode: HardwareMode.Cpu);
                var image = await decoded.GetFrameAsync(0, token);
                Assert.Equal(current.Document.Width * current.Document.Height * 4, image.Bgra.Length);
            }
        }
        finally
        {
            root.Delete(true);
        }

        ProjectFile Copy(string variable, string name)
        {
            var source = ProjectStore.Open(Environment.GetEnvironmentVariable(variable)!);
            return ProjectCreationService.Create(Path.Combine(root.FullName, name), source.Document, source);
        }
    }

    private static IEnumerable<(Guid, ClipKind, Guid?, VideoTime, VideoTime, VideoTime, double)> Clips(ProjectFile file) =>
        file.Document.Sequence.Tracks.SelectMany(t => t.Clips)
            .Select(c => (c.Id, c.Kind, c.AssetId, c.Start, c.Duration, c.SourceIn, c.Speed));

    private static async Task<SKBitmap> DrawAsync(FramePipeline pipeline, long index, FrameRate rate, CancellationToken token)
    {
        var draw = await pipeline.EvaluatePreviewAsync(new(index, rate), token, new(1));
        var bitmap = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap;
    }

    private static void Save(SKBitmap frame, string name, Guid id, long index)
    {
        if (Environment.GetEnvironmentVariable("NANOVIDEO_CASE_EVIDENCE") is not { Length: > 0 } directory)
        {
            return;
        }
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{id:N}-{index:D6}-{name}.png");
        if (!File.Exists(path))
        {
            using var stream = File.Open(path, FileMode.CreateNew);
            frame.Encode(stream, SKEncodedImageFormat.Png, 100);
        }
    }
}
