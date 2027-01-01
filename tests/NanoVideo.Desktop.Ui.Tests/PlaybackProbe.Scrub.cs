using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static async Task MeasureScrubbingAsync(MainWindow window, StudioController studio, ProjectFile project,
        bool waitForGpu, bool resume, CancellationToken token)
    {
        var panel = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
        var transport = (PlaybackViewModel)panel.DataContext!;
        transport.SelectQuality(PreviewQuality.Full);
        transport.SimplifiedPreview = false;
        var samples = new List<PreviewSample>();
        TaskCompletionSource<PreviewSample>? waiting = null;
        var target = 0L;
        studio.PreviewRequested += sample =>
        {
            sample.WaitForGpu = waitForGpu;
            samples.Add(sample);
            if (waiting is { } next && sample.Index == target)
            {
                sample.Presented = _ => next.TrySetResult(sample);
            }
        };
        async Task<PreviewSample> WaitAsync(long frame, Action request)
        {
            target = frame;
            waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
            request();
            var result = await waiting.Task.WaitAsync(TimeSpan.FromMinutes(2), token);
            waiting = null;
            if (!FullDetail(result))
            {
                throw new InvalidOperationException("Expected the original frame with all effects.");
            }
            return result;
        }
        await WaitAsync(0, () => studio.Attach(project));
        samples.Clear();
        void Seek(int index) => transport.Seek((index + .25) / FPS);
        // Measure isolated seeks across checkpoints separately, waiting for each window draw.
        foreach (var index in new[] { 60, 61, 89, 60, 119, 91, 121, 90, 31, 89 })
        {
            var sample = await WaitAsync(index, () =>
            {
                transport.BeginScrub();
                Seek(index);
                transport.EndScrub();
            });
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "seek", waitForGpu, index, sample.Render.ReplayedFrames, sample.Render.OmittedHistoryLayers,
                sample.Render.DirectVideoInputs, sample.Render.ScrubHits, videoMs = sample.Render.Video.TotalMilliseconds,
                scriptMs = sample.Render.Script.TotalMilliseconds, shaderMs = sample.Render.Shader.TotalMilliseconds,
                prepareMs = Milliseconds(sample.Requested, sample.Submitted),
                waitMs = Milliseconds(sample.Submitted, sample.DrawStarted),
                drawMs = Milliseconds(sample.DrawStarted, sample.DrawFinished),
                gpuWaitMs = Milliseconds(sample.DrawFinished, sample.Completed),
                totalMs = Milliseconds(sample.Requested, sample.Completed)
            }));
        }
        // Allow UI dispatch between moves. Use a unique release target so a redraw cannot pass the check.
        foreach (var step in new[] { 1, 6 })
        {
            samples.Clear();
            var start = Stopwatch.GetTimestamp();
            transport.BeginScrub();
            for (var i = 0; i < 60; i++)
            {
                Seek(30 + step * Math.Abs(i % 30 - 15));
                await Task.Delay(16, token);
            }
            var release = Stopwatch.GetTimestamp();
            var last = await WaitAsync(73, () =>
            {
                Seek(73);
                transport.EndScrub();
            });
            await Task.Delay(100, token);
            var drawn = samples.Where(s => s.Completed != 0).OrderBy(s => s.Completed).ToArray();
            var dragging = drawn.Where(s => s.Completed < release).ToArray();
            if (dragging.Length == 0 || drawn[^1] != last ||
                drawn.Any(s => !FullDetail(s)))
            {
                throw new InvalidOperationException("No live updates, stale picture or reduced quality while scrubbing.");
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "scrub", waitForGpu, step, inputs = 60, elapsedMs = Milliseconds(start, release),
                shownDuringDrag = dragging.Length, releaseFrame = last.Index, last.Render.ReplayedFrames,
                scrubHits = drawn.Sum(s => s.Render.ScrubHits),
                releaseMs = Milliseconds(release, last.Completed), releaseTiming = ReleaseTiming(last, release),
                inputToDrawMs = Distribution(dragging.Select(s => Milliseconds(s.Requested, s.Completed)))
            }));
        }
        if (resume)
        {
            await VerifyResumeAsync(transport, samples, token);
        }
    }

    private static async Task VerifyResumeAsync(PlaybackViewModel model, List<PreviewSample> samples, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        model.SelectPreviewFrameRate(0);
        var at = model.Position;
        model.Toggle();
        while (model.Position <= at)
        {
            await Task.Delay(2, deadline.Token);
        }
        foreach (var (reverse, capped) in new[] { (false, false), (true, false), (false, true) })
        {
            samples.Clear();
            model.BeginScrub();
            model.Seek(119.25 / FPS);
            while (!samples.Any(s => s.Index == 119 && s.Started > 0))
            {
                await Task.Delay(1, deadline.Token);
            }
            if (reverse)
            {
                model.Seek(73.25 / FPS);
            }
            if (capped)
            {
                model.SelectPreviewFrameRate(24);
                await WaitForScrubFrameAsync(model, samples, 0, 119, deadline.Token);
            }
            var target = reverse ? 73 : 119;
            var landing = model.Position;
            var released = Stopwatch.GetTimestamp();
            var from = samples.Count;
            model.EndScrub();
            if (!model.Playing || model.Position != landing)
            {
                throw new InvalidOperationException("Playback did not start at the released position.");
            }
            while (model.Position == landing)
            {
                await Task.Delay(2, deadline.Token);
            }
            var resumed = Stopwatch.GetTimestamp();
            var first = await WaitForScrubFrameAsync(model, samples, from, target, deadline.Token);
            if (model.Position < landing || samples.Skip(from).First().Index != target ||
                capped && !first.ReusedScrub ||
                first.Render is not { Divisor: 1, OutputDivisor: 1, Simplified: false, ProxyHits: 0, ProxyMisses: 0 })
            {
                throw new InvalidOperationException("Playback resumed on the wrong source time or quality.");
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "resume-scrub", target, reverse, capped, first.ReusedScrub,
                releaseMs = Milliseconds(released, first.Completed), clockMs = Milliseconds(released, resumed)
            }));
        }
        model.Toggle();
    }
}
