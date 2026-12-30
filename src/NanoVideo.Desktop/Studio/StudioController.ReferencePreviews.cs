using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ReferencePreviewCache ReferencePreviews => assets.Model.Previews;

    private AssetChoice DescribeChoice(AssetReferenceField target, int index, Guid? id, string name, bool inherited)
    {
        if (id is null || id == Guid.Empty)
        {
            var icon = target.AcceptedTypes.Contains("Material") ? "SourceGrid" : "Image";
            if (target.Field == nameof(ClipComponentStack.Content))
            {
                icon = Document.Sequence.Tracks.SelectMany(track => track.Clips)
                    .FirstOrDefault(clip => clip.Id == target.ObjectId)?.Kind switch
                {
                    ClipKind.Text => "TextLayer",
                    ClipKind.Shape => "ShapeLayer",
                    ClipKind.Adjustment => "AdjustmentLayer",
                    _ => "Layers"
                };
            }
            return new(index, id, name, "", icon);
        }
        var document = Document;
        var row = assets.Model.Find(id.Value);
        if (row is null)
        {
            var track = document.Sequence.Tracks.FirstOrDefault(t => t.Id == id || t.Clips.Any(c => c.Id == id));
            return track is not null
                ? new(index, id, name, track.Name, "Layers")
                : new(index, id, name, "", "File", inherited, UiLanguage.Get("Missing"));
        }
        var path = row.Asset?.Path ?? row.Resource?.Path ?? row.FilePath ?? "";
        var status = row.HasWarning ? row.Warning : null;
        Func<int, CancellationToken, Task<byte[]>>? render = null;
        if (!row.Missing && row.Asset is { Kind: AssetKind.Image or AssetKind.Video } asset && row.FilePath is { } media)
        {
            var decode = host.Settings.PreviewDecodeMode;
            render = (size, token) => ReferencePreviews.ReadMediaAsync(media, asset, decode, size, token);
        }
        else if (row is { Type: "Material", Missing: false, Resource: { } resource } && File is { } file)
        {
            if (trust.Allows(document))
            {
                render = MaterialPreview(file, resource, row);
            }
            else
            {
                status = UiLanguage.Get("InspectorPreviewUntrusted");
            }
        }
        return new(index, id, name, path, row.Icon, inherited || !row.Missing, status, render) { IsGraph = row.Graph };
    }

    private Func<int, CancellationToken, Task<byte[]>> MaterialPreview(ProjectFile file, ProjectResource resource,
        AssetTreeRow row, int? height = null, MaterialAsset? candidate = null)
    {
        var document = Document;
        var generation = trust.Generation;
        var decode = host.Settings.PreviewDecodeMode;
        var version = $"{file.Path}|{resource.Id:N}|{resource.Revision}|{projectRevision}|{generation}|{height}";
        // Snapshot the dependency tree on the UI thread, including shader graph defaults.
        var textures = new Dictionary<Guid, (ProjectAsset Asset, string Path)>();
        HashSet<Guid> visited = [];
        Collect(row);
        if (candidate is not null)
        {
            version += $"|shader:{candidate.ShaderId:N}|" + string.Join("|", candidate.Passes.Select(p => p.ShaderId));
            if (assets.Model.Find(candidate.ShaderId) is { Graph: true } graph)
            {
                Collect(graph);
            }
        }
        return PreviewAsync;

        void Collect(AssetTreeRow item)
        {
            if (!visited.Add(item.Id))
            {
                return;
            }
            foreach (var dependency in item.Dependencies)
            {
                if (dependency.Asset is { Kind: AssetKind.Image or AssetKind.Video } asset && dependency.FilePath is { } path)
                {
                    textures[asset.Id] = (asset, path);
                }
                else if (dependency.Graph)
                {
                    Collect(dependency);
                }
            }
        }

        void EnsureCurrent(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (generation != trust.Generation)
            {
                throw new InvalidOperationException(UiLanguage.Get("InspectorPreviewUntrusted"));
            }
        }

        async Task<byte[]> PreviewAsync(int size, CancellationToken token)
        {
            EnsureCurrent(token);
            var key = string.Join("|", textures.Values.Select(item => System.IO.File.Exists(item.Path)
                ? ReferencePreviewCache.MediaVersion(item.Path, item.Asset, decode) : item.Path));
            var preview = await ReferencePreviews.ReadAsync(version + "|" + key, size, async () =>
            {
                EnsureCurrent(token);
                using var program = LoadMaterial(document, candidate ?? ReadMaterial(resource));
                Dictionary<string, SKImage> images = [];
                try
                {
                    foreach (var (slot, id) in program.TextureBindings())
                    {
                        EnsureCurrent(token);
                        if (!textures.TryGetValue(id, out var item))
                        {
                            throw new InvalidDataException(UiLanguage.Get("MissingSource"));
                        }
                        var texture = item.Asset.Kind == AssetKind.Video
                            ? SKImage.FromEncodedData(await ReferencePreviews.ReadMediaAsync(item.Path, item.Asset,
                                decode, size, token).ConfigureAwait(false))
                            : SKImage.FromEncodedData(item.Path);
                        images[slot] = texture ?? throw new InvalidDataException(item.Path);
                    }
                    EnsureCurrent(token);
                    return DrawMaterialSample(document, program, images, new(size, height ?? size));
                }
                finally
                {
                    foreach (var image in images.Values)
                    {
                        image.Dispose();
                    }
                }
            }, token).ConfigureAwait(false);
            EnsureCurrent(token);
            return preview;
        }
    }
}
