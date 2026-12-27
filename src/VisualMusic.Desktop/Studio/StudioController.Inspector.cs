using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.NodeEditor;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private void Section(string icon, string title, Control? action = null)
    {
        var heading = WorkbenchIcon.Caption(icon, title);
        heading.Children.OfType<TextBlock>().Single().FontWeight = FontWeight.SemiBold;
        var top = new Grid { ColumnDefinitions = new("*,Auto"), Children = { heading }, MinHeight = 23 };
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            top.Children.Add(action);
        }
        properties.Children.Add(new Border
        {
            BorderThickness = new(0, properties.Children.Count == 0 ? 0 : 1, 0, 0),
            BorderBrush = Brush.Parse("#363A3E"), Margin = new(0, 3, 0, 0), Padding = new(0, 4, 0, 0), Child = top
        });
    }

    private void ProjectOverview()
    {
        Section("Screen", "画布", WorkbenchIcon.Button("Export", "导出视频", () => _ = RunAsync(ExportAsync)));
        properties.Children.AddRange([
            new InspectorRow("工程", Document.Name),
            new InspectorRow("尺寸", model.CanvasSizeText),
            new InspectorRow("帧率", model.FrameRateText)
        ]);
        Section("Folder", "工程素材", WorkbenchIcon.Button("Import", "导入素材", () => _ = RunAsync(ImportAsync)));
        var master = Document.Assets.FirstOrDefault(a => a.Id == Document.MasterId);
        var audio = Document.Assets.Count(a => a.Kind == AssetKind.Audio);
        var midi = Document.Assets.Count(a => a.Kind == AssetKind.Midi);
        properties.Children.AddRange([
            new InspectorRow("主音轨", master?.Name ?? "未指定"),
            new InspectorRow("音频 / MIDI", $"{audio} / {midi}"),
            new InspectorRow("视觉素材", Document.Assets.Count(a => a.Kind == AssetKind.Image).ToString())
        ]);
        Section("Graph", "节点图", WorkbenchIcon.Button("Fit", "显示全部节点", () =>
        {
            Window.ShowPanel(WorkbenchPanel.Graph);
            editor.Canvas.Fit();
        }));
        properties.Children.AddRange([
            new InspectorRow("节点 / 连线", $"{GraphData.Nodes.Length} / {GraphData.Connections.Length}"),
            new InspectorRow("脚本资源", Document.Scripts.Length.ToString())
        ]);
        Section("Scenes", "场景与镜头", WorkbenchIcon.Button("Edit", "编辑场景", () => _ = RunAsync(EditScenes)));
        if (Document.Scenes.Length == 0)
        {
            var clip = Document.Range;
            var range = clip.Start == 0 && clip.End is null ? "整首曲目" :
                $"{clip.Start:0.###} s – {(clip.End.HasValue ? $"{clip.End:0.###} s" : "曲末")}";
            properties.Children.Add(new InspectorRow("范围", range));
        }
        foreach (var scene in Document.Scenes)
        {
            var locate = Button(scene.Title, () => Seek(Math.Max(0, scene.StartSeconds - AnimationStart)));
            locate.HorizontalContentAlignment = HorizontalAlignment.Left;
            locate.HorizontalAlignment = HorizontalAlignment.Stretch;
            locate.Classes.Add("flat");
            locate.Content = InspectorRow.Description(scene.Title);
            properties.Children.Add(new InspectorRow(TimeSpan.FromSeconds(scene.StartSeconds).ToString(@"hh\:mm\:ss"), locate));
        }
        var issues = GraphCompiler.Validate(GraphData, CurrentDefinition is null).Concat(AssetCatalog.BindingIssues(Document, true)).ToList();
        if (issues.Count > 0)
        {
            Section("Warning", "待处理");
            foreach (var error in issues)
            {
                var message = Label(error, 12);
                message.Foreground = Brush.Parse("#EAB77D");
                properties.Children.Add(message);
            }
        }
    }

    private void Connections(VisualNode node)
    {
        Section("Link", "端口与连接");
        foreach (var port in node.Ports)
        {
            var edges = GraphData.Connections.Where(edge => port.IsOutput
                ? edge.From == node.Id && edge.Output == port.Id
                : edge.To == node.Id && edge.Input == port.Id);
            var names = edges.Select(edge => GraphData.Nodes.FirstOrDefault(n =>
                n.Id == (port.IsOutput ? edge.To : edge.From))?.Label ?? "节点已移除").ToArray();
            var type = port.Type switch
            {
                "Number" => "数值", "Audio" => "音频", "Series" => "序列",
                "Notes" => "音符", "Layer" => "图层", _ => port.Type
            };
            var value = InspectorRow.Description(names.Length == 0 ? type : string.Join("、", names));
            value.Foreground = GraphCanvas.Tint(port.Type);
            properties.Children.Add(new InspectorRow((port.IsOutput ? "出  " : "入  ") + port.Name, value,
                $"{port.Name} · {type} · {port.Id}"));
        }
    }
}
