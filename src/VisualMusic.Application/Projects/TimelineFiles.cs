using System.Security.Cryptography;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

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
        asset.Kind != AssetKind.Image && (document.TrackIds is null || document.MasterId == asset.Id ||
            document.TrackIds.Contains(asset.Id));

    public static ProjectDocument Capture(ProjectDocument document)
    {
        var active = document.Timelines.Single(t => t.Id == document.TimelineId);
        var tracks = document.Assets.Where(a => IsTrack(document, a))
            .Select(a => new TimelineTrack(a.Id, a.OffsetSeconds, a.MarchGroups, a.SuiteGroups)).ToArray();
        var snapshot = active with
        {
            Name = document.TimelineName,
            Tracks = tracks,
            Width = document.Width,
            Height = document.Height,
            FrameRate = document.FrameRate,
            MasterId = document.MasterId,
            Range = document.Range,
            Graph = document.Graph,
            Scenes = document.Scenes,
            Export = document.Export
        };
        return document with { Timelines = document.Timelines.Select(t => t.Id == active.Id ? snapshot : t).ToArray() };
    }

    public static ProjectDocument Select(ProjectDocument document, Guid id) => Activate(Capture(document), id);

    public static ProjectDocument Create(ProjectDocument document, string name, Guid? copy = null, string folder = "Assets/Timelines")
    {
        document = Capture(document);
        var id = Guid.NewGuid();
        var path = RelativeName(folder, name, ".vmtimeline");
        if (document.Timelines.Any(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase) ||
            t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("已有同名时间轴。");
        }
        var item = copy.HasValue
            ? document.Timelines.Single(t => t.Id == copy) with { Id = id, Name = name, Path = path }
            : new TimelineDocument(id, name, path, document.Width, document.Height, document.FrameRate);
        return Activate(document with { Timelines = [.. document.Timelines, item] }, id);
    }

    internal static ProjectDocument Activate(ProjectDocument document, Guid id)
    {
        var timeline = document.Timelines.SingleOrDefault(item => item.Id == id)
            ?? throw new InvalidDataException("当前时间轴不存在。");
        if (timeline.Width <= 0 || timeline.Height <= 0 || timeline.FrameRate is null ||
            timeline.Tracks.Any(track => !double.IsFinite(track.OffsetSeconds)))
        {
            throw new InvalidDataException("时间轴的画布尺寸、帧率或轨道偏移无效。");
        }
        var tracks = timeline.Tracks.ToDictionary(track => track.AssetId);
        return document with
        {
            TimelineId = timeline.Id, TimelineName = timeline.Name,
            MasterId = timeline.MasterId, Graph = timeline.Graph,
            Scenes = timeline.Scenes, Export = timeline.Export,
            Width = timeline.Width, Height = timeline.Height, FrameRate = timeline.FrameRate, Range = timeline.Range,
            TrackIds = tracks.Keys.ToArray(),
            Assets = document.Assets.Select(a => tracks.TryGetValue(a.Id, out var track)
                ? a with { OffsetSeconds = track.OffsetSeconds, MarchGroups = track.MarchGroups, SuiteGroups = track.SuiteGroups }
                : a with { OffsetSeconds = 0, MarchGroups = [], SuiteGroups = [] }).ToArray()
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
            throw new InvalidDataException($"工程内文件位置无效：{path}");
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
        throw new FileNotFoundException($"找不到工程引用的文件：{reference.Path}", path);
    }

    internal static ProjectFile Load(ProjectFile file)
    {
        var document = file.Document;
        var timelines = document.TimelineFiles.Select(reference =>
        {
            var path = Locate<TimelineDocument>(file, reference, "Timelines", ".vmtimeline", t => t.Id);
            var timeline = JsonFile.Read<TimelineDocument>(path);
            if (timeline.Id != reference.Id)
            {
                throw new InvalidDataException($"时间轴标识不匹配：{path}");
            }
            return timeline with { Path = Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/'), Name = Path.GetFileNameWithoutExtension(path) };
        }).ToArray();
        var graphs = document.GraphFiles.Select(reference =>
        {
            string path;
            try
            {
                path = Locate<GraphAsset>(file, reference, "Graphs", ".vmgraph", g => g.Id);
            }
            catch (FileNotFoundException)
            {
                // 保留节点及其图标识，允许其余时间轴继续编辑。恢复文件并刷新即可重连。
                return null;
            }
            var graph = JsonFile.Read<GraphAsset>(path);
            if (graph.Id != reference.Id)
            {
                throw new InvalidDataException($"图标识不匹配：{path}");
            }
            return graph with { Path = Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/'), Name = Path.GetFileNameWithoutExtension(path) };
        }).OfType<GraphAsset>().ToArray();
        return Index(file with { Document = Activate(document with { Timelines = timelines, Graphs = graphs }, document.TimelineId) });
    }

    private static string? Revision(string path)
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

    internal static ProjectDocument PrepareSave(ProjectFile file)
    {
        var document = Capture(Prepare(file).Document);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timelines = document.Timelines.Select(t => string.IsNullOrEmpty(t.Path)
            ? t with { Path = RelativeName("Assets/Timelines", t.Name, ".vmtimeline") } : t).ToArray();
        var graphs = document.Graphs.Select(g => string.IsNullOrEmpty(g.Path)
            ? g with { Path = RelativeName("Assets/Graphs", g.Name, ".vmgraph") } : g).ToArray();

        void Check<T>(string relative, string folder, string extension, Guid id, Func<T, Guid> key)
        {
            var path = Resolve(file.DirectoryPath, relative, folder, extension);
            var baseline = document.TimelineFiles.Concat(document.GraphFiles).FirstOrDefault(r => r.Id == id);
            if (baseline?.Revision is { } revision && Revision(path) != revision &&
                (File.Exists(path) || File.Exists(file.Path)))
            {
                throw new IOException($"「{relative}」有外部改动，请先刷新资产。");
            }
            if (!names.Add(path) || File.Exists(path) && key(JsonFile.Read<T>(path)) != id)
            {
                throw new IOException($"同名文件已存在：{relative}");
            }
        }
        foreach (var item in timelines)
        {
            Check<TimelineDocument>(item.Path, "Timelines", ".vmtimeline", item.Id, t => t.Id);
        }
        foreach (var item in graphs)
        {
            Check<GraphAsset>(item.Path, "Graphs", ".vmgraph", item.Id, g => g.Id);
        }
        return document with { Timelines = timelines, Graphs = graphs };
    }

    internal static ProjectFile Save(ProjectFile file)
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
            JsonFile.Write(Path.Combine(file.DirectoryPath, item.Path),
                item with { Graph = item.Graph is null ? null : ReferencesOnly(item.Graph) });
        }
        foreach (var item in document.Graphs)
        {
            JsonFile.Write(Path.Combine(file.DirectoryPath, item.Path), item with { Graph = ReferencesOnly(item.Graph) });
        }
        return Index(file with { Document = document });
    }
}
