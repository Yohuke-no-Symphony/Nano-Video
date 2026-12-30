using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Library;

/// <summary>Creates two works, a shared intro and an independently editable portrait variant. The default project uses only built-in graphs and editable layers.</summary>
public static partial class NightVoyage
{
    public const int WIDTH = 1920;
    public const int HEIGHT = 1080;
    public const int DURATION = 24;

    private static readonly NightVoyageStory story = LoadStory();
    private static string Root => "Assets/" + story.Collection;
    private const int SIGNAL_RATE = 24000;
    private const int SIGNAL_SAMPLES = SIGNAL_RATE * DURATION;
    private static readonly FrameRate rate = new(30);
    private static readonly JsonSerializerOptions json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true
    };

    public static string Name => story.Title;
    public static FrameRate FrameRate => rate;

    private static NightVoyageStory LoadStory()
    {
        using var input = Open("story.json");
        return JsonSerializer.Deserialize<NightVoyageStory>(input) ?? throw new InvalidDataException("story.json");
    }

    public static Stream OpenCover() => Open(story.Cover);

    /// <summary>Creates an editable local copy in a new project directory. Choosing a coding example grants no script execution permissions.</summary>
    public static async Task<ProjectFile> CreateAsync(string parent, string? name = null, bool includeCode = false,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        name ??= Name;
        var target = ProjectCreationService.Target(parent, name);
        var destination = Path.GetDirectoryName(target)!;
        if (Path.Exists(destination))
        {
            throw new IOException(LanguageCatalog.Get("ProjectDestinationExists"));
        }
        var stage = Path.Combine(Path.GetFullPath(parent), $".nvproj-{Guid.NewGuid():N}");
        try
        {
            var path = Path.Combine(stage, Path.GetFileName(target));
            var file = await Task.Run(() => Build(path, name, includeCode, token), token).ConfigureAwait(false);
            var original = file.Document.TimelineId;
            var branch = await CompositionVariants.CreateAsync(file, original, story.Portrait, Root, token)
                .ConfigureAwait(false);
            var portrait = Portrait(branch);
            var document = TimelineFiles.Select(portrait, original);
            token.ThrowIfCancellationRequested();
            var result = ProjectStore.Persist(file with { Document = document });
            await CompositionVariants.RememberValidAsync(result, portrait.TimelineId, token).ConfigureAwait(false);
            // The temporary landscape draft remains hidden during variant creation. Remove only that draft before publishing the new project.
            new ProjectVersions(result).Collect();
            var ready = ProjectStore.Open(path);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, destination);
            return ready with { Path = target };
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }

    private static ProjectFile Build(string path, string name, bool includeCode, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(Path.Combine(directory, Root));
        Directory.CreateDirectory(Path.Combine(directory, "backup"));
        var folder = new AssetFolder(Guid.NewGuid(), AssetFolders.Root, story.Collection);
        var assets = new List<ProjectAsset>();
        ProjectAsset Media(string filename, AssetKind kind, bool rain = false)
        {
            token.ThrowIfCancellationRequested();
            var relative = Root + "/" + filename;
            var full = AssetDisk.Resolve(directory, relative);
            using (var output = new FileStream(full, FileMode.CreateNew, FileAccess.Write))
            {
                if (kind == AssetKind.Image)
                {
                    using var input = Open(filename);
                    input.CopyTo(output);
                }
                else
                {
                    TestSignal(output, rain, token);
                }
            }
            var asset = new ProjectAsset(Guid.NewGuid(), kind, relative) { Fingerprint = AssetDisk.Stamp(full) };
            assets.Add(asset);
            return asset;
        }
        var sea = Media(story.Sea, AssetKind.Image);
        _ = Media(story.VerticalSea, AssetKind.Image);
        var city = Media(story.City, AssetKind.Image);
        var sail = Media(story.Sail + ".png", AssetKind.Image);
        var stars = Media(story.Stars + ".png", AssetKind.Image);
        var tide = Media(story.TideFile, AssetKind.Audio);
        var rain = Media(story.RainFile, AssetKind.Audio, rain: true);
        var style = new TextStyleAsset(Guid.NewGuid(), new()
        {
            FontAssetId = DefaultFonts.SerifId, FontSize = 182, Tracking = 24, Color = 0xFFFFF3D6,
            ShadowColor = 0x56041425, ShadowBlur = 12, ShadowOffset = new(0, 5), ShrinkToFit = true
        });
        var resources = new List<ProjectResource>
        {
            new(style.Id, Root + "/" + story.Heading + ".nvstyle", JsonSerializer.Serialize(style, json))
        };
        foreach (var font in DefaultFonts.Resources)
        {
            var local = font with { Path = Root + "/" + font.Name };
            AssetCopy.Create(DefaultFonts.PathFor(font.Id)!, AssetDisk.Resolve(directory, local.Path), token);
            resources.Add(local);
        }
        var scripts = new List<ScriptAsset>();
        ScriptAsset Script(string label, string extension, string kind)
        {
            var filename = label + extension;
            using var reader = new StreamReader(Open(filename));
            var script = new ScriptAsset(Guid.NewGuid(), kind, label, reader.ReadToEnd(), []) { Path = Root + "/" + filename };
            scripts.Add(script);
            return script;
        }
        Guid? pulse = null;
        Guid? material = null;
        if (includeCode)
        {
            pulse = Script("Pulse", ".cs", "Code").Id;
            _ = Script("Chapters", ".cs", "Code");
            var shader = Script(story.Glow, ".hlsl", "Shader");
            var glow = new MaterialAsset(Guid.NewGuid(), shader.Id) { Values = new() { ["warmth"] = [.76f] } };
            resources.Add(new(glow.Id, Root + "/" + story.Glow + ".nvmat", JsonSerializer.Serialize(glow, json)));
            material = glow.Id;
        }
        using var graphStream = Open(story.Graph);
        var graph = JsonSerializer.Deserialize<GraphAsset>(graphStream,
            new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } })!;
        var intro = Intro(style.Id);
        var wide = Scene(false, intro, sea, tide, sail, stars, graph.Id, pulse, material);
        var second = Scene(true, intro, city, rain, sail, stars, graph.Id, pulse, material);
        var document = new ProjectDocument(name, wide.Width, wide.Height, rate)
        {
            Timelines = [wide, second, intro],
            Folders = [folder],
            Assets = [.. assets],
            AssetFolderIds = assets.ToImmutableDictionary(item => item.Id, _ => folder.Id),
            Scripts = [.. scripts],
            ScriptFolderIds = scripts.ToImmutableDictionary(item => item.Id, _ => folder.Id),
            Graphs = [graph],
            Resources = [.. resources],
            Subclips =
            [
                new(Guid.NewGuid(), story.TideRange, new(tide.Id, 4, 10, SourceStreams.AudioOnly)),
                new(Guid.NewGuid(), story.RainRange, new(rain.Id, 16, 22, SourceStreams.AudioOnly))
            ]
        };
        return ProjectStore.Persist(new(path, TimelineFiles.Activate(document, wide.Id)));
    }

    private static Stream Open(string filename) =>
        typeof(NightVoyage).Assembly.GetManifestResourceStream("NightVoyage/" + filename)
        ?? throw new FileNotFoundException(filename);

    // Synthesize filtered noise for waveform selection and volume drivers, with pressure envelopes modeled on tides and raindrops.
    private static void TestSignal(Stream stream, bool rain, CancellationToken token)
    {
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + SIGNAL_SAMPLES * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SIGNAL_RATE);
        writer.Write(SIGNAL_RATE * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(SIGNAL_SAMPLES * 2);
        var random = new Random(rain ? 946 : 127);
        var water = 0d;
        var drop = 0d;
        for (var i = 0; i < SIGNAL_SAMPLES; i++)
        {
            if (i % SIGNAL_RATE == 0)
            {
                token.ThrowIfCancellationRequested();
            }
            var noise = random.NextDouble() * 2 - 1;
            water = water * .94 + noise * .06;
            drop = random.NextDouble() < .00023 ? .08 : drop * .998;
            var t = (double)i / SIGNAL_RATE;
            var level = Math.Min(1, Math.Min(t, DURATION - t) * 6);
            var swell = .25 + .75 * Math.Pow(.5 + .5 * Math.Sin(t * Math.PI / 2), 2);
            var value = rain ? (noise - water) * (.015 * swell + drop) : water * .26 * swell;
            writer.Write((short)(Math.Clamp(value * level, -1, 1) * short.MaxValue));
        }
    }
}
