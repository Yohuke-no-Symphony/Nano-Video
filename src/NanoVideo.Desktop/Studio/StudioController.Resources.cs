using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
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
    private Guid? selectedStyle;

    private void SaveInspectorResource(ProjectResource item, string source)
    {
        _ = RunAsync(() =>
        {
            if (Document.Resources.FirstOrDefault(r => r.Id == item.Id) != item)
            {
                throw new IOException(UiLanguage.Get("ScriptSaveAgain"));
            }
            SaveResource(item with { Source = source });
            return Task.CompletedTask;
        });
    }

    private void SaveResource(ProjectResource item)
    {
        if (item.Missing)
        {
            throw new IOException(UiLanguage.Format("ScriptRestoreMissing", item.Name));
        }
        var resources = Document.Resources.Where(r => r.Id != item.Id).Append(item).ToArray();
        var next = Document with { Resources = resources };
        if (File is { } file)
        {
            next = AssetDatabase.SaveResources(file with { Document = next }).Document;
        }
        Edit(next);
        RememberAssetState();
    }

    private ProjectResource CreateResource(string label, string extension, Func<Guid, string> source)
    {
        var folder = AssetFolders.RelativePath(Document, assets.Model.CurrentFolder);
        var path = $"{folder}/{label}{extension}";
        var number = 1;
        while (Document.Resources.Any(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ||
            File is { } file && System.IO.File.Exists(Path.Combine(file.DirectoryPath, path)))
        {
            path = $"{folder}/{label} {++number}{extension}";
        }
        var id = Guid.NewGuid();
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
        if (command == "NewInclude")
        {
            var include = CreateResource("Include", ".hlsli", _ => HlslTemplates.INCLUDE);
            await OpenCodeAsync(include.Id);
            return;
        }
        if (command == "NewStyle")
        {
            var style = CurrentStyle();
            var created = CreateResource(UiLanguage.Get("ProjectTextStyle"), ".nvstyle",
                key => JsonSerializer.Serialize(new TextStyleAsset(key, style), resourceJson));
            selectedStyle = created.Id;
            EditStyleResource(created);
            return;
        }
        if (command == "NewMaterial")
        {
            var shader = Document.Scripts.FirstOrDefault(s => s.Id == id && s.Kind == "Shader") ??
                Document.Scripts.FirstOrDefault(s => !s.Missing && s.Kind == "Shader");
            var created = CreateResource(shader?.Label ?? UiLanguage.Get("ProjectMaterial"), ".nvmat",
                key => JsonSerializer.Serialize(new MaterialAsset(key, shader?.Id ?? Guid.Empty), resourceJson));
            InspectMaterial(created);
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
            selectedStyle = item.Id;
            if (command == "Open")
            {
                EditStyleResource(item);
            }
            else if (command == "Capture")
            {
                RequireTextSelection();
                SaveResource(item with { Source = JsonSerializer.Serialize(new TextStyleAsset(item.Id, CurrentStyle()), resourceJson) });
            }
            else
            {
                var preset = ReadStyle(item);
                ChangeTextSelection(layer => TextStyles.Apply(layer, preset, command == "Link" ? item.Id : null));
                Window.ShowPanel(WorkbenchPanel.Styles);
            }
        }
        else if (item.Extension == ".nvmat")
        {
            if (command == "Insert" && CurrentDefinition is not null && !IsPreset)
            {
                var graph = GraphData;
                var x = graph.Nodes.Select(n => n.X).DefaultIfEmpty(-180).Max() + 260;
                var load = NodeCatalog.Create("LoadMaterial", x, 120) with { MaterialId = item.Id, Label = item.Name };
                var apply = NodeCatalog.Create("ApplyMaterial", x + 260, 120);
                ChangeGraph(graph with
                {
                    Nodes = [.. graph.Nodes, load, apply],
                    Connections = [.. graph.Connections, new(load.Id, "material", apply.Id, "material")]
                });
                Window.ShowPanel(WorkbenchPanel.Graph);
                editor.SelectNode(load.Id);
                editor.Canvas.Fit();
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
                var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(item.Id) };
                SequenceEditor.Commit(s => TimelineProperties.ChangeEffects(s, clip?.Id ?? track.Id, list => [.. list, effect]));
                SequenceEditor.Select(new(track.Id, clip?.Id, effect.Id));
            }
            else
            {
                InspectMaterial(item);
            }
        }
        else if (item.Extension is ".otf" or ".ttf" or ".ttc")
        {
            if (command == "Apply")
            {
                ChangeTextSelection(layer => TextStyles.Change(layer, layer with { FontAssetId = item.Id, FaceIndex = 0 },
                    [nameof(TextStyle.FontAssetId), nameof(TextStyle.FaceIndex)]));
                Window.ShowPanel(WorkbenchPanel.Styles);
            }
            else
            {
                properties.Children.Clear();
                Section("TextLayer", item.Name);
                properties.Children.Add(PreviewImage((canvas, size) => DrawStyle(canvas, size, new() { FontAssetId = item.Id })));
                properties.Children.Add(ResourceButton("ProjectApply", "Apply", item.Id));
                Window.ShowPanel(WorkbenchPanel.Properties);
            }
        }
    }

    private Button ResourceButton(string title, string command, Guid? id) =>
        Button(UiLanguage.Resource(title), () => _ = RunAsync(() => ResourceCommandAsync(command, id)));

    private static void SelectOption(Panel panel, UiLabel title, string[] choices, int current, Action<int> select)
    {
        var picker = new ComboBox { ItemsSource = choices, SelectedIndex = current, HorizontalAlignment = HorizontalAlignment.Stretch };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0 && picker.SelectedIndex != current)
            {
                select(picker.SelectedIndex);
            }
        };
        panel.Children.Add(new InspectorRow(title, picker));
    }

    internal static Image PreviewImage(Action<SKCanvas, SKSizeI> render)
    {
        var size = new SKSizeI(480, 180);
        using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
        surface.Canvas.Clear(new SKColor(29, 32, 38));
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

    private MaterialProgram LoadMaterial(MaterialAsset asset) => new(asset, id =>
    {
        var script = Document.Scripts.FirstOrDefault(s => s.Id == id && !s.Missing && s.Kind == "Shader")
            ?? throw new InvalidOperationException(UiLanguage.Get("MissingSource"));
        return ShaderIncludes.Expand(Document.Resources, script.Path ?? "", script.Source);
    });

    private void InspectQueue(Track track, Clip? clip)
    {
        var order = new RenderOrder(Document.Sequence, id =>
        {
            try
            {
                return Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) is { } item ? ReadMaterial(item).RenderQueue : null;
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                return null;
            }
        });
        var current = order.Resolve(track, clip);
        var manual = clip is null ? track.RenderQueue : clip.RenderQueue;
        var panel = new StackPanel { Spacing = 5 };
        var title = UiLanguage.Get(manual.HasValue ? "QueueManual" :
            clip is not null && track.RenderQueue.HasValue ? "QueueTrack" :
            clip?.QueueSourceId is not null && current != order.Automatic(track) ? "ProjectMaterial" : "QueueAutomatic");
        properties.Children.Add(new Expander { Header = $"{title} · {current}", Content = panel, HorizontalAlignment = HorizontalAlignment.Stretch });
        void Set(int? value) => SequenceEditor.Commit(s => clip is null
            ? TimelineProperties.ChangeTrack(s, track.Id, t => t with { RenderQueue = value })
            : TimelineProperties.ChangeClip(s, clip.Id, c => c with { RenderQueue = value, QueueSourceId = value.HasValue ? c.QueueSourceId : null }));
        SequenceNumber("Render Queue", current, value => Set(checked((int)value)), panel: panel);
        panel.Children.Add(Button(UiLanguage.Resource("QueueReset"), () => Set(null)));
        if (clip is not null)
        {
            var items = Document.Resources.Where(r => clip.Effects.Any(e => e.Material?.MaterialId == r.Id)).ToArray();
            if (items.Length > 0)
            {
                SelectOption(panel, UiLanguage.Resource("QueueSource"), [UiLanguage.Get("QueueTrack"), .. items.Select(i => i.Name)],
                    Array.FindIndex(items, i => i.Id == clip.QueueSourceId) + 1, index => SequenceEditor.Commit(s =>
                        TimelineProperties.ChangeClip(s, clip.Id, c => c with { QueueSourceId = index == 0 ? null : items[index - 1].Id })));
            }
        }
    }
}
