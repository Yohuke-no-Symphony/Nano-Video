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
        string folder = "Assets/Timelines", bool linked = false)
    {
        document = Capture(document);
        var id = Guid.NewGuid();
        var path = RelativeName(folder, name, ".nvtimeline");
        if (document.Timelines.Any(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase) ||
            t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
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
            item = original with { Id = id, Name = name, Path = path, Sequence = sequence };
        }
        return Activate(document with { Timelines = [.. document.Timelines, item] }, id);
    }

    internal static ProjectDocument Activate(ProjectDocument document, Guid id)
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

    public static string Resolve(string directory, string path, string category, string extension)
    {
        var root = Path.GetFullPath(Path.Combine(directory, "Assets", category));
        var full = Path.GetFullPath(path.Replace('\\', '/'), directory);
        var relative = Path.GetRelativePath(root, full);
        if (Path.IsPathRooted(path) || Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            !full.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(LanguageCatalog.Format("ProjectInvalidFileLocation", path));
        }
        AssetDisk.CheckPath(directory, full);
        return full;
    }

    private static string Locate<T>(ProjectFile file, FileReference reference, string folder, string extension, Func<T, Guid> id)
    {
        var path = Resolve(file.DirectoryPath, reference.Path, folder, extension);
        if (File.Exists(path))
        {
            return path;
        }
        var root = Path.Combine(file.DirectoryPath, "Assets", folder);
        if (Directory.Exists(root))
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden
            };
            var matches = Directory.EnumerateFiles(root, "*" + extension, options)
                .Where(candidate => id(JsonFile.Read<T>(candidate)) == reference.Id).ToArray();
            if (matches.Length == 1)
            {
                return matches[0];
            }
        }
        throw new FileNotFoundException(LanguageCatalog.Format("ProjectReferenceFileMissing", reference.Path), path);
    }

    internal static ProjectFile Load(ProjectFile file)
    {
        var document = file.Document;
        var timelines = document.TimelineFiles.Select(reference =>
        {
            var path = Locate<TimelineDocument>(file, reference, "Timelines", ".nvtimeline", t => t.Id);
            var timeline = JsonFile.Read<TimelineDocument>(path);
            if (timeline.Id != reference.Id)
            {
                throw new InvalidDataException(LanguageCatalog.Format("TimelineIdMismatch", path));
            }
            return timeline with { Path = Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/'), Name = Path.GetFileNameWithoutExtension(path) };
        }).ToArray();
        var graphs = document.GraphFiles.Select(reference =>
        {
            string path;
            try
            {
                var directory = reference.Path.Replace('\\', '/').StartsWith("Assets/Effects/", StringComparison.Ordinal)
                    ? "Effects" : "Graphs";
                path = Locate<GraphAsset>(file, reference, directory, ".nvgraph", g => g.Id);
            }
            catch (FileNotFoundException)
            {
                // 保留节点及其图标识，允许其余时间轴继续编辑。恢复文件并刷新即可重连。
                return null;
            }
            var graph = JsonFile.Read<GraphAsset>(path);
            _ = Resolve(file.DirectoryPath, Path.GetRelativePath(file.DirectoryPath, path),
                AssetFolders.GraphDirectory(graph.Kind), ".nvgraph");
            if (graph.Id != reference.Id)
            {
                throw new InvalidDataException(LanguageCatalog.Format("ProjectGraphIdMismatch", path));
            }
            return graph with { Path = Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/'), Name = Path.GetFileNameWithoutExtension(path) };
        }).OfType<GraphAsset>().ToArray();
        return Index(file with { Document = Activate(document with { Timelines = timelines, Graphs = graphs }, document.TimelineId) });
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

    internal static ProjectFile Index(ProjectFile file)
    {
        FileReference Reference(Guid id, string path) =>
            new(id, path) { Revision = Revision(Path.Combine(file.DirectoryPath, path)) };
        return file with
        {
            Document = file.Document with
            {
                TimelineFiles = file.Document.Timelines.Select(t => Reference(t.Id, t.Path)).ToArray(),
                GraphFiles = file.Document.Graphs.Select(g => Reference(g.Id, g.Path)).ToArray()
            }
        };
    }

    /// <summary>按当前资产路径核对已加载的时间线和图文件，忽略未落盘的新资产。</summary>
    public static bool HasExternalChanges(ProjectFile file)
    {
        var document = file.Document;
        var timelines = document.TimelineFiles.ToDictionary(r => r.Id);
        var graphs = document.GraphFiles.ToDictionary(r => r.Id);
        return document.Timelines.Any(t => Changed(timelines.GetValueOrDefault(t.Id), t.Path, "Timelines", ".nvtimeline")) ||
            document.Graphs.Any(g => Changed(graphs.GetValueOrDefault(g.Id), g.Path, AssetFolders.GraphDirectory(g.Kind), ".nvgraph"));

        bool Changed(FileReference? reference, string relative, string folder, string extension)
        {
            if (reference?.Revision is null)
            {
                return false;
            }
            var path = Resolve(file.DirectoryPath, string.IsNullOrEmpty(relative) ? reference.Path : relative, folder, extension);
            return HasChanged(file, path, reference);
        }
    }

    private static bool HasChanged(ProjectFile file, string path, FileReference? reference) =>
        reference?.Revision is { } revision && Revision(path) != revision &&
        (File.Exists(path) || File.Exists(file.Path));

    internal static ProjectDocument PrepareSave(ProjectFile file)
    {
        var document = Capture(Prepare(file).Document);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timelines = document.Timelines.Select(t => string.IsNullOrEmpty(t.Path)
            ? t with { Path = RelativeName("Assets/Timelines", t.Name, ".nvtimeline") } : t).ToArray();
        var graphs = document.Graphs.Select(g => string.IsNullOrEmpty(g.Path)
            ? g with { Path = RelativeName("Assets/" + AssetFolders.GraphDirectory(g.Kind), g.Name, ".nvgraph") } : g).ToArray();

        void Check<T>(string relative, string folder, string extension, Guid id, FileReference? reference, Func<T, Guid> key)
        {
            var path = Resolve(file.DirectoryPath, relative, folder, extension);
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
            Check<TimelineDocument>(item.Path, "Timelines", ".nvtimeline", item.Id, timelineFiles.GetValueOrDefault(item.Id), t => t.Id);
        }
        var graphFiles = document.GraphFiles.ToDictionary(r => r.Id);
        foreach (var item in graphs)
        {
            Check<GraphAsset>(item.Path, AssetFolders.GraphDirectory(item.Kind), ".nvgraph", item.Id,
                graphFiles.GetValueOrDefault(item.Id), g => g.Id);
        }
        return document with { Timelines = timelines, Graphs = graphs };
    }

    internal static ProjectFile Save(ProjectFile file, ProjectUpgrade? upgrade)
    {
        var document = PrepareSave(file);
        static NodeGraph ReferencesOnly(NodeGraph graph)
        {
            return graph with
            {
                Nodes = graph.Nodes.Select(n => n.ScriptId.HasValue ? n with { Source = "" } : n).ToArray()
            };
        }

        foreach (var item in document.Timelines)
        {
            JsonFile.Write(Path.Combine(file.DirectoryPath, item.Path), item, upgrade);
        }
        foreach (var item in document.Graphs)
        {
            JsonFile.Write(Path.Combine(file.DirectoryPath, item.Path), item with { Graph = ReferencesOnly(item.Graph) }, upgrade);
        }
        return Index(file with { Document = document });
    }
}
