using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Export;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ExportOptionsTests
{
    [AvaloniaFact]
    public async Task ExportPreviewPreservesAnAnimatorPulseBetweenOutputFrames()
    {
        var root = Directory.CreateTempSubdirectory("nv-export-controller-");
        try
        {
            var file = RigEditorFixture.Create(root.FullName);
            var rig = RigResources.Read<RigAsset>(Assert.Single(file.Document.Resources));
            var opacity = RigChannels.Opacity(Assert.Single(rig.Slots).Id);
            var hidden = new RigAnimation(Guid.NewGuid(), rig.Id, 1, [new(opacity, [new(0, 0)])]);
            var visible = new RigAnimation(Guid.NewGuid(), rig.Id, 1, [new(opacity, [new(0, 1)])]);
            var hide = new RigState(Guid.NewGuid(), "Hide", hidden.Id);
            var show = new RigState(Guid.NewGuid(), "Show", visible.Id);
            var trigger = new RigParameter(Guid.NewGuid(), "Reveal", RigParameterKind.Trigger);
            var edge = new RigTransition(hide.Id, show.Id, 0) { Conditions = [new(trigger.Id, RigComparison.True)] };
            var layer = new RigAnimationLayer(Guid.NewGuid(), "Body", hide.Id, [hide, show], [edge])
            {
                Mode = RigLayerMode.Conditional
            };
            var controller = new RigAnimator(Guid.NewGuid(), rig.Id, 1, [layer]) { Parameters = [trigger] };
            // A 10 fps controller catches the pulse at 0.10 s. A 25 fps output only samples 0.08 s and 0.12 s.
            var pulse = new RigParameterBinding(trigger.Id, RigParameterSource.Curve) { Keys = [new(.09, 1), new(.11, 0)] };
            var actor = new Clip(Guid.NewGuid(), "Ribbon", ClipKind.Rig, 0, 1)
            {
                Rig = new(rig.Id) { AnimationId = controller.Id, Parameters = [pulse] }
            };
            var document = file.Document with
            {
                FrameRate = new(10),
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Character", TrackKind.Standard) { Clips = [actor] }] },
                Resources = [.. file.Document.Resources,
                    new(hidden.Id, "Assets/Hide.nvanim", RigResources.Write(hidden)),
                    new(visible.Id, "Assets/Show.nvanim", RigResources.Write(visible)),
                    new(controller.Id, "Assets/Ribbon.nvcontroller", RigResources.Write(controller))]
            };
            var dialog = new ExportWindow(file with { Document = document }, root.FullName, false, .4);
            try
            {
                var options = Assert.IsType<ExportOptionsViewModel>(dialog.DataContext);
                var token = TestContext.Current.CancellationToken;
                using var authored = SKBitmap.Decode(await dialog.RenderAsync(dialog.Settings!, token));
                Assert.Contains(authored.Pixels, pixel => pixel.Green > pixel.Red);
                options.Rate = "25";
                Assert.Equal(new FrameRate(25), dialog.Settings!.FrameRate);
                using var overridden = SKBitmap.Decode(await dialog.RenderAsync(dialog.Settings, token));
                Assert.Equal(authored.Pixels, overridden.Pixels);
            }
            finally
            {
                dialog.Close();
                await dialog.FinishPreviewAsync();
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void ExportSectionsFoldIndependentlyAndKeepTheSizeDraft()
    {
        var model = new ExportOptionsViewModel(Source(), ".");
        var view = new ExportOptionsView { DataContext = model };
        var window = new Window { Content = view, Width = 410, Height = 900 };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Empty(view.GetVisualDescendants().OfType<Expander>());
            var sections = view.GetVisualDescendants().OfType<InspectorSection>().ToArray();
            Assert.Equal(3, sections.Length);
            Assert.All(sections, section => Assert.True(section.IsExpanded));
            var headers = sections.Select(section => section.GetVisualDescendants().OfType<ToggleButton>()
                .Single(button => button.Name == "InspectorSectionToggle")).ToArray();
            Assert.Equal(new[] { "Output.Picture", "Output.Video", "Output.Sound" }.Select(UiLanguage.Get),
                headers.Select(AutomationProperties.GetName));
            var size = Assert.Single(sections[0].GetVisualDescendants().OfType<VectorEditor>());
            Assert.Equal(("X", "Y"), (size.XLabel.Text, size.YLabel.Text));
            var x = size.XLabel.Input;
            var y = size.YLabel.Input;
            Assert.Equal(UiLanguage.Get("CanvasWidth"), AutomationProperties.GetName(x));
            Assert.Equal(UiLanguage.Get("CanvasHeight"), AutomationProperties.GetName(y));
            var start = size.XLabel.TranslatePoint(new Point(4, 5), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 16));
            window.MouseUp(start.WithX(start.X + 16), MouseButton.Left);
            Assert.Equal(("1952", "1098"), (model.Width, model.Height));
            view.AspectLock.IsChecked = false;
            y.Text = "720";
            Assert.Equal(new VideoExportGeometry(1952, 720), model.Settings!.Geometry);

            var click = headers[0].TranslatePoint(new Point(headers[0].Bounds.Width - 6, 10), window)!.Value;
            window.MouseDown(click, MouseButton.Left);
            window.MouseUp(click, MouseButton.Left);
            window.UpdateLayout();
            Assert.False(x.IsEffectivelyVisible);
            Assert.True(view.CodecField.IsEffectivelyVisible && view.AudioField.IsEffectivelyVisible);
            Assert.True(headers[1].Focus());
            window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            Assert.False(view.CodecField.IsEffectivelyVisible);
            Assert.True(view.AudioField.IsEffectivelyVisible);
            Assert.True(headers[0].Focus());
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Assert.True(x.IsEffectivelyVisible);
            Assert.False(view.CodecField.IsEffectivelyVisible);
            Assert.Equal(("1952", "720"), (x.Text, y.Text));
            Assert.False(view.AspectLock.IsChecked);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void AspectRangeCodecAndBitratesAreValidatedPerTask()
    {
        var source = Source();
        var model = new ExportOptionsViewModel(source, ".");
        Assert.Equal(VideoExportSettings.From(source), model.Settings);
        model.Preset = 1;
        Assert.Equal(new VideoExportGeometry(1280, 720), model.Settings!.Geometry);
        model.Scale = "75";
        Assert.Equal(new VideoExportGeometry(1440, 810), model.Settings!.Geometry);
        model.Height = "720";
        Assert.Equal("1280", model.Width);
        model.Locked = false;
        model.Width = "721";
        Assert.False(model.CanExport);
        model.Width = "720";
        model.Fit = 1;
        model.Rate = "60000/1001";
        model.RangeMode = 2;
        model.Start = "2";
        model.End = "5";
        Assert.False(model.CanExport);
        model.End = "4";
        Assert.Equal(new VideoRange(2, 4, true), model.Settings!.Range);
        Assert.Equal(new FrameRate(60000, 1001), model.Settings.FrameRate);
        Assert.Equal(new VideoExportGeometry(720, 720, ExportFit.Cover), model.Settings.Geometry);
        model.Codec = 3;
        model.RateControl = 1;
        Assert.True(model.ShowQuality && model.ShowBitrate);
        model.Quality = "64";
        Assert.False(model.CanExport);
        model.Quality = "32";
        model.VideoBitrate = "210";
        Assert.False(model.CanExport);
        model.VideoBitrate = "10";
        Assert.Equal(10000000, model.Settings!.VideoBitrate);
        model.Preset = 0;
        Assert.Equal(VideoExportSettings.From(source), model.Settings);
        model.EncodeMode = (int)HardwareMode.Gpu;
        model.RateControl = 1;
        Assert.Equal(VideoRateControl.Vbr, model.Settings!.RateControl);
        model.Audio = 1;
        model.AudioBitrate = "31";
        Assert.False(model.CanExport);
        model.AudioBitrate = "320";
        Assert.Equal(320000, model.Settings!.AudioBitrate);
    }

    [AvaloniaFact]
    public async Task ExportCommandOpensBoundOptionsAndCancelsWithoutChangingTimeline()
    {
        var root = Directory.CreateTempSubdirectory("nv-export-window-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        var studio = new StudioController(window, host);
        var file = ProjectCreationService.Create(root.FullName, Source());
        try
        {
            studio.Attach(file);
            window.Show();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            var original = studio.Document;
            var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Export").Command);
            var request = command.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<ExportWindow>(Assert.Single(window.OwnedWindows));
            dialog.UpdateLayout();
            using var frame = dialog.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var view = Assert.Single(dialog.GetVisualDescendants().OfType<ExportOptionsView>());
            Assert.Equal(VideoExportSettings.From(original), dialog.Settings);
            view.ScaleField.Text = "50";
            view.RateField.Text = "60";
            Assert.Equal("960", view.SizeFields.WidthField.Text);
            Assert.Equal("540", view.SizeFields.HeightField.Text);
            Assert.Equal(new FrameRate(60), dialog.Settings!.FrameRate);
            view.PresetField.SelectedItem = "ProRes 4444 · Alpha";
            Assert.True(view.AlphaField.IsChecked);
            Assert.Equal("MOV", view.ContainerField.SelectedItem);
            Assert.Equal("PCM · 48 kHz", view.AudioField.SelectedItem);
            Assert.Equal(VideoCodec.ProRes4444, dialog.Settings!.Codec);
            Assert.Equal(AudioExportMode.Pcm, dialog.Settings.Audio);
            Assert.EndsWith(".mov", dialog.OutputPath.Text);
            view.CodecField.SelectedIndex = 7;
            Assert.Equal(VideoCodec.ProRes4444Xq, dialog.Settings!.Codec);
            view.AlphaField.IsChecked = false;
            Assert.False(dialog.Settings.Alpha);
            view.CodecField.SelectedIndex = 5;
            view.ContainerField.SelectedIndex = 1;
            Assert.Equal(VideoContainer.WebM, dialog.Settings!.Container);
            Assert.Equal(AudioExportMode.Opus, dialog.Settings.Audio);
            Assert.Equal(0, view.AudioField.SelectedIndex);
            Assert.Equal("WebM", view.ContainerField.SelectedItem);
            Assert.Equal("Opus", view.AudioField.SelectedItem);
            Assert.EndsWith(".webm", dialog.OutputPath.Text);
            view.RateControlField.SelectedIndex = 1;
            view.QualityField.Text = "90";
            Assert.False(dialog.ExportButton.IsEnabled);
            view.QualityField.Text = "22";
            Assert.True(dialog.ExportButton.IsEnabled);
            Assert.Equal(22, dialog.Settings!.Quality);
            dialog.Close(false);
            await request;
            Assert.Empty(window.OwnedWindows);
            Assert.Same(original, studio.Document);
            Assert.False(File.Exists(dialog.OutputPath.Text));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray())
            {
                child.Close();
            }
            window.Close();
            root.Delete(true);
        }
    }

    private static ProjectDocument Source() => new("Output", 1920, 1080, new(24))
    {
        Range = new(1, 3, true),
        Sequence = new()
        {
            Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard)
            {
                Clips = [new(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 4) { Shape = new() }]
            }]
        }
    };
}
