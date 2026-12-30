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

    internal TextFont? Open(TextStyle style, Guid id, int index, bool inspect, bool packaged = false)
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
            var weight = inspect ? 0 : Math.Clamp(style.Bold ? Math.Max(700, style.Weight) : style.Weight, 1, 1000);
            var key = (path, file.LastWriteTimeUtc.Ticks, file.Length, index, weight);
            lock (faces)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!faces.TryGetValue(key, out var face))
                {
                    var typeface = FontVariation.Open(path, index, weight);
                    if (typeface is null || typeface.GlyphCount == 0)
                    {
                        typeface?.Dispose();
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
                    face = new(typeface);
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
