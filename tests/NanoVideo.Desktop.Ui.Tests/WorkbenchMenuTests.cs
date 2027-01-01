using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using Popup = Avalonia.Controls.Primitives.Popup;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WorkbenchMenuTests
{
    [AvaloniaFact]
    public void NodePaletteAndInlineOperationsResolveTheirIcons()
    {
        var entries = NodePaletteEntry.Root.Search("").ToArray();
        foreach (var entry in entries)
        {
            Assert.True(WorkbenchIcon.GeometryFor(entry.Icon).Bounds.Width > 0);
            if (entry.Operation is not null)
            {
                Assert.Equal(entry.Operation, entry.Icon);
            }
        }
    }

    [AvaloniaFact]
    public void AssetContextMenuAndScriptSubmenuShareThemeAndIcons()
    {
        var view = new AssetTreeView();
        view.Model.SetContext(ProjectDocument.CreateDefault("Menus"), null);
        view.Model.Selected = view.Model.Visible.Single(row => row.Id == AssetFolders.Root);
        var window = new Window { Content = view };
        var menu = view.CreateContextMenu();
        try
        {
            window.Show();
            menu.Open(view);
            Dispatcher.UIThread.RunJobs();
            AssertSurface(Assert.Single(menu.GetVisualChildren().OfType<Border>()));
            var create = menu.Items.OfType<MenuItem>().Single(item => item.HasSubMenu);
            create.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            var popup = Assert.Single(create.GetTemplateDescendants().OfType<Popup>());
            AssertSurface(Assert.IsType<Border>(popup.Child));
            AssertIcons(menu.Items);
            var scripts = create.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("ProjectScript")));
            Assert.Equal(["ScriptNode", "Draw", "Component", "EditorTool", "PlainClass", "PackageVariantClosed", "Link"], scripts.Items.OfType<MenuItem>()
                .Select(item => Assert.IsType<WorkbenchIcon>(item.Icon).Kind));
        }
        finally
        {
            menu.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TimelineMenusHaveIconsAndKeyboardHighlight()
    {
        var editor = new PlaybackViewModel().Editor;
        var anchor = new Button();
        var window = new Window { Content = anchor };
        try
        {
            window.Show();
            foreach (var menu in new[] { TimelinePanel.TrackMenu(editor, null), TimelinePanel.MarkerMenu(editor, () => 0) })
            {
                menu.ShowAt(anchor);
                Dispatcher.UIThread.RunJobs();
                AssertIcons(menu.Items);
                var first = menu.Items.OfType<MenuItem>().First();
                var presenter = first.GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single();
                AssertSurface(presenter.GetTemplateDescendants().OfType<Border>().Single(b => b.Name == "LayoutRoot"));
                Assert.True(first.Focus(NavigationMethod.Directional));
                Assert.True(first.IsSelected);
                var row = first.GetTemplateDescendants().OfType<Border>().Single(b => b.Name == "PART_LayoutRoot");
                Assert.Equal(new CornerRadius(4), row.CornerRadius);
                Assert.Equal(first.FindResource(first.ActualThemeVariant, "WorkbenchSelection"), row.Background);
                var next = menu.Items.OfType<MenuItem>().ElementAt(1);
                var popup = TopLevel.GetTopLevel(next)!;
                var center = next.TranslatePoint(new Rect(next.Bounds.Size).Center, popup)!.Value;
                popup.MouseMove(center);
                var hover = next.GetTemplateDescendants().OfType<Border>().Single(b => b.Name == "PART_LayoutRoot");
                Assert.Equal(next.FindResource(next.ActualThemeVariant, "WorkbenchSelection"), hover.Background);
                menu.Hide();
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TextAndDockMenusKeepTheirCommandsAndIconsAcrossLanguages()
    {
        var input = new TextBox { Text = "Movable", IsReadOnly = true };
        var window = App.CreateMainWindow();
        window.SetPanel(WorkbenchPanel.Assets, input);
        var original = UiLanguage.Current;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var tab = window.GetVisualDescendants().OfType<ToolTabStripItem>().First(t => t.IsEffectivelyVisible);
            var chrome = window.GetVisualDescendants().OfType<ToolChromeControl>().First(c => c.IsEffectivelyVisible);
            var context = Assert.IsType<ContextMenu>(tab.TabContextMenu);
            var dock = Assert.IsType<MenuFlyout>(chrome.ToolFlyout);
            var text = Assert.IsType<MenuFlyout>(input.ContextFlyout);
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                context.Open();
                Dispatcher.UIThread.RunJobs();
                AssertIcons(context.Items);
                context.Close();
                dock.ShowAt(chrome);
                Dispatcher.UIThread.RunJobs();
                AssertIcons(dock.Items);
                dock.Hide();
                input.SelectAll();
                text.ShowAt(input);
                Dispatcher.UIThread.RunJobs();
                var items = text.Items.OfType<MenuItem>().ToArray();
                Assert.Equal([TextBox.CutGesture, TextBox.CopyGesture, TextBox.PasteGesture], items.Select(i => i.InputGesture));
                Assert.Equal(["Split", "Copy", "Paste"], items.Select(i => Assert.IsType<WorkbenchIcon>(i.Icon).Kind));
                Assert.All(items, item => Assert.NotNull(item.Command));
                Assert.False(items[0].IsEffectivelyEnabled);
                Assert.True(items[1].IsEffectivelyEnabled);
                text.Hide();
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void ClipMenuKeepsTheCutTargetAndDisablesEditingWhenLocked()
    {
        var model = new PlaybackViewModel();
        var board = new TimelineBoard(model.Editor);
        var left = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 0, 5);
        var right = new Clip(Guid.NewGuid(), "B", ClipKind.Image, 5, 5);
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [left, right], Locked = true };
        var document = ProjectDocument.CreateDefault("Menus") with { Sequence = new() { Tracks = [track] } };
        model.Configure(document, 10);
        model.Editor.Show(document);
        var window = new Window { Width = 900, Height = 200, Content = board };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var row = model.Editor.Rows.First();
            var trackMenu = board.CreateContextMenu(row, null, 0);
            AssertIcons(trackMenu.Items);
            var unlock = trackMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, UiLanguage.Get("SequenceUnlock")));
            Assert.True(unlock.IsEnabled);
            var menu = board.CreateContextMenu(row, right, 5);
            menu.ShowAt(board);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(right.Id, model.Editor.Selection.ClipId);
            AssertIcons(menu.Items);
            var items = menu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(UiLanguage.Get("SequenceDeleteClip"), items[^1].Header);
            Assert.True(items[0].IsEffectivelyEnabled);
            Assert.All(items.Skip(1), item => Assert.False(item.IsEffectivelyEnabled));
            Assert.True(items[^1].Opacity < items[0].Opacity);
            Assert.Equal(TransitionPresets.All.Count, items.Sum(item => item.Items.Count));
            menu.Hide();
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertSurface(Border border)
    {
        Assert.Equal(border.FindResource(border.ActualThemeVariant, "WorkbenchSurface"), border.Background);
        Assert.Equal(border.FindResource(border.ActualThemeVariant, "WorkbenchBorder"), border.BorderBrush);
        Assert.Equal(new CornerRadius(10), border.CornerRadius);
        Assert.Equal(new Thickness(4), border.Padding);
        Assert.Equal(new Thickness(1), border.BorderThickness);
    }

    private static void AssertIcons(ItemCollection items)
    {
        Assert.IsType<MenuItem>(items.First());
        Assert.IsType<MenuItem>(items.Last());
        Assert.DoesNotContain(items.Zip(items.Skip(1)), pair => pair.First is Separator && pair.Second is Separator);
        foreach (var item in items.OfType<MenuItem>())
        {
            var icon = Assert.IsType<WorkbenchIcon>(item.Icon);
            Assert.True(WorkbenchIcon.GeometryFor(icon.Kind).Bounds.Width > 0);
            if (item.HasSubMenu)
            {
                AssertIcons(item.Items);
            }
        }
    }
}
