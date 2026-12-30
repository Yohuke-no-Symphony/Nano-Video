using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackFramesTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-playback-");

    [Fact]
    public async Task GapHoldsLastDueFrameAndOldGenerationsCannotPresent()
    {
        var token = TestContext.Current.CancellationToken;
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 1) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Playback", 8, 8, new(60)) { Sequence = new() { Tracks = [track] } };
        using var pipeline = await FramePipeline.LoadAsync(ProjectCreationService.Create(folder.FullName, document), token);
        var frames = new PlaybackFrames();
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        var count = 0;
        void Add(int index, long generation, SKColor color, PreviewSlot? slot = null)
        {
            var profile = new PreviewRender();
            var sample = new PreviewSample(index, profile) { Presented = _ => count++ };
            var request = new PreviewRequest(pipeline, new(index, document.FrameRate), token, generation, profile, sample, 1, false);
            if (slot.HasValue)
            {
                request = request with { Slot = slot.Value };
            }
            using var recorder = new SKPictureRecorder();
            recorder.BeginRecording(SKRect.Create(8, 8)).Clear(color);
            frames.Enqueue(request, recorder.EndRecording(), 0);
        }
        SKColor At(double seconds, long generation = 1)
        {
            canvas.Clear(SKColors.Transparent);
            frames.Draw(canvas, null, generation, () => seconds);
            return bitmap.GetPixel(4, 4);
        }
        try
        {
            Add(0, 1, SKColors.Red);
            Add(3, 1, SKColors.Blue);
            Assert.Equal(SKColors.Red, At(0));
            Assert.Equal(SKColors.Red, At(.035));
            Assert.Equal(1, count);
            Assert.Equal(SKColors.Blue, At(.05));
            Add(1, 2, SKColors.Green);
            Assert.Equal(0, At(.06).Alpha);
            Assert.Equal(0, At(0, 2).Alpha);
            Assert.Equal(SKColors.Green, At(.02, 2));
            Assert.Equal(3, count);
            Add(0, 3, SKColors.Red, new(0, new(24)));
            Add(2, 3, SKColors.Blue, new(1, new(24)));
            // 源帧 2 在 33.3 ms 就已存在，但第二个显示时窗到 41.7 ms 才开始。
            Assert.True(frames.NeedsRefresh(.038, false));
            Assert.False(frames.NeedsRefresh(.038, true));
            Assert.Equal(SKColors.Red, At(.038, 3));
            Assert.True(frames.NeedsRefresh(1d / 24, true));
            Assert.Equal(SKColors.Blue, At(1d / 24, 3));
            Assert.False(frames.NeedsRefresh(1, true));
        }
        finally
        {
            frames.Clear();
        }
    }

    public void Dispose() => folder.Delete(true);
}
