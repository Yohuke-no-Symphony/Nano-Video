using Avalonia.Controls;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Scenes;
using VisualMusic.Media;
using VisualMusic.Rendering.Effects;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private void AddGroupActions(bool available, Func<VisualNode> readProperties)
    {
        if (!available)
        {
            properties.Children.Add(Label("导入 MIDI 或 JSON 事件谱后可设置轨道分组。", 12));
            return;
        }

        var march = Button("进行曲分组…", () => _ = RunAsync(() => EditGroups(readProperties(), false)));
        var suite = Button("组曲分组…", () => _ = RunAsync(() => EditGroups(readProperties(), true)));
        var actions = new WrapPanel { Children = { march, suite } };
        ToolTip.SetTip(actions, "确认分组时会一并应用 MIDI 节点属性，引用该素材的节点共用分组。");
        properties.Children.Add(actions);
    }

    private static bool IsEventScore(string path) =>
        string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase);

    private async Task EditGroups(VisualNode node, bool suite)
    {
        if (File is not { } file)
        {
            throw new InvalidOperationException("请先保存工程。");
        }
        var asset = Document.Assets.First(item =>
            item.Kind == AssetKind.Midi && (node.AssetId is null || node.AssetId == item.Id));
        var path = AssetCatalog.Resolve(file, asset);
        var tracks = IsEventScore(path)
            ? await Task.Run(() => MarchScore.Load(path).TrackNames)
            : (await MidiSource.LoadAsync(path)).Tracks.Select(track => track.Name).ToArray();
        if (File != file || !Window.IsVisible || selectedNode != node.Id)
        {
            return;
        }
        var names = suite ? InstrumentGroups.SuiteNames : InstrumentGroups.MarchNames;
        var defaults = suite ? InstrumentGroups.Suite(tracks) : InstrumentGroups.March(tracks);
        var assignments = suite ? asset.SuiteGroups : asset.MarchGroups;
        var dialog = new TrackGroupWindow(tracks, names, defaults, assignments)
        {
            Title = $"{(suite ? "组曲分组" : "进行曲分组")} · {asset.Name}"
        };
        if (await dialog.ShowDialog<int[]?>(Window) is not { } result || File != file)
        {
            return;
        }

        if (result.All(group => group == -1))
        {
            result = [];
        }
        var updated = suite ? asset with { SuiteGroups = result } : asset with { MarchGroups = result };
        Edit(Document with
        {
            Graph = WithNode(node),
            Assets = Document.Assets.Select(item => item.Id == updated.Id ? updated : item).ToArray()
        });
    }
}
