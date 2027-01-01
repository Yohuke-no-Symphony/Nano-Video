using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    // Travel to the in point and back, with no wait between the last move and release.
    private static double MoveTarget(int move, double end, double landing) =>
        move == SCRUB_MOVES ? landing : end * (Math.Abs(move - SCRUB_MOVES / 2) / (SCRUB_MOVES / 2d));

    private static TimelinePanel? PreparePointerProbe(MainWindow window, PlaybackViewModel model, double end)
    {
        var mode = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_POINTER");
        if (string.IsNullOrEmpty(mode))
        {
            return null;
        }
        if (mode is not ("1" or "expanded"))
        {
            throw new ArgumentException("NANOVIDEO_TEST_POINTER must be 1 or expanded.");
        }
        window.ShowPanel(WorkbenchPanel.Timeline);
        var timeline = (TimelinePanel)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content!;
        model.Range = model.Range.Fit().Zoom(model.Range.MaximumSpan / (end * 1.1), 0);
        if (mode == "expanded")
        {
            window.ShowPanel(WorkbenchPanel.Properties);
            var editor = model.Editor;
            var (track, clip) = editor.Rows.Where(r => r.IsTrack)
                .SelectMany(r => r.Track.Clips.Where(c => c.HasPicture && c.Start < editor.Origin + end && c.End > editor.Origin)
                    .Select(c => (r.Track, Clip: c)))
                .OrderByDescending(item => item.Clip.Curves.Length + item.Clip.Drivers.Count)
                .First();
            editor.Select(new(track.Id, clip.Id));
            if (!editor.IsExpanded(track.Id))
            {
                editor.ToggleExpanded(track.Id);
            }
            if (!editor.IsExpanded(clip.Id))
            {
                editor.ToggleExpanded(clip.Id);
            }
            window.UpdateLayout();
            timeline.ScrollOffset = editor.Rows.First(r => r.Clip?.Id == clip.Id && r.Property is not null).Top;
        }
        window.UpdateLayout();
        var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
        if (mode == "expanded" && !board.HasVisibleChannels)
        {
            throw new InvalidOperationException("Expanded channels are outside the timeline viewport.");
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            phase = "pointer-setup", mode, visibleChannels = board.HasVisibleChannels,
            span = model.Range.Span.TotalSeconds, rows = model.Editor.Rows.Count
        }));
        return timeline;
    }

    private static async Task<(long Workers, long Released, int ReleaseIndex)> RoutePointerAsync(
        MainWindow window, TimelinePanel timeline, PlaybackViewModel model, int round, double end, double landing,
        List<PlaybackPointerSample> inputs, List<PreviewSample> frames, Func<long> countWorkers, CancellationToken token)
    {
        var ruler = timeline.GetVisualDescendants().OfType<TimelineRuler>().Single();
        var cursor = timeline.GetVisualDescendants().OfType<TimelineCursor>().Single();
        if (ruler.Bounds.Width <= 0 || !ruler.IsEffectivelyVisible || !cursor.IsEffectivelyVisible)
        {
            throw new InvalidOperationException("The timeline ruler and playhead must be visible.");
        }
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var move = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other);
        var up = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);
        PlaybackPointerSample? current = null;
        (long Workers, long Released, int ReleaseIndex) release = default;

        Point PointAt(double target) => ruler.TranslatePoint(
            new(model.Editor.RulerRange.Pixel(target, ruler.Bounds.Width), 8), window)!.Value;

        void Record(DrawingContext context)
        {
            if (current is { Drawn: 0 } sample)
            {
                // A second invalidation can replace an undrawn display list for the same cursor position.
                if (sample.Recorded == 0)
                {
                    sample.Recorded = Stopwatch.GetTimestamp();
                }
                context.Custom(sample);
            }
        }

        void Route(PlaybackPointerSample sample)
        {
            sample.Started = Stopwatch.GetTimestamp();
            if (sample.Move != (current?.Move ?? 0) + 1)
            {
                throw new InvalidOperationException("Pointer input was delivered out of sequence.");
            }
            current = sample;
            inputs.Add(sample);
            var target = MoveTarget(sample.Move, end, landing);
            var point = PointAt(target);
            var timestamp = (ulong)(sample.Move * MOVE_DELAY_MS);
            var args = new PointerEventArgs(InputElement.PointerMovedEvent, ruler, pointer, window, point,
                timestamp, move, KeyModifiers.None);
            ruler.RaiseEvent(args);
            sample.Processed = Stopwatch.GetTimestamp();
            sample.Position = model.Position.TotalSeconds;
            if (!args.Handled || Math.Abs(sample.Position - target) > 1e-7)
            {
                throw new InvalidOperationException($"The ruler missed move {sample.Move}: {sample.Position} vs {target}.");
            }
            if (sample.Move == SCRUB_MOVES)
            {
                release = (countWorkers(), Stopwatch.GetTimestamp(), frames.Count);
                sample.ReleaseStarted = release.Released;
                ruler.RaiseEvent(new PointerReleasedEventArgs(ruler, pointer, window, point, timestamp, up,
                    KeyModifiers.None, MouseButton.Left));
                sample.ReleaseFinished = Stopwatch.GetTimestamp();
                if (pointer.Captured is not null)
                {
                    throw new InvalidOperationException("The ruler did not release the pointer.");
                }
            }
        }

        async Task PostAsync(PlaybackPointerSample sample)
        {
            sample.Posted = Stopwatch.GetTimestamp();
            await Dispatcher.UIThread.InvokeAsync(() => Route(sample), DispatcherPriority.Input, token);
        }

        cursor.Recorded += Record;
        try
        {
            ruler.RaiseEvent(new PointerPressedEventArgs(ruler, pointer, window, PointAt(model.Position), 0, down,
                KeyModifiers.None, 1));
            if (pointer.Captured != ruler)
            {
                throw new InvalidOperationException("The ruler did not capture the pointer.");
            }
            // Keep issuing input during UI stalls. Await the queued actions before releasing the pointer object.
            await Task.Run(async () =>
            {
                var pending = new List<Task>(SCRUB_MOVES);
                var start = Stopwatch.GetTimestamp();
                try
                {
                    for (var i = 1; i <= SCRUB_MOVES; i++)
                    {
                        var scheduled = start + Stopwatch.Frequency * ((i - 1) * MOVE_DELAY_MS) / 1000;
                        var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), scheduled);
                        if (remaining > TimeSpan.Zero)
                        {
                            await Task.Delay(remaining, token).ConfigureAwait(false);
                        }
                        pending.Add(PostAsync(new(round, i, scheduled)));
                    }
                }
                finally
                {
                    await Task.WhenAll(pending).ConfigureAwait(false);
                }
            }, token);
            while (inputs[^1].Drawn == 0)
            {
                if (Stopwatch.GetElapsedTime(release.Released) > TimeSpan.FromSeconds(5))
                {
                    throw new InvalidOperationException("No cursor draw for the final routed move.");
                }
                await Task.Delay(5, token);
            }
            return release;
        }
        finally
        {
            cursor.Recorded -= Record;
            pointer.Capture(null);
        }
    }

    private static void ReportPointerProbe(List<PlaybackPointerSample> inputs, bool profile, int rounds, string? evidence)
    {
        if (inputs.Count != rounds * SCRUB_MOVES)
        {
            throw new InvalidOperationException("Not all scheduled moves reached the ruler.");
        }
        var recorded = inputs.Where(s => s.Recorded > 0).ToArray();
        var drawn = recorded.Where(s => s.Drawn > 0).ToArray();
        // Count superseded moves too: each input waits until the first draw of its position or a newer one.
        var waits = new (int Move, double Latency)[inputs.Count];
        PlaybackPointerSample? next = null;
        for (var index = inputs.Count - 1; index >= 0; index--)
        {
            var input = inputs[index];
            if (input.Drawn > 0)
            {
                next = input;
            }
            if (next is null || next.Round != input.Round || next.Drawn < input.Posted)
            {
                throw new InvalidOperationException("Input was not followed by a playhead draw in the same round.");
            }
            waits[index] = (next.Move, Milliseconds(input.Posted, next.Drawn));
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            phase = "pointer-summary", profile, moves = inputs.Count, recorded = recorded.Length, drawn = drawn.Length,
            coalescedBeforeRecord = inputs.Count - recorded.Length, coalescedBeforeDraw = recorded.Length - drawn.Length,
            scheduleErrorMs = Distribution(inputs.Select(s => Milliseconds(s.Scheduled, s.Posted))),
            inputQueueMs = Distribution(inputs.Select(s => Milliseconds(s.Posted, s.Started))),
            handlerMs = Distribution(inputs.Select(s => Milliseconds(s.Started, s.Processed))),
            releaseHandlerMs = Distribution(inputs.Where(s => s.ReleaseStarted != 0)
                .Select(s => Milliseconds(s.ReleaseStarted, s.ReleaseFinished))),
            uiRecordMs = Distribution(recorded.Select(s => Milliseconds(s.Processed, s.Recorded))),
            recordToDrawMs = Distribution(drawn.Select(s => Milliseconds(s.Recorded, s.Drawn))),
            inputToCursorMs = Distribution(drawn.Select(s => Milliseconds(s.Posted, s.Drawn))),
            inputToCursorOrNewerMs = Distribution(waits.Select(s => s.Latency)),
            scope = "Injected Avalonia ruler events through first compositor draw of the playhead. Excludes OS input and display scanout."
        }));
        if (evidence is not null)
        {
            using var file = new StreamWriter(evidence + ".pointer.csv");
            file.WriteLine("round,move,positionSeconds,scheduledMs,postedMs,startedMs,processedMs,recordedMs,drawnMs," +
                "releaseStartedMs,releaseFinishedMs,firstDrawnMove,inputToCursorOrNewerMs");
            double? At(long ticks) => ticks == 0 ? null : Milliseconds(inputs[0].Scheduled, ticks);
            for (var index = 0; index < inputs.Count; index++)
            {
                var s = inputs[index];
                file.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{s.Round},{s.Move},{s.Position:R},{At(s.Scheduled)},{At(s.Posted)},{At(s.Started)},{At(s.Processed)}," +
                    $"{At(s.Recorded)},{At(s.Drawn)},{At(s.ReleaseStarted)},{At(s.ReleaseFinished)}," +
                    $"{waits[index].Move},{waits[index].Latency}"));
            }
        }
    }
}
