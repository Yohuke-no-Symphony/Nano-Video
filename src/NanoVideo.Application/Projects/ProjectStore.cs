using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ProjectStore
{
    public static ProjectFile Open(string path) => Open(path, default, null);

    internal static ProjectFile Open(string path, CancellationToken token, Action<int, int, string>? progress)
    {
        token.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        if (fullPath.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase))
        {
            return OpenTimeline(fullPath, token, progress);
        }
        var bytes = File.ReadAllBytes(fullPath);
        var document = ReadDocument(bytes);
        var file = new ProjectFile(fullPath, document) { ManifestRevision = Convert.ToHexString(SHA256.HashData(bytes)) };
        if (document.Timelines.Length == 0 && document.TimelineFiles.Length != 0)
        {
            file = AssetDatabase.Load(file, token, progress);
        }
        else if (document.Timelines.Length != 0)
        {
            file = file with { Document = TimelineFiles.Activate(document, document.TimelineId) };
        }
        return Validate(file);
    }

    private static int Version(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(nameof(ProjectDocument.FormatVersion), out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var version) ? version : 0;

    internal static bool IsSupported(string path, Action<JsonElement>? inspect = null)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var json = JsonDocument.Parse(stream);
            if (Version(json.RootElement) != ProjectDocument.CURRENT_VERSION)
            {
                return false;
            }
            inspect?.Invoke(json.RootElement);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ProjectDocument ReadDocument(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Span.StartsWith(System.Text.Encoding.UTF8.Preamble))
        {
            bytes = bytes[System.Text.Encoding.UTF8.Preamble.Length..];
        }
        using var json = JsonDocument.Parse(bytes);
        var version = Version(json.RootElement);
        if (version != ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException(LanguageCatalog.Format("ProjectVersionUnsupported", version));
        }
        return json.RootElement.TryGetProperty(nameof(ProjectDocument.Timelines), out _)
            ? LegacyRigAssets.Restore(JsonFile.Read<ProjectDocument>(json.RootElement))
            : JsonFile.Read<ProjectManifest>(json.RootElement).ToProject();
    }

    private static ProjectFile OpenTimeline(string fullPath, CancellationToken token, Action<int, int, string>? progress)
    {
        var folder = new FileInfo(fullPath).Directory;
        while (folder is not null && (folder.Name != "Assets" || folder.Parent?.GetFiles("*.nvproj").Length == 0))
        {
            folder = folder.Parent;
        }
        var root = folder?.Parent
            ?? throw new InvalidDataException(LanguageCatalog.Get("TimelineProjectLocation"));
        var candidates = root.GetFiles("*.nvproj");
        if (candidates.Length != 1)
        {
            throw new InvalidDataException(LanguageCatalog.Get("TimelineSelectProject"));
        }
        var file = Open(candidates[0].FullName, token, progress);
        var relative = Path.GetRelativePath(root.FullName, fullPath).Replace('\\', '/');
        var timeline = file.Document.Timelines.FirstOrDefault(t => t.Path == relative)
            ?? throw new InvalidDataException(LanguageCatalog.Get("TimelineUnregistered"));
        return file with { Document = TimelineFiles.Activate(file.Document, timeline.Id) };
    }

    private static ProjectFile Validate(ProjectFile file)
    {
        if (file.Document.FormatVersion != ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectUnsupportedFormat"));
        }
        var assets = file.Document.Assets;
        if (assets is null || assets.Any(a => a is null || a.Id == Guid.Empty || !double.IsFinite(a.OffsetSeconds)) ||
            assets.DistinctBy(a => a.Id).Count() != assets.Length)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectInvalidAsset"));
        }

        ProjectSubclips.Validate(file.Document);
        foreach (var asset in assets)
        {
            _ = AssetCatalog.Resolve(file, asset);
        }
        var normalized = AssetFolders.Prune(file.Document);
        ProjectReferences.ValidateGraphFiles(normalized.Graphs);
        CompositionGraph.Validate(normalized);
        return file with { Document = normalized };
    }

    public static void Save(ProjectFile file)
    {
        _ = Persist(file);
    }

    public static ProjectFile Persist(ProjectFile file)
    {
        using var plan = ProjectWritePlan.Prepare(file);
        return plan.Commit();
    }

    internal static ProjectFile Stage(ProjectFile file, ProjectWritePlan plan)
    {
        file = Validate(file);
        ProjectWritePlan.CheckRecovery(file);
        if (File.Exists(file.Path) && !IsSupported(file.Path))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectUnsupportedOverwrite"));
        }
        file = plan.UpgradePoses(file);
        file = file with { Document = AssetFolders.IncludePaths(TimelineFiles.PrepareSave(file, plan)) };
        AssetDatabase.ValidateIndex(file);
        file = AssetDisk.Materialize(file, plan);
        file = AssetDatabase.SaveResources(file, plan);
        file = TimelineFiles.Save(ScriptFiles.Stage(file, plan), plan);
        AssetDatabase.WriteMetadata(file, null, plan);
        plan.WriteJson(file.Path, ProjectManifest.Capture(file.Document));
        return file with { PendingRigFiles = null };
    }

    public static string Backup(ProjectFile file, int keep)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(keep);
        var folder = Path.Combine(file.DirectoryPath, "backup");
        var path = Path.Combine(folder, $"snapshot-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.nvproj");
        JsonFile.Write(path, TimelineFiles.Capture(TimelineFiles.Prepare(Validate(file)).Document), false);
        foreach (var old in Directory.EnumerateFiles(folder, "snapshot-*.nvproj").OrderDescending().Skip(keep))
        {
            File.Delete(old);
        }
        return path;
    }

    public static ProjectFile Restore(ProjectFile current, string backupPath)
    {
        var restored = ReadDocument(File.ReadAllBytes(backupPath));
        if (restored.Timelines.Length == 0 && restored.TimelineFiles.Length != 0)
        {
            restored = Open(backupPath).Document;
        }
        var document = ScriptFiles.ForRestore(current.Document, restored) with
        {
            TimelineFiles = current.Document.TimelineFiles,
            GraphFiles = current.Document.GraphFiles
        };
        return Validate(current with { Document = TimelineFiles.Activate(document, document.TimelineId) });
    }
}
