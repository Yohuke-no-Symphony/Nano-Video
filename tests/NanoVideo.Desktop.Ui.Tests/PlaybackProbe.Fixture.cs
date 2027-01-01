using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    // Materialize both variants once. Subsequent probes can copy them without generating new component identities.
    private static async Task<int> PrepareMixedAsync(string videoPath, string destination)
    {
        const int MEASURE_SECONDS = 600;
        var parent = Path.GetFullPath(destination);
        if (Path.Exists(parent) || !File.Exists(videoPath))
        {
            throw new ArgumentException("Use an existing video and a new fixture directory.");
        }
        using var media = await VideoSource.OpenAsync(videoPath);
        if (media.Width != 3840 || media.Height != 2160 || media.Info.FrameRate != FPS ||
            media.DurationSeconds < MEASURE_SECONDS + 2)
        {
            throw new InvalidDataException("Use a 3840 × 2160, 60 fps video covering the ten-minute run and two seconds of headroom.");
        }
        var stage = Directory.CreateTempSubdirectory("nv-mixed-");
        try
        {
            var source = CopyReviewedCase(stage.FullName, MEASURE_SECONDS);
            source = AssetCatalog.Import(source, videoPath, out var video, null, default);
            var doc = source.Document;
            var duration = doc.Range.Duration(doc.Sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty().Max());
            var start = doc.Range.Start;
            var code = new ScriptAsset(Guid.NewGuid(), "Code", "Motion", COMPONENT, []) { Path = "Assets/ProbeMotion.cs" };
            var component = new ScriptComponent(Guid.NewGuid(), code.Id);
            var motion = new Clip(Guid.NewGuid(), "Rotation", ClipKind.Shape, start, duration)
            {
                Shape = new() { Fill = 0xAF8FF3D8 },
                Transform = new() { Scale = new(.2, .01) },
                Components = [component],
                Drivers = new()
                {
                    ["Rotation"] = [new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "angle" }]
                }
            };
            var label = new Clip(Guid.NewGuid(), "Label", ClipKind.Text, 0, duration)
            {
                Text = new("Full resolution") { FontAssetId = DefaultFonts.SansId, FontSize = 31 },
                Box = new(640, 360)
            };
            var nested = new TimelineDocument(Guid.NewGuid(), "ProbeOverlay", "Assets/ProbeOverlay.nvtimeline",
                640, 360, doc.FrameRate)
            {
                Sequence = new() { Tracks = [Layer(label)] }
            };
            var instance = new Clip(Guid.NewGuid(), "Overlay", ClipKind.Composition, start, duration)
            {
                CompositionId = nested.Id, IncludeAudio = false, Transform = new() { X = 520, Y = 160 }
            };
            var footage = new Clip(Guid.NewGuid(), "Video", ClipKind.Video, start, duration)
            {
                AssetId = video.Id, IncludeAudio = false, Transform = new() { Opacity = .12 }
            };
            var mixed = TimelineFiles.Capture(doc with
            {
                Width = 3840, Height = 2160,
                Scripts = [.. doc.Scripts, code],
                Timelines = [.. doc.Timelines, nested],
                Sequence = doc.Sequence with
                {
                    Tracks = [Layer(instance), Layer(motion), Layer(footage), .. doc.Sequence.Tracks]
                }
            });
            var feedback = AddFeedbackStress(source with { Document = mixed });
            foreach (var (name, variant) in new[] { ("control", mixed), ("feedback", feedback.Document) })
            {
                var file = ProjectCreationService.Create(Path.Combine(parent, name), TimelineFiles.Capture(variant), source);
                var saved = ProjectStore.Open(file.Path).Document;
                if (saved.Width != 3840 || saved.Height != 2160 || saved.Sequence.Tracks.Length != variant.Sequence.Tracks.Length)
                {
                    throw new InvalidDataException("Mixed playback fixture did not round-trip.");
                }
                Console.WriteLine($"{name}: {saved.Sequence.Tracks.Length} tracks, {file.Path}");
            }
            return 0;
        }
        finally
        {
            stage.Delete(true);
        }

        static Track Layer(Clip clip) => new(Guid.NewGuid(), clip.Name, TrackKind.Standard) { Clips = [clip] };
    }
}
