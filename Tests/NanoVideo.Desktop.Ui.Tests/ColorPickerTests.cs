using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ColorEditing;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ColorPickerTests
{
    [Fact]
    public void HsvPreservesHueAtBlackAndOnlyArgbExposesOpacity()
    {
        ColorDraft draft = new(Color.Parse("#6A10A3DF"), true);
        draft.Hsv = new(0.5, 120, 1, 0);
        draft.Alpha = "51";
        Assert.Equal(120, draft.Hsv.H);
        draft.Hsv = new(draft.Hsv.A, draft.Hsv.H, draft.Hsv.S, 1);
        Assert.Equal("#3300FF00", draft.Result);
        draft.Red = "256";
        Assert.False(draft.IsValid);
        draft.Restore();
        Assert.True(draft.IsValid);
        Assert.Equal("#6A10A3DF", draft.Result);
        ColorDraft secondary = new(Color.Parse("#6A10A3DF"), false);
        Assert.Equal("#10A3DF", secondary.Result);
        secondary.Hex = "#55122233";
        Assert.False(secondary.IsValid);
        secondary.Hex = "10acff";
        Assert.True(secondary.IsValid);
        Assert.Equal("#10ACFF", secondary.Result);
        Assert.Equal(1, secondary.Hsv.A);
    }

    [AvaloniaFact]
    public async Task WheelSlidersAndPreciseChannelsPreviewThenCancelOrRestore()
    {
        var field = InspectorRow.ColorValue("#FF73D8C1");
        Window owner = new() { Content = new InspectorRow("颜色 · ARGB", field), Width = 300, Height = 54 };
        owner.Show();
        try
        {
            var dialog = await Open(owner, field);
            dialog.HexBox.Text = "#CAEA7641";
            Render(dialog);
            Assert.Equal("#CAEA7641", field.Text);
            Assert.Equal("234", dialog.RedBox.Text);
            Assert.Equal("202", dialog.AlphaBox.Text);
            await WaitForSpectrum(dialog);
            var before = field.Text;
            Click(dialog, dialog.Wheel, 0.35, 0.35);
            Assert.NotEqual(before, field.Text);
            before = field.Text;
            Click(dialog, dialog.Brightness, 0.5, 0.72);
            Assert.NotEqual(before, field.Text);
            var color = Color.Parse(field.Text!);
            Click(dialog, dialog.OpacitySlider, 0.25, 0.5);
            Assert.NotEqual(color.A, Color.Parse(field.Text!).A);
            Assert.Equal(color.ToUInt32() & 0xFFFFFF, Color.Parse(field.Text!).ToUInt32() & 0xFFFFFF);
            dialog.RedBox.Text = "-1";
            Assert.False(dialog.AcceptButton.IsEnabled);
            Click(dialog, dialog.RestoreButton);
            Assert.True(dialog.AcceptButton.IsEnabled);
            Assert.Equal("#FF73D8C1", field.Text);
            Click(dialog, dialog.Palette.GetVisualDescendants().OfType<Button>().First());
            Assert.Equal("#FFFFFFFF", field.Text);
            Click(dialog, dialog.CancelButton);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal("#FF73D8C1", field.Text);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task InvalidImportedSecondaryCanBeRepairedAndEscapeKeepsOriginalText()
    {
        var field = InspectorRow.ColorValue("bad input", allowAlpha: false);
        Window owner = new() { Content = new InspectorRow("副色 · RGB", field), Width = 300, Height = 54 };
        owner.Show();
        try
        {
            var dialog = await Open(owner, field);
            Assert.False(dialog.OpacitySlider.IsVisible);
            Assert.False(dialog.AlphaBox.IsVisible);
            dialog.HexBox.Text = "#E25C99";
            Assert.Equal("#E25C99", field.Text);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Empty(owner.OwnedWindows);
            Assert.Equal("bad input", field.Text);
            dialog = await Open(owner, field);
            dialog.HexBox.Text = "#07aacc";
            Click(dialog, dialog.AcceptButton);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal("#07AACC", field.Text);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void InspectorKeepsUnappliedEditsWhenLabelsChange()
    {
        var original = UiLanguage.Current;
        var directory = Directory.CreateTempSubdirectory("nv-draft-");
        var file = ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault("保存"));
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(directory.FullName));
        try
        {
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var graph = Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]);
            var panel = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            studio.CreateSubgraph("配色");
            graph.AddNode("Backdrop");
            Render(window);
            var before = studio.Document;
            var color = panel.GetLogicalDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == UiLanguage.Get("GraphColor"));
            color.Text = "#83112233";
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Render(window);
                Assert.Contains(color, panel.GetLogicalDescendants().OfType<TextBox>());
                Assert.Equal("#83112233", color.Text);
                Assert.Equal(pack.Strings["GraphColor"], AutomationProperties.GetName(color));
                Assert.Contains(panel.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, pack.Strings["Properties"]));
                var mode = Assert.Single(panel.GetVisualDescendants().OfType<ComboBox>());
                Assert.Contains(mode.GetVisualDescendants().OfType<TextBlock>(),
                    item => item.Text == pack.Strings["NodeBackdropAurora"]);
                Assert.Same(before, studio.Document);
            }
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            UiLanguage.Use(original);
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task InspectorWritesArgbAndRgbOnlyWhenApplyingNodeProperties()
    {
        var directory = Directory.CreateTempSubdirectory("vm-color-");
        var file = ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault("颜色"));
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(directory.FullName));
        studio.Attach(file);
        try
        {
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var graph = Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]);
            var panel = Assert.IsType<StackPanel>(Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]).Content);
            studio.CreateSubgraph("配色");
            graph.AddNode("Backdrop");
            var initial = studio.Document;
            var fields = panel.GetLogicalDescendants().OfType<TextBox>().ToArray();
            foreach (var (name, text) in new[] { ("颜色 · ARGB", "#83112233"), ("副色 · RGB", "#9764FF") })
            {
                var field = fields.Single(box => AutomationProperties.GetName(box) == name);
                var dialog = await Open(window, field);
                dialog.HexBox.Text = text;
                Click(dialog, dialog.AcceptButton);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Assert.Equal(text, field.Text);
                Assert.Same(initial, studio.Document);
            }
            panel.Children.OfType<Button>().Single(b => Equals(b.Content, "应用属性")).Command!.Execute(null);
            var node = studio.CurrentGraph.Nodes.Single(n => n.Kind == "Backdrop");
            Assert.Equal(0x83112233u, node.Color);
            Assert.Equal("#9764FF", node.Settings["SecondaryColor"]);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    private static async Task<ColorDialog> Open(Window owner, TextBox field)
    {
        Render(owner);
        Click(owner, Assert.IsType<Button>(field.InnerLeftContent));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        var dialog = Assert.IsType<ColorDialog>(Assert.Single(owner.OwnedWindows));
        Render(dialog);
        return dialog;
    }

    private static async Task WaitForSpectrum(ColorDialog window)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!window.Wheel.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>()
            .Any(shape => shape.Fill is IImageBrush { Source: not null }))
        {
            await Task.Delay(10, timeout.Token);
            Render(window);
        }
        if (Environment.GetEnvironmentVariable("NANOVIDEO_COLOR_CAPTURE") is { } path)
        {
            Render(window);
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(path, PngBitmapEncoderOptions.Default);
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    private static void Click(Window window, Control target, double x = 0.5, double y = 0.5)
    {
        var point = target.TranslatePoint(new(target.Bounds.Width * x, target.Bounds.Height * y), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        if (window.IsVisible)
        {
            Render(window);
        }
    }
}
