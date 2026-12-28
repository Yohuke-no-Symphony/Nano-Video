using System.Text.Json;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ProjectStore
{
    private const int FIRST_SUPPORTED_VERSION = 2;

    public static ProjectFile Open(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (fullPath.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase))
        {
            return OpenTimeline(fullPath);
        }
        var document = ReadDocument(fullPath, out var revision);
        var file = new ProjectFile(fullPath, document) { LegacyRevision = revision };
        if (document.Timelines.Length == 0 && document.TimelineFiles.Length != 0)
        {
            file = ScriptFiles.Load(TimelineFiles.Load(file));
        }
        else if (document.Timelines.Length != 0)
        {
            file = file with { Document = TimelineFiles.Activate(document, document.TimelineId) };
        }
        if (revision is not null && file.Document.GraphFiles.Length > 0)
        {
            file = file with { Document = NoteMigration.PreserveViewport(file.Document) };
        }
        return Validate(file);
    }

    private static int Version(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(nameof(ProjectDocument.FormatVersion), out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var version) ? version : 0;

    internal static bool IsSupported(string path) => StoredVersion(path) is >= FIRST_SUPPORTED_VERSION and <= ProjectDocument.CURRENT_VERSION;

    private static int StoredVersion(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var json = JsonDocument.Parse(stream);
            return Version(json.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static ProjectDocument ReadDocument(string path, out string? revision)
    {
        using var stream = File.OpenRead(path);
        using var json = JsonDocument.Parse(stream);
        var version = Version(json.RootElement);
        if (version is < FIRST_SUPPORTED_VERSION or > ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException(LanguageCatalog.Format("ProjectVersionUnsupported", version));
        }
        revision = version < ProjectDocument.CURRENT_VERSION ? TimelineFiles.Revision(path) : null;
        var document = json.RootElement.TryGetProperty(nameof(ProjectDocument.Timelines), out _)
            ? JsonFile.Read<ProjectDocument>(json.RootElement)
            : JsonFile.Read<ProjectManifest>(json.RootElement).ToProject();
        if (revision is not null)
        {
            NoteMigration.PreserveAssignments(document.Assets);
        }
        return document with { FormatVersion = ProjectDocument.CURRENT_VERSION };
    }

    private static ProjectFile OpenTimeline(string fullPath)
    {
        var folder = new FileInfo(fullPath).Directory;
        while (folder is not null && (folder.Name != "Timelines" || folder.Parent?.Name != "Assets"))
        {
            folder = folder.Parent;
        }
        var root = folder?.Parent?.Parent
            ?? throw new InvalidDataException(LanguageCatalog.Get("TimelineProjectLocation"));
        var candidates = root.GetFiles("*.nvproj");
        if (candidates.Length != 1)
        {
            throw new InvalidDataException(LanguageCatalog.Get("TimelineSelectProject"));
        }
        var file = Open(candidates[0].FullName);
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
        if (assets is null || assets.Any(a => a.Id == Guid.Empty || !double.IsFinite(a.OffsetSeconds)) ||
            assets.DistinctBy(a => a.Id).Count() != assets.Length)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectInvalidAsset"));
        }

        if (file.Document.MasterId is { } master && !assets.Any(a => a.Id == master && a.Kind == AssetKind.Audio))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectMasterMissing"));
        }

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
        file = Validate(file);
        if (file.LegacyRevision is { } revision && TimelineFiles.Revision(file.Path) != revision)
        {
            throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", Path.GetFileName(file.Path)));
        }
        var version = File.Exists(file.Path) ? StoredVersion(file.Path) : ProjectDocument.CURRENT_VERSION;
        if (version is < FIRST_SUPPORTED_VERSION or > ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectUnsupportedOverwrite"));
        }
        ProjectUpgrade? upgrade = null;
        if (version < ProjectDocument.CURRENT_VERSION)
        {
            _ = TimelineFiles.PrepareSave(file);
            upgrade = new(file, version);
        }
        try
        {
            file = AssetDisk.Materialize(file, upgrade);
            file = TimelineFiles.Save(ScriptFiles.Save(file, upgrade), upgrade);
            JsonFile.Write(file.Path, ProjectManifest.Capture(file.Document), upgrade);
            return file with { LegacyRevision = null };
        }
        catch (Exception failure)
        {
            upgrade?.Rollback(failure);
            throw;
        }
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
        var restored = ReadDocument(backupPath, out var revision);
        if (revision is not null)
        {
            restored = NoteMigration.PreserveViewport(restored);
        }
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
