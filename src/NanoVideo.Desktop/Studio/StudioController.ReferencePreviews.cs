using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ReferencePreviewCache ReferencePreviews => assets.Model.Previews;

    private AssetChoice DescribeChoice(AssetReferenceField target, int index, Guid? id, string name, bool inherited)
    {
        if (id is null || id == Guid.Empty)
        {
            var kind = target.InheritedFrom.HasValue ? AssetChoiceKind.Inherit : AssetChoiceKind.Clear;
            return new(index, id, name, "", kind == AssetChoiceKind.Inherit ? "Refresh" : "Close") { Kind = kind };
        }
        var document = Document;
        var row = assets.Model.Find(id.Value);
        if (row is null)
        {
            if (assets.Model.Describe(id.Value) is { } assetInfo)
            {
                var type = assetInfo.Type.ToString();
                return new(index, id, name, assetInfo.Path ?? "", type, !assetInfo.Missing)
                {
                    Type = type,
                    Preview = type == "Font" ? TextPreview(id.Value, null) : null
                };
            }
            var track = document.Sequence.Tracks.FirstOrDefault(t => t.Id == id || t.Clips.Any(c => c.Id == id));
            if (track is not null)
            {
                var clip = track.Clips.FirstOrDefault(item => item.Id == id);
                var owners = document.Sequence.Hierarchy(track).Skip(clip is null ? 1 : 0).Reverse();
                var hierarchy = string.Join(" / ", owners.Select(item => item.Name));
                var detail = clip is null ? UiLanguage.Get("Sequence" + track.Kind) :
                    $"{clip.Start.FormatClock(compact: true)} – {clip.End.FormatClock(compact: true)}";
                if (hierarchy.Length > 0)
                {
                    detail += " · " + hierarchy;
                }
                var compatible = target.Accepts(track, clip);
                return new(index, id, name, detail, clip is null ? "Layers" : "Timeline",
                    compatible, compatible ? null : UiLanguage.Get("PickerIncompatible"))
                {
                    Type = clip is null ? "Track" : "Clip"
                };
            }
            return new(index, id, name, "", "File", inherited, UiLanguage.Get("Missing"))
            {
                Type = target.AcceptedTypes.Length == 1 ? target.AcceptedTypes[0] : ""
            };
        }
        var path = row.Asset?.Path ?? row.Resource?.Path ?? row.FilePath ?? "";
        var status = row.HasWarning ? row.Warning : null;
        Func<int, CancellationToken, Task<byte[]>>? render = null;
        if (!row.Missing && row.Asset is { Kind: AssetKind.Image or AssetKind.Video } asset && row.FilePath is { } media)
        {
            var decode = host.Settings.PreviewDecodeMode;
            var directory = File?.CacheProjectDirectory;
            render = (size, token) => ReferencePreviews.ReadMediaAsync(media, asset, decode, size, token, directory);
        }
        else if (row is { Type: "Font" or "TextStyle", Missing: false, Resource: { } text })
        {
            render = TextPreview(text.Id, text.IsFont ? null : text);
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
        return new(index, id, row.Display(name), path, row.Icon, inherited || !row.Missing, status, render)
        {
            Type = row.Type, MatchesType = row.Matches, IsGraph = row.Graph
        };
    }

    private Func<int, CancellationToken, Task<byte[]>> TextPreview(Guid id, ProjectResource? preset)
    {
        // Only visible thumbnails request rendering. Read the same immutable snapshot even if the editor switches projects.
        var document = Document;
        var file = File;
        var sample = sampleText;
        var cache = ReferencePreviews;
        var version = $"{id:N}|{preset?.Revision}|{projectRevision}|{sample}";
        return (size, token) =>
        {
            token.ThrowIfCancellationRequested();
            var style = preset is null ? new TextStyle { FontAssetId = id } : ReadStyle(preset);
            var path = AssetCatalog.ResolveFont(document, file?.DirectoryPath, style.FontAssetId);
            if (string.IsNullOrEmpty(path))
            {
                throw new InvalidDataException(UiLanguage.Get("InspectorInvalidFont"));
            }
            return cache.ReadTextAsync(version + "|" + ReferencePreviewCache.Version(path), size, () =>
            {
                using var resolver = new FontResolver(key => AssetCatalog.ResolveFont(document, file?.DirectoryPath, key), issue =>
                {
                    if (issue.Codepoint is null)
                    {
                        throw new InvalidDataException(issue.Message);
                    }
                });
                var compact = size <= 128;
                var bounds = compact ? new SKSizeI(128, 104) : new SKSizeI(480, 180);
                var scale = (float)size / bounds.Width;
                using var surface = SKSurface.Create(new SKImageInfo(size, (int)Math.Ceiling(bounds.Height * scale)));
                surface.Canvas.Clear(SKColors.Transparent);
                surface.Canvas.Scale(scale);
                DrawStyle(surface.Canvas, bounds, style, compact ? "Aa" : sample, resolver);
                token.ThrowIfCancellationRequested();
                using var image = surface.Snapshot();
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                return data.ToArray();
            }, token);
        };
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
                                decode, size, token, file.CacheProjectDirectory).ConfigureAwait(false))
                            : await ImportedImage.ReadTextureAsync(file.CacheProjectDirectory, item.Path,
                                item.Asset.ImportSettings ?? new(), token).ConfigureAwait(false);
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
