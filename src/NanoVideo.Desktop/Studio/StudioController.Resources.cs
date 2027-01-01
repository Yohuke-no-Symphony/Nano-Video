using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private static readonly JsonSerializerOptions resourceJson = new() { WriteIndented = true };

    private static string SerializeStyle(Guid id, TextStyle style)
    {
        if (!style.FontAssetId.HasValue && string.IsNullOrWhiteSpace(style.Family))
        {
            style = style with { FontAssetId = DefaultFonts.SansId };
        }
        return JsonSerializer.Serialize(new TextStyleAsset(id, style), resourceJson);
    }

    private void SaveInspectorResource(ProjectResource item, string source) =>
        SaveInspectorResource(item, item with { Source = source });

    private void SaveInspectorResource(ProjectResource item, ProjectResource updated)
    {
        _ = RunAsync(() =>
        {
            if (Document.Resources.FirstOrDefault(r => r.Id == item.Id) != item)
            {
                throw new IOException(UiLanguage.Get("ScriptSaveAgain"));
            }
            SaveResource(updated);
            return Task.CompletedTask;
        });
    }

    private void SaveResource(ProjectResource item) => SaveResources([item]);

    private void SaveResources(ProjectResource[] changes)
    {
        if (changes.FirstOrDefault(r => r.Missing) is { } missing)
        {
            throw new IOException(UiLanguage.Format("ScriptRestoreMissing", missing.Name));
        }
        var ids = changes.Select(r => r.Id).ToHashSet();
        var resources = Document.Resources.Where(r => !ids.Contains(r.Id)).Concat(changes).ToArray();
        var next = AssetFolders.IncludePaths(Document with { Resources = resources });
        if (File is { } file)
        {
            next = AssetDatabase.SaveResources(file with { Document = next }).Document;
        }
        Edit(next);
        RememberAssetState();
    }

    private ProjectResource CreateResource(string label, string extension, Func<Guid, string> source, Guid? rigOwner = null)
    {
        var id = Guid.NewGuid();
        string path;
        if (rigOwner is { } rigId)
        {
            var rig = Document.Resources.Single(r => r.Id == rigId && !r.Missing);
            path = RigAssetPaths.Unique(Document, rig, label + extension, File?.DirectoryPath);
        }
        else
        {
            var folder = AssetFolders.RelativePath(Document, assets.Model.CurrentFolder);
            path = $"{folder}/{label}{extension}";
            var number = 1;
            while (Document.Resources.Any(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ||
                File is { } file && System.IO.File.Exists(Path.Combine(file.DirectoryPath, path)))
            {
                path = $"{folder}/{label} {++number}{extension}";
            }
        }
        SaveResource(new(id, path, source(id)));
        generatedAssets.Add(id);
        assets.SelectResource(id);
        return Document.Resources.Single(r => r.Id == id);
    }

    internal async Task ResourceCommandAsync(string command, Guid? id)
    {
        if (id is { } timelineId)
        {
            switch (command)
            {
                case "OutputVersions":
                    await ManageOutputAsync(timelineId);
                    return;
                case "NewVariant":
                    await CreateVariantAsync(timelineId);
                    return;
                case "OpenVariantSource":
                    await SwitchTimelineAsync(Document.Timelines.Single(t => t.Id == timelineId).Variant!.SourceId);
                    return;
                case "ReviewVariant":
                    await ReviewVariantAsync(timelineId);
                    return;
                case "RecoverVariant":
                    await RecoverVariantAsync(timelineId);
                    return;
            }
        }
        if (command == "RunTool" && id is { } toolId)
        {
            await RunEditorToolAsync(toolId);
            return;
        }
        if (command == "AttachComponent" && id is { } scriptId)
        {
            AttachComponent(scriptId, SequenceEditor.Selection);
            return;
        }
        if (command is "NewAssembly" or "NewAssemblyRef")
        {
            CreateAssembly(command == "NewAssemblyRef");
            return;
        }
        if (command == "NewInclude")
        {
            var include = CreateResource("Include", ".hlsli", _ => HlslTemplates.INCLUDE);
            await OpenCodeAsync(include.Id);
            return;
        }
        if (command == "NewRig")
        {
            CreateRig();
            return;
        }
        if (command is "NewRigAnimation" or "NewRigAnimator")
        {
            await CreateRigMotionAsync(id, command == "NewRigAnimator");
            return;
        }
        if (id is { } rigId && Document.Resources.FirstOrDefault(r => r.Id == rigId && !r.Missing) is { } rig &&
            RigResources.Recognizes(rig))
        {
            if (RigResources.IsMask(rig))
            {
                OpenRigMask(rig);
            }
            else if (rig.Extension == ".nvrig")
            {
                if (command == "InsertRig")
                {
                    SequenceEditor.InsertRig(rig);
                }
                else
                {
                    OpenRig(rig);
                }
            }
            else if (command == "EditMotion" || command == "Open" && RigResources.IsMotion(rig))
            {
                OpenRigAnimator(rig);
            }
            else if (command is "Open" or "PreviewMotion")
            {
                PreviewRigResource(rig);
            }
            else if (SequenceEditor.Selection.ClipId is { } clipId &&
                Document.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.Id == clipId && c.Rig is not null))
            {
                await BindRigResourceAsync(clipId, id, RigResources.IsPose(rig));
            }
            else if (command == "Apply")
            {
                throw new InvalidOperationException(UiLanguage.Get("RigAnimator.NeedClip"));
            }
            return;
        }
        if (command == "NewStyle")
        {
            var style = CurrentStyle();
            CreateResource(UiLanguage.Get("ProjectTextStyle"), ".nvstyle", key => SerializeStyle(key, style));
            Window.ShowPanel(WorkbenchPanel.Properties);
            return;
        }
        if (command == "NewMaterial")
        {
            var shader = Document.Scripts.FirstOrDefault(s => s.Id == id && s.Kind == "Shader") ??
                Document.Scripts.FirstOrDefault(s => !s.Missing && s.Kind == "Shader");
            var graph = Document.Graphs.FirstOrDefault(g => g.Kind == GraphKind.Shader && g.HasTimelineOutput && g.Id == id) ??
                (shader is null ? Document.Graphs.FirstOrDefault(g => g.Kind == GraphKind.Shader && g.HasTimelineOutput) : null);
            CreateResource(graph?.Name ?? shader?.Label ?? UiLanguage.Get("ProjectMaterial"), ".nvmat",
                key => JsonSerializer.Serialize(new MaterialAsset(key, graph?.Id ?? shader?.Id ?? Guid.Empty), resourceJson));
            Window.ShowPanel(WorkbenchPanel.Properties);
            return;
        }
        if (command is "External" or "Internal" || EditableScript(id) is not null)
        {
            await OpenCodeAsync(id, external: command == "External" ? true : command == "Internal" ? false : null);
            return;
        }
        if (Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) is not { } item)
        {
            return;
        }
        if (item.Extension == ".nvstyle")
        {
            if (command == "Open")
            {
                EditStyleResource(item);
            }
            else if (command == "Capture")
            {
                RequireTextSelection();
                SaveResource(item with { Source = SerializeStyle(item.Id, textSelection.Current()) });
            }
            else if (command == "Apply")
            {
                AssignTextAsset(item.Id, nameof(TextLayer.StyleId));
            }
        }
        else if (item.Extension == ".nvmat")
        {
            if (command == "Insert" && CurrentDefinition is not null && !IsPreset)
            {
                InsertMaterial(item);
            }
            else if (command == "Apply")
            {
                var selection = SequenceEditor.Selection;
                var track = Document.Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId)
                    ?? throw new InvalidOperationException(UiLanguage.Get("SequenceSelectEffectOwner"));
                var clip = track.Clips.FirstOrDefault(c => c.Id == selection.ClipId);
                if (clip is { HasPicture: false })
                {
                    throw new InvalidOperationException(UiLanguage.Get("SequenceSelectEffectOwner"));
                }
                var effect = ComponentCatalog.Get(EffectRole.MaterialEffect).Create(Guid.NewGuid()) with { Material = new(item.Id) };
                SequenceEditor.Commit(s => TimelineProperties.ChangeEffects(s, clip?.Id ?? track.Id, list => [.. list, effect]));
                SequenceEditor.Select(new(track.Id, clip?.Id, effect.Id));
            }
            else
            {
                InspectMaterial(item);
            }
        }
        else if (item.IsFont)
        {
            if (command == "Apply")
            {
                AssignTextAsset(item.Id, nameof(TextStyle.FontAssetId));
            }
            else
            {
                InspectSharedResource(item);
            }
        }
    }

    private void AssignTextAsset(Guid id, string field)
    {
        RequireTextSelection();
        var original = Document;
        var next = original;
        foreach (var (_, clip) in textSelection.Clips)
        {
            next = SetReference(next, clip.Id, field, id);
        }
        editingStyle = null;
        if (next != original)
        {
            SequenceEditor.Commit(sequence => sequence == original.Sequence ? next.Sequence : throw ReferenceChanged());
        }
        Window.ShowPanel(WorkbenchPanel.Styles);
    }

    private static InspectorRow SelectOption(Panel panel, UiLabel title, string[] choices, int current, Action<int> select)
    {
        var picker = new ComboBox { ItemsSource = choices, SelectedIndex = current, HorizontalAlignment = HorizontalAlignment.Stretch };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0 && picker.SelectedIndex != current)
            {
                select(picker.SelectedIndex);
            }
        };
        var row = new InspectorRow(title, picker);
        panel.Children.Add(row);
        return row;
    }

    internal static Image PreviewImage(Action<SKCanvas, SKSizeI> render, bool transparent = false)
    {
        var size = new SKSizeI(480, 180);
        using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
        surface.Canvas.Clear(transparent ? SKColors.Transparent : new SKColor(29, 32, 38));
        render(surface.Canvas, size);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 95);
        // Dock may detach and reattach the same inspector when a tab moves to a floating window.
        var png = data.ToArray();
        var view = new Image { MaxHeight = 146, Stretch = Avalonia.Media.Stretch.Uniform };
        view.AttachedToVisualTree += (_, _) =>
        {
            using var stream = new MemoryStream(png, false);
            view.Source = new Bitmap(stream);
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            var previous = view.Source as Bitmap;
            view.Source = null;
            previous?.Dispose();
        };
        return view;
    }

    private static MaterialAsset ReadMaterial(ProjectResource resource) =>
        (JsonSerializer.Deserialize<MaterialAsset>(resource.Source) ?? throw new InvalidDataException(resource.Path)) with { Id = resource.Id };

    private MaterialProgram LoadMaterial(MaterialAsset asset) => LoadMaterial(Document, asset);

    private static MaterialProgram LoadMaterial(ProjectDocument document, MaterialAsset asset)
    {
        string Source(Guid id)
        {
            var script = document.Scripts.FirstOrDefault(s => s.Id == id && !s.Missing && s.Kind == "Shader")
                ?? throw new InvalidOperationException(UiLanguage.Get("MissingSource"));
            return ShaderIncludes.Expand(document.Resources, script.Path ?? "", script.Source);
        }
        if (document.Graphs.FirstOrDefault(g => g.Id == asset.ShaderId && g.Kind == GraphKind.Shader) is { } graph)
        {
            var compiled = ShaderGraphs.Compile(graph, Source, document.Graphs);
            return new(compiled.Bind(asset), id => compiled.Sources[id]);
        }
        return new(asset, Source);
    }

    private void InspectQueue(Track track, Clip? clip)
    {
        var usesMaterial = false;
        var order = new RenderOrder(Document.Sequence, id =>
        {
            try
            {
                var value = Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) is { } item ? ReadMaterial(item).RenderQueue : null;
                usesMaterial = value.HasValue;
                return value;
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                return null;
            }
        });
        var current = order.Resolve(track, clip);
        var manual = clip is null ? track.RenderQueue : clip.RenderQueue;
        var panel = WorkbenchTemplates.FieldGroup(compact: true);
        var source = manual.HasValue ? "DriverManual" :
            clip is not null && track.RenderQueue.HasValue ? "QueueTrack" :
            usesMaterial ? "ProjectMaterial" : "MaterialAutomatic";
        properties.Children.Add(new InspectorSection(UiLanguage.Resource("InspectorRenderOrder"), panel,
            new UiLabel(() => $"{UiLanguage.Get(source)} · {current}")) { Name = "InspectorQueue" });
        void Set(int? value) => SequenceEditor.Commit(s => clip is null
            ? TimelineProperties.ChangeTrack(s, track.Id, t => t with { RenderQueue = value })
            : TimelineProperties.ChangeClip(s, clip.Id, c => c with { RenderQueue = value, QueueSourceId = value.HasValue ? c.QueueSourceId : null }));
        var field = SequenceNumber(UiLanguage.Resource("MaterialQueue"), current, value => Set(checked((int)value)), panel: panel);
        var reset = WorkbenchIcon.Button("Refresh", "QueueReset", () => Set(null));
        reset.Name = "QueueReset";
        reset.IsEnabled = manual.HasValue || clip?.QueueSourceId is not null;
        Grid.SetColumn(reset, 2);
        field.Children.Add(reset);
        if (clip is not null)
        {
            var items = Document.Resources.Where(r => clip.Effects.Any(e => e.Material?.MaterialId == r.Id)).ToArray();
            if (items.Length > 0)
            {
                var target = new AssetReferenceField(clip.Id, nameof(Clip.QueueSourceId),
                    ["Material"], clip.QueueSourceId, true)
                {
                    Locked = TimelineProperties.IsLocked(Document.Sequence, track)
                };
                var picker = ReferencePicker(target, [(null, UiLanguage.Get("QueueTrack")),
                    .. items.Select(item => ((Guid?)item.Id, item.Name))], clip.QueueSourceId, "QueueSource",
                    selected => SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id,
                        current => current with { QueueSourceId = selected })));
                panel.Children.Add(new InspectorRow(UiLanguage.Resource("QueueSource"), picker));
            }
        }
    }
}
