using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineAudioRenderingTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("NanoVideo-timeline-");

    [AvaloniaFact]
    public async Task SampleAtTileBoundaryAlignsWithPulseAndPositiveEnvelopeStaysAboveZero()
    {
        var audio = Fixture();
        var path = AssetCatalog.Resolve(audio, audio.Document.Assets[0]);
        using (var writer = new BinaryWriter(File.OpenWrite(path)))
        {
            writer.BaseStream.Position = 44;
            for (var i = 0; i < 48000; i++)
            {
                var value = (short)(i == 256 ? 28672 : 16384);
                writer.Write(value);
                writer.Write(value);
            }
        }
        using var source = await new TimelineAnalysisStore(directory.FullName).OpenAsync(path);
        var block = await source.ReadAsync(0, false);
        foreach (var step in new[] { 1, 2, 256 })
        {
            using var bitmap = new RenderTargetBitmap(new(128, 100));
            using (var context = bitmap.CreateDrawingContext())
            {
                var key = TimelineTileKey.At(248, step, false);
                for (; key.Start < 264; key = key with { Start = key.Start + key.Length })
                {
                    using var tile = new TimelineAudioTile(key, source.SampleCount);
                    if (step < TimelineAudioBlock.HOP)
                    {
                        tile.ReadFine(source);
                    }
                    else
                    {
                        tile.Merge(block);
                    }
                    var left = step == 1 ? (key.Start - 248) * 8 : 64 - 256 / step;
                    var width = step == 1 ? tile.Width * 8 : tile.Width;
                    tile.DrawWave(context, new(left, 0, width, 100), false, 0, 128);
                }
            }
            using var bytes = new MemoryStream();
            bitmap.Save(bytes, PngBitmapEncoderOptions.Default);
            bytes.Position = 0;
            using var image = SKBitmap.Decode(bytes);
            Assert.Contains(Enumerable.Range(63, 3), x => image.GetPixel(x, 10).Alpha > 0);
            Assert.Equal(0, image.GetPixel(64, 40).Alpha);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedSourceBuildsOnlyRequestedLayersAndMapsFrequencyThroughSpeed(bool delayedVideo)
    {
        var file = Fixture();
        if (delayedVideo)
        {
            file = await WithDelayedVideo(file);
        }
        using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
        Assert.Equal(delayedVideo ? .375 : 0, pipeline.AudioOffset(file.Document.Assets[0].Id), 5);
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        model.Configure(file.Document, 1);
        editor.Show(file.Document);
        editor.Pipeline = pipeline;
        var tasks = new StudioTaskService { MaximumConcurrentTasks = 1 };
        var library = new TimelineAudioLibrary(tasks);
        var board = new TimelineBoard(editor);
        var window = new Window { Width = TimelineBoard.HEADER + 1200, Height = 350, Content = board };
        var view = new TimelineAudioView(library, editor, Guid.NewGuid(), board.InvalidateVisual);
        var tracks = file.Document.Sequence.Tracks;
        var root = Path.Combine(directory.FullName, "Caches", "timeline-audio");
        string[] Blocks() => Directory.Exists(root) ? Directory.GetFiles(root, "*.block", SearchOption.AllDirectories) : [];
        try
        {
            window.Show();
            view.Show(file, pipeline);
            await Until(window, () => Blocks().Length == 1 && !tasks.IsEditingRestricted(view.ScopeId));
            Assert.Contains("wave-", Assert.Single(Blocks()));
            foreach (var track in tracks)
            {
                Assert.True(editor.CanShowAudio(track));
                editor.SetAudioMode(track.Id, TimelineAudioMode.Spectrum);
            }
            board.InvalidateVisual();
            await Until(window, () =>
            {
                if (Blocks().Length != 2)
                {
                    return false;
                }
                using var image = Capture(window);
                return Peak(image, 0, 440) && Peak(image, 1, 880);
            });
            Assert.Single(Directory.GetDirectories(root));
            var stamps = Blocks().ToDictionary(path => path, File.GetLastWriteTimeUtc);
            Assert.Equal(2, stamps.Count);
            view.Clear();
            view.Show(file, pipeline);
            board.InvalidateVisual();
            await Until(window, () =>
            {
                using var image = Capture(window);
                return Peak(image, 1, 880);
            });
            Assert.Equal(stamps, Blocks().ToDictionary(path => path, File.GetLastWriteTimeUtc));
            Assert.False(editor.CanRetryAudio!(tracks[0].Id));
        }
        finally
        {
            view.Clear();
            window.Close();
            await tasks.DrainAsync(TestContext.Current.CancellationToken);
        }

        bool Peak(SKBitmap image, int track, double frequency)
        {
            var row = editor.Rows[track];
            var y = row.Top + 20 + (1 - Math.Log(frequency / 20, 1000)) * (row.Height - 25);
            var speed = tracks[track].Clips[0].Speed;
            int X(double time) => (int)editor.Range.Pixel(time / speed, 1200) + TimelineBoard.HEADER;
            var x = X(.5);
            var peak = Enumerable.Range((int)y - 2, 5).Max(at => image.GetPixel(x, at).Green);
            var other = image.GetPixel(x, (int)y + (track == 0 ? -13 : 13)).Green;
            var before = Enumerable.Range((int)y - 2, 5).Max(at => image.GetPixel(X(.125), at).Green);
            return peak > 145 && other < 95 && (delayedVideo ? before < 120 : before > 145);
        }
    }

    private async Task<ProjectFile> WithDelayedVideo(ProjectFile file)
    {
        var asset = file.Document.Assets[0];
        var path = Path.Combine(directory.FullName, "offset.mkv");
        using var encode = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "color=size=32x16:rate=20:duration=2",
                "-itsoffset", "0.375", "-i", AssetCatalog.Resolve(file, asset), "-c:v", "ffv1", "-c:a", "copy", path
            }
        })!;
        await encode.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, encode.ExitCode);
        var tracks = file.Document.Sequence.Tracks.Select(track => track with
        {
            Clips = [track.Clips[0] with { Kind = ClipKind.Video, SourceIn = .125 }]
        }).ToArray();
        return file with
        {
            Document = file.Document with
            {
                Assets = [AssetCatalog.Bind(directory.FullName, asset with { Kind = AssetKind.Video }, path)],
                Sequence = new() { Tracks = tracks }
            }
        };
    }

    [AvaloniaFact]
    public async Task ClosingQueuedOwnerTransfersSharedAnalysisToRemainingWindow()
    {
        var file = Fixture();
        using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
        var tasks = new StudioTaskService { MaximumConcurrentTasks = 1 };
        var library = new TimelineAudioLibrary(tasks);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tasks.Submit(new StudioTask("Preview", _ => gate.Task));
        var firstRefresh = 0;
        var secondRefresh = 0;
        TimelineAudioView Open(Action refresh)
        {
            var editor = new PlaybackViewModel().Editor;
            editor.Show(file.Document);
            var view = new TimelineAudioView(library, editor, Guid.NewGuid(), refresh);
            view.Show(file, pipeline);
            return view;
        }
        var first = Open(() => firstRefresh++);
        var second = Open(() => secondRefresh++);
        var token = TestContext.Current.CancellationToken;
        try
        {
            Dispatcher.UIThread.RunJobs();
            var queued = Assert.Single(tasks.GetSnapshots(), t => t.State == StudioTaskState.Queued);
            Assert.Equal(first.ScopeId, queued.ScopeId);
            first.Clear();
            tasks.CancelScope(first.ScopeId);
            await tasks.DrainScopeAsync(first.ScopeId, token);
            gate.SetResult();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var root = Path.Combine(directory.FullName, "Caches", "timeline-audio");
            while (!Directory.Exists(root) || !Directory.EnumerateFiles(root, "*.block", SearchOption.AllDirectories).Any())
            {
                await Task.Delay(10, timeout.Token);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(0, firstRefresh);
            Assert.True(secondRefresh > 0);
            Assert.Single(Directory.GetFiles(root, "*.block", SearchOption.AllDirectories));
        }
        finally
        {
            gate.TrySetResult();
            first.Clear();
            second.Clear();
            await tasks.DrainAsync(token);
        }
    }

    [AvaloniaFact]
    public async Task FailedCacheCanRetryWithoutReplacingThePlaybackPipeline()
    {
        var file = Fixture();
        using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
        var model = new PlaybackViewModel();
        var editor = model.Editor;
        model.Configure(file.Document, 1);
        editor.Show(file.Document);
        editor.Pipeline = pipeline;
        var tasks = new StudioTaskService { MaximumConcurrentTasks = 1 };
        var board = new TimelineBoard(editor);
        var window = new Window { Width = 850, Height = 205, Content = board };
        var view = new TimelineAudioView(new(tasks), editor, Guid.NewGuid(), board.InvalidateVisual);
        var root = Path.Combine(directory.FullName, "Caches", "timeline-audio");
        var id = file.Document.Sequence.Tracks[0].Id;
        File.WriteAllText(root, "occupied");
        try
        {
            window.Show();
            view.Show(file, pipeline);
            await Until(window, () => editor.CanRetryAudio!(id));
            File.Delete(root);
            editor.RetryAudio!(id);
            await Until(window, () => Directory.Exists(root) &&
                Directory.EnumerateFiles(root, "*.block", SearchOption.AllDirectories).Any());
            Assert.False(editor.CanRetryAudio!(id));
            Assert.Same(pipeline, editor.Pipeline);
        }
        finally
        {
            view.Clear();
            window.Close();
            await tasks.DrainAsync(TestContext.Current.CancellationToken);
        }
    }

    private static async Task Until(Window window, Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        do
        {
            await Task.Delay(10, timeout.Token);
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
        } while (!done());
    }

    private static SKBitmap Capture(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        using var bytes = new MemoryStream();
        frame!.Save(bytes, PngBitmapEncoderOptions.Default);
        bytes.Position = 0;
        return SKBitmap.Decode(bytes);
    }

    private ProjectFile Fixture()
    {
        var path = Path.Combine(directory.FullName, "tone.wav");
        const int RATE = 48000;
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + RATE * 4);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)2);
            writer.Write(RATE);
            writer.Write(RATE * 4);
            writer.Write((short)4);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(RATE * 4);
            for (var i = 0; i < RATE; i++)
            {
                var sample = (short)(Math.Sin(Math.Tau * 440 * i / RATE) * 24576);
                writer.Write(sample);
                writer.Write((short)-sample);
            }
        }
        var asset = FixtureMedia.Import(directory.FullName, path);
        var clip = new Clip(Guid.NewGuid(), "Tone", ClipKind.Audio, 0, 1) { AssetId = asset.Id };
        var first = new Track(Guid.NewGuid(), "1x", TrackKind.Standard) { Clips = [clip] };
        var second = new Track(Guid.NewGuid(), "2x", TrackKind.Standard)
        {
            Clips = [clip with { Id = Guid.NewGuid(), Speed = 2, Duration = .5 }]
        };
        return new(Path.Combine(directory.FullName, "test.nvproj"), ProjectDocument.CreateDefault("Audio") with
        {
            Assets = [asset], Sequence = new() { Tracks = [first, second] }
        });
    }

    public void Dispose() => directory.Delete(true);
}
