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
    [AvaloniaFact]
    public async Task EditSelectionLinkStylesAndUndoAMultiClipRevert()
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
            await studio.ResourceCommandAsync("Apply", asset.Id);
            Assert.Equal(asset.Id, Read(first.ClipId).StyleId);
            Format("StyleItalic");
            Assert.Contains("Italic", Read(first.ClipId).Overrides);
            Assert.Single(Read(first.ClipId).Runs);
            editor.InsertLayer(ClipKind.Text);
            var second = editor.Selection;
            await studio.ResourceCommandAsync("Apply", asset.Id);
            Assert.Equal(asset.Id, Read(second.ClipId).StyleId);
            Assert.False(Read(second.ClipId).Italic);
            editor.Select(first, extend: true);
            Assert.Equal(2, editor.SelectedClips.Count);
            Format("StyleItalic", null);
            Assert.True(Read(first.ClipId).Italic);
            Assert.True(Read(second.ClipId).Italic);
            Dispatcher.UIThread.RunJobs();
            using var mixedFrame = window.CaptureRenderedFrame();
            var revert = panel.GetVisualDescendants().OfType<Button>().Single(box => box.Name == "StyleRevertAll");
            Assert.True(revert.IsVisible);
            revert.Command!.Execute(null);
            Assert.Empty(Read(first.ClipId).Overrides);
            Assert.Empty(Read(second.ClipId).Overrides);
            Assert.Single(Read(first.ClipId).Runs);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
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
    public async Task SelectionShowsMixedFieldsWithoutLosingFocusAndCanRestoreOnlyFill()
    {
        var root = Directory.CreateTempSubdirectory("nv-selected-text-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Selection"));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Styles]);
            window.ShowPanel(WorkbenchPanel.Styles);
            editor.InsertLayer(ClipKind.Text);
            var model = new TextSelectionModel(editor);
            model.Edit(layer => TextStyles.Change(layer with { Content = "ABC", FontSize = 48 },
                new() { FontAssetId = DefaultFonts.SerifId, Color = 0xFFFF3366, FontSize = 81, Bold = true },
                ["FontAssetId", "FaceIndex", "Color", "FontSize", "Bold"], 1, 2));
            TextLayer Read() => model.Clips.Single().Clip.Text!;
            T Find<T>(string name) where T : Control =>
                panel.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
            TextBox Value(string label) => panel.GetVisualDescendants().OfType<Grid>()
                .Single(g => AutomationProperties.GetName(g) == UiLanguage.Get(label)).Children.OfType<TextBox>().Single();
            using var frame = window.CaptureRenderedFrame();
            var content = Find<TextBox>("StyleContent");
            var bold = Find<ToggleButton>("StyleBold");
            void Select(int start, int end)
            {
                content.SelectionStart = start;
                content.SelectionEnd = end;
                Dispatcher.UIThread.RunJobs();
                using var capture = window.CaptureRenderedFrame();
                Assert.True(content.IsFocused);
                Assert.Same(content, Find<TextBox>("StyleContent"));
                Assert.Same(bold, Find<ToggleButton>("StyleBold"));
            }
            Assert.True(content.Focus());
            Select(3, 0);
            Assert.Null(bold.IsChecked);
            Assert.Contains(UiLanguage.Get("VectorMixed"), Assert.IsType<string>(ToolTip.GetTip(bold)));
            Assert.Empty(Value("StyleColor").Text!);
            Assert.Empty(Value("ChannelFontSize").Text!);
            Assert.Equal(UiLanguage.Get("VectorMixed"), Find<ComboBox>("StyleProjectFont").PlaceholderText);
            Select(2, 1);
            Assert.True(bold.IsChecked);
            Assert.Equal("NotoSerifSC.ttf", Find<ComboBox>("StyleProjectFont").SelectedItem);
            Assert.Equal("#FFFF3366", Value("StyleColor").Text);
            Assert.Equal("81", Value("ChannelFontSize").Text);
            Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(), button =>
                button.IsEffectivelyVisible && button.Content is WorkbenchIcon { Kind: "Keyframe" });
            Select(2, 3);
            Assert.False(bold.IsChecked);
            Assert.Equal("#FFFFFFFF", Value("StyleColor").Text);
            Assert.Equal("48", Value("ChannelFontSize").Text);
            Select(1, 2);
            var restore = Find<Button>("StyleRestoreColor");
            Assert.Equal(UiLanguage.Format("StyleRestoreField", UiLanguage.Get("StyleColor")), AutomationProperties.GetName(restore));
            Assert.True(restore.Focus());
            Press(window, Key.Enter);
            var restored = TextStyles.At(Read(), 1);
            Assert.Equal(0xFFFFFFFF, restored.Color);
            Assert.True(restored.Bold);
            Assert.Equal(81, restored.FontSize);
            Assert.Equal(DefaultFonts.SerifId, restored.FontAssetId);
            Assert.DoesNotContain("Color", Assert.Single(Read().Runs).Fields);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.Equal(0xFFFF3366, TextStyles.At(Read(), 1).Color);
            Dispatcher.UIThread.RunJobs();
            using var refreshed = window.CaptureRenderedFrame();
            var menu = Assert.IsType<MenuFlyout>(Find<Button>("StyleRestoreMenu").Flyout);
            var restoreWeight = menu.Items.OfType<MenuItem>().Single(item => item.Name == "StyleResetBold");
            Assert.Equal(UiLanguage.Format("StyleRestoreField", UiLanguage.Get("StyleBold")), restoreWeight.Header);
            restoreWeight.Command!.Execute(null);
            Assert.False(TextStyles.At(Read(), 1).Bold);
            Assert.Equal(0xFFFF3366, TextStyles.At(Read(), 1).Color);
            Dispatcher.UIThread.RunJobs();
            Find<Button>("StyleRevertAll").Command!.Execute(null);
            Assert.Empty(Read().Runs);
            Assert.Equal(48, Read().FontSize);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void MissingProjectFontCanBeOverriddenAndRevertedInsideTheSelection()
    {
        var root = Directory.CreateTempSubdirectory("nv-font-recovery-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Missing font"));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Styles]);
            window.ShowPanel(WorkbenchPanel.Styles);
            editor.InsertLayer(ClipKind.Text);
            var model = new TextSelectionModel(editor);
            var font = Guid.NewGuid();
            model.Edit(layer => layer with { Content = "AB", FontAssetId = font, FaceIndex = 3 });
            using var frame = window.CaptureRenderedFrame();
            var content = panel.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "StyleContent");
            Assert.True(content.Focus());
            content.SelectionStart = 0;
            content.SelectionEnd = 1;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var picker = panel.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "StyleProjectFont");
            Assert.Equal(-1, picker.SelectedIndex);
            Assert.Equal(UiLanguage.Get("Missing"), picker.PlaceholderText);
            Assert.Equal(UiLanguage.Get("StyleInheritFont"), picker.Items[0]);
            Assert.DoesNotContain(panel.GetVisualDescendants(), control => control is AutoCompleteBox { Name: "StyleFamily" });
            picker.SelectedItem = "NotoSerifSC.ttf";
            var text = model.Clips.Single().Clip.Text!;
            Assert.Equal(DefaultFonts.SerifId, TextStyles.At(text, 0).FontAssetId);
            Assert.Equal(0, TextStyles.At(text, 0).FaceIndex);
            Assert.Equal(font, TextStyles.At(text, 1).FontAssetId);
            Assert.Equal(3, TextStyles.At(text, 1).FaceIndex);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            panel.GetVisualDescendants().OfType<Button>().Single(box => box.Name == "StyleRestoreFontAssetId")
                .Command!.Execute(null);
            var reverted = model.Clips.Single().Clip.Text!;
            Assert.Empty(reverted.Runs);
            Assert.Equal(font, reverted.FontAssetId);
            Assert.Equal(3, reverted.FaceIndex);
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
