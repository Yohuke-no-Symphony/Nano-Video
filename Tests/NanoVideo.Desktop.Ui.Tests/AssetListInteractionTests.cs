using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetListInteractionTests
{
    [AvaloniaFact]
    public void FileZoomFollowsTheToolbarAndLeavesUnmodifiedWheelEventsAlone()
    {
        var tree = CreatePanel();
        var model = tree.Model;
        model.TwoColumns = true;
        var window = new Window { Width = 330, Height = 540, Content = tree };
        try
        {
            window.Show();
            model.Selected = model.Visible.Single(row => row.Script);
            Render(window);
            var scale = tree.FindControl<Slider>("ThumbnailScale")!;
            var path = tree.FindControl<TextBlock>("SelectionPath")!;
            Assert.True(scale.TranslatePoint(default, window)!.Value.Y < tree.Tree.TranslatePoint(default, window)!.Value.Y);
            Assert.True(scale.Bounds.Width >= 60);
            Assert.Equal(model.PathOf(model.Selected), path.Text);
            Assert.True(path.TranslatePoint(default, window)!.Value.Y >= tree.Tree.TranslatePoint(new(0, tree.Tree.Bounds.Height), window)!.Value.Y);
            var point = tree.Tree.TranslatePoint(new Rect(tree.Tree.Bounds.Size).Center, window)!.Value;
            var size = model.ThumbnailSize;
            window.MouseWheel(point, new(0, -1));
            Assert.Equal(size, model.ThumbnailSize);
            window.MouseWheel(point, new(0, 1), RawInputModifiers.Control);
            Assert.Equal(size + scale.SmallChange, model.ThumbnailSize);
            window.MouseWheel(point, new(0, -1), RawInputModifiers.Meta);
            Assert.Equal(size, model.ThumbnailSize);
            window.MouseWheel(point, new(0, -100), RawInputModifiers.Control);
            Assert.False(model.Thumbnails);
            window.MouseWheel(point, new(0, 100), RawInputModifiers.Meta);
            Assert.Equal(scale.Maximum, model.ThumbnailSize);
            model.TwoColumns = false;
            Render(window);
            Assert.False(scale.IsEffectivelyVisible);
            window.MouseWheel(point, new(0, -1), RawInputModifiers.Control);
            Assert.Equal(scale.Maximum, model.ThumbnailSize);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PingRevealsOffscreenFilesInBothLayoutsWithoutInspectingThem()
    {
        var document = AssetFolders.Create(ProjectDocument.CreateDefault("Ping"), AssetFolders.Root, "Shared");
        var files = Enumerable.Range(0, 100).Select(i =>
            new ProjectResource(Guid.NewGuid(), $"Assets/Shared/Include{i:D3}.hlsli", "")).ToArray();
        var tree = new AssetTreeView();
        tree.Model.SetContext(document with { Resources = files }, null);
        var folder = tree.Model.Find(document.Folders.Single().Id)!;
        var first = tree.Model.Find(files[0].Id)!;
        var last = tree.Model.Find(files[^1].Id)!;
        var inspected = false;
        tree.InspectionRequested += _ => inspected = true;
        var window = new Window { Width = 480, Height = 400, Content = tree };
        try
        {
            window.Show();
            foreach (var twoColumns in new[] { false, true })
            {
                tree.Model.TwoColumns = twoColumns;
                tree.Model.Navigate(AssetFolders.Root);
                tree.Model.Toggle(folder);
                Render(window);
                Assert.DoesNotContain(last, tree.Model.Visible);
                tree.Ping(last);
                Render(window);
                Assert.True(folder.Expanded);
                Assert.True(last.IsPinged);
                AssertVisible(last);
                tree.Ping(first);
                Render(window);
                Assert.False(last.IsPinged);
                Assert.True(first.IsPinged);
                AssertVisible(first);
                Assert.Null(tree.Model.Selected);
                Assert.False(inspected);
            }
        }
        finally
        {
            window.Close();
        }
        Assert.False(first.IsPinged);

        void AssertVisible(AssetTreeRow target)
        {
            var item = Assert.IsType<ListBoxItem>(tree.Tree.ContainerFromItem(target));
            var highlight = Assert.Single(item.GetVisualDescendants().OfType<Border>(),
                border => border.Classes.Contains("assetPing") && border.IsEffectivelyVisible);
            Assert.False(highlight.IsHitTestVisible);
            Assert.True(highlight.BorderThickness.Left >= 2);
            Assert.True(highlight.Bounds.Width >= item.Bounds.Width - 16);
            var center = item.TranslatePoint(new Rect(item.Bounds.Size).Center, tree.Tree)!.Value;
            Assert.InRange(center.Y, 0, tree.Tree.Bounds.Height);
        }
    }

    [AvaloniaFact]
    public void CreationMenusUseDistinctGlyphsAndOnlyOfferGraphTemplates()
    {
        var initial = UiLanguage.Current;
        var tree = CreatePanel();
        var window = new Window { Content = tree };
        try
        {
            window.Show();
            foreach (var language in UiLanguage.Packs)
            {
                UiLanguage.Use(language.LanguageID);
                var toolbar = Assert.IsType<MenuFlyout>(tree.CreateButton.Flyout);
                var context = Assert.Single(tree.CreateContextMenu().Items.OfType<MenuItem>(),
                    item => Equals(item.Header, UiLanguage.Get("ProjectCreate")));
                var items = Descendants(toolbar.Items).ToArray();
                Assert.Equal(items.Select(i => i.Header), Descendants(context.Items).Select(i => i.Header));
                var shapes = items.Select(i => WorkbenchIcon.PathData(Assert.IsType<WorkbenchIcon>(i.Icon).Kind)).ToArray();
                Assert.Equal(shapes.Length, shapes.Distinct().Count());
                Assert.DoesNotContain(items, i => Equals(i.Header, UiLanguage.Get("CreateGraph")) ||
                    Equals(i.Header, UiLanguage.Get("ShaderSubgraph")));
                Assert.Contains(items, i => Equals(i.Header, UiLanguage.Get("NewFilter")));
                Assert.Contains(items, i => Equals(i.Header, UiLanguage.Get("ComponentShaderGraph")));
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(initial);
        }

        static IEnumerable<MenuItem> Descendants(ItemCollection items) =>
            items.OfType<MenuItem>().SelectMany(item => Descendants(item.Items).Prepend(item));
    }

    [AvaloniaFact]
    public void AudioAssetsShowTheirDetailsAndUseTheSameForegroundInBothLayouts()
    {
        var tree = new AssetTreeView();
        var path = typeof(AssetListInteractionTests).Assembly.Location;
        var first = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, path);
        var second = first with { Id = Guid.NewGuid() };
        var document = ProjectDocument.CreateDefault("Audio") with { Assets = [first, second] };
        var window = new Window { Width = 580, Height = 480, Content = tree };
        try
        {
            window.Show();
            foreach (var twoColumns in new[] { false, true })
            {
                tree.Model.TwoColumns = twoColumns;
                tree.Model.SetContext(document, null);
                tree.Model.Search = "t:Audio";
                Render(window);
                var audio = tree.Model.Visible.Where(row => row.Asset is not null).ToArray();
                Assert.Equal(2, audio.Length);
                Assert.All(audio, row => Assert.Equal($"{UiLanguage.Get("AssetAudio")}\n{path}", row.Summary));
                var cells = audio.Select(row => tree.Tree.ContainerFromItem(row)!.GetVisualDescendants().ToArray()).ToArray();
                Assert.Single(cells.Select(cell => cell.OfType<TextBlock>().Single(text => text.IsEffectivelyVisible).Foreground).Distinct());
                Assert.Single(cells.Select(cell => cell.OfType<WorkbenchIcon>().Single(icon => icon.Kind == "Audio").Foreground).Distinct());
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ActiveInspectionWaitsForReleaseAndIgnoresRefreshAndFocus()
    {
        var tree = CreatePanel();
        tree.Model.TwoColumns = true;
        var inspected = new List<Guid[]>();
        tree.InspectionRequested += rows => inspected.Add(rows.Select(row => row.Id).ToArray());
        var window = new Window { Width = 480, Height = 540, Content = tree };
        try
        {
            window.Show();
            var row = tree.Model.Visible.Single(entry => entry.Script);
            tree.Model.Selected = row;
            tree.Tree.Focus();
            Render(window);
            var cell = Assert.IsType<ListBoxItem>(tree.Tree.ContainerFromItem(row));
            var point = cell.TranslatePoint(new Rect(cell.Bounds.Size).Center, window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            Assert.Empty(inspected);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal([row.Id], Assert.Single(inspected));
            tree.Model.ThumbnailSize = 54;
            tree.Filter.Focus();
            Render(window);
            Assert.Single(inspected);
            tree.Filter.Text = ".nvmat";
            Render(window);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Render(window);
            var material = Assert.Single(tree.Model.Visible);
            Assert.Equal([material.Id], inspected.Last());
            tree.SelectResource(row.Id);
            Assert.Equal([row.Id], inspected.Last());
            tree.Tree.Focus();
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Render(window);
            Assert.Equal([tree.Model.Selected!.Id], inspected.Last());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void NormalRowsShowOnlyTheFileNameInBothLayoutsAndDetailsFollowSelection()
    {
        var tree = CreatePanel();
        var model = tree.Model;
        var window = new Window { Width = 275, Height = 570, Content = tree };
        try
        {
            window.Show();
            foreach (var twoColumns in new[] { false, true })
            {
                model.TwoColumns = twoColumns;
                model.ThumbnailSize = 32;
                var folder = model.Find(AssetFolders.Root)!;
                model.Selected = twoColumns ? null : folder;
                Render(window);
                if (!twoColumns)
                {
                    VerifyRow(folder);
                }
                var summary = tree.FindControl<TextBlock>("SelectionSummary")!;
                Assert.Equal(UiLanguage.Format("AssetItems", folder.Count), summary.Text);
                var timeline = model.Visible.Single(row => row.ActiveTimeline);
                VerifyRow(timeline);
                Assert.Equal(timeline.Name + ".nvtimeline", timeline.DisplayName);
                model.ShowFileExtensions = false;
                Render(window);
                VerifyRow(timeline);
                Assert.Equal(timeline.Name, timeline.DisplayName);
                model.ShowFileExtensions = true;
                model.Selected = timeline;
                Assert.False(model.CanRemove);
                var shader = model.Visible.Single(row => row.Script);
                VerifyRow(shader);
                model.Selected = shader;
                Render(window);
                Assert.Equal(UiLanguage.Format("ProjectReferenceCount", 1), summary.Text);
                Assert.Contains(summary.Text!, shader.Tooltip);
                Assert.False(model.CanRemove);
                var missing = model.Visible.Single(row => row.Missing);
                var warning = Assert.Single(Icons(missing), icon => icon.Kind == "Warning");
                Assert.True(warning.IsEffectivelyVisible);
            }
        }
        finally
        {
            window.Close();
        }

        IEnumerable<WorkbenchIcon> Icons(AssetTreeRow row) =>
            tree.Tree.ContainerFromItem(row)!.GetVisualDescendants().OfType<WorkbenchIcon>();

        void VerifyRow(AssetTreeRow row)
        {
            var container = Assert.IsType<ListBoxItem>(tree.Tree.ContainerFromItem(row));
            var title = Assert.Single(container.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible);
            Assert.Equal(row.DisplayName, title.Text);
            Assert.DoesNotContain(Icons(row), icon => icon.IsEffectivelyVisible && icon.Kind == "Check");
        }
    }

    [AvaloniaFact]
    public void SearchingExtensionsAndFollowingReferencesKeepsTheFileInFocus()
    {
        var tree = CreatePanel();
        var model = tree.Model;
        model.TwoColumns = true;
        var window = new Window { Width = 320, Height = 460, Content = tree };
        try
        {
            window.Show();
            tree.Filter.Text = ".NVTIMELINE";
            Assert.True(Assert.Single(model.Visible).ActiveTimeline);
            tree.Filter.Text = ".hlsL";
            model.Selected = Assert.Single(model.Visible);
            Render(window);
            var menu = tree.CreateContextMenu().Items.OfType<MenuItem>().ToArray();
            var references = Assert.Single(menu, item => Equals(item.Header, UiLanguage.Format("ProjectReferences", 1)));
            Assert.Empty(references.Items);
            (Guid Id, bool References) request = default;
            tree.DependenciesRequested += (id, incoming) => request = (id, incoming);
            references.Command!.Execute(null);
            Assert.Equal((model.Selected!.Id, true), request);
            Assert.Equal(".hlsL", model.Search);
            tree.FollowReference(Assert.Single(model.Selected.ReferencedBy).Id);
            Render(window);
            Assert.Null(model.Search);
            Assert.Equal("Glow.nvmat", model.Selected!.Name);
            Assert.True(tree.Tree.IsKeyboardFocusWithin);
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Assert.True(tree.Filter.IsFocused);
            tree.Filter.Text = "Glow";
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(model.Searching);
            Assert.True(tree.Tree.IsKeyboardFocusWithin);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void BatchCommandsDistinguishInternalAndExternalReferencesAndMissingFiles()
    {
        var tree = CreatePanel();
        var shader = tree.Model.Visible.Single(row => row.Script);
        var material = tree.Model.Visible.Single(row => row.Type == "Material");
        var missing = tree.Model.Visible.Single(row => row.Missing);
        tree.Model.Selected = shader;
        Assert.False(Action("ProjectDelete").IsEnabled);
        tree.Tree.SelectedItems!.Add(missing);
        Assert.False(Action("ProjectDelete").IsEnabled);
        Assert.False(Action("ProjectDuplicate").IsEnabled);
        tree.Tree.SelectedItems!.Remove(missing);
        tree.Tree.SelectedItems!.Add(material);
        Assert.True(Action("ProjectDelete").IsEnabled);
        Assert.True(Action("ProjectDuplicate").IsEnabled);
        Assert.DoesNotContain(tree.CreateContextMenu().Items.OfType<MenuItem>(),
            item => Equals(item.Header, UiLanguage.Get("ProjectCreateMaterial")));

        MenuItem Action(string key) => Assert.Single(tree.CreateContextMenu().Items.OfType<MenuItem>(),
            item => Equals(item.Header, UiLanguage.Get(key)));
    }

    private static AssetTreeView CreatePanel()
    {
        var shader = Guid.NewGuid();
        var material = Guid.NewGuid();
        var document = ProjectDocument.CreateDefault("Night") with
        {
            Scripts = [new(shader, "Shader", "Glow", HlslTemplates.FILTER, []) { Path = "Assets/Glow.hlsl" }],
            Resources = [new(material, "Assets/Glow.nvmat", JsonSerializer.Serialize(new MaterialAsset(material, shader)))],
            Assets = [new(Guid.NewGuid(), AssetKind.Image, "Assets/Offline.png")]
        };
        var file = TimelineFiles.Prepare(new(Path.GetFullPath("Night.nvproj"), document));
        var view = new AssetTreeView();
        view.Model.SetContext(file.Document, null);
        return view;
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var capture = window.CaptureRenderedFrame();
        Assert.NotNull(capture);
    }
}
