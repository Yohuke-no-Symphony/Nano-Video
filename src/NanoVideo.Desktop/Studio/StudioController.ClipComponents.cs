using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void AddBuiltInComponents(MenuFlyout menu, Track track, Clip clip)
    {
        var pin = buildingInspector;
        foreach (var descriptor in ComponentCatalog.All)
        {
            var enabled = descriptor.CanAttach(clip);
            var item = WorkbenchMenu.Item("Effect", UiLanguage.Get(descriptor.LabelId), () =>
            {
                var instance = descriptor.Create(Guid.NewGuid());
                SequenceEditor.Commit(sequence => ClipComponents.Attach(sequence, clip.Id, instance));
                if (Document.Sequence.Tracks.Any(t => TimelineProperties.Instances(t).Any(e => e.Id == instance.Id)))
                {
                    if (pin is null)
                    {
                        SequenceEditor.Select(new(track.Id, clip.Id, instance.Id));
                        ShowComponent(instance.Id);
                    }
                    else
                    {
                        pin.Selection = new(track.Id, clip.Id, instance.Id);
                        RefreshPinned(pin);
                    }
                }
            }, enabled);
            item.Name = "Add" + descriptor.Role;
            menu.Items.Add(item);
        }
    }

    private static MaterialInstance? SelectMaterial(ProjectDocument document, MaterialInstance? current, Guid? id)
    {
        if (!id.HasValue)
        {
            return null;
        }
        var next = document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing && r.Extension == ".nvmat")
            ?? throw ReferenceChanged();
        using var program = LoadMaterial(document, ReadMaterial(next));
        return current is null ? new(next.Id) : current with { MaterialId = next.Id };
    }

    private void MaterialSlot(Panel panel, Guid owner, string field, string name)
    {
        var target = DescribeReference(Document, owner, field);
        var choices = Document.Resources.Where(item => !item.Missing && item.Extension == ".nvmat");
        panel.Children.Add(new InspectorRow(UiLanguage.Resource(field == nameof(Clip.ContentMaterial)
            ? "ComponentContentMaterial" : "ProjectMaterial"), ReferencePicker(target,
            [(null, UiLanguage.Get("ComponentAssetEmpty")), .. choices.Select(item => ((Guid?)item.Id, item.Name))],
            target.AssetId, name)));
    }

    private (string Path, DateTime Modified, long Length, Task<SourceMediaInfo> Info)? contentProbe;

    private Task<SourceMediaInfo> ProbeContent(ProjectFile file, ProjectAsset asset)
    {
        var source = new FileInfo(AssetCatalog.Resolve(file, asset));
        if (!source.Exists)
        {
            throw ReferenceChanged();
        }
        if (contentProbe is { } last && last.Path == source.FullName && last.Length == source.Length &&
            last.Modified == source.LastWriteTimeUtc && !last.Info.IsFaulted && !last.Info.IsCanceled)
        {
            return last.Info;
        }
        var info = Operations.RunAsync("Tasks.ReadMedia",
            context => SourceMediaInfo.ReadAsync(file, asset, context.CancellationToken),
            restrictEditing: false, canCancel: true, keepHistory: false);
        contentProbe = (source.FullName, source.LastWriteTimeUtc, source.Length, info);
        return info;
    }

    private void InspectPrimaryContent(Track track, Clip clip)
    {
        var document = Document;
        var locked = TimelineProperties.IsLocked(document.Sequence, track);
        var preserveSound = new CheckBox
        {
            Name = "PreserveOriginalAudio", Content = UiLanguage.Get("ComponentKeepSound"),
            IsVisible = false, IsEnabled = !locked
        };
        if (clip.Kind == ClipKind.Video && clip.HasSound && File is { } file &&
            document.Assets.FirstOrDefault(a => a.Id == clip.AssetId) is { } video)
        {
            _ = CheckOriginalAudioAsync(file, video, preserveSound);
        }
        void Replace(ContentComponent? source, double? duration = null)
        {
            if (locked || !ReferenceEquals(Document, document))
            {
                return;
            }
            SequenceEditor.Commit(sequence =>
            {
                var next = ClipComponents.ReplaceContent(sequence, clip.Id, source,
                    preserveSound.IsVisible && preserveSound.IsChecked == true, scripts: CurrentComponents,
                    sourceDuration: duration, graphs: document.Graphs);
                if (source is CompositionContent)
                {
                    CompositionGraph.Validate(document with { Sequence = next });
                }
                return next;
            });
        }
        var replace = new MenuFlyout();
        foreach (var kind in new[] { ClipKind.Text, ClipKind.Shape, ClipKind.Adjustment, ClipKind.Empty })
        {
            if (kind == clip.Kind)
            {
                continue;
            }
            var label = kind == ClipKind.Empty ? "ComponentRemoveContent" : "Layer" + kind;
            var item = WorkbenchMenu.Item(kind == ClipKind.Empty ? "Trash" : "Layers", UiLanguage.Get(label), () =>
                Replace(LayerClips.Create(document, kind, UiLanguage.Get(label), clip.Start, clip.Duration).ComponentStack.Content));
            item.Name = "Content" + kind;
            replace.Items.Add(item);
        }
        var action = WorkbenchIcon.Button("More", "ComponentReplace", () => { });
        action.Name = "ReplaceContent";
        action.IsEnabled = !locked;
        action.Flyout = replace;
        Section("Layers", UiLanguage.Resource("ClipPrimaryContent"), action);
        if (clip.Kind != ClipKind.Empty)
        {
            SequenceFlag(UiLanguage.Resource("ComponentSourceEnabled"), !clip.ContentDisabled, value =>
                SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id, c => c with { ContentDisabled = !value })));
        }
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorSource"),
            PrimarySourcePicker(document, clip, locked, Replace)));
        if (clip.ExtendSource)
        {
            properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentShortSource")));
        }
        properties.Children.Add(preserveSound);
        InspectSuspendedGenerators(clip, locked, source => Replace(source));
        InspectSuspendedOverrides(clip, locked);
        if (ComponentCatalog.Get(EffectRole.ContentMaterial).Compatible(clip.Kind))
        {
            MaterialSlot(properties, clip.Id, nameof(Clip.ContentMaterial), "ContentMaterial");
            if (clip.ContentMaterial is { } material)
            {
                var pin = buildingInspector;
                properties.Children.Add(Button(UiLanguage.Resource("ComponentInspect"), () =>
                {
                    if (pin is null)
                    {
                        SequenceEditor.Select(new(track.Id, clip.Id, material.Id));
                        ShowComponent(material.Id);
                    }
                    else
                    {
                        pin.Selection = new(track.Id, clip.Id, material.Id);
                        RefreshPinned(pin);
                    }
                }));
            }
        }
    }

    private async Task CheckOriginalAudioAsync(ProjectFile file, ProjectAsset asset, CheckBox preserveSound)
    {
        try
        {
            preserveSound.IsVisible = (await ProbeContent(file, asset)).HasAudio;
        }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or IOException or
            InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            // 缺失或损坏的原素材仍允许替换，但不能分离出有效音轨。
            preserveSound.IsVisible = false;
        }
    }

    private AssetReferencePicker PrimarySourcePicker(ProjectDocument document, Clip clip, bool locked,
        Action<ContentComponent?, double?> replace)
    {
        var compositions = CompositionGraph.Candidates(document);
        var generators = document.Graphs.Where(graph => graph.Kind == GraphKind.Generator).ToArray();
        var selected = clip.AssetId ?? clip.CompositionId ?? clip.Generator?.GraphId;
        var target = new AssetReferenceField(clip.Id, nameof(ClipComponentStack.Content),
            ["Image", "Video", "Audio", "Midi", "Timeline", "Graph"], selected, false) { Locked = locked };
        var name = clip.Kind switch
        {
            ClipKind.Image or ClipKind.Video or ClipKind.Audio or ClipKind.Midi => "InspectorClipSource",
            ClipKind.Composition => "InspectorCompositionSource",
            _ => "ContentSource"
        };
        (Guid? Id, string Name)[] options =
        [
            .. document.Assets.Select(asset => ((Guid?)asset.Id, asset.Name)),
            .. compositions.Select(timeline => ((Guid?)timeline.Id, timeline.Name)),
            .. generators.Select(graph => ((Guid?)graph.Id, graph.Name))
        ];
        var initial = Array.FindIndex(options, choice => choice.Id == selected);
        AssetReferencePicker picker = null!;
        picker = ReferencePicker(target, options, selected, name, id => _ = RunAsync(() => AssignAsync(id)));
        if (selected is null)
        {
            var label = clip.Kind is ClipKind.Shape or ClipKind.Text or ClipKind.Adjustment
                ? "Layer" + clip.Kind : "ComponentAssetEmpty";
            picker.Picker.PlaceholderText = UiLanguage.Get(label);
        }
        return picker;

        async Task AssignAsync(Guid? id)
        {
            picker.IsEnabled = false;
            try
            {
                if (compositions.FirstOrDefault(item => item.Id == id) is { } child)
                {
                    var length = SequenceEditor.CompositionDuration(child);
                    replace(new CompositionContent { CompositionId = child.Id }, length > 0 ? length : null);
                }
                else if (generators.FirstOrDefault(item => item.Id == id) is { } graph)
                {
                    replace(new GeneratorContent { Generator = LayerEffectApplication.Create(document, graph) }, null);
                }
                else if (File is { } file && document.Assets.FirstOrDefault(item => item.Id == id) is { } asset)
                {
                    var info = asset.Kind == AssetKind.Image ? null : await ProbeContent(file, asset);
                    if (File != file || !ReferenceEquals(Document, document))
                    {
                        return;
                    }
                    replace(asset.Kind switch
                    {
                        AssetKind.Video => new MovieContent { AssetId = id, IncludeAudio = info!.HasAudio },
                        AssetKind.Image => new ImageContent { AssetId = id },
                        AssetKind.Audio => new AudioContent { AssetId = id },
                        AssetKind.Midi => new MidiContent { AssetId = id },
                        _ => throw ReferenceChanged()
                    }, info?.Duration);
                }
            }
            finally
            {
                if (ReferenceEquals(Document, document))
                {
                    picker.Picker.SelectedIndex = initial;
                    picker.IsEnabled = !locked;
                }
            }
        }
    }

    private void InspectComponentGraph(EffectInstance effect, GraphAsset? graph, GraphKind kind)
    {
        var target = DescribeReference(Document, effect.Id, nameof(EffectInstance.GraphId));
        var choices = Document.Graphs.Concat(GraphPresets.All).Where(candidate => candidate.Kind == kind)
            .Select(candidate => ((Guid?)candidate.Id, GraphPresets.NameId(candidate) is { } id
                ? UiLanguage.Get(id) : candidate.Name)).ToList();
        if (target.CanClear)
        {
            choices.Insert(0, (null, UiLanguage.Get("ComponentAssetEmpty")));
        }
        effects.Children.Add(new InspectorRow(UiLanguage.Resource("Panel.Graph"),
            ReferencePicker(target, [.. choices], target.AssetId, "EffectGraph")));
        var actions = new WrapPanel();
        if (graph is null)
        {
            if (effect.GraphId != Guid.Empty)
            {
                effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceMissing")));
            }
            var create = Button(UiLanguage.Resource("ComponentCreateGraph"),
                () => _ = RunAsync(() => CreateGraphAsync(false, kind, effect.Id)));
            create.Name = "CreateComponentGraph";
            actions.Children.Add(create);
        }
        else
        {
            actions.Children.Add(Button(UiLanguage.Resource("SequenceEditEffect"), () => SequenceEditor.Open(graph.Id)));
            actions.Children.Add(Button(UiLanguage.Resource("SequenceDuplicate"), () => _ = RunAsync(() =>
            {
                var next = DuplicateGraph(Document, graph.Id, out var copy);
                var sequence = TimelineProperties.ChangeEffect(next.Sequence, effect.Id, e => e with { GraphId = copy });
                Edit(next with { Sequence = sequence });
                SequenceEditor.Open(copy);
                return Task.CompletedTask;
            })));
        }
        effects.Children.Add(actions);
    }
}
