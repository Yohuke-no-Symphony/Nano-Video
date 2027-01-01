using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Media.Tests;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

[Collection(nameof(ExportLocalizationCollection))]
public sealed class ExportStartupTests
{
    [Fact]
    public async Task CanceledMusicPreparationDrainsReaderBeforeReturning()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = false;
        var preparation = new FrameLoadPreparation();
        preparation.StartMusic(async token =>
        {
            entered.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException();
            }
            finally
            {
                await release.Task.WaitAsync(TimeSpan.FromSeconds(8));
                finished = true;
            }
        }, stop.Token);
        await entered.Task.WaitAsync(stop.Token);
        await stop.CancelAsync();
        var drain = preparation.DrainAsync();
        Assert.False(drain.IsCompleted);
        release.SetResult();
        await drain.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.True(finished);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ParallelPreparationDrainsTheOtherReaderBeforePropagatingFailure(bool assets, bool firstFails)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var drained = false;
        async Task WaitAsync(CancellationToken token)
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                drained = true;
            }
        }
        async Task FailAsync(CancellationToken token)
        {
            await started.Task.WaitAsync(token);
            throw new InvalidDataException("Reader failed");
        }
        var preparation = new FrameLoadPreparation();
        Func<CancellationToken, Task> first = firstFails ? FailAsync : WaitAsync;
        Func<CancellationToken, Task> second = firstFails ? WaitAsync : FailAsync;
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => assets
            ? preparation.PrepareAssetsAsync(first, second, timeout.Token)
            : preparation.PrepareAudioAsync(first, second, timeout.Token));
        Assert.Equal("Reader failed", error.Message);
        Assert.True(drained);
    }

    [Fact]
    public void WarmupOnlyTargetsVisibleDirectVideoAtTheExportStart()
    {
        var video = new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 1, 2)
        {
            AssetId = Guid.NewGuid(), SourceIn = 10
        };
        var visible = new Track(Guid.NewGuid(), "Visible", TrackKind.Standard) { Clips = [video] };
        var document = new ProjectDocument("Test", 128, 72, new(60))
        {
            Range = new(2, 3),
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "Hidden", TrackKind.Standard)
                    {
                        Visible = false, Clips = [video with { AssetId = Guid.NewGuid() }]
                    },
                    new(Guid.NewGuid(), "Disabled", TrackKind.Standard)
                    {
                        Clips = [video with { AssetId = Guid.NewGuid(), ContentDisabled = true }]
                    },
                    visible
                ]
            }
        };
        Assert.Equal(video.AssetId, FrameLoadPreparation.FirstVideo(document));
        Assert.Null(FrameLoadPreparation.FirstVideo(document with { Range = new(0, 1) }));
        Assert.Null(FrameLoadPreparation.FirstVideo(document with { Range = new(3, 4) }));
    }

    [Fact]
    public async Task OpenEncoderWhileAudioIsPendingAndDoNotRenderOnMixFailure()
    {
        using var folder = new AudioFixture();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendered = false;
        var output = Path.Combine(folder.DirectoryPath, "output.mp4");
        var options = new VideoExportOptions(EncodeMode: HardwareMode.Cpu,
            Mix: new(48000, async (_, token) =>
            {
                await opened.Task.WaitAsync(token);
                throw new InvalidDataException("Audio mix failed");
            }),
            EncoderSelected: (_, _) => opened.SetResult());
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => FfmpegVideoWriter.ExportAsync(
            MediaTools.Resolve("ffmpeg"), output, null, new("Test", 128, 72, new(60)), .1, (_, _) =>
            {
                rendered = true;
                return Task.FromResult<ReadOnlyMemory<byte>>(new byte[128 * 72 * 4]);
            }, token: timeout.Token, options: options));
        Assert.Equal("Audio mix failed", error.Message);
        Assert.False(rendered);
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.DirectoryPath, ".nanovideo-*"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WorkerCancelsSiblingAndPreservesOriginalError(bool audioFails)
    {
        using var folder = new AudioFixture();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var mixing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendering = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var document = new ProjectDocument("Test", 128, 72, new(60));
        var settings = VideoExportSettings.From(document) with { EncodeMode = HardwareMode.Cpu };
        using var encoder = ExportEncoder.Open(folder.DirectoryPath, settings, 0, null);
        var output = Path.Combine(folder.DirectoryPath, "worker.mp4");
        var mixStopped = false;
        var options = new VideoExportOptions(Settings: settings, Mix: new(48000, async (_, token) =>
        {
            try
            {
                mixing.SetResult();
                await rendering.Task.WaitAsync(token);
                if (audioFails)
                {
                    throw new InvalidDataException("Mix failed");
                }
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                mixStopped = true;
            }
        }));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => FfmpegVideoWriter.ExportVerifiedAsync(
            MediaTools.Resolve("ffmpeg"), output, null, document, .1, async (_, token) =>
            {
                rendering.SetResult();
                if (audioFails)
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                throw new InvalidDataException("Render failed");
            }, null, timeout.Token, options, new(1), bind: async () =>
            {
                await mixing.Task.WaitAsync(timeout.Token);
                return (encoder, null);
            }));
        Assert.Equal(audioFails ? "Mix failed" : "Render failed", error.Message);
        Assert.True(mixStopped);
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.DirectoryPath, ".nanovideo-*"));
    }

    [Fact]
    public async Task PreopenedEncoderUsesProbedAacDurationBeforeCountingFrames()
    {
        using var folder = new AudioFixture(1);
        var input = Path.Combine(folder.DirectoryPath, "source.m4a");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", folder.Path, "-c:a", "aac", input);
        var document = new ProjectDocument("Test", 128, 72, new(60));
        var settings = VideoExportSettings.From(document) with
        {
            Audio = AudioExportMode.CopyCompatible, EncodeMode = HardwareMode.Cpu
        };
        using var encoder = ExportEncoder.Open(folder.DirectoryPath, settings, 0, null);
        var output = Path.Combine(folder.DirectoryPath, "worker.mp4");
        var image = new byte[128 * 72 * 4];
        var result = await FfmpegVideoWriter.ExportVerifiedAsync(MediaTools.Resolve("ffmpeg"), output, input,
            document, 1.01, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(image), null, default,
            new(Settings: settings), new(1), bind: () => Task.FromResult((encoder, (GpuFrameSource?)null)));
        Assert.Equal(60, result.FrameCount);
        Assert.True(result.HasAudio);
    }

    [Fact]
    public async Task WorkerProfileIncludesFreezeDispatchAndFinalCommit()
    {
        const string VARIABLE = "NANOVIDEO_EXPORT_PROFILE";
        var previous = Environment.GetEnvironmentVariable(VARIABLE);
        using var folder = new AudioFixture(1);
        var profile = Directory.CreateDirectory(Path.Combine(folder.DirectoryPath, "profile"));
        var project = ProjectCreationService.Create(folder.DirectoryPath, new("Trace", 128, 72, new(60)));
        project = ExportTools.AddAudioClip(project, folder.Path, 1);
        var output = Path.Combine(folder.DirectoryPath, "worker.mp4");
        var settings = VideoExportSettings.From(project.Document) with { EncodeMode = HardwareMode.Cpu };
        try
        {
            Environment.SetEnvironmentVariable(VARIABLE, profile.FullName);
            await VideoExport.RunAsync(project, output, default, outputSettings: settings);
            var path = Assert.Single(profile.GetFiles("export-*.json")).FullName;
            using var trace = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
            var data = trace.RootElement;
            Assert.True(data.GetProperty("freezeMs").GetDouble() > 0);
            var freeze = data.GetProperty("freeze");
            Assert.True(freeze.GetProperty("DependenciesMs").GetDouble() > 0);
            Assert.True(freeze.GetProperty("SerializeMs").GetDouble() > 0);
            Assert.True(freeze.GetProperty("VerifyMs").GetDouble() > 0);
            Assert.True(freeze.GetProperty("ClonedFiles").GetInt32() + freeze.GetProperty("CopiedFiles").GetInt32() > 0);
            Assert.False(freeze.GetProperty("RuntimeOverlapped").GetBoolean());
            Assert.Equal(0d, freeze.GetProperty("RuntimeCompileMs").GetDouble());
            Assert.True(data.GetProperty("firstEvaluateMs").GetDouble() > 0);
            Assert.True(data.GetProperty("firstDrawMs").GetDouble() >= 0);
            Assert.True(data.GetProperty("afterLoadToSubmitMs").GetDouble() > 0);
            Assert.True(data.GetProperty("firstFrameStartMs").GetDouble() >= data.GetProperty("framesStartMs").GetDouble());
            Assert.True(data.GetProperty("queueMs").GetDouble() >= 0);
            Assert.True(data.GetProperty("processStartMs").GetDouble() > 0);
            Assert.True(data.GetProperty("commitMs").GetDouble() > 0);
            Assert.Equal(JsonValueKind.Null, data.GetProperty("transferPrepared").ValueKind);
            var frame = data.GetProperty("firstFrameSubmittedMs").GetDouble();
            var total = data.GetProperty("totalMs").GetDouble();
            Assert.InRange(frame, data.GetProperty("beforeWorkerMs").GetDouble(), total);
            if (data.GetProperty("firstPacketMs").ValueKind == JsonValueKind.Number)
            {
                Assert.InRange(data.GetProperty("firstPacketMs").GetDouble(), frame - 1, total);
            }
            Assert.Equal(60, data.GetProperty("writtenFrames").GetInt32());
        }
        finally
        {
            Environment.SetEnvironmentVariable(VARIABLE, previous);
        }
    }
}
