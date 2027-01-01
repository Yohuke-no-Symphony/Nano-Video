using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectMultipleAssets()
    {
        mainProperties.Children.Clear();
        var rows = inspectedAssets.Select(assets.Model.Find).OfType<AssetTreeRow>().ToArray();
        mainProperties.Children.Add(new InspectorHeader("Layers", UiLanguage.Format("ProjectSelectionCount", rows.Length), ""));
        string Common(Func<AssetTreeRow, string> get)
        {
            return rows.Select(get).Distinct().Take(2).ToArray() is [var value] ? value : "—";
        }
        if (rows.Length > 1 && rows.All(r => r is { Asset: not null, ReadOnly: false, Missing: false }) &&
            rows.Select(r => r.Asset!.Kind).Distinct().Count() == 1)
        {
            mainProperties.Children.Add(MediaImportInspector(rows.Select(r => r.Asset!)));
        }
        mainProperties.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceType"), Common(AssetType)));
        mainProperties.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorAssets"),
            Common(row => row.ParentId is { } parent ? assets.Model.Find(parent)?.Name ?? "—" : "—")));
    }

    private static string AssetType(AssetTreeRow row) => row switch
    {
        { IsFolder: true } => UiLanguage.Get("InspectorFolder"),
        { PluginType: { } type } => type.Role ?? UiLanguage.Get("Plugin.Type"),
        { Resource: { } binary } when PluginLibraries.IsPlugin(binary) =>
            UiLanguage.Get(PluginLibraries.IsManaged(binary) ? "Plugin.Managed" : "Plugin.Native"),
        { IsRigMask: true } => UiLanguage.Get("Animator.Mask"),
        { Type: "Rig" } => UiLanguage.Get("LayerRig"),
        { Type: "RigAnimation" } => UiLanguage.Get("Rig.Motion"),
        { Type: "RigAnimator" } => UiLanguage.Get("RigAnimator.Title"),
        { Type: "RigPose" } => UiLanguage.Get("Rig.Pose"),
        _ => row.Extension is { Length: > 0 } ext ? ext : row.Type
    };

    private void AddAssetActions(InspectorHeader header, AssetTreeRow item, PinnedInspector? pin)
    {
        var id = item.Id;
        if (item is { Graph: true, Missing: false, ReadOnly: true } && Definition(id) is not null)
        {
            AddGraphCopyAction(header, id);
        }
        if (!item.Missing && item.Type is "TextStyle" or "Material")
        {
            header.AddMenu("SaveAs", "SaveAs", () => _ = RunAsync(() =>
            {
                if (Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) is { } resource)
                {
                    var copy = CreateResource(Path.GetFileNameWithoutExtension(resource.Name), resource.Extension,
                        key => resource.Extension == ".nvstyle"
                            ? SerializeStyle(key, ReadStyle(resource))
                            : JsonSerializer.Serialize(ReadMaterial(resource) with { Id = key }, resourceJson));
                    InspectSharedResource(copy);
                }
                return Task.CompletedTask;
            }));
            if (item.Type == "TextStyle" && pin is null && textSelection.Clips.Length != 0)
            {
                header.AddAction("Undo", "InspectorTextReturn", () => SequenceEditor.Select(SequenceEditor.Selection));
            }
        }
        if (item is { Missing: false, Type: "TextStyle" or "Material" or "Font" } &&
            (item.Type == "Material" ? SequenceEditor.Selection.TrackId.HasValue : textSelection.Clips.Length != 0))
        {
            header.AddMenu(item.Type == "TextStyle" ? "Link" : "Check",
                item.Type == "TextStyle" ? "ProjectLinkStyle" : "ProjectApply", () => assets.ApplyResource(id));
        }
        if (item.Missing && item.Asset is not null && !item.ReadOnly)
        {
            header.AddMenu("Relink", "Relink", () =>
            {
                assets.SelectResource(id);
                _ = RunAsync(RelinkAsync);
            });
        }
        else if (!item.Missing && item.Type is not ("TextStyle" or "Material" or "Font"))
        {
            header.AddMenu("Open", item.Asset is null ? "ProjectOpen" : "ProjectPreview", () =>
            {
                if (assets.Model.Find(id) is { } row)
                {
                    assets.Model.Activate(row);
                }
            }).IsEnabled = assets.CanOpen(item);
        }
        if (pin is null)
        {
            header.AddMenu("Reveal", "InspectorLocate", () => LocateAsset(id));
        }
        if (item.References > 0)
        {
            var count = UiLanguage.Resource("ProjectReferenceCount", item.References);
            var link = new Button
            {
                Name = "InspectorReferences", Classes = { "flat" },
                Content = WorkbenchIcon.Caption("Link", item.References.ToString(), localize: false),
                IsEnabled = item.ReferencedBy.Count > 0
            };
            count.Bind(link, ToolTip.TipProperty);
            count.Bind(link, AutomationProperties.NameProperty);
            link.Click += (_, _) => OpenAssetDependencies(id, showReferences: true);
            header.AddAction(link);
        }
        if (item.ReferencedBy.Count > 0)
        {
            header.AddMenu("Link", "ProjectReferences", () => OpenAssetDependencies(id, showReferences: true), item.ReferencedBy.Count);
        }
        if (item.Dependencies.Count > 0)
        {
            header.AddMenu("Link", "ProjectDependencies", () => OpenAssetDependencies(id, showReferences: false), item.Dependencies.Count);
        }
    }

    private void AddGraphCopyAction(InspectorHeader header, Guid id)
    {
        header.AddMenu("Copy", "GraphCopyEdit", () => _ = RunAsync(() => CopyGraphAsync(id)));
    }

    private void LocateAsset(Guid id)
    {
        Window.ShowPanel(WorkbenchPanel.Assets);
        assets.SelectResource(id);
    }

    private IEnumerable<AssetTreeRow> MaskControllers(AssetTreeRow mask)
    {
        // An open controller may have assigned or detached the mask since its last save.
        var drafts = motionEditors.Values.Where(editor => editor.Draft.Controller?.Layers.Any(layer => layer.MaskId == mask.Id) == true)
            .Select(editor => assets.Model.Find(editor.Draft.Id)).OfType<AssetTreeRow>();
        return mask.ReferencedBy.Where(row => row.Type == "RigAnimator" && !motionEditors.ContainsKey(row.Id))
            .Concat(drafts).Where(row => !row.Missing);
    }

    private void InspectRigMask(AssetTreeRow row, RigMask mask)
    {
        var rig = assets.Model.Find(mask.RigId);
        var role = new InspectorRow(UiLanguage.Resource("LayerRig"), rig?.DisplayName ?? UiLanguage.Get("Missing"));
        if (rig is not null)
        {
            role.AddAction(WorkbenchIcon.Button("Reveal", "InspectorLocate", () => TryPingAsset(mask.RigId)));
        }
        properties.Children.Add(role);
        if (rig?.Resource is { Missing: false } source)
        {
            var asset = RigResources.Read<RigAsset>(source);
            var weights = RigMaskWeights.Resolve(mask, asset)!;
            var active = asset.Bones.Count(bone => weights[RigChannels.Rotation(bone.Id)] > 0 ||
                weights[RigChannels.Position(bone.Id)] > 0);
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("Rig.Bone"), $"{active} / {asset.Bones.Length}"));
        }
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("Animator.Default"), $"{mask.DefaultWeight:P0}"));
        var controllers = MaskControllers(row).Select(item => item.DisplayName).ToArray();
        var reference = new InspectorRow(UiLanguage.Resource("RigAnimator.Title"),
            controllers.Length == 0 ? UiLanguage.Get("Animator.None") : string.Join(" · ", controllers));
        var edit = WorkbenchIcon.Button("Edit", "ProjectOpen", () => _ = RunAsync(() => ResourceCommandAsync("Open", row.Id)));
        edit.Name = "OpenRigMask";
        edit.IsEnabled = controllers.Length > 0;
        reference.AddAction(edit);
        properties.Children.Add(reference);
    }

    private void InspectAsset(AssetTreeRow row)
    {
        void Field(string key, string value) => properties.Children.Add(new InspectorRow(UiLanguage.Resource(key), value));
        Field("SequenceType", row.Extension == ".nvasset" && !row.IsRigMask
            ? InspectorTargetName(row).Split('.').Last() : AssetType(row));
        if (row.Missing)
        {
            properties.Children.Add(new InspectorNotice(row.FilePath ?? row.Details, heading: UiLanguage.Resource("Missing")));
            return;
        }
        if (row.PluginType is { } type && row.ParentId is { } id)
        {
            Field("Plugin.Type", type.FullName);
            Field("Plugin.Assembly", assets.Model.Find(id)?.Name ?? "");
            if (type.IsSettings || type.Role == "IDesktopExtension")
            {
                var state = HasPluginType(row) ? "Plugin.Loaded" : "Plugin.NotLoaded";
                Field("Plugin.State", UiLanguage.Get(state));
            }
            return;
        }
        if (row.Resource is { } binary && PluginLibraries.IsPlugin(binary))
        {
            properties.Children.Add(PluginInspector(binary));
            return;
        }
        if (InspectDataAsset(row))
        {
            return;
        }
        if (row.Resource is { Extension: ".asmdef" or ".asmref" } assembly)
        {
            properties.Children.Add(AssemblyInspector(assembly));
            return;
        }
        if (row.ParentAssetId is null)
        {
            InspectImporter(row);
        }
        var graph = row.Graph ? Definition(row.Id) : null;
        if (row.IsFolder || row.ReadOnly && graph is null && row.Origin is null)
        {
            properties.Children.Add(InspectorRow.Description(row.Summary));
            return;
        }
        if (row.Asset is { } media)
        {
            if (!row.ReadOnly)
            {
                properties.Children.Add(MediaImportInspector([media]));
            }
        }
        else if (row.Timeline && TimelineFiles.Capture(Document).Timelines.FirstOrDefault(t => t.Id == row.Id) is { } timeline)
        {
            var sequence = timeline.Sequence;
            if (timeline.Id == Document.TimelineId)
            {
                InspectCurrentTimeline();
            }
            else
            {
                Field("InspectorSize", $"{timeline.Width} × {timeline.Height}");
                Field("FrameRateLabel", $"{VideoFormats.FormatRate(timeline.FrameRate)} fps");
                foreach (var input in sequence.Blackboard.Variables.Where(item => item.IsPublic))
                {
                    properties.Children.Add(new InspectorRow(input.Name, VariablePreview(input)));
                }
                properties.Children.Add(OpenTimelineEditor(timeline.Id));
            }
            Field("InspectorTrackStats", $"{sequence.Tracks.Length} / {sequence.Markers.Length}");
            var end = timeline.Range.End ?? sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty().Max();
            Field("SequenceDuration", VideoTime.FromSeconds(Math.Max(0, end - timeline.Range.Start)).Format());
            if (timeline.Variant is { } variant)
            {
                Field("InspectorSource", assets.Model.Find(variant.SourceId)?.DisplayName ?? UiLanguage.Get("Missing"));
            }
            foreach (var input in sequence.Parameters)
            {
                Field("InspectorInputName", input.Name);
            }
        }
        else if (graph is not null)
        {
            Field("InspectorGraphStats", $"{graph.Graph.Nodes.Length} / {graph.Graph.Connections.Length}");
            if (GraphModes.IsShader(graph.Kind))
            {
                InspectShaderAsset(graph, row.ReadOnly);
            }
            else if (graph.Kind == GraphKind.Vfx)
            {
                InspectVfxAsset(row.ReadOnly ? GraphPresets.Localize(graph) : graph, row.ReadOnly);
            }
            else
            {
                foreach (var input in graph.Graph.Nodes.Where(node => node.Kind is "GraphInput" or "EffectInput"))
                {
                    Field("InspectorInputName", input.Label);
                }
            }
        }
        else if (row.Script && Document.Scripts.FirstOrDefault(s => s.Id == row.Id) is { } script)
        {
            Field("InspectorEntry", script.TypeName ?? script.MenuPath ?? script.Label);
            foreach (var port in script.Ports.Where(p => !p.IsOutput))
            {
                Field("InspectorInputName", $"{port.Id} · {port.Type}");
            }
        }
    }

    private void AppendAssetNotices(AssetTreeRow row)
    {
        if (row.Missing)
        {
            return;
        }
        if (row.HasWarning)
        {
            properties.Children.Add(new InspectorNotice(UiLanguage.Resource("GraphMissingReference"), error: false));
        }
        if (currentVersion is { } version && (row.Script || row.Resource is not null))
        {
            var issues = version.Errors.Concat(version.EditorBuild.Diagnostics)
                .Where(d => d.ScriptId == row.Id || d.FilePath is not null &&
                    (d.FilePath == row.FilePath || d.FilePath == row.Resource?.Path || d.FilePath == row.Details))
                .Distinct().OrderByDescending(d => d.IsError).ThenBy(d => d.Line).ThenBy(d => d.Column);
            foreach (var issue in issues)
            {
                var location = issue.Line > 0 ? $"  ({issue.Line}, {issue.Column})" : "";
                properties.Children.Add(new InspectorNotice(issue.Message, issue.IsError, issue.Id + location));
            }
        }
    }
}
