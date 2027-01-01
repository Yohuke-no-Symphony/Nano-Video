using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MediaSettingsTests
{
    [Fact]
    public void MixedSelectionPreservesUneditedSettings()
    {
        var first = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/one.png");
        var second = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/two.png")
        {
            ImportSettings = new() { Filter = ImageFilter.Nearest, MaxImageSize = 64 }
        };
        var doc = ProjectDocument.CreateDefault("Images") with { Assets = [first, second] };
        var draft = new MediaSettingsDraft(doc.Assets);
        Assert.Null(draft.Common(s => s.Filter));
        draft.Set("Alpha", value => value with { Alpha = ImageAlpha.Opaque });
        var actual = draft.Apply(doc);
        Assert.All(actual.Assets, asset => Assert.Equal(ImageAlpha.Opaque, asset.ImportSettings?.Alpha));
        Assert.Equal(64, actual.Assets[1].ImportSettings!.MaxImageSize);
        Assert.Equal(ImageFilter.Nearest, actual.Assets[1].ImportSettings!.Filter);
        Assert.Null(first.ImportSettings);
    }

    [AvaloniaFact]
    public async Task AudioInspectorAppliesOnlyValidDraftsAndRevertsWithoutMutatingSource()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("nv-media-settings-");
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var path = Path.Combine(root.FullName, "stereo.wav");
        SourceTestAudio.Write(path, 48000, _ => (8192, -4096));
        var file = AssetCatalog.Import(ProjectCreationService.Create(root.FullName,
            ProjectDocument.CreateDefault("Media")), path);
        var asset = Assert.Single(file.Document.Assets);
        try
        {
            window.Show();
            studio.Attach(file);
            await host.Tasks.DrainAsync(token);
            window.ShowPanel(WorkbenchPanel.Assets);
            window.ShowPanel(WorkbenchPanel.Properties);
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var tree = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            tree.SelectResource(asset.Id);
            Dispatcher.UIThread.RunJobs();
            T Get<T>(string name) where T : Control =>
                inspector.GetVisualDescendants().OfType<T>().Single(item => item.Name == name);
            Get<TextBox>("MediaGainDb").Text = "NaN";
            Assert.False(Get<Button>("MediaApply").IsEnabled);
            Get<TextBox>("MediaGainDb").Text = "-6";
            Assert.True(Get<Button>("MediaApply").IsEnabled);
            Assert.Null(studio.Document.Assets.Single().ImportSettings);
            Get<Button>("MediaRevert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("0", Get<TextBox>("MediaGainDb").Text);
            Get<TextBox>("MediaGainDb").Text = "-3";
            Get<Button>("MediaApply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await host.Tasks.DrainAsync(token);
            Assert.Equal(-3, studio.Document.Assets.Single().ImportSettings!.GainDb);
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(AssetCatalog.Resolve(file, asset)));
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            await host.Tasks.DrainAsync(token);
            root.Delete(true);
        }
    }
}
