using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetIconTests
{
    [AvaloniaFact]
    public async Task RebindingAnImageIconCancelsTheBackgroundLoadAndDisplaysTheNewImage()
    {
        var started = new TaskCompletionSource<(bool OnUiThread, CancellationToken Token)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var icon = new WorkbenchIcon
        {
            Kind = WorkbenchIcon.ImageKey("first.png", null, (_, token) =>
            {
                started.SetResult((Dispatcher.UIThread.CheckAccess(), token));
                return delayed.Task;
            })
        };
        var window = new Window { Width = 48, Height = 48, Content = icon };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            window.Show();
            _ = Center();
            var first = await started.Task.WaitAsync(timeout.Token);
            Assert.False(first.OnUiThread);
            icon.Kind = WorkbenchIcon.ImageKey("second.png", null, (_, _) => Task.FromResult(Png(SKColors.Teal)));
            Assert.True(first.Token.IsCancellationRequested);
            delayed.SetResult(Png(SKColors.Orange));
            while (Center() != SKColors.Teal)
            {
                await Task.Delay(10, timeout.Token);
            }
            icon.Kind = "File";
            Assert.NotEqual(SKColors.Teal, Center());
        }
        finally
        {
            delayed.TrySetCanceled();
            window.Close();
        }

        static byte[] Png(SKColor color)
        {
            using var bitmap = new SKBitmap(16, 16);
            bitmap.Erase(color);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }

        SKColor Center()
        {
            using var capture = window.CaptureRenderedFrame();
            using var stream = new MemoryStream();
            capture!.Save(stream, PngBitmapEncoderOptions.Default);
            using var pixels = SKBitmap.Decode(stream.ToArray());
            return pixels.GetPixel(pixels.Width / 2, pixels.Height / 2);
        }
    }

    [AvaloniaFact]
    public void FileTypesHaveDistinctGlyphsRegardlessOfTimelineOutput()
    {
        Assert.Equal(WorkbenchIcon.PathData("Volume"), WorkbenchIcon.PathData("Audio"));
        Assert.NotEqual(WorkbenchIcon.PathData("Waveform"), WorkbenchIcon.PathData("Audio"));

        var rows = new List<AssetTreeRow>();
        foreach (var kind in Enum.GetValues<GraphKind>())
        {
            var graph = new AssetTreeRow(Guid.NewGuid(), "Graph", null) { Graph = true, Kind = kind };
            var effect = new AssetTreeRow(Guid.NewGuid(), "Effect", null) { Graph = true, Kind = kind, IsEffectGraph = true };
            Assert.Equal(graph.Icon, effect.Icon);
            rows.Add(graph);
        }
        foreach (var kind in new[] { "Shader", "Code", "Draw" })
        {
            rows.Add(new(Guid.NewGuid(), "Script", null) { ScriptKind = kind });
        }
        foreach (var extension in new[] { ".nvmat", ".nvstyle", ".ttf", ".hlsli", ".unknown" })
        {
            rows.Add(new(Guid.NewGuid(), "Asset" + extension, null));
        }
        var shapes = rows.Select(row => WorkbenchIcon.PathData(row.Icon)).ToArray();
        Assert.Equal(rows.Count, shapes.Distinct().Count());
    }

    [AvaloniaFact]
    public void MediaKeepTheirTypeColorsAcrossLayoutsSelectionAndPicker()
    {
        var tree = new AssetTreeView();
        var media = Enum.GetValues<AssetKind>().Select(kind =>
            new ProjectAsset(Guid.NewGuid(), kind, $"Assets/{kind}")).ToArray();
        tree.Model.SetContext(ProjectDocument.CreateDefault("Media") with { Assets = media }, null);
        var rows = media.Select(asset => tree.Model.Find(asset.Id)!).ToArray();
        var window = new Window { Width = 500, Height = 500, Content = tree };
        var choices = rows.Select((row, i) => new AssetChoice(i, row.Id, row.Name, "", row.Icon)).ToArray();
        var picker = new AssetSelectionWindow(new(choices, 0));
        try
        {
            window.Show();
            var colors = rows.Select(TreeColor).ToArray();
            Assert.Equal(rows.Length, colors.Distinct().Count());
            tree.Model.TwoColumns = true;
            tree.Model.ThumbnailSize = 32;
            tree.Model.Selected = rows[0];
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(colors, rows.Select(TreeColor));

            var filters = Assert.IsType<MenuFlyout>(tree.FilterButton.Flyout);
            foreach (var row in rows)
            {
                var item = Assert.Single(filters.Items.OfType<MenuItem>(),
                    option => option.Icon is WorkbenchIcon icon && icon.Kind == row.Icon);
                item.Command!.Execute(null);
                Assert.Same(row, Assert.Single(tree.Model.Visible));
            }

            picker.Show();
            for (var i = 0; i < rows.Length; i++)
            {
                picker.Options.SelectedIndex = i;
                Dispatcher.UIThread.RunJobs();
                picker.UpdateLayout();
                var icons = picker.GetVisualDescendants().OfType<WorkbenchIcon>()
                    .Where(icon => icon.Kind == rows[i].Icon && icon.IsEffectivelyVisible).ToArray();
                Assert.Equal(2, icons.Length);
                Assert.All(icons, icon => Assert.Equal(colors[i], ColorOf(icon)));
            }
        }
        finally
        {
            picker.Close();
            window.Close();
        }

        Color TreeColor(AssetTreeRow row)
        {
            var icons = tree.Tree.ContainerFromItem(row)!.GetVisualDescendants().OfType<WorkbenchIcon>();
            return ColorOf(Assert.Single(icons, icon => icon.Kind == row.Icon && icon.IsEffectivelyVisible));
        }

        static Color ColorOf(WorkbenchIcon icon) => Assert.IsAssignableFrom<ISolidColorBrush>(icon.Foreground).Color;
    }
}
