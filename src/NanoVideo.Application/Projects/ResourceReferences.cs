using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ResourceReferences
{
    // Rig validation deserializes meshes and animation keys. Keep only the IDs for this immutable resource revision.
    private static readonly ConditionalWeakTable<ProjectResource, IReadOnlyList<Guid>> rigDependencies = new();

    public static bool UsesAssetDirectory(ProjectDocument document)
    {
        static bool Uses(string source) => source.Contains("AssetDatabase", StringComparison.Ordinal) ||
            source.Contains("@resource-folder", StringComparison.Ordinal);

        return document.FrozenAssets is not null || document.Settings.Pages.Count != 0 ||
            document.Scripts.Any(script => !script.Missing && !script.IsEditorOnly && script.Kind != "Shader" && Uses(script.Source)) ||
            document.Graphs.SelectMany(graph => graph.Graph.Nodes).Concat(document.Graph?.Nodes ?? [])
                .Any(node => node is { Kind: "Code" or "Draw", ScriptId: null } && Uses(node.Source));
    }

    public static bool IsReferenced(ProjectDocument document, Guid id) =>
        DataReferences.Enumerate(document.Settings).Contains(id) || DrawResourceReferences.Uses(document, id) ||
        ProjectReferences.Sequences(document).Any(sequence =>
            ProjectReferences.Suspended(sequence).Any(item => item.CompositionId == id) ||
            ProjectReferences.SuspendedGenerators(sequence).Any(effect => effect.GraphId == id)) ||
        document.Resources.Select(r => r.Id).Concat(document.Scripts.Select(s => s.Id))
            .Concat(document.Graphs.Select(g => g.Id)).Concat(document.Timelines.Select(t => t.Id))
            .Append(document.TimelineId).Distinct().Any(owner => owner != id && Dependencies(document, owner).Contains(id));

    /// <summary>Collects direct asset references from drawing scripts for editing, deletion checks and undo. Freezing follows only connected active nodes.</summary>
    public static IReadOnlyCollection<Guid> DrawDependencies(ProjectDocument document, Guid scriptId) =>
        DrawResourceReferences.Dependencies(document, scriptId);

    public static IEnumerable<Guid> Dependencies(ProjectDocument document, Guid resourceId)
    {
        var resource = document.Resources.FirstOrDefault(item => item.Id == resourceId);
        if (resource is { Missing: false, Extension: ".nvasset" })
        {
            return DataReferences.Enumerate(resource);
        }
        if (resource is { Missing: false } && RigResources.Recognizes(resource))
        {
            try
            {
                return rigDependencies.GetValue(resource, static item => Array.AsReadOnly(RigResources.Dependencies(item).ToArray()));
            }
            catch (InvalidDataException)
            {
                // Keep unrelated assets editable. Active playback validates the complete binding.
                return [];
            }
        }
        if (resource is { Missing: false, Extension: ".nvmat" or ".nvstyle" })
        {
            return Parse(resource);
        }
        var script = document.Scripts.FirstOrDefault(s => s.Id == resourceId);
        if (resource?.Extension == ".axaml" || script is { Kind: not "Shader" })
        {
            return EditorViews.Dependencies(document, resource, script);
        }
        if (script?.Kind == "Shader" || resource?.Extension == ".hlsli")
        {
            var path = script?.Path ?? resource?.Path;
            return ShaderIncludes.Paths(path ?? "", script?.Source ?? resource!.Source)
                .SelectMany(name => document.Resources.Where(r => r.Path == name).Select(r => r.Id));
        }
        var graph = document.Graphs.FirstOrDefault(g => g.Id == resourceId);
        if (graph is not null)
        {
            var resources = graph.Graph.Nodes.Select(n => n.MaterialId).OfType<Guid>();
            if (graph.Kind is GraphKind.Shader or GraphKind.ShaderSubgraph)
            {
                resources = resources.Concat(graph.Graph.Nodes.Select(n => n.ScriptId).OfType<Guid>())
                    .Concat(graph.Graph.Nodes.Select(n => n.GraphId).OfType<Guid>())
                    .Concat(graph.Graph.Nodes.Select(n => n.AssetId).OfType<Guid>());
            }
            return resources.Concat(ProjectReferences.LayerDependencies(graph));
        }
        var sequence = resourceId == document.TimelineId ? document.Sequence :
            document.Timelines.FirstOrDefault(t => t.Id == resourceId)?.Sequence;
        return sequence is null ? [] : TimelineResources(sequence)
            .Concat(ProjectReferences.Suspended(sequence).Select(item => item.Edit.FontAssetId).OfType<Guid>());
    }

    internal static IEnumerable<Guid> TimelineResources(TimelineSequence sequence, bool includeMaterialTextures = true)
    {
        foreach (var reference in sequence.Blackboard.Variables.Select(v => v.DefaultValue.AssetId)
            .Concat(sequence.Tracks.SelectMany(t => t.Clips).SelectMany(c => c.BlackboardInputs.Values)
                .Select(value => value.AssetId)).OfType<Guid>())
        {
            yield return reference;
        }
        foreach (var component in ProjectReferences.Components(sequence))
        {
            yield return component.ScriptId;
        }
        foreach (var track in sequence.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if (clip.Rig is { } rig && (includeMaterialTextures || !clip.ContentDisabled))
                {
                    foreach (var id in rig.References())
                    {
                        yield return id;
                    }
                }
                if (includeMaterialTextures)
                {
                    foreach (var id in (clip.SuspendedRigs ?? []).SelectMany(r => r.Instance.References()))
                    {
                        yield return id;
                    }
                }
                foreach (var edit in clip.PropertyOverrides)
                {
                    if (edit.FontAssetId is { } resource)
                    {
                        yield return resource;
                    }
                }
                if (clip.Text is { } text)
                {
                    foreach (var reference in TextReferences(text))
                    {
                        yield return reference.Id;
                    }
                }
            }
            foreach (var effect in track.Effects.Concat(track.Clips.SelectMany(c => c.Effects))
                .Concat(track.Clips.Select(c => c.Generator).OfType<EffectInstance>()).Concat(track.Transitions.Select(t => t.Effect)))
            {
                if (effect.Material is { } material)
                {
                    yield return material.MaterialId;
                    if (includeMaterialTextures)
                    {
                        foreach (var texture in material.Textures.Values)
                        {
                            yield return texture;
                        }
                    }
                }
            }
        }
    }

    // A snapshot contains every style property, including inherited values that can be stale.
    internal static IEnumerable<(Guid Id, string Field)> TextReferences(TextLayer text)
    {
        if (text.StyleId is { } style)
        {
            yield return (style, "textStyle");
        }
        if (text.FontAssetId is { } font && (!text.StyleId.HasValue || text.Overrides.Contains(nameof(TextStyle.FontAssetId))))
        {
            yield return (font, "font");
        }
        foreach (var run in text.Runs)
        {
            if (run.Style.FontAssetId is { } id && run.Fields.Contains(nameof(TextStyle.FontAssetId)))
            {
                yield return (id, "runFont");
            }
        }
    }

    internal static IEnumerable<Guid> StyleFonts(ProjectDocument document) =>
        document.Resources.Where(item => !item.Missing && item.Extension == ".nvstyle").SelectMany(Parse);

    private static IEnumerable<Guid> Parse(ProjectResource resource)
    {
        try
        {
            if (resource.Extension == ".nvmat" && JsonSerializer.Deserialize<MaterialAsset>(resource.Source) is { } m)
            {
                return m.Passes.Select(p => p.ShaderId).Append(m.ShaderId).Concat(m.Textures.Values).Where(id => id != Guid.Empty);
            }
            if (resource.Extension == ".nvstyle" && JsonSerializer.Deserialize<TextStyleAsset>(resource.Source)?.Style?.FontAssetId is { } id)
            {
                return [id];
            }
        }
        catch (JsonException)
        {
            // The asset inspector reports invalid JSON. Keep scanning independent assets.
        }
        return [];
    }
}
