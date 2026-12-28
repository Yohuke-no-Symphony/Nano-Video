using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Scenes;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Rendering.Effects;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void AddGroupActions(bool available, Func<VisualNode> readProperties)
    {
        if (!available)
        {
            properties.Children.Add(Label(UiLanguage.Resource("GroupImportHint"), 12));
            return;
        }

        var march = Button(UiLanguage.Resource("GroupMarch"), () => _ = RunAsync(() => EditGroups(readProperties(), false)));
        var suite = Button(UiLanguage.Resource("GroupSuite"), () => _ = RunAsync(() => EditGroups(readProperties(), true)));
        var actions = new WrapPanel { Children = { march, suite } };
        UiLanguage.Bind(actions, ToolTip.TipProperty, "GroupHint");
        properties.Children.Add(actions);
    }

    private static bool IsEventScore(string path) =>
        string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase);

    private async Task EditGroups(VisualNode node, bool suite)
    {
        if (File is not { } file)
        {
            throw new InvalidOperationException(UiLanguage.Get("SaveProjectFirst"));
        }
        var asset = Document.Assets.First(item =>
            item.Kind == AssetKind.Midi && (node.AssetId is null || node.AssetId == item.Id));
        var path = AssetCatalog.Resolve(file, asset);
        var trackNames = await Operations.RunAsync("Tasks.ReadScore", async context =>
        {
            var token = context.CancellationToken;
            var names = IsEventScore(path)
                ? await Task.Run(() => MarchScore.Load(path).TrackNames, token)
                : (await MidiSource.LoadAsync(path, token: token)).Tracks.Select(track => track.Name).ToArray();
            token.ThrowIfCancellationRequested();
            return names;
        }, restrictEditing: false, canCancel: true);
        if (!ReferenceEquals(File, file) || !Window.IsVisible || selectedNode != node.Id)
        {
            return;
        }
        var names = suite ? InstrumentGroups.SuiteNames : InstrumentGroups.MarchNames;
        var defaults = suite ? InstrumentGroups.Suite(trackNames) : InstrumentGroups.March(trackNames);
        var assignments = suite ? asset.SuiteGroups : asset.MarchGroups;
        var dialog = new TrackGroupWindow(trackNames, names, defaults, assignments)
        {
            Title = UiLanguage.Format(suite ? "GroupSuiteTitle" : "GroupMarchTitle", asset.Name)
        };
        if (await dialog.ShowDialog<int[]?>(Window) is not { } result || !ReferenceEquals(File, file))
        {
            return;
        }

        if (result.All(group => group == -1))
        {
            result = [];
        }
        var updated = suite ? asset with { SuiteGroups = result } : asset with { MarchGroups = result };
        Edit(WithGraph(WithNode(node)) with
        {
            Assets = Document.Assets.Select(item => item.Id == updated.Id ? updated : item).ToArray()
        });
    }
}
