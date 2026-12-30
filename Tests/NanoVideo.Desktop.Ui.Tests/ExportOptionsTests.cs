using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Export;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ExportOptionsTests
{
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
            Assert.Equal("960", view.WidthField.Text);
            Assert.Equal("540", view.HeightField.Text);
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
