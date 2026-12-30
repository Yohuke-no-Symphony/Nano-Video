using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Export.Tests;

internal static class ExportTools
{
    internal static ProjectFile AddAudioClip(ProjectFile file, string path, double duration)
    {
        var imported = AssetCatalog.Import(file, path, out var asset, null, default);
        var clip = new Clip(Guid.NewGuid(), asset.Name, ClipKind.Audio, 0, duration)
        {
            AssetId = asset.Id, SourceDuration = duration
        };
        var track = new Track(Guid.NewGuid(), asset.Name, TrackKind.Standard) { Clips = [clip] };
        var sequence = imported.Document.Sequence;
        var document = imported.Document with { Sequence = sequence with { Tracks = [.. sequence.Tracks, track] } };
        return ProjectStore.Persist(imported with { Document = document });
    }

    internal static Task EncodeAsync(string audio, string destination, double duration, VideoExportOptions? options = null,
        IProgress<double>? progress = null, Action<long>? onFrame = null, FrameRate? frameRate = null)
    {
        var video = new ProjectDocument("编码验收", 320, 180, frameRate ?? new(60));
        var buffer = new byte[video.Width * video.Height * 4];
        return FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), destination, audio, video, duration, (frame, _) =>
        {
            onFrame?.Invoke(frame.FrameIndex);
            return Task.FromResult<ReadOnlyMemory<byte>>(buffer);
        }, progress, options: (options ?? new()) with { FfprobePath = MediaTools.Resolve("ffprobe") });
    }

    internal static async Task<JsonDocument> ProbeAsync(string path) =>
        JsonDocument.Parse(await RunAsync("ffprobe", "-v", "error", "-show_streams", "-show_chapters", "-of", "json", path));

    internal static async Task<string> RunAsync(string executable, params string[] args)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve(executable))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await errors);
        return await output;
    }
}
