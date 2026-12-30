using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed partial class EffectPackage
{
    public EffectImportReview Review(ProjectFile target, Guid? preferredId = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var document = target.Document;
        var existing = document.Graphs.Where(graph => graph.PackageOriginId == Manifest.EntryId &&
            graph.Kind == GraphKind.Filter).ToArray();
        var current = existing.Length == 1 ? existing[0] : existing.FirstOrDefault(item => item.Id == preferredId);
        var previous = current is null ? [] : Inputs(current);
        var changed = previous.Where(input => Manifest.Inputs.All(next => next.Id != input.Id || next.Kind != input.Kind))
            .Select(input => input.Label).ToArray();
        var added = current is null ? [] : Manifest.Inputs.Where(input => previous.All(old => old.Id != input.Id))
            .Select(input => input.Label).ToArray();
        var names = document.Graphs.Select(graph => graph.Name).Concat(document.Resources.Select(item => item.Name))
            .Concat(document.Assets.Select(asset => asset.Name)).Concat(document.Scripts.Select(script => script.Label));
        var conflicts = package.Graphs.Select(graph => graph.Name).Concat(package.Resources.Select(item => item.Name))
            .Concat(package.Assets.Select(asset => asset.Name)).Concat(package.Scripts.Select(script => script.Label))
            .Intersect(names, StringComparer.OrdinalIgnoreCase).ToArray();
        var classes = ContainsCode ? TypeNames(package.Scripts, token).Intersect(TypeNames(document.Scripts, token)).ToArray() : [];
        var reuse = Reusable(target, token);
        return new(this, target, current, reuse.ToFrozenDictionary(), classes, conflicts,
            [.. changed, .. added], changed.Length == 0);
    }

    private static IEnumerable<string> TypeNames(ScriptAsset[] scripts, CancellationToken token)
    {
        foreach (var script in scripts.Where(script => script.Kind != "Shader" && !script.Missing))
        {
            token.ThrowIfCancellationRequested();
            var root = CSharpSyntaxTree.ParseText(script.Source, cancellationToken: token).GetRoot(token);
            foreach (var declaration in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                yield return declaration.Identifier.ValueText;
            }
        }
    }

    private Dictionary<Guid, Guid> Reusable(ProjectFile target, CancellationToken token)
    {
        var document = target.Document;
        var ids = new Dictionary<Guid, Guid>();
        var binaries = Manifest.Files.Where(item => item.Kind is "Texture" or "Font" or "Data")
            .ToLookup(item => Path.GetExtension(item.Path), StringComparer.OrdinalIgnoreCase);
        var images = document.Assets.Where(asset => !asset.Linked && asset.Kind == AssetKind.Image)
            .Select(item => (item.Id, item.Path)).Concat(document.Resources.Where(item => !item.IsText && !item.Missing)
                .Select(item => (item.Id, item.Path)));
        foreach (var (id, relative) in images)
        {
            token.ThrowIfCancellationRequested();
            var candidates = binaries[Path.GetExtension(relative)].Where(item => !ids.ContainsKey(item.Id)).ToArray();
            var path = AssetDisk.Resolve(target.DirectoryPath, relative);
            if (candidates.Length == 0 || !File.Exists(path))
            {
                continue;
            }
            using var input = File.OpenRead(path);
            var digest = Copy(input, Stream.Null, token);
            foreach (var candidate in candidates.Where(item => item.Digest == digest))
            {
                ids.Add(candidate.Id, id);
            }
        }

        bool Matches(string path, string source, string candidate)
        {
            // Expanded shader diagnostics include different #line paths after relocation.
            var pairs = ShaderIncludes.Paths(path, source).Zip(ShaderIncludes.Paths(candidate, source));
            foreach (var (left, right) in pairs)
            {
                token.ThrowIfCancellationRequested();
                var original = package.Resources.First(item => item.Path == left);
                var local = document.Resources.FirstOrDefault(item => item.Path == right && !item.Missing);
                if (local?.Source != original.Source || !Matches(left, original.Source, right))
                {
                    return false;
                }
            }
            return true;
        }
        foreach (var script in package.Scripts.Where(script => script.Kind == "Shader"))
        {
            var match = document.Scripts.FirstOrDefault(candidate => SameSource(script, candidate) &&
                candidate.Path is { } path && Matches(script.Path!, script.Source, path));
            if (match is not null)
            {
                ids.Add(script.Id, match.Id);
            }
        }
        foreach (var item in package.Resources.Where(item => item.IsText))
        {
            token.ThrowIfCancellationRequested();
            if (item.Extension == ".hlsli" && package.Scripts.Any(script => script.Kind == "Shader" && !ids.ContainsKey(script.Id)))
            {
                // Keep relative includes in the same new tree as their owner, even if a leaf is identical.
                continue;
            }
            if (item.Extension != ".hlsli" && !ResourceReferences.Dependencies(package, item.Id).All(ids.ContainsKey))
            {
                continue;
            }
            var match = document.Resources.FirstOrDefault(candidate => candidate.Extension == item.Extension &&
                !candidate.Missing && (item.Extension == ".hlsli"
                    ? candidate.Source == item.Source && Matches(item.Path, item.Source, candidate.Path)
                    : LibraryResources.Remap(item, id => id == item.Id ? candidate.Id : ids.GetValueOrDefault(id, id)) ==
                        LibraryResources.Remap(candidate, id => id)));
            if (match != null)
            {
                ids.Add(item.Id, match.Id);
            }
        }
        MatchCode(document, ids, token);
        // Only reuse whole subgraphs when local node keys, settings, code and every referenced dependency agree.
        var remaining = package.Graphs.Where(graph => graph.Id != Manifest.EntryId).ToList();
        while (remaining.Count != 0)
        {
            token.ThrowIfCancellationRequested();
            var count = remaining.Count;
            foreach (var graph in remaining.ToArray())
            {
                var dependencies = graph.Graph.Nodes.SelectMany(node => new[] { node.GraphId, node.AssetId,
                    node.MaterialId, node.ScriptId }).OfType<Guid>().Concat(ProjectReferences.LayerDependencies(graph));
                if (!dependencies.All(ids.ContainsKey))
                {
                    continue;
                }
                var table = Manifest.Files.ToDictionary(file => file.Id, file => ids.GetValueOrDefault(file.Id, file.Id));
                var group = new GroupInstantiation(package, table, table);
                var known = graph with
                {
                    Graph = group.Clone(graph.Graph, graph.Id, 0, 0), Definition = group.CloneDefinition(graph)
                };
                var digest = Signature(known);
                var match = document.Graphs.FirstOrDefault(candidate => Signature(candidate) == digest);
                if (match != null)
                {
                    ids.Add(graph.Id, match.Id);
                }
                remaining.Remove(graph);
            }
            if (count == remaining.Count)
            {
                break;
            }
        }
        return ids;
    }

    private void MatchCode(ProjectDocument document, Dictionary<Guid, Guid> ids, CancellationToken token)
    {
        var code = package.Scripts.Where(script => script.Kind != "Shader").ToArray();
        if (code.Length == 0)
        {
            return;
        }
        var dependencies = code.SelectMany(script => ResourceReferences.DrawDependencies(package, script.Id)).ToHashSet();
        if (!dependencies.All(ids.ContainsKey))
        {
            return;
        }
        // Compare the complete original source or the exact isolated copy we would generate in the same namespace.
        // Never mix one project's helper with another project's node.
        var scopes = document.Scripts.Where(script => !script.Missing && script.Kind != "Shader")
            .GroupBy(ScriptCopy.Scope);
        foreach (var group in scopes)
        {
            token.ThrowIfCancellationRequested();
            var local = group.ToArray();
            if (local.Length < code.Length || code.Any(script => local.All(candidate => candidate.Label != script.Label)) ||
                group.Key.Length == 0 && dependencies.Any(id => ids[id] != id))
            {
                continue;
            }
            var table = new Dictionary<Guid, Guid>(ids);
            foreach (var script in code)
            {
                table.Add(script.Id, Guid.NewGuid());
            }
            var expected = group.Key.Length == 0 ? code : ImportScripts(code, table, path => path, group.Key, token, validate: false);
            var matches = expected.Select(script => local.FirstOrDefault(candidate => SameSource(script, candidate))).ToArray();
            if (matches.Any(script => script == null))
            {
                continue;
            }
            for (var index = 0; index < code.Length; index++)
            {
                ids.Add(code[index].Id, matches[index]!.Id);
            }
            return;
        }
    }

    private static string Signature(GraphAsset graph) => JsonSerializer.Serialize(graph with
    {
        Id = Guid.Empty, Name = "", Path = "", PackageOriginId = null,
        Graph = graph.Graph with
        {
            Nodes = graph.Graph.Nodes.Select(node => node.ScriptId.HasValue ? node with { Source = "" } : node).ToArray()
        }
    });

    private static bool SameSource(ScriptAsset script, ScriptAsset candidate) =>
        !candidate.Missing && script.Kind == candidate.Kind && script.Label == candidate.Label && script.Source == candidate.Source &&
        script.TypeName == candidate.TypeName && script.MenuPath == candidate.MenuPath &&
        script.Ports.SequenceEqual(candidate.Ports);
}
