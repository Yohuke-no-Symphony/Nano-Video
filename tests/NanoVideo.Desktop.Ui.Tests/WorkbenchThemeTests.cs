using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WorkbenchThemeTests
{
    [AvaloniaFact]
    public void PreviewUpdatesOtherWindowsAndCustomDrawingButClosingKeepsOnlySavedChanges()
    {
        var directory = Directory.CreateTempSubdirectory("nv-theme-");
        var host = new StudioHost(directory.FullName);
        var window = new Window();
        var settings = new PreferencesWindow(host, mcpService: new TestMcpSettingsService());
        var view = settings.ThemeView;
        try
        {
            window.Show();
            settings.Show(window);
            settings.Pages.SelectedItem = settings.ThemeTab;
            settings.UpdateLayout();
            Assert.True(view.ModeSelector.IsEffectivelyVisible && view.ModeSelector.Bounds.Width > 0);
            Assert.Equal(7, view.SearchFields.Where(row => row.Section is not null).Select(row => row.Section).Distinct().Count());
            AssertColor("#73D8C1", new WorkbenchPalette(window).Accent);
            Edit(view, "Accent", "#DA58B4");
            Edit(view, "Background", "#012345");
            Edit(view, "Error", "#BB5341");
            Edit(view, "ClipVideo", "#445533");
            Edit(view, "CurveY", "#338899");
            Edit(view, "Keyword", "#AABBCC");
            Edit(view, "PortAudio", "#EF8A02");
            AssertColor("#DA58B4", new WorkbenchPalette(window).Accent);
            AssertColor("#012345", window.Background);
            AssertColor("#BB5341", CodeUi.Error);
            AssertColor("#445533", TimelineDrawing.Fill(ClipKind.Video));
            AssertColor("#338899", TimelinePaint.VectorY.Brush);
            AssertColor("#AABBCC", CodeColorizer.Keyword);
            AssertColor("#EF8A02", GraphCanvas.Tint("Audio"));

            var path = Path.Combine(directory.FullName, "settings.json");
            Assert.False(File.Exists(path));
            host.Configure(host.Settings with { ShowFileExtensions = true });
            Assert.Empty(JsonFile.Read<UserSettings>(path).Theme.Dark);
            view.ModeSelector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
            AssertColor("#006F62", new WorkbenchPalette(window).Accent);
            Edit(view, "Accent", "#125786");
            AssertColor("#125786", new WorkbenchPalette(window).Accent);
            view.PaletteSelector.SelectedIndex = 0;
            Assert.Equal("#DA58B4", Field(view, "Accent").Text);
            Assert.True(view.PalettePreview.IsVisible);
            Assert.Equal(ThemeVariant.Dark, view.PalettePreview.ActualThemeVariant);
            AssertColor("#DA58B4", new WorkbenchPalette(view.PalettePreview).Accent);
            AssertColor("#125786", new WorkbenchPalette(window).Accent);
            settings.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            AssertColor("#73D8C1", new WorkbenchPalette(window).Accent);
            AssertColor("#354E63", TimelineDrawing.Fill(ClipKind.Video));
            Assert.True(host.Settings.ShowFileExtensions);
            Assert.Empty(host.Settings.Theme.Light);
        }
        finally
        {
            settings.Close();
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void ApplyPersistsBothPalettesAndSystemModeWhileResetAndValidationStayScoped()
    {
        var directory = Directory.CreateTempSubdirectory("nv-theme-");
        var host = new StudioHost(directory.FullName);
        var settings = new PreferencesWindow(host, mcpService: new TestMcpSettingsService());
        var view = settings.ThemeView;
        try
        {
            settings.Show();
            settings.Pages.SelectedItem = settings.ThemeTab;
            settings.UpdateLayout();
            Edit(view, "Accent", "#639856");
            Edit(view, "WaveLeft", "#654321");
            view.ModeSelector.SelectedIndex = 1;
            Edit(view, "Accent", "#372A6A");
            Edit(view, "WaveLeft", "#bad-value");
            view.PaletteSelector.SelectedIndex = 0;
            Assert.Throws<InvalidDataException>(() => view.Build(host.Settings));
            Assert.Equal(1, view.PaletteSelector.SelectedIndex);
            Assert.Equal("#bad-value", Field(view, "WaveLeft").Text);
            var rows = Assert.IsType<StackPanel>(view.GroupTarget("Theme.Group.Audio"));
            var header = Assert.IsType<Grid>(rows.Children[0]);
            Assert.Single(header.Children.OfType<Button>()).RaiseEvent(new(Button.ClickEvent));
            Assert.Equal("#0A7864", Field(view, "WaveLeft").Text);
            view.ModeSelector.SelectedIndex = 2;
            Assert.Equal(ThemeVariant.Default, Avalonia.Application.Current!.RequestedThemeVariant);
            var blocker = directory.CreateSubdirectory("settings.json");
            settings.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            Assert.True(settings.IsVisible);
            Assert.NotEmpty(Assert.IsType<PreferencesViewModel>(settings.DataContext).Error);
            Assert.Empty(host.Settings.Theme.Light);
            Assert.Equal("#372A6A", view.Build(host.Settings).Theme.Light["Accent"]);
            blocker.Delete();
            settings.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            Assert.False(settings.IsVisible);
            var saved = new StudioHost(directory.FullName).Settings.Theme;
            Assert.Equal("System", saved.Mode);
            Assert.Equal("#639856", saved.Dark["Accent"]);
            Assert.Equal("#654321", saved.Dark["WaveLeft"]);
            Assert.Equal("#372A6A", saved.Light["Accent"]);
            Assert.False(saved.Light.ContainsKey("WaveLeft"));
        }
        finally
        {
            settings.Close();
            host.Configure(host.Settings with { Theme = new() });
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void SpectrumRecolorsCachedTilesAndRestoresClassicPalette()
    {
        var directory = Directory.CreateTempSubdirectory("nv-theme-");
        var host = new StudioHost(directory.FullName);
        var view = new ThemeSettingsView();
        view.Initialize(host);
        try
        {
            var key = TimelineTileKey.At(0, 512, true);
            using var tile = new TimelineAudioTile(key, key.Length);
            var original = WorkbenchTheme.Spectrum;
            tile.Colorize(original);
            Assert.Equal(0xFF101526u, Pixel());
            var presets = Assert.IsType<ComboBox>(view.SearchFields.Single(row => row.Key == "Theme.Spectrum").Target);
            presets.SelectedIndex = 3;
            Assert.Equal(0xFF000000u, Pixel());
            Edit(view, "SpectrumLow", "#124477");
            Assert.Equal(4, presets.SelectedIndex);
            Assert.Equal(0xFF124477u, Pixel());
            Assert.Equal(0xFF101526u, original[0]);
            presets.SelectedIndex = 0;
            Assert.Equal(0xFF101526u, Pixel());

            uint Pixel()
            {
                using var bitmap = new RenderTargetBitmap(new PixelSize(50, 50));
                using (var context = bitmap.CreateDrawingContext())
                {
                    tile.DrawSpectrum(context, new Rect(0, 0, 50, 50), 0, 50);
                }
                using var image = new MemoryStream();
                bitmap.Save(image, PngBitmapEncoderOptions.Default);
                using var data = SKBitmap.Decode(image.ToArray());
                return (uint)data.GetPixel(25, 25);
            }
        }
        finally
        {
            view.Dispose();
            directory.Delete(true);
        }
    }

    private static TextBox Field(ThemeSettingsView view, string key) =>
        Assert.IsType<TextBox>(view.SearchFields.Single(row => row.Key == "Theme.Color." + key).Target);

    private static void Edit(ThemeSettingsView view, string key, string value) => Field(view, key).Text = value;

    private static void AssertColor(string expected, IBrush? brush) =>
        Assert.Equal(Color.Parse(expected), Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color);
}
