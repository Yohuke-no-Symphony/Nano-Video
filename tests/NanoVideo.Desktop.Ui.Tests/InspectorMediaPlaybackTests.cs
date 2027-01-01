using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorMediaPlaybackTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-inspector-media-");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task VideoTransportPlaysPausesAndSeeksWithoutChangingSourceMonitorState()
    {
        var path = Path.Combine(root.FullName, "sample.mkv");
        await InspectorFixtures.MakeVideo(path, false, Token);
        var file = Import(path);
        var asset = file.Document.Assets.Single();
        using var monitor = new SourcePreviewViewModel(root.FullName);
        await monitor.OpenAsync(file, asset, HardwareMode.Auto);
        monitor.Seek(.4);
        monitor.MarkIn(.2);
        monitor.Save();
        var state = SourceViewState.Location(root.FullName, file, asset.Id);
        var saved = await File.ReadAllBytesAsync(state, Token);
        var preview = new InspectorMediaPreview(file, asset, HardwareMode.Auto);
        var section = new InspectorSection { Body = preview, IsExpanded = true };
        var window = new Window { Width = 280, Height = 260, Content = section };
        try
        {
            window.Show();
            var transport = preview.MediaPreviewTransport;
            var playback = await Ready(window, preview);
            Assert.Equal(0, playback.Position);
            Assert.Equal(1, playback.Duration, 2);
            var bitmap = Assert.IsType<WriteableBitmap>(preview.Frame.Source);
            var start = Pixels(bitmap);
            var button = transport.FindControl<Button>("Play")!;
            Click(window, button);
            await Wait(window, () => playback.IsPlaying && playback.Position > .05);
            Click(window, button);
            Assert.False(playback.IsPlaying);
            var slider = transport.FindControl<Slider>("Seek")!;
            var thumb = Assert.Single(slider.GetVisualDescendants().OfType<Thumb>());
            var origin = Center(thumb, window);
            var target = slider.TranslatePoint(new Point(slider.Bounds.Width * .8, slider.Bounds.Height / 2), window)!.Value;
            window.MouseDown(origin, MouseButton.Left);
            window.MouseMove(target);
            window.MouseUp(target, MouseButton.Left);
            await Wait(window, () => playback.Position > .55 && !Pixels(bitmap).SequenceEqual(start));
            Assert.Equal(playback.Position, slider.Value, 3);
            Assert.Same(bitmap, preview.Frame.Source);
            playback.Position = 0;
            playback.TogglePlayback();
            Assert.True(playback.IsPlaying);
            section.IsExpanded = false;
            await Wait(window, () => !playback.CanPlay);
            Assert.False(playback.IsPlaying);
            Assert.Null(preview.Frame.Source);
            Assert.Null(transport.DataContext);
            section.IsExpanded = true;
            var reopened = await Ready(window, preview);
            Assert.NotSame(playback, reopened);
            Assert.False(reopened.IsPlaying);
            Assert.Equal(.4, monitor.Position.TotalSeconds, 3);
            Assert.Equal(saved, await File.ReadAllBytesAsync(state, Token));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScopeSeeksAndReleasesOnHideReplacementAndDetach(bool midi)
    {
        var path = Path.Combine(root.FullName, midi ? "note.mid" : "silence.wav");
        if (midi)
        {
            WriteMidi(path);
        }
        else
        {
            SourceTestAudio.Write(path, AudioMix.SAMPLE_RATE * 2, _ => (0, 0));
        }
        var file = Import(path);
        var asset = file.Document.Assets.Single();
        var preview = new InspectorMediaPreview(file, asset, HardwareMode.Auto);
        var host = new Border { Child = preview };
        var window = new Window { Width = 300, Height = 200, Content = host };
        try
        {
            window.Show();
            var playback = await Ready(window, preview);
            var view = Assert.IsType<SourceScope>(preview.ScopeHost.Content);
            await Wait(window, () => !view.IsLoading);
            var point = Center(view, window);
            window.MouseDown(point, MouseButton.Left);
            var end = point + new Vector(view.Bounds.Width / 4, 0);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Left);
            Assert.Equal(playback.Duration * .75, playback.Position, 2);
            playback.Position = 0;
            playback.TogglePlayback();
            if (midi)
            {
                await Wait(window, () => playback.Position > 0);
            }
            host.IsVisible = false;
            await Wait(window, () => !playback.CanPlay);
            Assert.False(playback.IsPlaying);
            Assert.Null(preview.ScopeHost.Content);
            host.IsVisible = true;
            var resumed = await Ready(window, preview);
            Assert.False(resumed.IsPlaying);
            resumed.TogglePlayback();
            var next = new InspectorMediaPreview(file, asset, HardwareMode.Auto);
            host.Child = next;
            var replacement = await Ready(window, next);
            Assert.False(resumed.CanPlay);
            Assert.False(resumed.IsPlaying);
            Assert.False(replacement.IsPlaying);
            Assert.Equal(0, replacement.Position);
            host.Child = null;
            Assert.False(replacement.CanPlay);
            Assert.Null(next.ScopeHost.Content);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task StillImagesKeepMetadataAndBrokenSourcesReportOnceWithoutAPlayButton()
    {
        var file = RigEditorFixture.Create(root.FullName);
        var image = file.Document.Assets.Single();
        var still = new InspectorMediaPreview(file, image, HardwareMode.Auto);
        var window = new Window { Width = 265, Height = 240, Content = still };
        try
        {
            window.Show();
            await Wait(window, () => still.Frame.Source is not null);
            Assert.Single(still.Metadata.Children);
            Assert.False(still.MediaPreviewTransport.IsEffectivelyVisible);
            var broken = new InspectorMediaPreview(file, image with { Path = "Assets/missing.png" }, HardwareMode.Auto);
            var errors = new List<string>();
            broken.Failed += (message, _) => errors.Add(message);
            window.Content = broken;
            await Wait(window, () => broken.Status.IsEffectivelyVisible && errors.Count > 0);
            Assert.Null(still.Frame.Source);
            Assert.NotEmpty(Assert.Single(errors));
            Assert.False(broken.MediaPreviewTransport.IsEffectivelyVisible);
            Assert.Null(broken.Frame.Source);
        }
        finally
        {
            window.Close();
        }
    }

    private ProjectFile Import(string path) =>
        AssetCatalog.Import(ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Inspector")), path);

    private static void WriteMidi(string path)
    {
        using var output = File.Create(path);
        output.Write("MThd"u8);
        output.Write([0, 0, 0, 6, 0, 0, 0, 1, 0, 96]);
        output.Write("MTrk"u8);
        output.Write([0, 0, 0, 13, 0, 0x90, 60, 78, 0x83, 0, 0x80, 60, 0, 0, 0xff, 0x2f, 0]);
    }

    private static byte[] Pixels(WriteableBitmap frame)
    {
        using var stream = new MemoryStream();
        frame.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    private static Point Center(Control control, Window window) =>
        control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;

    private static void Click(Window window, Control control)
    {
        var point = Center(control, window);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static async Task<IInspectorPlayback> Ready(Window window, InspectorMediaPreview preview)
    {
        await Wait(window, () => preview.MediaPreviewTransport.DataContext is IInspectorPlayback { CanPlay: true });
        Assert.True(preview.MediaPreviewTransport.IsEffectivelyVisible);
        return Assert.IsAssignableFrom<IInspectorPlayback>(preview.MediaPreviewTransport.DataContext);
    }

    private static async Task Wait(Window window, Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        do
        {
            await Task.Delay(15, timeout.Token);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        while (!condition());
    }

    public void Dispose() => root.Delete(true);
}
