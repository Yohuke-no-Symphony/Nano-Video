using System.Security.Cryptography;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class TimelineFiles
{
    public static ProjectFile Prepare(ProjectFile file)
    {
        var document = file.Document;
        if (document.Timelines.Length != 0)
        {
            return file;
        }
        var id = Guid.NewGuid();
        var name = string.IsNullOrEmpty(document.TimelineName) ? document.Name : document.TimelineName;
        var timeline = new TimelineDocument(id, name, "", document.Width, document.Height, document.FrameRate);
        return file with
        {
            Document = Capture(document with { TimelineId = id, TimelineName = name, Timelines = [timeline] })
        };
    }

    public static bool IsTrack(ProjectDocument document, ProjectAsset asset) =>
        asset.Kind is AssetKind.Audio or AssetKind.Midi &&
        document.Sequence.Tracks
            .Any(t => t.Clips.Any(c => c.AssetId == asset.Id));

    public static ProjectDocument Capture(ProjectDocument document)
    {
        var active = document.Timelines.Single(t => t.Id == document.TimelineId);
        var snapshot = active with
        {
            Name = document.TimelineName,
            Sequence = document.Sequence,
            Width = document.Width,
            Height = document.Height,
            FrameRate = document.FrameRate,
            MasterId = document.MasterId,
            Range = document.Range,
            Export = document.Export
        };
        return document with { Timelines = document.Timelines.Select(t => t.Id == active.Id ? snapshot : t).ToArray() };
    }

    public static ProjectDocument Select(ProjectDocument document, Guid id) => Activate(Capture(document), id);

    public static ProjectDocument Create(ProjectDocument document, string name, Guid? copy = null,
        string folder = "Assets", bool linked = false)
    {
        document = Capture(document);
        var id = Guid.NewGuid();
        var path = RelativeName(folder, name, ".nvtimeline");
        if (document.Timelines.Any(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("DuplicateTimelineName"));
        }
        var item = new TimelineDocument(id, name, path, document.Width, document.Height, document.FrameRate);
        if (copy is { } sourceId)
        {
            var original = document.Timelines.Single(t => t.Id == sourceId);
            TimelineSequence sequence;
            if (linked)
            {
                sequence = SequenceCopy.Duplicate(original.Sequence);
            }
            else
            {
                document = CompositionCopy.Duplicate(document, original.Sequence, false, out sequence, name);
            }
            item = original with { Id = id, Name = name, Path = path, Sequence = sequence, Variant = null };
        }
        return Activate(document with { Timelines = [.. document.Timelines, item] }, id);
    }

    public static ProjectDocument Activate(ProjectDocument document, Guid id)
    {
        var timeline = document.Timelines.SingleOrDefault(item => item.Id == id)
            ?? throw new InvalidDataException(LanguageCatalog.Get("MissingTimeline"));
        if (timeline.Width <= 0 || timeline.Height <= 0 || timeline.FrameRate is null ||
            timeline.Sequence?.Tracks is null || timeline.Sequence.Markers is null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("TimelineInvalidSettings"));
        }
        return document with
        {
            TimelineId = timeline.Id, TimelineName = timeline.Name,
            Sequence = timeline.Sequence,
            MasterId = timeline.MasterId, Export = timeline.Export,
            Width = timeline.Width, Height = timeline.Height, FrameRate = timeline.FrameRate, Range = timeline.Range,
        };
    }

    public static string RelativeName(string folder, string name, string extension)
    {
        _ = ProjectCreationService.Target(".", name);
        return $"{folder}/{name}{extension}";
    }

    public static string Resolve(string directory, string path, string extension)
    {
        if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(LanguageCatalog.Format("ProjectInvalidFileLocation", path));
        }
        return AssetDisk.Resolve(directory, path);
    }

    internal static string? Revision(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static ProjectFile Index(ProjectFile file, ProjectWritePlan? plan = null)
    {
        FileReference Reference(Guid id, string path) =>
            new(id, path) { Revision = plan is null ? Revision(Path.Combine(file.DirectoryPath, path))
                : plan.Revision(Path.Combine(file.DirectoryPath, path)) };
        return file with
        {
            Document = file.Document with
            {
                TimelineFiles = file.Document.Timelines.Select(t => Reference(t.Id, t.Path)).ToArray(),
                GraphFiles = file.Document.Graphs.Select(g => Reference(g.Id, g.Path)).ToArray()
            }
        };
    }

    /// <summary>Checks loaded timelines and graphs against current asset paths, skipping new assets that have yet to be saved.</summary>
    public static bool HasExternalChanges(ProjectFile file)
    {
        var document = file.Document;
        var timelines = document.TimelineFiles.ToDictionary(r => r.Id);
        var graphs = document.GraphFiles.ToDictionary(r => r.Id);
        return ManifestChanged(file) || AssetDatabase.HasExternalChanges(file) ||
            document.Timelines.Any(t => Changed(timelines.GetValueOrDefault(t.Id), t.Path, ".nvtimeline")) ||
            document.Graphs.Any(g => Changed(graphs.GetValueOrDefault(g.Id), g.Path, ".nvgraph"));

        bool Changed(FileReference? reference, string relative, string extension)
        {
            if (reference?.Revision is null)
            {
                return false;
            }
            var path = Resolve(file.DirectoryPath, string.IsNullOrEmpty(relative) ? reference.Path : relative, extension);
            return HasChanged(file, path, reference);
        }
    }

    public static bool ManifestChanged(ProjectFile file) =>
        file.ManifestRevision is { } expected && Revision(file.Path) != expected;

    private static bool HasChanged(ProjectFile file, string path, FileReference? reference) =>
        reference?.Revision is { } revision && Revision(path) != revision &&
        (File.Exists(path) || File.Exists(file.Path));

    internal static ProjectDocument PrepareSave(ProjectFile file, ProjectWritePlan? plan = null)
    {
        var document = Capture(Prepare(file).Document);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timelines = document.Timelines.Select(t => string.IsNullOrEmpty(t.Path)
            ? t with { Path = RelativeName("Assets", t.Name, ".nvtimeline") } : t).ToArray();
        var graphs = document.Graphs.Select(g => string.IsNullOrEmpty(g.Path)
            ? g with { Path = RelativeName("Assets", g.Name, ".nvgraph") } : g).ToArray();

        void Check<T>(string relative, string extension, Guid id, FileReference? reference, Func<T, Guid> key)
        {
            var path = Resolve(file.DirectoryPath, relative, extension);
            _ = plan?.Watch(path);
            if (HasChanged(file, path, reference))
            {
                throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", relative));
            }
            if (!names.Add(path) || File.Exists(path) && key(JsonFile.Read<T>(path)) != id)
            {
                throw new IOException(LanguageCatalog.Format("ProjectFileAlreadyExists", relative));
            }
        }
        var timelineFiles = document.TimelineFiles.ToDictionary(r => r.Id);
        foreach (var item in timelines)
        {
            Check<TimelineDocument>(item.Path, ".nvtimeline", item.Id, timelineFiles.GetValueOrDefault(item.Id), t => t.Id);
        }
        var graphFiles = document.GraphFiles.ToDictionary(r => r.Id);
        foreach (var item in graphs)
        {
            Check<GraphAsset>(item.Path, ".nvgraph", item.Id,
                graphFiles.GetValueOrDefault(item.Id), g => g.Id);
        }
        return document with { Timelines = timelines, Graphs = graphs };
    }

    internal static ProjectFile Save(ProjectFile file, ProjectWritePlan plan)
    {
        var document = file.Document;
        static NodeGraph ReferencesOnly(NodeGraph graph)
        {
            return graph with
            {
                Nodes = graph.Nodes.Select(n => n.ScriptId.HasValue ? n with { Source = "" } : n).ToArray()
            };
        }

        foreach (var item in document.Timelines)
        {
            plan.WriteJson(Path.Combine(file.DirectoryPath, item.Path), item);
        }
        foreach (var item in document.Graphs)
        {
            plan.WriteJson(Path.Combine(file.DirectoryPath, item.Path), item with { Graph = ReferencesOnly(item.Graph) });
        }
        return Index(file with { Document = document }, plan);
    }
}
