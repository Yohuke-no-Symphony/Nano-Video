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
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class StylePanelTests
{
    [Fact]
    public void OpenTypeNamesIncludeLocalizedFamiliesAndIgnoreInvalidOffsetsAndSubfamilies()
    {
        byte[] nameTable =
        [
            0, 0, 0, 4, 0, 54,
            0, 3, 0, 1, 4, 9, 0, 1, 0, 6, 0, 0,
            0, 3, 0, 1, 8, 4, 0, 16, 0, 4, 0, 6,
            0, 0, 0, 4, 0, 0, 0, 2, 0, 8, 0, 10,
            0, 0, 0, 4, 0, 0, 0, 21, 0, 4, 255, 255,
            .. System.Text.Encoding.BigEndianUnicode.GetBytes("Sky天空Bold")
        ];
        Assert.Equal(["Sky", "天空"], FontFamilyIndex.Decode(nameTable));
        Assert.Empty(FontFamilyIndex.Decode(nameTable[..12]));
    }

    [AvaloniaFact]
    public async Task EditSelectionLinkCopyAndUndoAMultiClipChange()
    {
        var root = Directory.CreateTempSubdirectory("nv-styles-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Styles"));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Styles]);
            window.ShowPanel(WorkbenchPanel.Styles);
            TextLayer Read(Guid? id) => studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id).Text!;
            void Format(string name, bool? state = false)
            {
                using var capture = window.CaptureRenderedFrame();
                var button = panel.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == name);
                Assert.Equal(state, button.IsChecked);
                Assert.Equal(UiLanguage.Get(name), AutomationProperties.GetName(button));
                Assert.True(button.Focus(NavigationMethod.Tab));
                Press(window, Key.Space);
            }

            editor.InsertLayer(ClipKind.Text);
            var first = editor.Selection;
            editor.ChangeText(first.ClipId!.Value, "A👩‍💻B");
            using var draw = window.CaptureRenderedFrame();
            var content = panel.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "StyleContent");
            Assert.True(content.Focus());
            content.SelectionStart = 1;
            content.SelectionEnd = 6;
            Format("StyleBold");
            var selection = Read(first.ClipId);
            Assert.False(selection.Bold);
            var run = Assert.Single(selection.Runs);
            Assert.Equal((1, 6), (run.Start, run.End));
            Assert.True(run.Style.Bold);
            Dispatcher.UIThread.RunJobs();
            using var formattedFrame = window.CaptureRenderedFrame();
            var formatted = panel.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "StyleContent");
            var bold = panel.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "StyleBold");
            Assert.True(bold.IsChecked);
            Assert.True(formatted.Focus());
            formatted.SelectionStart = 6;
            formatted.SelectionEnd = 7;
            Assert.False(bold.IsChecked);
            formatted.SelectionStart = 6;
            formatted.SelectionEnd = 1;
            Assert.True(bold.IsChecked);

            editor.Select(default);
            editor.Select(first);
            await studio.ResourceCommandAsync("NewStyle", null);
            var asset = Assert.Single(studio.Document.Resources, r => r.Extension == ".nvstyle");
            await studio.ResourceCommandAsync("Link", asset.Id);
            Assert.Equal(asset.Id, Read(first.ClipId).StyleId);
            Format("StyleItalic");
            Assert.Contains("Italic", Read(first.ClipId).Overrides);
            Assert.Single(Read(first.ClipId).Runs);
            editor.InsertLayer(ClipKind.Text);
            var second = editor.Selection;
            await studio.ResourceCommandAsync("Apply", asset.Id);
            Assert.Null(Read(second.ClipId).StyleId);
            Assert.False(Read(second.ClipId).Italic);
            editor.Select(first, extend: true);
            Assert.Equal(2, editor.SelectedClips.Count);
            Format("StyleItalic", null);
            Assert.True(Read(first.ClipId).Italic);
            Assert.True(Read(second.ClipId).Italic);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.True(Read(first.ClipId).Italic);
            Assert.False(Read(second.ClipId).Italic);
            Assert.Single(Read(first.ClipId).Runs);
            Assert.Equal("A👩‍💻B", Read(first.ClipId).Content);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void FormatAndAnchorControlsStayCompactAndAccessibleWhenChangingLanguage()
    {
        var language = UiLanguage.Current;
        var formats = new TextFormatBar();
        string? changed = null;
        formats.Add("StyleBold", () => true, _ => changed = "Bold");
        formats.Add("StyleItalic", () => false, _ => changed = "Italic");
        formats.Add("StyleUnderline", () => null, _ => changed = "Underline");
        formats.Add("StyleStrike", () => false, _ => changed = "Strike");
        var anchors = new TextAnchorPicker(4, index => changed = index.ToString());
        var window = new Window
        {
            Width = 236, Height = 140,
            Content = new StackPanel
            {
                Margin = new(12), Spacing = 6,
                Children =
                {
                    new InspectorRow(UiLanguage.Resource("StyleFormat"), formats),
                    new InspectorRow(UiLanguage.Resource("ChannelAnchor"), anchors)
                }
            }
        };
        try
        {
            window.Show();
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                var buttons = formats.GetVisualDescendants().OfType<ToggleButton>().ToArray();
                Assert.Equal(4, buttons.Length);
                Assert.All(buttons, button =>
                {
                    Assert.Equal(button.Name, Assert.IsType<WorkbenchIcon>(button.Content).Kind);
                    Assert.Equal(UiLanguage.Get(button.Name!), AutomationProperties.GetName(button));
                    Assert.Contains(UiLanguage.Get(button.Name!), Assert.IsType<string>(ToolTip.GetTip(button)));
                    Assert.Equal(buttons[0].Bounds.Top, button.Bounds.Top);
                    Assert.True(button.Bounds.Width >= 24);
                });
                var points = anchors.GetVisualDescendants().OfType<RadioButton>().ToArray();
                Assert.Equal(9, points.Length);
                Assert.All(points, point =>
                {
                    Assert.Equal(UiLanguage.Get(point.Name!), AutomationProperties.GetName(point));
                    Assert.Equal(UiLanguage.Get(point.Name!), ToolTip.GetTip(point));
                    Assert.Equal(new Size(24, 24), point.Bounds.Size);
                });
                Assert.Single(points, button => button.IsTabStop);
            }
            Assert.True(formats.Formats.Children[0].Focus(NavigationMethod.Tab));
            Press(window, Key.Right);
            Press(window, Key.Space);
            Assert.Equal("Italic", changed);
            var point = anchors.Anchors.Children[8];
            var target = point.TranslatePoint(new(12, 12), window)!.Value;
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
            Assert.Equal("8", changed);
        }
        finally
        {
            window.Close();
            UiLanguage.Use(language);
        }
    }

    [AvaloniaFact]
    public void AnchorKeysAndMixedSelectionRespectBothAxesAndRetainFocus()
    {
        var root = Directory.CreateTempSubdirectory("nv-anchors-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Anchors"));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Styles]);
            window.ShowPanel(WorkbenchPanel.Styles);
            RadioButton[] Anchors()
            {
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                return panel.GetVisualDescendants().OfType<RadioButton>().Where(b => b.Name?.StartsWith("Anchor") == true).ToArray();
            }

            editor.InsertLayer(ClipKind.Text);
            var first = editor.Selection;
            var initial = Anchors();
            Assert.Equal(9, initial.Length);
            var center = Assert.Single(initial, b => b.IsChecked == true);
            Assert.Equal("AnchorMiddleCenter", center.Name);
            Assert.True(center.Focus(NavigationMethod.Tab));
            Press(window, Key.Down);
            var afterDown = Anchors();
            Assert.Equal("AnchorBottomCenter", Assert.Single(afterDown, b => b.IsChecked == true).Name);
            Assert.Equal("AnchorBottomCenter", (window.FocusManager.GetFocusedElement() as Control)?.Name);
            Press(window, Key.Left);
            _ = Anchors();
            Press(window, Key.Left);
            var bottomLeft = Assert.Single(Anchors(), b => b.IsChecked == true);
            Assert.Equal("AnchorBottomLeft", bottomLeft.Name);
            Assert.True(bottomLeft.IsFocused);
            editor.InsertLayer(ClipKind.Text);
            editor.Select(first, extend: true);
            var mixed = Anchors();
            Assert.Equal(2, editor.SelectedClips.Count);
            Assert.All(mixed, b => Assert.False(b.IsChecked));
            var topRight = mixed.Single(b => b.Name == "AnchorTopRight");
            Assert.True(topRight.Focus(NavigationMethod.Tab));
            Press(window, Key.Enter);
            Assert.Equal("AnchorTopRight", Assert.Single(Anchors(), b => b.IsChecked == true).Name);
            Assert.All(studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Where(c => editor.SelectedClips.Contains(c.Id)),
                c => Assert.Equal((ParagraphAlign.Right, 0), (c.Text!.Alignment, c.Text.VerticalAlignment)));
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    private static void Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
    }
}
