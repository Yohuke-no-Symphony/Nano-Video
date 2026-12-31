using NanoVideo.Core.Projects;

namespace NanoVideo.Rendering;

/// <summary>Resolves project fonts and caches immutable faces for a preview or export session.</summary>
public sealed class FontResolver(Func<Guid, string?>? fontPath = null, Action<FontIssue>? report = null) : IDisposable
{
    private readonly Dictionary<(string Path, long Modified, long Size, int Index, int Weight), FontFace> faces = [];
    private readonly long budget = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 64;
    private long usage;
    private long clock;
    private bool disposed;

    public static bool IsValid(string path, int faceIndex)
    {
        try
        {
            using var face = faceIndex >= 0 && File.Exists(path) ? FontVariation.Open(path, faceIndex, 0) : null;
            return face is { GlyphCount: > 0 };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    internal void Report(FontIssue issue) => report?.Invoke(issue);

    public TextLayer Resolve(TextLayer text, ProjectResource[] resources) =>
        TextStyles.Resolve(text, resources, id => Report(new(id, 0, null, text.Content) { IsStyle = true }));

    /// <summary>Prepare referenced faces without evicting fonts in use by a live preview.</summary>
    public void Prepare(IEnumerable<TextStyle> styles, CancellationToken token)
    {
        HashSet<(Guid? Asset, int Index, int Weight)> prepared = [];
        foreach (var style in styles)
        {
            token.ThrowIfCancellationRequested();
            if (!prepared.Add((style.FontAssetId, style.FaceIndex, Weight(style))))
            {
                continue;
            }
            using var font = Open(style, style.FontAssetId ?? DefaultFonts.SansId, style.FaceIndex,
                inspect: false, packaged: !style.FontAssetId.HasValue, preload: true);
            if (font is not null)
            {
                _ = font.Shaper;
            }
        }
    }

    private static int Weight(TextStyle style) => Math.Clamp(style.Bold ? Math.Max(700, style.Weight) : style.Weight, 1, 1000);

    internal TextFont? Open(TextStyle style, Guid id, int index, bool inspect, bool packaged = false, bool preload = false)
    {
        if (index < 0)
        {
            return null;
        }
        try
        {
            var path = packaged || fontPath is null ? DefaultFonts.PathFor(id) : fontPath(id);
            if (string.IsNullOrEmpty(path) || new FileInfo(path) is not { Exists: true } file)
            {
                return null;
            }
            var weight = inspect ? 0 : Weight(style);
            var key = (path, file.LastWriteTimeUtc.Ticks, file.Length, index, weight);
            lock (faces)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faces.TryGetValue(key, out var existing))
                {
                    existing.LastUse = ++clock;
                    return new(style, existing);
                }
                if (preload && usage + file.Length > budget)
                {
                    return null;
                }
            }

            // Pinning a variable font can take longer than a frame. Keep unrelated cached faces available.
            var typeface = FontVariation.Open(path, index, weight);
            if (typeface is null || typeface.GlyphCount == 0)
            {
                typeface?.Dispose();
                return null;
            }
            using var candidate = new FontFace(typeface);
            lock (faces)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!faces.TryGetValue(key, out var face))
                {
                    if (preload && usage + file.Length > budget)
                    {
                        return null;
                    }
                    // Estimate the native footprint from the source file. Keep at least the current face.
                    while (usage + file.Length > budget && faces.Count > 0)
                    {
                        var oldest = faces.MinBy(pair => pair.Value.LastUse);
                        faces.Remove(oldest.Key);
                        usage -= oldest.Key.Size;
                        oldest.Value.Dispose();
                    }
                    face = candidate.Retain();
                    faces.Add(key, face);
                    usage += file.Length;
                }
                face.LastUse = ++clock;
                return new(style, face);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        lock (faces)
        {
            disposed = true;
            foreach (var face in faces.Values)
            {
                face.Dispose();
            }
            faces.Clear();
        }
    }
}
