using System.Text;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class AssetReaderTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-reader-");

    [Fact]
    public void QueryUsesStablePathsAndScopesWithoutWritingOrRescanning()
    {
        var file = Create();
        var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "图库"));
        var backup = folder.CreateSubdirectory("Backup");
        var picture = Path.Combine(folder.FullName, "Night Sky.png");
        File.WriteAllText(picture, "a");
        File.WriteAllText(Path.Combine(folder.FullName, "Rain.mp4"), "b");
        File.WriteAllText(Path.Combine(backup.FullName, "Night Sky.png"), "c");
        file = AssetDatabase.Refresh(file);
        File.Delete(picture + ".meta");
        File.WriteAllText(Path.Combine(folder.FullName, "outside.json"), "{}");
        var db = AssetDatabase.Open(file);
        var image = db.AssetPathToGUID("assets/图库/NIGHT SKY.PNG");
        Assert.NotEqual(Guid.Empty, image);
        Assert.Equal("Assets/图库/Night Sky.png", db.GUIDToAssetPath(image));
        Assert.Equal(image, Assert.Single(db.FindAssets("\"Night Sky\" t:Image -path:backup")));
        Assert.Equal(2, db.FindAssets("ext:png", ["Assets/图库"]).Length);
        Assert.Equal(2, db.FindAssets("图库 t:Image").Length);
        Assert.Equal(3, db.FindAssets("t:image t:video", ["Assets/图库", "Assets/图库/Backup"]).Length);
        Assert.Empty(db.FindAssets("t:image", ["Assets/图"]));
        Assert.Equal(image, Assert.Single(db.FindAssets<ProjectAsset>($"guid:{image:N}")));
        Assert.Equal("Assets/图库/Backup", Assert.Single(db.GetSubFolders("Assets/图库")));
        Assert.True(db.IsValidFolder("Assets"));
        Assert.Equal("Assets/图库/night sky 2.png", db.GenerateUniqueAssetPath("Assets/图库/night sky.png"));
        Assert.False(db.AssetPathExists("Assets/图库/outside.json"));
        Assert.False(File.Exists(picture + ".meta"));
        Assert.Throws<ArgumentException>(() => db.GenerateUniqueAssetPath("Assets/../outside.json"));
        Assert.Throws<FileNotFoundException>(() => db.ReadAllText(picture));
        Assert.Throws<FileNotFoundException>(() => db.ReadAllText("Assets/图库/../图库/Night Sky.png"));
    }

    [Fact]
    public void ReadsFreshGraphAndTimelineBeforeFirstSaveAndPreservesWorkingCopy()
    {
        var file = Create();
        var graph = new GraphAsset(Guid.NewGuid(), "New", new([], [])) { Path = "Assets/New.nvgraph" };
        var document = TimelineFiles.Create(file.Document, "New") with { Width = 1456, Graphs = [graph] };
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Demo", "// draft", []) { Path = "Assets/Demo.cs" };
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid()) { Values = new() { ["test"] = [1f] } };
        var resource = new ProjectResource(material.Id, "Assets/Foo.nvmat", JsonSerializer.Serialize(material));
        file = file with { Document = document with { Scripts = [script], Resources = [resource] } };
        var db = AssetDatabase.Open(file);
        Assert.True(db.AssetPathExists("Assets/New.nvgraph"));
        Assert.True(db.AssetPathExists("Assets/New.nvtimeline"));
        Assert.Equal(graph.Id, db.LoadAssetAtPath<GraphAsset>("Assets/New.nvgraph")!.Id);
        Assert.Equal(1456, db.LoadAsset<TimelineDocument>(document.TimelineId)!.Width);
        Assert.Equal(1456, db.ReadJson<TimelineDocument>("Assets/New.nvtimeline")!.Width);
        Assert.Equal("// draft", db.LoadAsset<ScriptAsset>(script.Id)!.Source);
        Assert.Equal("// draft", db.ReadAllText(script.Id));
        var reference = db.GetReference<MaterialAsset>("Assets/Foo.nvmat");
        Assert.Equal(material.Id, reference.Id);
        var result = reference.Load(db)!;
        result.Values["test"][0] = 2;
        Assert.Equal(1, db.LoadAsset(reference)!.Values["test"][0]);
        Assert.False(db.TryLoadAsset<GraphAsset>(material.Id, out _));
        Assert.Equal(default, db.GetReference<TextStyleAsset>(material.Id));
        Assert.False(File.Exists(Path.Combine(file.DirectoryPath, graph.Path)));
    }

    [Fact]
    public void UsesScopedChunksAndGuardsAgainstStaleOrUndeclaredData()
    {
        var file = Create();
        var path = Path.Combine(file.DirectoryPath, "Assets", "binary.dat");
        var bytes = new byte[240_000];
        new Random(27).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        File.WriteAllText(Path.Combine(file.DirectoryPath, "Assets", "data.json"), "{\"count\": 22}", Encoding.UTF8);
        file = AssetDatabase.Refresh(file);
        var db = AssetDatabase.Open(file);
        var descriptor = JsonSerializer.Deserialize<AssetDirectory>(JsonSerializer.Serialize(db.Directory))!;
        var requests = new List<AssetReadRequest>();
        var proxy = new AssetReader(descriptor, request =>
        {
            requests.Add(request);
            return db.Read(request);
        });
        var id = Assert.Single(proxy.FindAssets("t:dat"));
        Assert.Empty(requests);
        Assert.Equal(22, proxy.ReadJson<Dictionary<string, int>>("Assets/data.json")!["count"]);
        Assert.Equal(bytes, proxy.ReadAllBytes(id));
        Assert.True(requests.Count(item => item.Id == id && item.Count > 0) > 1);
        Assert.All(requests, item => Assert.InRange(item.Count, 0, 65536));
        Assert.Equal(bytes[7..11], proxy.ReadBytes(id, 7, 4));
        Assert.Empty(proxy.ReadBytes(id, bytes.Length + 12L, 100));
        using var stream = proxy.OpenRead(id);
        Assert.Equal(bytes.Length - 2, stream.Seek(-2, SeekOrigin.End));
        Assert.Equal(bytes[^2], stream.ReadByte());
        Assert.Equal(bytes[^1], stream.ReadByte());
        Assert.Equal(-1, stream.ReadByte());
        Assert.Throws<ArgumentOutOfRangeException>(() => proxy.ReadBytes(id, -1, 1));
        var frozen = file with { Document = file.Document with { Resources = [], FrozenAssets = descriptor } };
        var version = AssetDatabase.Open(frozen);
        Assert.Equal(id, Assert.Single(version.FindAssets("ext:dat")));
        Assert.Throws<InvalidDataException>(() => version.ReadAllBytes(id));
        File.WriteAllText(path, "replaced");
        Assert.Throws<IOException>(() => proxy.ReadAllBytes(id));
    }

    [Fact]
    public void ImportedMediaHasOnlyAProjectPathAndProbeIsLazy()
    {
        var file = Create();
        var audio = Path.Combine(root.FullName, "Track.wav");
        File.WriteAllText(audio, "source");
        file = AssetCatalog.Import(file, audio);
        var id = Assert.Single(file.Document.Assets).Id;
        var segment = new NamedSubclip(Guid.NewGuid(), "Intro", new(id, 0, 3));
        file = file with { Document = file.Document with { Subclips = [segment] } };
        var count = 0;
        var db = AssetDatabase.Open(file, source =>
        {
            Assert.Equal(Path.Combine(file.DirectoryPath, "Assets/Track.wav"), source);
            count++;
            return new(7, 0, 0, true, false, SampleRate: 48000, Channels: 2);
        });
        Assert.Equal(id, Assert.Single(db.FindAssets("t:audio")));
        Assert.Equal(segment, Assert.Single(db.GetSubclips(id)));
        Assert.DoesNotContain(id, db.FindUnusedAssets());
        Assert.Equal("Assets/Track.wav", db.GUIDToAssetPath(id));
        Assert.DoesNotContain(root.FullName, JsonSerializer.Serialize(db.Directory));
        Assert.DoesNotContain(root.FullName, JsonSerializer.Serialize(db.LoadAsset<ProjectAsset>(id)));
        Assert.Throws<NotSupportedException>(() => db.OpenRead(id));
        Assert.Equal(0, count);
        Assert.Equal(48000, db.GetMediaInfo(id).SampleRate);
        Assert.Equal(2, db.LoadAsset<AssetMediaInfo>(id)!.Channels);
        Assert.Equal(1, count);
    }

    [Fact]
    public void ReferenceGraphTracksWorkingMasterAndClipAndIgnoresLocalMarkersAndCycles()
    {
        var file = Create();
        var id = file.Document.TimelineId;
        var audio = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, "Assets/offline.wav");
        var marker = new TimelineMarker(Guid.NewGuid(), "Start", 0, MarkerKind.Point);
        var clip = new Clip(Guid.NewGuid(), "Sound", ClipKind.Audio, 0, 2) { AssetId = audio.Id };
        var track = new Track(Guid.NewGuid(), "Test", TrackKind.Standard) { Clips = [clip] };
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var graphA = new GraphAsset(a, "G", new([
            new(Guid.NewGuid(), "OnMarker", "M", 0, 0) { AssetId = marker.Id },
            new(Guid.NewGuid(), "Subgraph", "S", 0, 0) { GraphId = b }
        ], []));
        var graphB = new GraphAsset(b, "H", new([new(Guid.NewGuid(), "Subgraph", "T", 0, 0) { GraphId = a }], []));
        file = file with
        {
            Document = file.Document with
            {
                MasterId = audio.Id, Assets = [audio], Graphs = [graphA, graphB],
                Sequence = new() { Markers = [marker], Tracks = [track] }
            }
        };
        var db = AssetDatabase.Open(file);
        Assert.Equal(audio.Id, Assert.Single(db.GetDependencies(id)));
        Assert.Equal(audio.Id, Assert.Single(db.GetMissingDependencies(id)));
        Assert.Equal(id, Assert.Single(db.GetReferences(audio.Id)));
        Assert.Equal(id, Assert.Single(db.FindAssets($"ref:{audio.Id}")));
        Assert.Contains(db.GetUsages(audio.Id), usage => usage.Property == "master");
        Assert.Contains(db.GetUsages(audio.Id), usage => usage.TrackId == track.Id && usage.ClipId == clip.Id);
        Assert.Equal(b, Assert.Single(db.GetDependencies(a)));
        Assert.Empty(db.GetReferences(marker.Id));
        Assert.Empty(db.GetMissingDependencies(a));
        Assert.Equal(a, Assert.Single(db.GetReferences(b, true)));
        Assert.True(db.GetAssetInfo(id)!.MissingReference);
    }

    [Fact]
    public void DependenciesHashContentEvenWhenFileLengthAndTimestampMatch()
    {
        var file = Create();
        var path = Path.Combine(file.DirectoryPath, "Assets", "texture.png");
        File.WriteAllText(path, "one");
        var original = File.GetLastWriteTimeUtc(path);
        file = AssetDatabase.Refresh(file);
        var asset = Assert.Single(file.Document.Assets);
        var graph = new GraphAsset(Guid.NewGuid(), "X", new([
            new(Guid.NewGuid(), "Image", "X", 0, 0) { AssetId = asset.Id }
        ], []));
        file = file with { Document = file.Document with { Graphs = [graph] } };
        var first = AssetDatabase.Open(file).GetAssetDependencyHash(graph.Id);
        File.WriteAllText(path, "two");
        File.SetLastWriteTimeUtc(path, original);
        var second = AssetDatabase.Open(file).GetAssetDependencyHash(graph.Id);
        Assert.NotEqual(first, second);
    }

    private ProjectFile Create() => ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Check"));

    public void Dispose() => root.Delete(true);
}
