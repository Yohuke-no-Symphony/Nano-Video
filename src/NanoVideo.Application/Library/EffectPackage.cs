using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Library;

/// <summary>以单个滤镜为入口的可移植工程子集。只携带声明的文件，绑定和脚本信任由接收方决定。</summary>
public sealed partial class EffectPackage
{
    public const string EXTENSION = ".nveffect";
    private const int VERSION = 1;
    private const string MANIFEST = "effect.json";
    private readonly string archivePath;
    private readonly string archiveDigest;
    private readonly ProjectDocument package;

    private EffectPackage(string archivePath, string archiveDigest, EffectPackageManifest manifest, ProjectDocument package)
    {
        this.archivePath = archivePath;
        this.archiveDigest = archiveDigest;
        this.package = package;
        Manifest = manifest;
    }

    public EffectPackageManifest Manifest { get; }
    public bool ContainsCode => package.Scripts.Any(script => script.Kind != "Shader");

    private static ProjectDocument Select(ProjectDocument source, Guid entryId, bool includeInputImages,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var entry = source.Graphs.FirstOrDefault(graph => graph.Id == entryId && graph.Kind == GraphKind.Filter)
            ?? throw Invalid(MANIFEST);
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), entry.Name, TrackKind.Standard) { Effects = [new(Guid.NewGuid(), entryId)] }]
        };
        var images = source.Assets.Where(asset => asset.Kind == AssetKind.Image).Select(asset => asset.Id).ToHashSet();
        VisualNode Portable(VisualNode node)
        {
            var kind = SourceResolver.InputKind(node);
            if (kind is AssetKind.Audio or AssetKind.Midi || kind == AssetKind.Image &&
                (!images.Contains(node.AssetId ?? Guid.Empty) || !includeInputImages && GraphInputDefaults.IsDeclaration(node)))
            {
                node = node with { AssetId = null };
            }
            return node.ScriptId is null ? node : node with { Source = "" };
        }
        var graphs = ProjectReferences.Definitions(source, [sequence]).Select(graph => graph with
        {
            Graph = graph.Graph with { Nodes = graph.Graph.Nodes.Select(Portable).ToArray() },
            PackageOriginId = null,
            Path = string.IsNullOrEmpty(graph.Path)
                ? TimelineFiles.RelativeName("Assets", graph.Name, ".nvgraph") : graph.Path
        }).ToArray();
        var document = LibraryResources.Collect(source, ProjectDocument.CreateDefault(entry.Name) with
        {
            Sequence = sequence, Graphs = graphs
        }, explicitOnly: true, token);
        if (document.Scripts.Any(item => item.Missing) || document.Assets.Any(item => item.Kind != AssetKind.Image) ||
            graphs.SelectMany(graph => graph.Graph.Nodes).Any(node =>
                node.ScriptId is { } id && document.Scripts.All(item => item.Id != id)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("LibraryMissingAsset"));
        }
        var paths = ScriptFiles.PlannedPaths(document, null);
        var sources = ScriptClassSource.UpgradeForProject(document.Scripts);
        var scripts = document.Scripts.Select((script, index) => script with
        {
            Path = paths[index], SourceHash = null, Source = sources[index]
        }).ToArray();
        foreach (var shader in scripts.Where(script => script.Kind == "Shader"))
        {
            token.ThrowIfCancellationRequested();
            _ = ShaderIncludes.Expand(document.Resources, shader.Path!, shader.Source);
        }
        foreach (var resource in document.Resources)
        {
            if (resource.Extension is ".nvmat" or ".nvstyle")
            {
                if (AssetDatabase.EmbeddedId(resource.Extension, resource.Source) != resource.Id)
                {
                    throw Invalid(resource.Path);
                }
                _ = LibraryResources.Remap(resource, id => id);
            }
            else if (resource.Extension != ".hlsli" && !resource.IsFont && !ProjectResource.IsDataExtension(resource.Extension))
            {
                throw Invalid(resource.Path);
            }
        }
        return document with { Scripts = scripts, Subclips = [] };
    }

    private static EffectPackageInput[] Inputs(GraphAsset graph)
    {
        var inputs = new Dictionary<Guid, EffectPackageInput>();
        foreach (var node in graph.Graph.Nodes.Where(node =>
            node.Kind is "EffectInput" or "GraphInput" || SourceResolver.InputKind(node) is not null))
        {
            if (node.Settings.ContainsKey("Role"))
            {
                inputs.Add(node.Id, new(node.Id, node.Label, "TargetLayer", false));
                continue;
            }
            var kind = node.Ports.FirstOrDefault()?.Type ?? node.Kind;
            inputs.Add(node.Id, new(node.Id, node.Label, kind, node.AssetId is null &&
                (SourceResolver.InputKind(node).HasValue || kind is "Object" or "Texture" or "Layer")));
        }
        foreach (var port in graph.Definition?.Ports ?? [])
        {
            if (port.Kind != LayerEffectPortKind.Value || !inputs.ContainsKey(port.Id))
            {
                inputs.Add(port.Id, new(port.Id, port.Label, port.Kind.ToString(), port.Kind != LayerEffectPortKind.Value));
            }
        }
        return inputs.Values.OrderBy(input => input.Id).ToArray();
    }

    private static IEnumerable<string> Capabilities(ProjectDocument document)
    {
        yield return "filter";
        if (document.Graphs.Any(graph => graph.Definition != null))
        {
            yield return "layer-effect";
        }
        if (document.Scripts.Any(script => script.Kind != "Shader"))
        {
            yield return "csharp";
        }
        if (document.Scripts.Any(script => script.Kind == "Shader"))
        {
            yield return "hlsl";
        }
        if (document.Resources.Any(item => item.Extension == ".nvmat" &&
            JsonSerializer.Deserialize<MaterialAsset>(item.Source) is { Passes.Length: > 0 }))
        {
            yield return "multi-pass";
        }
        if (document.Assets.Length > 0)
        {
            yield return "textures";
        }
        if (document.Resources.Any(item => !item.IsText))
        {
            yield return "fonts";
        }
    }

    private static InvalidDataException Invalid(string path) =>
        new(LanguageCatalog.Format("EffectPackageInvalid", path));
}
