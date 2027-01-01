using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ScriptInspectorPreviewTests
{
    private static readonly AssetInfo asset = new(Guid.NewGuid(), "Sample", AssetType.TextAsset,
        "Assets/sample.txt", Guid.Empty, "Assets");
    private static readonly AssetReader reader = new(new([asset], []));
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ProjectScripts Compile()
    {
        const string source = """
            using NanoVideo.Core.Assets;
            using NanoVideo.Scripting;

            [CustomEditor(typeof(TextAsset))]
            public sealed class Preview : IInspectorPreview
            {
                public void Draw(InspectorPreviewContext preview)
                {
                    preview.Duration = 4;
                    var canvas = preview.Canvas;
                    var input = canvas.Event;
                    if (input.Button == "Left" && input.Kind is "down" or "drag")
                    {
                        preview.Pause();
                        preview.Seek(4 * input.X / canvas.Width);
                    }
                    if (input.Kind == "key" && input.Key == "Space")
                    {
                        preview.Play();
                    }
                    canvas.Text(input.Kind + ":" + input.Button, preview.Position, canvas.Height / 2, 14, "WorkbenchText");
                    canvas.Line(preview.Width, preview.Height, preview.Zoom, input.Delta, "WorkbenchBorder");
                    canvas.Line(input.X, input.Y, preview.FrameRate.Numerator, preview.FrameRate.Denominator, "WorkbenchBorder");
                }
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Preview", source, []) { Path = "Assets/Editor/Preview.cs" };
        var build = ProjectScripts.Compile([script], Token);
        Assert.True(build.Success, build.Message);
        return build;
    }

    [AvaloniaFact]
    public async Task CanvasAndTransportUseOneLocalClockAndReleaseItWhenCollapsed()
    {
        var build = Compile();
        var frames = new List<InspectorPreviewFrame>();
        Exception? failure = null;
        var preview = new ScriptInspectorPreview(asset.Id, position =>
        {
            var session = new ScriptPreviewSession(build, asset.Id, position, new(30000, 1001), () => Task.FromResult(reader),
                () => true, _ => { });
            session.Presented += (frame, _) => frames.Add(frame);
            return session;
        });
        preview.Failed += error => failure = error;
        var section = new InspectorSection { Body = preview, IsExpanded = true };
        var window = new Window { Width = 340, Height = 280, Content = section };
        var shortcuts = new WorkbenchShortcuts();
        var playedTimeline = false;
        shortcuts.Configure([new("Transport", "Play", new RelayCommand(() => playedTimeline = true), new(Key.Space))],
            new Dictionary<string, KeyGesture?> { ["Play"] = new(Key.Space) });
        shortcuts.Attach(window);
        try
        {
            window.Show();
            await Wait(() => preview.Session?.CanPlay == true);
            var player = Assert.IsType<ScriptPreviewSession>(preview.Session);
            Assert.True(preview.PreviewTransport.IsEffectivelyVisible);
            Assert.Equal(4, player.Duration);
            var play = preview.PreviewTransport.FindControl<Button>("Play")!;
            var button = play.TranslatePoint(new Rect(play.Bounds.Size).Center, window)!.Value;
            window.MouseMove(button);
            window.MouseDown(button, MouseButton.Left);
            window.MouseUp(button, MouseButton.Left);
            await Wait(() => player.IsPlaying && player.Position > 0);
            var slider = preview.PreviewTransport.FindControl<Slider>("Seek")!;
            slider.Value = .5;
            await Wait(() => !player.IsPlaying && frames[^1].Drawing[0].X == .5);
            var surface = preview.Surface;
            var center = surface.TranslatePoint(new Rect(surface.Bounds.Size).Center, window)!.Value;
            var target = center + new Point(surface.Bounds.Width / 4, 0);
            window.MouseMove(center);
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(target);
            window.MouseUp(target, MouseButton.Left);
            await Wait(() => frames.Any(frame => frame.Drawing[0].Text == "up:Left"));
            Assert.Equal(3, player.Position, 1);
            Assert.Equal(player.Position, slider.Value, 3);
            Assert.True(surface.IsFocused);
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            await Wait(() => player.IsPlaying);
            Assert.False(playedTimeline);
            section.IsExpanded = false;
            await Wait(() => preview.Session is null);
            Assert.False(player.IsPlaying);
            Assert.False(player.CanPlay);
            section.IsExpanded = true;
            await Wait(() => preview.Session?.CanPlay == true);
            Assert.NotSame(player, preview.Session);
            Assert.False(preview.Session!.IsPlaying);
            Assert.Equal(player.Position, preview.Session.Position, 3);
            window.Content = null;
            Assert.Null(preview.Session);
        }
        finally
        {
            window.Close();
        }

        async Task Wait(Func<bool> condition)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            do
            {
                await Task.Delay(15, timeout.Token);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Null(failure);
            }
            while (!condition());
        }
    }

    [AvaloniaFact]
    public async Task ViewportPansWithMiddleButtonAndMapsOtherPointerEventsBackToTheScript()
    {
        var build = Compile();
        var frames = new List<InspectorPreviewFrame>();
        var preview = new ScriptInspectorPreview(asset.Id, position =>
        {
            var session = new ScriptPreviewSession(build, asset.Id, position, new(30000, 1001),
                () => Task.FromResult(reader), () => true, _ => { });
            session.Presented += (frame, _) => frames.Add(frame);
            return session;
        });
        var window = new Window { Width = 340, Height = 240, Content = preview };
        try
        {
            window.Show();
            await Wait(() => frames.Count != 0);
            var surface = preview.Surface;
            var local = new Rect(surface.Bounds.Size).Center;
            var center = surface.TranslatePoint(local, window)!.Value;
            var offset = new Vector(24, 12);
            window.MouseMove(center);
            window.MouseDown(center, MouseButton.Middle);
            window.MouseMove(center + offset);
            window.MouseUp(center + offset, MouseButton.Middle);
            Assert.Equal(local + offset, surface.PreviewTransform!.Value.Transform(local));
            window.MouseDown(center + offset, MouseButton.Right);
            window.MouseUp(center + offset, MouseButton.Right);
            await Wait(() => frames.Any(frame => frame.Drawing[0].Text == "up:Right"));
            var presses = frames.Where(frame => frame.Drawing[0].Text!.StartsWith("down:")).ToArray();
            var press = Assert.Single(presses);
            Assert.Equal("down:Right", press.Drawing[0].Text);
            Assert.DoesNotContain(frames, frame => frame.Drawing[0].Text!.StartsWith("drag:"));
            Assert.Equal(500, press.Drawing[2].X, 4);
            Assert.Equal(local.Y, press.Drawing[2].Y, 4);
            Assert.Equal(30000, press.Drawing[2].A);
            Assert.Equal(1001, press.Drawing[2].B);
            Assert.Equal(0, preview.Session!.Position);
            Click(preview.ZoomIn);
            await Wait(() => frames[^1].Drawing[1].A > 1);
            var transform = surface.PreviewTransform.Value;
            window.MouseWheel(center, new(0, 2));
            await Wait(() => frames.Any(frame => frame.Drawing[0].Text == "wheel:"));
            var wheel = frames.Last(frame => frame.Drawing[0].Text == "wheel:");
            Assert.Equal(2, wheel.Drawing[1].B);
            Assert.Equal(transform, surface.PreviewTransform);
            var original = transform.Invert().Transform(local);
            Assert.Equal(original.X / surface.Bounds.Width * 1000, wheel.Drawing[2].X, 4);
            Assert.Equal(original.Y, wheel.Drawing[2].Y, 4);
            window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            window.KeyRelease(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            Assert.Equal(Matrix.Identity, surface.PreviewTransform);
            Click(preview.ZoomOut);
            Assert.True(surface.PreviewTransform.Value.M11 < 1);
            Click(preview.Fit);
            Assert.Equal(Matrix.Identity, surface.PreviewTransform);
            window.Width = 460;
            await Wait(() => frames[^1].Drawing[1].X > press.Drawing[1].X);
            Assert.Equal(surface.Bounds.Width, frames[^1].Drawing[1].X);
            Assert.Equal(surface.Bounds.Height, frames[^1].Drawing[1].Y);
        }
        finally
        {
            window.Close();
        }

        void Click(Control control)
        {
            var center = control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
            window.MouseMove(center);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
        }

        async Task Wait(Func<bool> condition)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            while (!condition())
            {
                window.UpdateLayout();
                Assert.False(preview.Status.IsVisible, preview.Status.Text);
                await Task.Delay(15, deadline.Token);
            }
        }
    }

    [AvaloniaFact]
    public void OrdinaryEditorCanvasKeepsItsOwnMiddleDragAndHomeEvents()
    {
        var inputs = new List<EditorWindowEvent>();
        using var canvas = new EditorDrawingSurface { Input = inputs.Add };
        var window = new Window { Width = 320, Height = 180, Content = canvas };
        try
        {
            window.Show();
            window.UpdateLayout();
            var center = canvas.TranslatePoint(new Rect(canvas.Bounds.Size).Center, window)!.Value;
            window.MouseMove(center);
            window.MouseDown(center, MouseButton.Middle);
            window.MouseMove(center + new Vector(14, 3));
            window.MouseUp(center, MouseButton.Middle);
            window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            window.KeyRelease(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            Assert.Contains(inputs, input => input.Kind == "drag");
            Assert.Contains(inputs, input => input.Kind == "key" && input.Key == "Home");
            Assert.All(inputs, input => Assert.Null(input.Button));
            Assert.Null(canvas.PreviewTransform);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task StudioRefreshesDataAssetPreviewsInMainAndPinnedInspectorsAndStopsOnRevoke()
    {
        var data = new ScriptAsset(Guid.NewGuid(), "Code", "Ramp", """
            using NanoVideo.Core.Assets;
            using NanoVideo.Scripting;
            [CreateAssetMenu("Examples/Ramp", Id = "example.ramp")]
            public sealed class Ramp : DataAsset
            {
                [Input("time", "Time", 2)] public double Time { get; set; }
            }
            """, []) { Path = "Assets/Ramp.cs" };
        var editor = new ScriptAsset(Guid.NewGuid(), "Code", "RampPreview", """
            using NanoVideo.Scripting;
            [CustomEditor(typeof(Ramp))]
            public sealed class RampPreview : IInspectorPreview
            {
                public void Draw(InspectorPreviewContext preview)
                {
                    preview.Duration = preview.Load<Ramp>()!.Time;
                    preview.Canvas.Line(0, 0, preview.Position * 10, 60, "WorkbenchAccent");
                }
            }
            """, []) { Path = "Assets/Editor/RampPreview.cs" };
        await using var app = new McpStudioFixture(new ProjectDocument("Preview", 160, 90, new(30))
        {
            Scripts = [data, editor]
        }, trustFixture: true);
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var studio = app.Studio;
        var window = studio.Window;
        var bench = window.Workbench;
        window.ShowPanel(WorkbenchPanel.Properties);
        var main = bench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties);
        var id = studio.CreateDataAsset("Ramp", new("example.ramp", JsonSerializer.SerializeToElement(new { time = 4 })));
        var before = studio.Document;
        var player = await Ready(main, 4);
        player.Position = 1;
        Assert.Same(before, studio.Document);
        main.Body.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorPin").Command!.Execute(null);
        var pin = Assert.Single(bench.Inspectors);
        var pinned = await Ready(pin, 4);
        Assert.NotSame(player, pinned);
        Assert.Equal(0, pinned.Position);
        await Update(editor.Source + "!");
        await Ready(pin, 4);
        await Update(editor.Source.Replace(".Time;", ".Time * 2;"));
        var updated = await Ready(pin, 8);
        Assert.False(pinned.CanPlay);
        Assert.NotSame(updated, pinned);
        const string reason = "preview first frame failed";
        var broken = editor.Source.Replace("preview.Canvas.Line(0, 0, preview.Position * 10, 60, \"WorkbenchAccent\");",
            "throw new System.InvalidOperationException(\"preview first frame failed\");");
        await Update(broken);
        var fallback = await Ready(pin, 8);
        Assert.False(updated.CanPlay);
        var notice = Assert.IsType<ScriptInspectorPreview>(Assert.IsType<InspectorSection>(pin.Preview.Content).Body)
            .FallbackStatus;
        Assert.True(notice.IsVisible);
        Assert.Contains(reason, notice.Text);
        studio.ConsoleModel.ShowHistory = true;
        Assert.Contains(studio.ConsoleModel.Rows, entry => entry.Error && entry.Origin == "Inspector" &&
            entry.AssetId == id && entry.Message.Contains(reason));
        fallback.Position = 2;
        Assert.Equal(2, fallback.Position);
        await Update(editor.Source.Replace(".Time;", ".Time * 3;"));
        var fixedPlayer = await Ready(pin, 12);
        Assert.False(fallback.CanPlay);
        Assert.False(Assert.IsType<ScriptInspectorPreview>(Assert.IsType<InspectorSection>(pin.Preview.Content).Body)
            .FallbackStatus.IsVisible);
        await Update(broken);
        var latest = await Ready(pin, 12);
        Assert.False(fixedPlayer.CanPlay);
        window.Commands.Single(command => command.Id == "Revoke").Command.Execute(null);
        await app.Host.Tasks.DrainAsync(Token);
        Assert.False(studio.OutputTrusted);
        Assert.False(latest.CanPlay);
        Assert.Null(main.Preview.Content);
        Assert.Null(pin.Preview.Content);

        async Task Update(string source)
        {
            studio.Edit(studio.Document with { Scripts = [data, editor with { Source = source }] });
            await app.Host.Tasks.DrainAsync(Token);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        async Task<ScriptPreviewSession> Ready(WorkbenchTool tool, double duration)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var section = Assert.IsType<InspectorSection>(tool.Preview.Content);
            section.IsExpanded = true;
            var view = Assert.IsType<ScriptInspectorPreview>(section.Body);
            Assert.Equal(id, view.Tag);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            while (view.Session is not { CanPlay: true })
            {
                window.UpdateLayout();
                Assert.False(view.Status.IsVisible, view.Status.Text);
                await Task.Delay(20, deadline.Token);
            }
            Assert.Equal(duration, view.Session.Duration);
            return view.Session;
        }
    }

    [Fact]
    public void AFrameCheckpointRequiresTheOriginalGrantAssetAndEditorSource()
    {
        var build = Compile();
        var editor = Assert.IsType<InspectorRegistration>(build.PreviewFor(asset));
        var checkpoint = new ScriptPreviewCheckpoint(7, asset, editor, build);
        Assert.True(checkpoint.Matches(7, asset, editor));
        Assert.False(checkpoint.Matches(8, asset, editor));
        Assert.False(checkpoint.Matches(7, asset with { Missing = true }, editor));
        Assert.False(checkpoint.Matches(7, asset with { MissingReference = true }, editor));
        Assert.False(checkpoint.Matches(7, asset with { Id = Guid.NewGuid() }, editor));
        Assert.False(checkpoint.Matches(7, asset with { DataType = "different" }, editor));
        Assert.False(checkpoint.Matches(7, asset with { ParentAssetId = Guid.NewGuid() }, editor));
        Assert.False(checkpoint.Matches(7, asset, editor with { SourceId = Guid.NewGuid() }));
        Assert.False(checkpoint.Matches(7, asset, editor with { Target = "other" }));
    }

    [AvaloniaFact]
    public async Task AReplacedOrHiddenSnapshotCannotStartRendering()
    {
        var build = Compile();
        var pending = new TaskCompletionSource<AssetReader>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = true;
        var reads = 0;
        var frames = 0;
        var preview = new ScriptInspectorPreview(asset.Id, position =>
        {
            var session = new ScriptPreviewSession(build, asset.Id, position, new(30), () =>
            {
                reads++;
                return pending.Task;
            }, () => current, _ => { });
            session.Presented += (_, _) => frames++;
            return session;
        });
        var window = new Window { Width = 320, Height = 260, Content = preview };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Equal(1, reads);
            current = false;
            preview.IsVisible = false;
            Assert.Null(preview.Session);
            pending.SetResult(reader);
            preview.IsVisible = true;
            window.UpdateLayout();
            Assert.Equal(1, reads);
            Assert.False(preview.Session!.CanPlay);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(0, frames);
        }
        finally
        {
            window.Close();
        }
    }
}
