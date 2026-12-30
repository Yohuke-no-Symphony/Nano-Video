using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Effects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task ShowLayerEffectInstancesAsync()
    {
        if (CurrentDefinition is not { } graph)
        {
            return;
        }
        var paths = GraphInputReferences.InstancePaths(Document, graph.Id);
        var title = UiLanguage.Format("LayerEffectCount", graph.Name, paths.Length);
        var list = new ScrollViewer { MaxHeight = 400, Content = Label(string.Join(Environment.NewLine, paths)) };
        var actions = Row();
        var dialog = Dialog(UiLanguage.Get("LayerEffectUsers"), Column(Label(title), list, actions));
        actions.Children.Add(Button(UiLanguage.Resource("Ok"), () => dialog.Close(), true));
        await dialog.ShowDialog(Window);
    }

    private async Task ShowLayerEffectAsync(Guid? clipId = null)
    {
        if (File is not { } file)
        {
            return;
        }
        var project = ProjectId;
        var revision = Revision;
        var before = Document;
        var source = clipId.HasValue ? before.Sequence.Tracks.SelectMany(track => track.Clips)
            .Single(clip => clip.Id == clipId.Value) : null;
        var prefix = UiLanguage.Get("LayerEffectDefaultName");
        var name = source == null ? prefix : $"{source.Name} · {prefix}";
        var title = name;
        for (var i = 2; before.Graphs.Any(graph => graph.Name.Equals(title, StringComparison.OrdinalIgnoreCase)); i++)
        {
            title = $"{name} {i}";
        }
        using var edit = new LayerEffectEditorViewModel(file with { Document = before }, title,
            CurrentComponents.ToArray(), MusicSources(before).ToArray(), source, SequenceEditor.Now, trust.IsTrusted);
        var window = new LayerEffectEditorWindow(edit);
        if (!await window.ShowDialog<bool>(Window) || edit.Plan is not { } plan)
        {
            return;
        }
        if (ProjectId != project || revision != Revision || closing)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        await ApplyLayerEffectAsync(plan, edit.Associate);
        if (ProjectId != project || closing || Document.Graphs.All(graph => graph.Id != plan.Asset.Id))
        {
            return;
        }
        if (edit.Associate)
        {
            var owner = Document.Sequence.Tracks.Single(track => track.Clips.Any(clip => clip.Id == plan.Source.Id));
            SequenceEditor.Select(new TimelineSelection(owner.Id, plan.Source.Id, plan.Instance.Id));
            Window.ShowPanel(WorkbenchPanel.Properties);
        }
        else if (source == null)
        {
            OpenGraphFile(plan.Asset.Id);
            Window.ShowPanel(WorkbenchPanel.Graph);
        }
    }

    internal Task ApplyLayerEffectAsync(LayerEffectPlan plan, bool associate)
    {
        if (Document != plan.Original)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var asset = Locate(plan.Asset with { Name = GraphName(plan.Asset.Name) });
        if (File is { } file)
        {
            var path = AssetDisk.Resolve(file.DirectoryPath, asset.Path);
            if (Path.Exists(path) || Path.Exists(path + ".meta"))
            {
                throw new IOException(UiLanguage.Format("ProjectFileAlreadyExists", asset.Path));
            }
        }
        var next = (plan with { Asset = asset }).Apply(associate);
        var action = associate ? "LayerEffectExtract" : "LayerEffectSaved";
        return CommitEffectStructureAsync(plan.Original, ScriptAssets.Normalize(next), action);
    }
}
