using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void ShowAssetPreview(WorkbenchTool tool, ProjectFile file, AssetTreeRow row)
    {
        try
        {
            var target = InspectorTargetName(row);
            foreach (var registry in host.Extensions.Active)
            {
                if (registry.Previews.TryGetValue(target, out var create) && assets.Model.Describe(row.Id) is { } info &&
                    InspectorAssets() is { } catalog)
                {
                    tool.ShowPreview(registry.Decorate(create(new(info, catalog))));
                    return;
                }
            }
            if (CreateScriptPreview(row) is { } custom)
            {
                tool.ShowPreview(custom);
                return;
            }
            if (row.IsRigMask || row.Type is "Rig" or "RigAnimation" or "RigPose" or "RigAnimator")
            {
                tool.ShowPreview(CreateRigPreview(row));
            }
            else if (row.Asset is { } asset)
            {
                var media = new InspectorMediaPreview(file, asset, host.Settings.PreviewDecodeMode);
                var session = ProjectId;
                var targetPanel = properties;
                InspectorNotice? failure = null;
                media.Failed += (message, stack) =>
                {
                    if (session == ProjectId && !closing)
                    {
                        if (failure is null && targetPanel.Children.Contains(media.Metadata))
                        {
                            failure = new InspectorNotice(message);
                            targetPanel.Children.Add(failure);
                        }
                        LogEditorMessage("Error", "Preview", message, asset.Id, path: asset.Path, stack: stack);
                    }
                };
                properties.Children.Add(media.Metadata);
                tool.ShowPreview(media);
            }
            else if (row.Type == "Font")
            {
                if (StyleFont(row.Id) is { } path && FontResolver.IsValid(path, 0))
                {
                    tool.ShowPreview(StyleSample(new() { FontAssetId = row.Id }));
                }
                else
                {
                    properties.Children.Add(new InspectorNotice(UiLanguage.Resource("InspectorInvalidFont")));
                }
            }
            else if (row.Script && EditableScript(row.Id) is { } script)
            {
                tool.ShowPreview(new InspectorTextPreview(script.Source, row.Extension));
            }
            else if (row.Resource is { } text && InspectorTextPreview.Supports(text))
            {
                tool.ShowPreview(new InspectorTextPreview(file, text));
            }
            else if (row.Resource is { IsText: true } resource && row.Type is "Include" or "File")
            {
                tool.ShowPreview(new InspectorTextPreview(resource.Source, resource.Extension));
            }
            else if (row.Timeline || row.Graph)
            {
                var graph = row.Graph ? Definition(row.Id) : null;
                var source = file with { Document = TimelineFiles.Capture(Document) };
                var mode = previewDecodeMode;
                var trusted = trust.Allows(source.Document);
                var build = trusted ? InspectorVersion?.Build : null;
                var context = new InspectorScene(source, row.Id, graph);
                var preview = new InspectorScenePreview(context, (project, token) =>
                    FramePipeline.LoadAsync(project, token, trusted, decodeMode: mode, scriptBuild: build));
                tool.ShowPreview(preview, action: preview.Settings);
            }
        }
        catch (Exception error)
        {
            LogEditorMessage("Error", "Preview", error.Message, row.Id, stack: error.StackTrace);
            tool.ShowPreview(new InspectorNotice(error.Message));
        }
    }
}
