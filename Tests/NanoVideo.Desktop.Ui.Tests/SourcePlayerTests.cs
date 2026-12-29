using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Source;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SourcePlayerTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-source-");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImageKeepsNativeStraightAlphaAndASeparateBoundedClock()
    {
        var path = Path.Combine(root.FullName, "半透明.png");
        using (var bitmap = new SKBitmap(17, 9))
        {
            bitmap.Erase(new SKColor(255, 0, 0, 128));
            using var stream = File.Create(path);
            Assert.True(bitmap.Encode(stream, SKEncodedImageFormat.Png, 100));
        }
        using var source = await OpenAsync(path);
        Assert.Equal(5, source.DurationSeconds);
        Assert.False(source.HasAudio);
        Assert.Equal((17, 9), (source.Width, source.Height));
        var frame = Assert.IsType<VideoFrame>(await source.GetFrameAsync(0, Token));
        Assert.Equal(new byte[] { 0, 0, 255, 128 }, frame.Bgra[..4]);
        Assert.Same(frame, await source.GetFrameAsync(5, Token));
        await source.PlayAsync(.1, .12, false, Token);
        await Task.Delay(60, Token);
        Assert.False(source.IsPlaying);
        Assert.Equal(.12, source.PositionSeconds);
        source.Seek(4.8);
        Assert.Equal(4.8, source.PositionSeconds);
        source.Seek(6);
        Assert.Equal(5, source.PositionSeconds);
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "caches")));
    }

    [Fact]
    public async Task MidiUsesSourceTempoMapAndKeepsSourceTimeIndependentOfTimelineOffset()
    {
        var path = Path.Combine(root.FullName, "节拍.mid");
        using (var output = File.Create(path))
        {
            output.Write("MThd"u8);
            output.Write([0, 0, 0, 6, 0, 0, 0, 1, 0, 96]);
            output.Write("MTrk"u8);
            output.Write([0, 0, 0, 19, 0, 0x90, 60, 127, 96, 0xff, 0x51, 3, 0xf, 0x42, 0x40,
                96, 0x80, 60, 0, 0, 0xff, 0x2f, 0]);
        }
        using var source = await OpenAsync(path, 3.5);
        Assert.Equal(1.5, source.DurationSeconds);
        Assert.False(source.HasAudio);
        Assert.Null(await source.GetFrameAsync(.75, Token));
        var score = Assert.IsType<EventScore>(source.Score);
        Assert.Equal(60, Assert.Single(score.Notes).Pitch);
        Assert.Equal(120, score.PositionAt(.25)!.Bpm);
        Assert.Equal(60, score.PositionAt(1)!.Bpm);
    }

    [Fact]
    public async Task AudioReusesProjectCachesAndResolvesIndividualStereoFramesAcrossBlocks()
    {
        var path = Path.Combine(root.FullName, "双声道.wav");
        const int BLOCK = TimelineAudioSource.BLOCK_SAMPLES;
        const int RATE = AudioMix.SAMPLE_RATE;
        const int COUNT = BLOCK + 1024;
        SourceTestAudio.Write(path, COUNT, i =>
            ((short)(i == BLOCK - 1 ? 24576 : 0), (short)(i == BLOCK ? -16384 : 0)));
        using var source = await OpenAsync(path);
        Assert.True(source.HasAudio);
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "caches")));
        Assert.Null(await source.GetFrameAsync(0, Token));
        Assert.Equal(1d / RATE, await source.StepAsync(0, 1, Token), 10);
        var start = (BLOCK - 2d) / RATE;
        var end = (BLOCK + 2d) / RATE;
        var raw = await source.AnalyzeAsync(start, end, 4, false, Token);
        Assert.Equal(new float[] { 0, .75f, 0, 0 }, raw.Maximum);
        Assert.Equal(new float[] { 0, 0, -.5f, 0 }, raw.Minimum);
        Assert.Empty(raw.Spectrum);
        var broad = await source.AnalyzeAsync(0, source.DurationSeconds, 256, true, Token);
        Assert.Equal(.75f, broad.Maximum.Max());
        Assert.Equal(-.5f, broad.Minimum.Min());
        Assert.Equal(256 * TimelineAudioBlock.BINS, broad.Spectrum.Length);
        Assert.Contains(broad.Spectrum, value => value > 0);
        using var shared = await new TimelineAnalysisStore(root.FullName).OpenAsync(path, Token);
        Assert.True(shared.HasBlock(0, false));
        Assert.True(shared.HasBlock(1, true));
        Assert.False((await shared.ReadAsync(1, true, Token)).WasBuilt);
        Assert.Single(Directory.GetFiles(Path.Combine(root.FullName, "caches", "audio"), "*.f32"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            source.AnalyzeAsync(0, 1, 64, false, new CancellationToken(true)));
        source.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.AnalyzeAsync(0, 1, 64, false, Token));
    }

    [Fact]
    public async Task VariableFrameRateStepsUseAdjacentPtsAndAudioStartsOnItsOwnTimestamp()
    {
        var path = Path.Combine(root.FullName, "变帧率.mkv");
        using var process = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=32x16:rate=10:duration=1",
                "-itsoffset", "0.25", "-f", "lavfi", "-i", "aevalsrc=if(eq(n\\,2)\\,0.75\\,0.25)|-0.5:s=48000:d=0.3",
                "-vf", "setpts=if(lt(N\\,4)\\,N\\,N+5)", "-fps_mode", "passthrough", "-c:v", "ffv1",
                "-g", "5", "-c:a", "pcm_s16le", path
            }
        })!;
        await process.WaitForExitAsync(Token);
        Assert.Equal(0, process.ExitCode);
        using var source = await OpenAsync(path);
        Assert.Equal(1.5, source.DurationSeconds, 6);
        Assert.True(source.HasAudio);
        Assert.Equal(.25, source.AudioOffsetSeconds, 6);
        Assert.Equal(.9, await source.StepAsync(.3, 1, Token), 6);
        Assert.Equal(.3, await source.StepAsync(.9, -1, Token), 6);
        Assert.Equal(.9, await source.StepAsync(.8, 1, Token), 6);
        Assert.Equal(.2, await source.StepAsync(.8, -1, Token), 6);
        Assert.Equal(0, await source.StepAsync(0, -1, Token));
        var last = await source.StepAsync(source.DurationSeconds, -1, Token);
        Assert.Equal(1.4, last, 6);
        Assert.Equal(source.DurationSeconds, await source.StepAsync(last, 1, Token));
        Assert.Equal(last, (await source.GetFrameAsync(source.DurationSeconds, Token))!.Seconds);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetFrameAsync(1, new CancellationToken(true)));
        Assert.Equal(.3, (await source.GetFrameAsync(.85, Token))!.Seconds, 6);
        var audio = await source.AnalyzeAsync(0, .75, 750, false, Token);
        Assert.Equal(0, audio.Maximum[249]);
        Assert.Equal(.75, audio.Maximum[250], 6);
        Assert.Equal(-.5, audio.Minimum[549], 6);
        Assert.Equal(0, audio.Minimum[550]);
        using var shared = await new TimelineAnalysisStore(root.FullName).OpenAsync(path, Token);
        var samples = new float[8];
        shared.ReadSamples(0, samples);
        Assert.Equal(new float[] { .25f, -.5f, .25f, -.5f, .75f, -.5f, .25f, -.5f }, samples);
        Assert.Equal(.25, source.AudioOffsetSeconds);
        var detail = await source.AnalyzeAsync(.25 + 2d / AudioMix.SAMPLE_RATE, .25 + 6d / AudioMix.SAMPLE_RATE,
            4, false, Token);
        Assert.Equal(new float[] { .75f, .25f, .25f, .25f }, detail.Maximum);
        await source.PlayAsync(0, source.DurationSeconds, true, Token);
        source.Pause();
        Assert.False(source.IsPlaying);
    }

    private Task<SourcePlayer> OpenAsync(string path, double offset = 0)
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetCatalog.CandidateKind(path), path, true, offset);
        var document = ProjectDocument.CreateDefault("预览") with { Assets = [asset] };
        var file = new ProjectFile(Path.Combine(root.FullName, "test.nvproj"), document);
        return SourcePlayer.OpenAsync(file, asset, HardwareMode.Cpu, Token);
    }

    public void Dispose() => root.Delete(true);
}
