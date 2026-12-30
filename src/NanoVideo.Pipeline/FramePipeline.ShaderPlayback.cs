using NanoVideo.Core.Frames;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<string, ShaderPlayback> shaderInstances = [];
    private readonly AsyncLocal<ShaderPlayback?> shaderFrame = new();
    private readonly SemaphoreSlim playbackGate = new(1, 1);

    private bool HasShaderHistory => materialPasses.Values.Any(program => program.UsesHistory) ||
        passes.Values.Any(pass => pass.UsesHistory);

    private Action<SKCanvas> ScheduleShader(ShaderCall key, long frame, bool stateful, Action<SKCanvas?, ShaderHistory?> render)
    {
        if (stateful && shaderFrame.Value is { } playback)
        {
            return playback.Bind(key, frame, render);
        }
        return canvas => render(canvas, null);
    }

    private async Task<Action<SKCanvas>> ReplayShadersAsync(FrameContext frame, CancellationToken token, bool transparent,
        FramePreview? snapshot, PreviewRender? request, Action<CompositionFrameResults>? capture)
    {
        await playbackGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            var path = instancePath.Value ?? "";
            if (!shaderInstances.TryGetValue(path, out var playback))
            {
                playback = new();
                shaderInstances.Add(path, playback);
            }
            var mapped = file.Document.Range.Map(frame, SourceDuration);
            playback.Prepare(snapshot, mapped, request?.Simplified == true);
            if (playback.Context == frame && playback.Picture is { } cached)
            {
                if (playback.Results is { } results)
                {
                    capture?.Invoke(results);
                }
                return cached;
            }

            shaderFrame.Value = playback;
            try
            {
                var index = playback.Seek(mapped.FrameIndex);
                var rate = frame.FrameRate;
                // 选段不重启动画时，按原始时钟预热。每个历史帧重采样素材、脚本、驱动、嵌套合成和关键帧。
                for (; index < mapped.FrameIndex; ++index)
                {
                    var delta = mapped.FrameIndex - index;
                    var earlier = frame with
                    {
                        FrameIndex = frame.FrameIndex - delta,
                        AnimationSeconds = frame.AnimationSeconds - delta * (double)rate.Denominator / rate.Numerator
                    };
                    await ComposeFrameAsync(earlier, token, transparent, snapshot, request, null).ConfigureAwait(false);
                    playback.Complete(index, token);
                }
                CompositionFrameResults? completedFrame = null;
                var draw = await ComposeFrameAsync(frame, token, transparent, snapshot, request, result => completedFrame = result)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                // 延迟绘制的调用方可能在下一帧求值后才使用画面。只捕获最后的不可变像素，重放阶段不创建画布。
                using var surface = SKSurface.Create(new SKImageInfo(Size.Width, Size.Height))
                    ?? throw new InvalidOperationException(NanoVideo.Localization.LanguageCatalog.Get("PipelineShaderInput"));
                surface.Canvas.Clear(SKColors.Transparent);
                draw(surface.Canvas);
                playback.Complete(index, token);
                var image = surface.Snapshot();
                void Picture(SKCanvas canvas)
                {
                    if (!lifetime.IsClosing)
                    {
                        canvas.DrawImage(image, 0, 0);
                    }
                }
                playback.Publish(frame, Picture, completedFrame);
                if (completedFrame is not null)
                {
                    capture?.Invoke(completedFrame);
                }
                return Picture;
            }
            catch
            {
                playback.DiscardLive();
                throw;
            }
            finally
            {
                shaderFrame.Value = null;
            }
        }
        finally
        {
            playbackGate.Release();
        }
    }

    private void DisposeShaderPlayback()
    {
        foreach (var playback in shaderInstances.Values)
        {
            playback.Dispose();
        }
        shaderInstances.Clear();
    }
}
