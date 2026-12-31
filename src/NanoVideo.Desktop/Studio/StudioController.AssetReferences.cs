using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Music;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using ProjectAssetType = NanoVideo.Core.Assets.AssetType;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal AssetReferenceField DescribeReference(ProjectDocument document, Guid objectId, string field,
        CompositionAddress? address = null, Guid? graphId = null) => ReferenceBinding(document, objectId, field, address, graphId).Field;

    internal ProjectDocument SetReference(ProjectDocument document, Guid objectId, string field, Guid? assetId,
        CompositionAddress? address = null, Guid? graphId = null)
    {
        var binding = ReferenceBinding(document, objectId, field, address, graphId);
        var descriptor = binding.Field;
        if (descriptor.Locked)
        {
            throw new InvalidOperationException(UiLanguage.Get("InspectorFieldLocked"));
        }
        if (assetId is { } id)
        {
            if (descriptor.AcceptsTimeline(document.Sequence, id))
            {
                return Apply();
            }
            // A dry run or an in-progress batch can see assets that are not in the displayed tree yet.
            var item = ReferenceEquals(document, Document) ? assets.Model.Describe(id) :
                AssetDatabase.DescribeAssets(document).FirstOrDefault(asset => asset.Id == id) ?? DefaultFonts.Describe(id);
            if (item is null && GraphPresets.All.FirstOrDefault(graph => graph.Id == id) is { } preset)
            {
                item = new(id, preset.Name, ProjectAssetType.Graph, null, Guid.Empty, "", GraphKind: preset.Kind);
            }
            if (CheckCandidate(document, descriptor, item, true) is { } reason)
            {
                throw new InvalidOperationException(reason);
            }
        }
        else if (!descriptor.CanClear)
        {
            throw WrongAsset(descriptor.AcceptedTypes);
        }
        return Apply();

        ProjectDocument Apply()
        {
            // Explicitly choosing the source value creates an override. Repeating a stored choice creates no history entry.
            var unchanged = descriptor.IsInherited ? assetId is null :
                !descriptor.HasAdditionalBindings && descriptor.AssetId == assetId;
            return unchanged ? document : binding.Write(assetId);
        }
    }

    private static InvalidOperationException ReferenceChanged() => new(UiLanguage.Get("InspectorReferenceGone"));

    private static InvalidOperationException WrongAsset(string[] types) =>
        new(UiLanguage.Format("InspectorNeedAsset", string.Join(" / ", types.Select(ReferenceType))));

    private static string ReferenceType(string type) => type switch
    {
        "TextStyle" => ".nvstyle",
        "Material" => ".nvmat",
        "Timeline" => ".nvtimeline",
        "Rig" => ".nvrig",
        "RigPose" => UiLanguage.Get("Rig.Pose"),
        "RigAnimation" => ".nvanim",
        "RigAnimator" => ".nvcontroller",
        "Graph" => ".nvgraph",
        "Shader" => "HLSL",
        "Script" => "C#",
        "Font" => UiLanguage.Get("StyleProjectFont"),
        "Clip" => UiLanguage.Get("SequenceClip"),
        "Track" => UiLanguage.Get("SequenceTrack"),
        "Audio" => UiLanguage.Get("AssetAudio"),
        "Image" => UiLanguage.Get("AssetImages"),
        "Video" => UiLanguage.Get("AssetVideos"),
        "Midi" => "MIDI",
        _ => type
    };

    private string? CheckCandidate(AssetReferenceField field, AssetTreeRow row, bool inspectContents)
    {
        if (assets.Model.Find(row.Id) != row || row.ReadOnly && row.PresetId is null && row.Origin is null)
        {
            return UiLanguage.Get("InspectorReferenceGone");
        }
        return CheckCandidate(Document, field, assets.Model.Describe(row.Id), inspectContents);
    }

    private string? CheckCandidate(ProjectDocument document, AssetReferenceField field, AssetInfo? item, bool inspectContents)
    {
        if (field.Locked)
        {
            return UiLanguage.Get("InspectorFieldLocked");
        }
        if (item is not { Missing: false })
        {
            return UiLanguage.Get("InspectorReferenceGone");
        }
        var type = item.Type switch
        {
            ProjectAssetType.ShaderInclude => "Include",
            ProjectAssetType.Resource => "File",
            _ => item.Type.ToString()
        };
        // Rig files are catalogued as Resource or DataAsset but have distinct picker types.
        var resourceType = item.Type is ProjectAssetType.Resource or ProjectAssetType.DataAsset && item.Path is { } resourcePath
            ? AssetTreeRow.ResourceType(Path.GetExtension(resourcePath).ToLowerInvariant()) : null;
        var resource = item.ParentAssetId.HasValue || field.AcceptedTypes.Contains("RigPose")
            ? document.Resources.FirstOrDefault(entry => entry.Id == item.Id) : null;
        if (!field.AcceptedTypes.Contains(type) && (item.DataType is null || !field.AcceptedTypes.Contains(item.DataType)) &&
            (resourceType is null || !field.AcceptedTypes.Contains(resourceType)) &&
            !(resource is not null && field.AcceptedTypes.Contains("RigPose") && RigResources.IsPose(resource)))
        {
            return WrongAsset(field.AcceptedTypes).Message;
        }
        // New graphs reach disk on first save. Check the disk state of existing graphs.
        if (!inspectContents || item.Type == ProjectAssetType.Graph && document.GraphFiles.All(reference => reference.Id != item.Id) ||
            item.Type == ProjectAssetType.Timeline && document.TimelineFiles.All(reference => reference.Id != item.Id))
        {
            return null;
        }
        var physicalPath = resource?.PhysicalPath ?? item.Path;
        var location = File is { } file && physicalPath is { } relative ? AssetDisk.Resolve(file.DirectoryPath, relative) :
            physicalPath ?? (item.Type == ProjectAssetType.Font ? DefaultFonts.PathFor(item.Id) : null);
        if (location is { Length: > 0 } path)
        {
            if (!System.IO.File.Exists(path))
            {
                return UiLanguage.Get("Missing");
            }
            if (item.Type == ProjectAssetType.Font && !FontResolver.IsValid(path, 0))
            {
                return UiLanguage.Get("InspectorInvalidFont");
            }
            if (field.RequiresAudio && item.Type is ProjectAssetType.Video or ProjectAssetType.Audio &&
                !MediaProbe.ReadAsync(path).GetAwaiter().GetResult().HasAudio)
            {
                return UiLanguage.Get("SourceNoAudio");
            }
        }
        return null;
    }

    private AssetReferenceBinding ReferenceBinding(ProjectDocument document, Guid id, string field, CompositionAddress? address,
        Guid? graphId = null)
    {
        if (graphId.HasValue)
        {
            var definition = document.Graphs.SingleOrDefault(g => g.Id == graphId) ?? throw ReferenceChanged();
            var target = definition.Graph.Nodes.SingleOrDefault(n => n.Id == id) ?? throw ReferenceChanged();
            return NodeReference(document, definition, target, field);
        }
        var sequence = document.Sequence;
        if (address is null && field == nameof(MusicController.AssetId) &&
            sequence.Controllers.FirstOrDefault(c => c.Id == id) is { } controller)
        {
            return new(new(id, field, ["Audio", "Video", "Midi"], controller.AssetId, false) { RequiresAudio = true }, value =>
            {
                var media = document.Assets.SingleOrDefault(a => a.Id == value) ?? throw ReferenceChanged();
                var origin = new MusicOrigin(media.Name, null, media.Id, [media]);
                return document with
                {
                    Sequence = sequence with
                    {
                        Controllers = sequence.Controllers.Select(c => c.Id == id ? origin.Apply(c) : c).ToArray()
                    }
                };
            });
        }
        if (address is null && document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) is { } asset)
        {
            return ResourceReference(document, asset, field);
        }
        foreach (var track in sequence.Tracks)
        {
            if (address is null && (field == nameof(ScriptComponent.ScriptId) || field.StartsWith("Objects.", StringComparison.Ordinal)))
            {
                var owner = track.Clips.FirstOrDefault(c => c.Components.Any(component => component.Id == id));
                if ((owner?.Components ?? track.Components).FirstOrDefault(component => component.Id == id) is { } component)
                {
                    return field == nameof(ScriptComponent.ScriptId)
                        ? ComponentReference(document, track, owner, component)
                        : ComponentObjectReference(document, track, owner, component, field);
                }
            }
            if (track.Clips.FirstOrDefault(c => c.Id == id) is { } clip)
            {
                var locked = TimelineProperties.IsLocked(sequence, track);
                if (address is not null)
                {
                    return InstanceReference(document, clip, field, address, locked);
                }
                ProjectDocument Replace(Clip next) => document with
                {
                    Sequence = TimelineProperties.ChangeClip(sequence, clip.Id, _ => next)
                };
                if (field == nameof(Clip.ContentMaterial) && ComponentCatalog.Get(EffectRole.ContentMaterial).Compatible(clip.Kind))
                {
                    return new(new(id, field, ["Material"], clip.ContentMaterial?.Material?.MaterialId, true) { Locked = locked },
                        value => document with
                        {
                            Sequence = ClipComponents.AssignMaterial(sequence, id,
                                SelectMaterial(document, clip.ContentMaterial?.Material, value))
                        });
                }
                if (clip.Text is { } text)
                {
                    if (field == nameof(TextLayer.StyleId))
                    {
                        return new(new(id, field, ["TextStyle"], text.StyleId, true) { Locked = locked }, value =>
                            Replace(clip with { Text = ApplyTextReference(document, text, value) }));
                    }
                    if (field == nameof(TextStyle.FontAssetId))
                    {
                        var resolved = TextStyles.Resolve(text, document.Resources);
                        return new(new(id, field, ["Font"], resolved.FontAssetId, true)
                        {
                            Locked = locked, InheritedFrom = text.StyleId,
                            IsOverride = text.Overrides.Contains(field) || text.Overrides.Contains(nameof(TextStyle.FaceIndex))
                        }, value =>
                        {
                            var changed = TextStyles.SetFont(text, value, document.Resources);
                            return changed == text ? document : Replace(clip with { Text = changed });
                        });
                    }
                }
                if (field == nameof(Clip.AssetId) && clip.Kind is ClipKind.Image or ClipKind.Video or ClipKind.Audio or ClipKind.Midi)
                {
                    return new(new(id, field, [clip.Kind.ToString()], clip.AssetId, false)
                    {
                        Locked = locked, RequiresAudio = clip.Kind == ClipKind.Audio || clip.Kind == ClipKind.Video && clip.IncludeAudio
                    }, value => Replace(clip with { AssetId = value }));
                }
                if (field == nameof(Clip.CompositionId) && clip.Kind == ClipKind.Composition)
                {
                    return new(new(id, field, ["Timeline"], clip.CompositionId, false) { Locked = locked }, value =>
                    {
                        var child = document.Timelines.SingleOrDefault(timeline => timeline.Id == value) ?? throw ReferenceChanged();
                        var duration = SequenceEditor.CompositionDuration(child);
                        var updated = ClipComponents.ReplaceContent(sequence, clip.Id,
                            new CompositionContent { CompositionId = value, IncludeAudio = clip.IncludeAudio, Enabled = !clip.ContentDisabled },
                            scripts: CurrentComponents, sourceDuration: duration > 0 ? duration : null);
                        var changed = document with { Sequence = updated };
                        CompositionGraph.Validate(changed);
                        return changed;
                    });
                }
                break;
            }
            if (address is null && TimelineProperties.Instances(track).FirstOrDefault(e => e.Id == id) is { } effect)
            {
                return EffectReference(document, track, effect, field);
            }
        }
        if (address is null)
        {
            foreach (var graph in document.Graphs)
            {
                if (graph.Graph.Nodes.FirstOrDefault(n => n.Id == id) is { } node)
                {
                    return NodeReference(document, graph, node, field);
                }
            }
        }
        throw ReferenceChanged();
    }

    private static TextLayer ApplyTextReference(ProjectDocument document, TextLayer text, Guid? id)
    {
        if (text.StyleId == id)
        {
            return text;
        }
        if (!id.HasValue)
        {
            return TextStyles.Resolve(text, document.Resources) with { StyleId = null, Overrides = [] };
        }
        var resource = document.Resources.SingleOrDefault(r => r.Id == id && !r.Missing && r.Extension == ".nvstyle")
            ?? throw ReferenceChanged();
        return TextStyles.Apply(text, ReadStyle(resource), id);
    }

    private AssetReferenceBinding InstanceReference(ProjectDocument document, Clip clip, string field, CompositionAddress address, bool locked)
    {
        if (field != address.Target.Property || clip.CompositionId is not { } child)
        {
            throw ReferenceChanged();
        }
        var source = CompositionGraph.Resolve(document, clip with { TextOverrides = [], ImageOverrides = [], PropertyOverrides = [] });
        var definition = CompositionFields(source, [address]).SingleOrDefault(f => f.Address == address)
            ?? throw ReferenceChanged();
        var legacy = CompositionProperties.Published(source.Sequence).Any(p => p.Id == address.Target.ObjectId && p.Address == address);
        var local = CompositionProperties.Local(clip, address);
        var types = definition.ProjectFont ? ["Font"] : Enum.GetValues<AssetKind>().Where(definition.Accepts).Select(k => k.ToString()).ToArray();
        if (types.Length == 0)
        {
            throw ReferenceChanged();
        }
        var value = definition.ProjectFont ? local?.FontAssetId : local?.AssetId;
        return new(new(clip.Id, field, types, value ?? definition.AssetId, true)
        {
            Address = address, Locked = locked, InheritedFrom = child, IsOverride = value.HasValue,
            RequiresAudio = definition.AssetKind == AssetKind.Audio
        }, id => document with
        {
            Sequence = TimelineProperties.ChangeClip(document.Sequence, clip.Id, c =>
                CompositionProperties.Change(c, address, p => definition.ProjectFont ?
                    p with { FontAssetId = id } : p with { AssetId = id }, legacy))
        });
    }
}
