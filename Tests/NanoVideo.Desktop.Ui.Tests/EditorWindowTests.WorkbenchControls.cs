using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed partial class EditorWindowTests
{
    private const string WORKBENCH_VIEW = """
        <UserControl xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                     xmlns:nv="using:NanoVideo">
          <StackPanel>
            <nv:ToolBar x:Name="tools" Background="{DynamicResource WorkbenchSurface}" Spacing="3">
              <Button Command="{Binding apply}" Icon="Save"/>
              <TextBlock x:Name="heading"/>
            </nv:ToolBar>
            <nv:InspectorRow Title="Speed">
              <nv:ScalarEditor Value="{Binding speed}" Step="0.1" Minimum="0" Maximum="2"/>
            </nv:InspectorRow>
            <Grid ColumnDefinitions="*,*">
              <nv:ReorderList Grid.Column="0" ItemsSource="{Binding layers}" Height="100"/>
              <TreeView Grid.Column="1" ItemsSource="{Binding hierarchy}" Height="100"/>
            </Grid>
            <nv:Canvas x:Name="pad"/>
          </StackPanel>
        </UserControl>
        """;

    [AvaloniaFact]
    public async Task ScriptReceivesReorderAndScalarGesturesWithThemedIconsAndTreeState()
    {
        var project = Project();
        var script = project.Scripts.Single() with
        {
            Source = """
                using NanoVideo.Scripting;
                [EditorWindowMenu("Lab/Composition", View = "Tool.axaml")]
                public sealed class Composition : EditorWindow
                {
                    private double speed = 1;
                    private int selected;
                    private string[] layers = ["Arms", "Body"];
                    private string message = "ready";

                    public override void CreateGUI(EditorWindowContext ui)
                    {
                        if (ui.Event is { Kind: "reorder", Target: "layers", FromIndex: var from, ToIndex: var to })
                        {
                            (layers[from], layers[to]) = (layers[to], layers[from]);
                            message = $"move {from}-{to}";
                            selected = to;
                        }
                        selected = ui.ReorderList("layers", layers, selected);
                        ui.Tree("hierarchy", ["Pose/" + layers[0], "Pose/" + layers[1]], selected);
                        var draft = ui.Scalar("speed", speed);
                        if (ui.Event.Target == "speed")
                        {
                            message = ui.Event.Kind;
                            if (message == "change")
                            {
                                speed = draft;
                            }
                        }
                        ui.ToolBar("tools", () =>
                        {
                            if (ui.Button("apply", "Apply pose"))
                            {
                                message = "clicked";
                            }
                            ui.Label("heading", message);
                        });
                        var canvas = ui.Canvas("pad", 40);
                        canvas.Rect(0, 0, 1000, 40, "WorkbenchAccent");
                        canvas.Outline(5, 5, 60, 30, "WorkbenchText");
                        canvas.Ellipse(100, 5, 45, 30, "WorkbenchSurface");
                        canvas.Line(180, 5, 220, 35, "WorkbenchBorder");
                        canvas.Text("Pose", 250, 5, 11, "WorkbenchText");
                    }
                }
                """
        };
        await using var fixture = new McpStudioFixture(project with
        {
            Scripts = [script],
            Resources = [project.Resources[0] with { Source = WORKBENCH_VIEW }]
        }, trustFixture: true);
        var studio = fixture.Studio;
        var window = studio.Window;
        await studio.OpenScriptWindowAsync("Composition");
        var session = Assert.Single(studio.ScriptWindows).Value;
        await Wait(window, () => session.HasError || session.Content?.GetVisualDescendants().OfType<ReorderList>().Any() == true);
        Assert.Null(session.Error);
        T Find<T>() where T : Control => Assert.Single(session.Content!.GetVisualDescendants().OfType<T>());
        var bar = Find<WrapPanel>();
        var button = Assert.IsType<Button>(bar.Children[0]);
        Assert.Equal("Apply pose", AutomationProperties.GetName(button));
        Assert.Equal("Save", Assert.IsType<WorkbenchIcon>(button.Content).Kind);
        Assert.Equal("ready", Label(session));
        var tree = Find<TreeView>();
        var layer = Find<ReorderList>();
        var branch = Assert.IsType<TreeViewItem>(tree.Items[0]);
        branch.IsExpanded = false;
        var grips = layer.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "PART_Grip")
            .OrderBy(b => b.TranslatePoint(default, window)!.Value.Y).ToArray();
        Assert.Equal(2, grips.Length);
        var start = grips[0].TranslatePoint(new(8, 6), window)!.Value;
        var end = grips[1].TranslatePoint(new(8, grips[1].Bounds.Height - 3), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end);
        window.MouseUp(end, MouseButton.Left);
        await Wait(window, () => session.HasError || Label(session) == "move 0-1");
        Assert.Null(session.Error);
        Assert.Equal("Body", layer.Items[0]);
        Assert.False(Assert.IsType<TreeViewItem>(tree.Items[0]).IsExpanded);

        var scalar = Find<ScalarEditor>();
        var handle = Find<NumericDragLabel>();
        Assert.Same(scalar.Drag, handle);
        Assert.Equal("Speed", handle.Text);
        start = handle.TranslatePoint(new(7, 8), window)!.Value;
        end = start + new Vector(25, 0);
        foreach (var cancel in new[] { true, false })
        {
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            await Wait(window, () => session.HasError || Label(session) == "preview");
            Assert.Null(session.Error);
            Assert.Equal(2, scalar.Value);
            if (cancel)
            {
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            }
            window.MouseUp(end, MouseButton.Left);
            await Wait(window, () => session.HasError || Label(session) == (cancel ? "cancel" : "change"));
            Assert.Null(session.Error);
            Assert.Equal(cancel ? 1 : 2, scalar.Value);
        }

        var pad = Find<EditorDrawingSurface>();
        var center = pad.TranslatePoint(new(pad.Bounds.Width / 2, pad.Bounds.Height / 2), window)!.Value;
        foreach (var color in new[] { Colors.SlateBlue, Colors.DarkOrange })
        {
            pad.Resources["WorkbenchAccent"] = new SolidColorBrush(color);
            using var capture = window.CaptureRenderedFrame()!;
            using var buffer = new MemoryStream();
            capture.Save(buffer, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            using var bitmap = SkiaSharp.SKBitmap.Decode(buffer.ToArray());
            var pixel = bitmap.GetPixel((int)center.X, (int)center.Y);
            Assert.Equal(new SkiaSharp.SKColor(color.R, color.G, color.B), pixel);
        }
    }

    [AvaloniaFact]
    public void StructuredRowsRouteActionsByCurrentKeyAndKeepLiteralText()
    {
        var template = Project().Resources[0] with
        {
            Source = """<ReorderList ItemsSource="{Binding layers}" Height="160"/>"""
        };
        var a = new EditorListRow("a", "<Button Click='Run'/>", "Details", "Image", false, "Open");
        var b = new EditorListRow("b", "Title");
        EditorWidget widget = new("ReorderList", "layers", Number: 0) { Rows = [a, b] };
        List<EditorWindowEvent> inputs = [];
        using var surface = new EditorSurface([template], new(Guid.NewGuid(), "tool", "Tool", "Tools/Tool",
            "Assets/Editor/Tool.cs", "Tool.axaml"), [widget], inputs.Add);
        surface.Present([widget], null);
        var window = new Window { Content = surface.Root, Width = 380, Height = 220 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var list = Assert.IsType<ReorderList>(surface.Root);
            EditorListRowView View(int index) =>
                Assert.Single(list.ContainerFromIndex(index)!.GetVisualDescendants().OfType<EditorListRowView>());
            void Click(Control control)
            {
                var point = control.TranslatePoint(new(8, 8), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }

            var first = View(0);
            var labels = first.GetVisualDescendants().OfType<TextBlock>();
            Assert.Contains(labels, title => title.Text == a.Title && Equals(ToolTip.GetTip(title), a.Title));
            Assert.Contains(labels, detail => detail.Text == a.Detail && Equals(ToolTip.GetTip(detail), a.Detail));
            Assert.Equal("Image", Assert.Single(first.GetVisualDescendants().OfType<WorkbenchIcon>()).Kind);
            Assert.False(View(1).RowAction.IsVisible);
            Assert.False(View(1).RowCheck.IsVisible);
            Click(first.RowCheck);
            Assert.Equal(new EditorWindowEvent("rowToggle", "layers", Number: 1) { RowKey = "a", RowIndex = 0 },
                Assert.Single(inputs, input => input.Kind == "rowToggle"));
            Assert.False(first.RowCheck.IsChecked);
            inputs.Clear();
            list.Focus();
            window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
            Assert.Equal(new EditorWindowEvent("reorder", "layers") { FromIndex = 0, ToIndex = 1, RowKey = "a", RowIndex = 0 },
                Assert.Single(inputs));
            inputs.Clear();
            surface.Present([widget with { Rows = [b, a with { Checked = true }], Number = 1 }], null);
            window.UpdateLayout();
            Assert.Empty(inputs);
            Assert.True(View(1).RowCheck.IsChecked);
            Click(View(1).RowAction);
            Assert.Equal(new EditorWindowEvent("rowAction", "layers") { RowKey = "a", RowIndex = 1 },
                Assert.Single(inputs, input => input.Kind == "rowAction"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ProjectListsFilterAssetDropsByCurrentExtensionsAndReportRowOrEmptySpace()
    {
        var template = Project().Resources[0] with
        {
            Source = """
                <StackPanel xmlns="https://github.com/avaloniaui" xmlns:nv="using:NanoVideo">
                  <ListBox ItemsSource="{Binding images}" Height="100"/>
                  <nv:ReorderList ItemsSource="{Binding motions}" Height="100"/>
                </StackPanel>
                """
        };
        EditorWidget[] widgets =
        [
            new("ListBox", "images", Number: 0, Items: ["A", "B"]) { DropExtensions = [".PNG"] },
            new("ReorderList", "motions", Number: -1, Items: [])
        ];
        List<EditorWindowEvent> inputs = [];
        using var surface = new EditorSurface([template], new(Guid.NewGuid(), "tool", "Tool", "Tools/Tool",
            "Assets/Editor/Tool.cs", "Tool.axaml"), widgets, inputs.Add);
        surface.Present(widgets, null);
        var window = new Window { Content = surface.Root, Width = 260, Height = 240 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var lists = surface.Root.GetVisualDescendants().OfType<ListBox>().ToArray();
            var images = Assert.IsType<ListBox>(lists[0]);
            var motions = Assert.IsType<ReorderList>(lists[1]);
            Assert.All(lists, list => Assert.Contains("editorList", list.Classes));
            var target = Assert.IsType<ListBoxItem>(images.ContainerFromIndex(1));
            var rowPoint = target.TranslatePoint(new(5, 5), images)!.Value;
            var asset = new AssetTreeRow(Guid.NewGuid(), "image.png", null);
            var motion = new AssetTreeRow(Guid.NewGuid(), "play.nvanim", null);
            Assert.Equal(DragDropEffects.None, Drag(images, rowPoint, motion));
            Assert.Equal(DragDropEffects.None, Drag(motions, new(10, 70), motion));
            Assert.Empty(inputs);
            Assert.Equal(DragDropEffects.Copy, Drag(images, rowPoint, asset, hover: true));
            Assert.Contains("referenceDrop", target.Classes);
            Assert.Equal(DragDropEffects.Copy, Drag(images, rowPoint, asset));
            Assert.DoesNotContain("referenceDrop", target.Classes);
            Assert.Equal(new EditorWindowEvent("drop", "images", AssetId: asset.Id) { ToIndex = 1 }, Assert.Single(inputs));
            Assert.Equal(0, images.SelectedIndex);

            inputs.Clear();
            widgets[0] = widgets[0] with { DropExtensions = [] };
            widgets[1] = widgets[1] with { DropExtensions = [".nvanim"] };
            surface.Present(widgets, null);
            Assert.Equal(DragDropEffects.None, Drag(images, rowPoint, asset));
            Assert.Equal(DragDropEffects.Copy, Drag(motions, new(10, 70), motion));
            Assert.Equal(new EditorWindowEvent("drop", "motions", AssetId: motion.Id) { ToIndex = -1 }, Assert.Single(inputs));
        }
        finally
        {
            window.Close();
        }

        static DragDropEffects Drag(ListBox list, Point point, AssetTreeRow row, bool hover = false)
        {
            using var data = new DataTransfer();
            data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
            var args = new DragEventArgs(hover ? DragDrop.DragOverEvent : DragDrop.DropEvent, data, list, point, KeyModifiers.None);
            list.RaiseEvent(args);
            return args.DragEffects;
        }
    }

    [AvaloniaFact]
    public void ScalarAndReorderTemplatesAcceptLegacyBindingsAndRejectUnknownProperties()
    {
        var template = Project().Resources[0] with { Source = WORKBENCH_VIEW };
        EditorWidget[] widgets =
        [
            new("Button", "apply", "Apply"), new("TextBlock", "heading", "Heading"),
            new("NumericUpDown", "speed", Number: .125), new("ListBox", "layers", Items: ["a", "b"]),
            new("TreeView", "hierarchy", Items: ["root/child"]), new("Canvas", "pad", Number: 40, Drawing: [])
        ];
        using var surface = new EditorSurface([template], new(Guid.NewGuid(), "tool", "Tool", "Tools/Tool",
            "Assets/Editor/Tool.cs", "Tool.axaml"), widgets, _ => { });
        surface.Present(widgets, null);
        foreach (var invalid in new[]
        {
            WORKBENCH_VIEW.Replace("Step=\"0.1\"", "Step=\"-1\""),
            WORKBENCH_VIEW.Replace("Minimum=\"0\"", "Minimum=\"3\""),
            WORKBENCH_VIEW.Replace("Icon=\"Save\"", "Click=\"Run\""),
            WORKBENCH_VIEW.Replace("Value=\"{Binding speed}\"", "Value=\"{Binding speed.Value}\"")
        })
        {
            var loader = new EditorTemplate([template with { Source = invalid }]);
            Assert.Throws<InvalidDataException>(() => loader.Load("Assets/Editor/Tool.cs", "Tool.axaml"));
        }
    }
}
