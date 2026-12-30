using System.Collections.Specialized;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    internal static ProjectFile PrepareInspectorFixture(string root)
    {
        var original = Prepare(root, 3, 18);
        var document = original.Document;
        var code = document.Scripts.Single(script => script.Kind == "Code");
        var source = code.Source.Replace("[Output", """
            [Input("gain", "Gain", 1)]
                public double Gain { get; set; }
                [Output
            """, StringComparison.Ordinal).Replace("* 12;", "* 12 * Gain;", StringComparison.Ordinal);
        source += """

            [CustomEditor(typeof(Motion))]
            public sealed class MotionInspector : IInspectorEditor
            {
                public void Build(InspectorContext editor)
                {
                    editor.Field("gain", "Motion gain");
                }
            }
            """;
        return ProjectCreationService.Create(root, document with
        {
            Name = "Inspector-UHD",
            Scripts = document.Scripts.Select(item => item.Id == code.Id ? code with { Source = source } : item).ToArray()
        }, original);
    }

    internal static async Task ProfileInspectorsAsync(StudioController studio, ProjectFile file, string directory,
        bool quick, CancellationToken token)
    {
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel);
        var main = tools[WorkbenchPanel.Properties];
        var transport = (PlaybackViewModel)((PreviewPanel)tools[WorkbenchPanel.Preview].Body.Content!).DataContext!;
        var editor = transport.Editor;
        var samples = new List<PreviewSample>();
        TaskCompletionSource<PreviewSample>? completion = null;
        var backend = "";
        studio.PreviewRequested += sample =>
        {
            samples.Add(sample);
            if (completion is { } current)
            {
                sample.Presented = value =>
                {
                    backend = value;
                    current.TrySetResult(sample);
                };
            }
        };
        async Task<double> Present(Action start)
        {
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var begin = Stopwatch.GetTimestamp();
            start();
            var result = await completion.Task.WaitAsync(TimeSpan.FromSeconds(35), token);
            completion = null;
            return Stopwatch.GetElapsedTime(begin, result.Completed).TotalMilliseconds;
        }
        var startup = await Present(() => studio.Attach(file));
        var track = studio.Document.Sequence.Tracks.Single(row => row.Clips.Any(clip => clip.Components.Length > 0));
        var clip = track.Clips.Single();
        var target = new TimelineSelection(track.Id, clip.Id);
        var count = quick ? 4 : 20;
        var seconds = quick ? 2 : 8;
        var fields = (StackPanel)((ScrollViewer)main.Body.Content!).Content!;
        var pages = 0;
        var cards = 0;
        void Rebuilt(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (sender is IReadOnlyCollection<Control> { Count: 0 } || args.Action == NotifyCollectionChangedAction.Reset)
            {
                pages++;
            }
            if (args.NewItems is { } items)
            {
                cards += items.OfType<InspectorCard>().Count();
            }
        }
        fields.Children.CollectionChanged += Rebuilt;
        var all = new List<object>();
        foreach (var state in new[] { "closed", "folded", "expanded", "pinned" })
        {
            Console.WriteLine($"Inspector {state}");
            if (state == "closed")
            {
                window.Workbench.Hide(WorkbenchPanel.Properties);
            }
            else
            {
                window.ShowPanel(WorkbenchPanel.Properties);
            }
            editor.Select(target);
            window.UpdateLayout();
            foreach (var card in fields.Children.OfType<InspectorCard>().ToArray())
            {
                card.IsExpanded = state != "folded";
            }
            if (state == "pinned")
            {
                for (var i = 0; i < 2; i++)
                {
                    main.Body.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorPin").Command!.Execute(null);
                    var pin = window.Workbench.Inspectors.Last();
                    var pinned = (StackPanel)((ScrollViewer)pin.Body.Content!).Content!;
                    pinned.Children.CollectionChanged += Rebuilt;
                    ((ScrollViewer)pin.Body.Content!).ScrollToEnd();
                }
            }
            await Task.Delay(350, token);
            var initial = MeasureSelections(true);
            var repeated = MeasureSelections(false);
            var open = state is "expanded" or "pinned";
            var settled = open ? await MeasureEditorReadyAsync() : (double?)null;
            var beforeInteractions = (pages, cards, requests: studio.InspectorRequests, bytes: GC.GetTotalAllocatedBytes());
            var scrub = new List<double>();
            for (var i = 0; i < count; i++)
            {
                var frame = 3 + i * 6;
                scrub.Add(await Present(() =>
                {
                    transport.BeginScrub();
                    transport.Seek((frame + .25) / FPS);
                    transport.EndScrub();
                }));
            }
            await Present(() => transport.Seek(0));
            var drag = new List<double>();
            if (open)
            {
                var transform = fields.Children.OfType<InspectorCard>().Single(card => card.Slot == "Transform");
                var label = transform.GetVisualDescendants().OfType<VectorEditor>().First().XLabel;
                label.BringIntoView();
                await Task.Delay(150, token);
                var begin = label.TranslatePoint(new Rect(label.Bounds.Size).Center, window)!.Value;
                using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
                var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                var original = label.Input.Text;
                label.RaiseEvent(new PointerPressedEventArgs(label, pointer, window, begin, 0, down, KeyModifiers.None, 1));
                for (var i = 0; i < count; i++)
                {
                    var point = begin.WithX(begin.X + i + 1);
                    drag.Add(await Present(() => label.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
                        label, pointer, window, point, (ulong)i + 1, down, KeyModifiers.None))));
                }
                Assert.NotEqual(original, label.Input.Text);
                pointer.Capture(null);
                Assert.Equal(original, label.Input.Text);
                ((ScrollViewer)main.Body.Content!).ScrollToEnd();
            }
            await Task.Delay(550, token);
            if (open)
            {
                Assert.True(studio.InspectorRequests > 0);
                Assert.Contains(main.Body.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "Motion gain");
            }
            var interactions = new
            {
                pageRebuilds = pages - beforeInteractions.pages, newCards = cards - beforeInteractions.cards,
                inspectorIpc = studio.InspectorRequests - beforeInteractions.requests,
                totalAllocatedBytes = GC.GetTotalAllocatedBytes() - beforeInteractions.bytes
            };
            Assert.Equal(state == "pinned" ? 2 : 0, window.Workbench.Inspectors.Count);
            Assert.Equal(3840, studio.Document.Width);
            Assert.Equal(2160, studio.Document.Height);
            samples.Clear();
            var playing = Stopwatch.GetTimestamp();
            transport.Toggle();
            async Task Reach(double until)
            {
                while (transport.Position < until)
                {
                    if (Stopwatch.GetElapsedTime(playing).TotalSeconds > seconds + 20)
                    {
                        throw new InvalidOperationException($"Playback stalled. {transport.Status}");
                    }
                    await Task.Delay(10, token);
                }
            }
            await Reach(1);
            var beforePages = pages;
            var beforeCards = cards;
            var requests = studio.InspectorRequests;
            var allocated = GC.GetTotalAllocatedBytes();
            await Reach(1 + seconds);
            var bytes = GC.GetTotalAllocatedBytes() - allocated;
            var measuredPages = pages - beforePages;
            var measuredCards = cards - beforeCards;
            var measuredIpc = studio.InspectorRequests - requests;
            await Reach(1 + seconds + .15);
            transport.Toggle();
            await Task.Delay(220, token);
            var frames = samples.Where(frame => frame.Index >= FPS && frame.Index < FPS * (1 + seconds) && frame.Completed > 0)
                .DistinctBy(frame => frame.Index).ToArray();
            var onTime = frames.Count(frame => frame.AudioSeconds - frame.Index / (double)FPS is >= 0 and < 1d / FPS);
            var result = new
            {
                state, initial, repeated, selectToCustomEditorP95Ms = settled, interactions,
                scrubToFrameP95Ms = Percentile(scrub), axisDragToFrameP95Ms = drag.Count > 0 ? Percentile(drag) : (double?)null,
                playback = new
                {
                    seconds, expected = FPS * seconds, completed = frames.Length, onTime,
                    repeatedDraws = frames.Sum(frame => frame.Draws - 1),
                    worstGpuGapMs = frames.Zip(frames.Skip(1), (left, right) =>
                        Stopwatch.GetElapsedTime(left.Completed, right.Completed).TotalMilliseconds).DefaultIfEmpty().Max(),
                    totalAllocatedBytes = bytes, pageRebuilds = measuredPages, newCards = measuredCards,
                    inspectorIpc = measuredIpc
                }
            };
            Console.WriteLine(JsonSerializer.Serialize(result));
            all.Add(result);
            var report = new
            {
                backend, size = "3840x2160", fps = FPS, samples = count, startupMs = startup,
                completion = "synchronous GPU flush compared with audio clock", states = all
            };
            await File.WriteAllTextAsync(Path.Combine(directory, "inspector-profile.json"),
                JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), token);
            using var image = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1), new(96, 96));
            image.Render(window);
            image.Save(Path.Combine(directory, state + ".png"), PngBitmapEncoderOptions.Default);
            foreach (var tool in window.Workbench.Inspectors.Take(1))
            {
                var pin = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(tool.Body));
                using var screenshot = new RenderTargetBitmap(PixelSize.FromSize(pin.Bounds.Size, 1), new(96, 96));
                screenshot.Render(pin);
                screenshot.Save(Path.Combine(directory, "floating.png"), PngBitmapEncoderOptions.Default);
            }
            Assert.NotEmpty(frames);
            Assert.All(frames, frame => Assert.Equal(1, frame.Render.Divisor));
            Assert.Equal(0, result.playback.pageRebuilds);
            Assert.Equal(0, result.playback.newCards);
            Assert.Equal(0, result.playback.inspectorIpc);
            await Present(() => transport.Seek(0));
        }

        async Task<double> MeasureEditorReadyAsync()
        {
            var times = new List<double>();
            for (var i = 0; i < count; i++)
            {
                editor.Select(default);
                var start = Stopwatch.GetTimestamp();
                editor.Select(target);
                window.UpdateLayout();
                while (!main.Body.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Motion gain"))
                {
                    if (Stopwatch.GetElapsedTime(start).TotalSeconds > 8)
                    {
                        throw new InvalidOperationException("Custom editor did not appear.");
                    }
                    await Task.Delay(1, token);
                }
                window.UpdateLayout();
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            return Percentile(times);
        }

        object MeasureSelections(bool clear)
        {
            var times = new List<double>();
            var bytes = new List<double>();
            var startPages = pages;
            var startCards = cards;
            var startRequests = studio.InspectorRequests;
            for (var i = 0; i < count; i++)
            {
                if (clear)
                {
                    editor.Select(default);
                }
                var before = GC.GetAllocatedBytesForCurrentThread();
                var started = Stopwatch.GetTimestamp();
                editor.Select(target);
                window.UpdateLayout();
                times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                bytes.Add(GC.GetAllocatedBytesForCurrentThread() - before);
            }
            if (!clear)
            {
                Assert.Equal(startPages, pages);
                Assert.Equal(startCards, cards);
                Assert.Equal(startRequests, studio.InspectorRequests);
            }
            return new
            {
                selectToLayoutP95Ms = Percentile(times), allocatedBytesP95 = Percentile(bytes),
                pageRebuilds = pages - startPages, newCards = cards - startCards,
                inspectorIpc = studio.InspectorRequests - startRequests
            };
        }

        static double Percentile(List<double> observations) =>
            observations.Order().ElementAt((int)Math.Ceiling(observations.Count * .95) - 1);
    }
}
