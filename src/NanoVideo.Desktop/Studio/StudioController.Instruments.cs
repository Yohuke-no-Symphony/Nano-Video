using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Scenes;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void AddGroupActions(StackPanel panel, GraphAsset graph, VisualNode node, EffectInstance? instance,
        Action<NoteGroupScheme?> update, GraphAsset? root = null, Guid[]? path = null, Guid? scopedId = null)
    {
        var custom = instance?.GroupOverrides.GetValueOrDefault((scopedId ?? node.Id).ToString("N"));
        var scheme = custom ?? node.GroupScheme;
        var summary = InspectorRow.Description(scheme?.Name ?? UiLanguage.Get("GroupNoScheme"));
        var actions = Row();
        var label = NodeLabels.TitleId(node) is { } id ? UiLanguage.Resource(id) : node.Label;
        if (path is { Length: > 0 })
        {
            label = $"{graph.Name} · {label}";
        }
        panel.Children.Add(new InspectorRow(label, summary));
        panel.Children.Add(actions);
        RefreshActions(instance is null ? scheme is not null : custom is not null);

        void RefreshActions(bool canReset)
        {
            var reset = WorkbenchIcon.Button("Refresh", instance is null ? "GroupClear" : "GroupResetOverride",
                () => Apply(null));
            reset.Name = "ResetNoteGroups";
            reset.IsEnabled = canReset;
            var edit = Button(UiLanguage.Resource(instance is null ? "GroupEditDefault" : "GroupEditInstance"),
                () => _ = RunAsync(async () =>
                {
                    var edited = await EditGroups(graph, node, instance, scheme, root ?? GraphRoot, path ?? instancePath);
                    if (edited is not null)
                    {
                        Apply(edited);
                    }
                }));
            edit.Name = "EditNoteGroups";
            actions.Children.Clear();
            actions.Children.Add(edit);
            actions.Children.Add(reset);
        }

        void Apply(NoteGroupScheme? next)
        {
            update(next);
            scheme = next ?? (instance is null ? null : node.GroupScheme);
            summary.Text = scheme?.Name ?? UiLanguage.Get("GroupNoScheme");
            ToolTip.SetTip(summary, summary.Text);
            RefreshActions(next is not null);
        }
    }

    private async Task<NoteGroupScheme?> EditGroups(GraphAsset graph, VisualNode node, EffectInstance? instance,
        NoteGroupScheme? scheme, GraphAsset root, Guid[] path)
    {
        var file = File;
        var document = Document;
        var sources = NoteGroupSources.Resolve(document, graph, node, instance, root, path);
        var draft = scheme ?? new NoteGroupScheme(Guid.NewGuid(), UiLanguage.Get("NodeKindNoteGroups"));
        var model = new TrackGroupViewModel(draft, sources, ReadTracks);
        var dialog = new TrackGroupWindow(model)
        {
            Title = instance is null
                ? UiLanguage.Format("GroupDefaultTitle", graph.Name, AffectedInstances())
                : UiLanguage.Format("GroupInstanceTitle", graph.Name)
        };
        var result = await dialog.ShowDialog<NoteGroupScheme?>(Window);
        if (result is null || !Window.IsVisible)
        {
            return null;
        }
        if (!ReferenceEquals(Document, document))
        {
            throw new InvalidOperationException(UiLanguage.Get("GroupDocumentChanged"));
        }
        return result;

        int AffectedInstances()
        {
            var keys = document.Graphs.Where(g => g.Kind is not (GraphKind.Subgraph or GraphKind.ShaderSubgraph)).ToDictionary(g => g.Id,
                g => GraphReferences.NoteGroups(g, document.Graphs)
                    .Where(match => match.Owner.Id == graph.Id && match.Node.Id == node.Id)
                    .Select(match => match.Id.ToString("N")).ToArray());
            return ProjectReferences.Sequences(document).SelectMany(ProjectReferences.Effects)
                .Count(e => keys.TryGetValue(e.GraphId, out var ids) && ids.Any(id => !e.GroupOverrides.ContainsKey(id)));
        }

        Task<(string[] Names, string[] Keys)> ReadTracks(ProjectAsset asset, CancellationToken cancellationToken)
        {
            if (file is null)
            {
                throw new InvalidOperationException(UiLanguage.Get("SaveProjectFirst"));
            }
            var path = AssetCatalog.ResolvePlayback(file, asset);
            return Operations.RunAsync("Tasks.ReadScore", async context =>
            {
                var score = await MediaImporter.OpenScoreAsync(file.CacheProjectDirectory, asset, path, context.CancellationToken).ConfigureAwait(false);
                return (score.TrackNames, score.TrackKeys);
            }, restrictEditing: false, canCancel: true, cancellationToken: cancellationToken);
        }
    }
}
