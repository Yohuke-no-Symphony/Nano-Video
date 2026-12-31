using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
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

    private InspectorRow MaterialSlot(Guid owner, string field, string name)
    {
        var target = DescribeReference(Document, owner, field);
        var choices = Document.Resources.Where(item => !item.Missing && item.Extension == ".nvmat");
        return new InspectorRow(UiLanguage.Resource(field == nameof(Clip.ContentMaterial)
            ? "ComponentContentMaterial" : "ProjectMaterial"), ReferencePicker(target,
            [(null, UiLanguage.Get("ComponentAssetEmpty")), .. choices.Select(item => ((Guid?)item.Id, item.Name))],
            target.AssetId, name));
    }

    private (string Path, DateTime Modified, long Length, Task<SourceMediaInfo> Info)? contentProbe;

    private Task<SourceMediaInfo> ProbeContent(ProjectFile file, ProjectAsset asset)
    {
        var source = new FileInfo(AssetCatalog.ResolvePlayback(file, asset));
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

    private static readonly (ClipKind Kind, string Icon)[] builtinContent =
    [
        (ClipKind.Text, "TextLayer"),
        (ClipKind.Shape, "ShapeLayer"),
        (ClipKind.Adjustment, "AdjustmentLayer")
    ];

    private static ContentComponent? BuiltinContent(ProjectDocument document, Clip clip, ClipKind kind) =>
        LayerClips.Create(document, kind, UiLanguage.Get("Layer" + kind), clip.Start, clip.Duration).ComponentStack.Content;

    private void AddContentMenu(InspectorCard card, Track track, Clip clip, CheckBox preserveSound)
    {
        var editable = !TimelineProperties.IsLocked(Document.Sequence, track);
        var replace = card.AddMenu("Layers", "ComponentReplace", null);
        replace.IsEnabled = editable;
        foreach (var (kind, icon) in builtinContent)
        {
            if (kind == clip.Kind)
            {
                continue;
            }
            var item = AddInspectorMenu(card, icon, "Layer" + kind,
                () => ReplacePrimaryContent(clip, preserveSound, BuiltinContent(Document, clip, kind)),
                editable, parent: replace);
            item.Name = "Content" + kind;
        }
        if (clip.Kind != ClipKind.Empty)
        {
            AddInspectorMenu(card, "Trash", "ComponentRemoveContent",
                () => ReplacePrimaryContent(clip, preserveSound, null), editable);
        }
    }

    private void ReplacePrimaryContent(Clip clip, CheckBox preserveSound, ContentComponent? source, double? duration = null)
    {
        SequenceEditor.Commit(sequence =>
        {
            var next = ClipComponents.ReplaceContent(sequence, clip.Id, source,
                preserveSound.IsVisible && preserveSound.IsChecked == true, scripts: CurrentComponents,
                sourceDuration: duration, graphs: Document.Graphs);
            if (source is CompositionContent)
            {
                CompositionGraph.Validate(Document with { Sequence = next });
            }
            return next;
        });
    }

    private void InspectPrimaryContent(Track track, Clip clip, CheckBox preserveSound)
    {
        var document = Document;
        var locked = TimelineProperties.IsLocked(document.Sequence, track);
        preserveSound.IsEnabled = !locked;
        if (clip.Kind == ClipKind.Video && clip.HasSound && File is { } file &&
            document.Assets.FirstOrDefault(a => a.Id == clip.AssetId) is { } video)
        {
            _ = CheckOriginalAudioAsync(file, video, preserveSound);
        }
        void Replace(ContentComponent? source, double? duration = null)
        {
            if (!locked && ReferenceEquals(Document, document))
            {
                ReplacePrimaryContent(clip, preserveSound, source, duration);
            }
        }
        var sourceRow = new InspectorRow(UiLanguage.Resource("InspectorSource"),
            PrimarySourcePicker(document, clip, locked, Replace));
        properties.Children.Add(sourceRow);
        if (clip.Rig is { } rig)
        {
            InspectRig(track, clip, rig, locked);
        }
        if (clip.Kind is ClipKind.Video or ClipKind.Audio or ClipKind.Image or ClipKind.Midi)
        {
            VariableBinding(sourceRow, clip.Id, nameof(Clip.AssetId));
        }
        if (clip.ExtendSource)
        {
            properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentShortSource")));
        }
        properties.Children.Add(preserveSound);
        InspectSuspendedGenerators(clip, locked, source => Replace(source));
        InspectSuspendedRigs(clip, locked, source => Replace(source));
        InspectSuspendedOverrides(clip, locked);
        if (clip.ContentMaterial is null && ComponentCatalog.Get(EffectRole.ContentMaterial).Compatible(clip.Kind))
        {
            properties.Children.Add(MaterialSlot(clip.Id, nameof(Clip.ContentMaterial), "ContentMaterial"));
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
            // Missing or damaged media can be replaced but cannot supply a valid audio track.
            preserveSound.IsVisible = false;
        }
    }

    private AssetReferencePicker PrimarySourcePicker(ProjectDocument document, Clip clip, bool locked,
        Action<ContentComponent?, double?> replace)
    {
        var compositions = CompositionGraph.Candidates(document);
        var generators = document.Graphs.Where(graph => graph.Kind == GraphKind.Generator && graph.HasTimelineOutput).ToArray();
        var selected = clip.AssetId ?? clip.CompositionId ?? clip.Generator?.GraphId ?? clip.Rig?.RigId;
        var target = new AssetReferenceField(clip.Id, nameof(ClipComponentStack.Content),
            ["Image", "Video", "Audio", "Midi", "Timeline", "Graph", "Rig"], selected, true) { Locked = locked };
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
            .. generators.Select(graph => ((Guid?)graph.Id, graph.Name)),
            .. document.Resources.Where(r => r.Extension == ".nvrig" && !r.Missing).Select(r => ((Guid?)r.Id, r.Name)),
            (null, UiLanguage.Get("ComponentAssetEmpty"))
        ];
        var builtins = builtinContent.Select(entry => new BuiltinChoice(entry.Kind.ToString(),
            UiLanguage.Get("Layer" + entry.Kind), entry.Icon, clip.Kind == entry.Kind,
            () => replace(BuiltinContent(document, clip, entry.Kind), null))).ToArray();
        var initial = -1;
        AssetReferencePicker picker = null!;
        picker = ReferencePicker(target, options, selected, name, id => _ = RunAsync(() => AssignAsync(id)),
            builtins: builtins);
        initial = picker.Picker.SelectedIndex;
        return picker;

        async Task AssignAsync(Guid? id)
        {
            picker.IsEnabled = false;
            try
            {
                if (id is null)
                {
                    replace(null, null);
                }
                else if (document.Resources.FirstOrDefault(r => r.Id == id && r.Extension == ".nvrig") is { } rig)
                {
                    replace(new RigContent { Instance = new(rig.Id) }, null);
                }
                else if (compositions.FirstOrDefault(item => item.Id == id) is { } child)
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
        var choices = Document.Graphs.Concat(GraphPresets.All).Where(candidate => candidate.Kind == kind && candidate.HasTimelineOutput)
            .Select(candidate => ((Guid?)candidate.Id, GraphPresets.NameId(candidate) is { } id
                ? UiLanguage.Get(id) : candidate.Name)).ToList();
        if (target.CanClear)
        {
            choices.Insert(0, (null, UiLanguage.Get("ComponentAssetEmpty")));
        }
        effects.Children.Add(new InspectorRow(UiLanguage.Resource("Panel.Graph"),
            ReferencePicker(target, [.. choices], target.AssetId, "EffectGraph")));
        if (graph is null)
        {
            if (effect.GraphId != Guid.Empty)
            {
                effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceMissing")));
            }
            var create = Button(UiLanguage.Resource("ComponentCreateGraph"),
                () => _ = RunAsync(() => CreateGraphAsync(false, kind, effect.Id)));
            create.Name = "CreateComponentGraph";
            effects.Children.Add(create);
        }
    }

    private void ComponentGraphActions(InspectorCard card, EffectInstance effect, GraphAsset graph, bool editable)
    {
        AddInspectorMenu(card, "Open", "SequenceEditEffect", () => SequenceEditor.Open(graph.Id), editable);
        AddInspectorMenu(card, "Copy", "SequenceDuplicate", () => _ = RunAsync(() =>
        {
            var next = DuplicateGraph(Document, graph.Id, out var copy);
            var sequence = TimelineProperties.ChangeEffect(next.Sequence, effect.Id, e => e with { GraphId = copy });
            Edit(next with { Sequence = sequence });
            SequenceEditor.Open(copy);
            return Task.CompletedTask;
        }), editable);
    }
}
