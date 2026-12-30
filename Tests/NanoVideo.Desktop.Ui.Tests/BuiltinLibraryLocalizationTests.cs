using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class BuiltinLibraryLocalizationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-localized-library-");
    private readonly string original = UiLanguage.Current;

    [AvaloniaFact]
    public void BuiltinEntriesAndTheirContentsResolveInEachLanguage()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var templates = catalog.ListTemplates();
        var groups = catalog.ListGroups();
        Assert.Equal(12, templates.Count);
        Assert.Equal(8, templates.Count(entry => entry.TemplateCategory == "MusicVisualization"));
        Assert.Equal(["Builtin.VideoCinema", "Builtin.VideoSnow", "Builtin.VideoVertical", "Builtin.VideoWipe"],
            templates.Where(entry => entry.TemplateCategory == "VideoEffects").Select(entry => Path.GetFileNameWithoutExtension(entry.Path))
                .Order(StringComparer.Ordinal));
        foreach (var entry in templates)
        {
            using var file = JsonDocument.Parse(File.ReadAllBytes(entry.Path));
            Assert.Equal(file.RootElement.GetProperty("TemplateCategory").GetString(), entry.TemplateCategory);
            var sample = file.RootElement.TryGetProperty("PreviewSeconds", out var seconds) ? seconds.GetInt32() : 8;
            Assert.Equal(sample, entry.PreviewSeconds);
        }
        Assert.Equal(8, groups.Count);
        Assert.All(groups, entry => Assert.Empty(entry.TemplateCategory));
        foreach (var pack in UiLanguage.Packs)
        {
            UiLanguage.Use(pack.LanguageID);
            foreach (var entry in templates.Concat(groups))
            {
                var fileName = Path.GetFileNameWithoutExtension(entry.Path);
                Assert.StartsWith("Builtin.", fileName);
                var name = pack.Strings[fileName["Builtin.".Length..]];
                Assert.Equal(name, entry.Name);
                if (entry.IsTemplate)
                {
                    var document = catalog.OpenTemplate(entry).Document;
                    Assert.Equal(name, document.Name);
                    Assert.Equal(name, document.TimelineName);
                    if (entry.TemplateCategory == "VideoEffects")
                    {
                        CheckVideoTemplate(entry.Path, document, pack.Strings);
                        continue;
                    }
                    var track = Assert.Single(document.Sequence.Tracks);
                    Assert.Equal(name, track.Name);
                    Assert.Equal(name, Assert.Single(track.Clips).Name);
                    var asset = Assert.Single(document.Graphs);
                    Assert.Equal(name, asset.Name);
                    var input = Assert.Single(asset.Graph.Nodes, node => node.Kind == "Audio");
                    Assert.Equal(pack.Strings["NodeKindAudio"], NodeLabels.Title(input));
                    CheckGraph(asset.Graph);
                }
                else
                {
                    CheckGraph(catalog.InsertGroup(entry, null, new([], [])).Graph!);
                }
            }

            void CheckGraph(NodeGraph graph)
            {
                Assert.NotEmpty(graph.Nodes);
                foreach (var node in graph.Nodes)
                {
                    Assert.Contains(NodeLabels.Title(node), pack.Strings.Values);
                    foreach (var port in node.Ports)
                    {
                        Assert.Contains(NodeLabels.Port(node, port), pack.Strings.Values);
                    }
                }
            }
        }
    }

    private static void CheckVideoTemplate(string path, ProjectDocument document, IReadOnlyDictionary<string, string> labels)
    {
        var sourceDocument = ProjectStore.Open(path).Document;
        var originalTracks = sourceDocument.Sequence.Tracks;
        var tracks = document.Sequence.Tracks;
        Assert.True(tracks.Length > 1);
        Assert.Equal(originalTracks.Select(track => track.Id), tracks.Select(track => track.Id));
        foreach (var (originalTrack, localizedTrack) in originalTracks.Zip(tracks))
        {
            Assert.Equal(labels[originalTrack.Name], localizedTrack.Name);
            Assert.Equal(originalTrack.Clips.Select(clip => clip.Id), localizedTrack.Clips.Select(clip => clip.Id));
            foreach (var (source, localized) in originalTrack.Clips.Zip(localizedTrack.Clips))
            {
                Assert.Equal(labels[source.Name], localized.Name);
                if (source.Text is { } text)
                {
                    Assert.Equal(labels[text.Content], localized.Text?.Content);
                }
            }
        }
        var clips = tracks.SelectMany(track => track.Clips).ToArray();
        Assert.Contains(clips, clip => clip.Name == labels["VideoFootageA"]);
        Assert.Contains(clips, clip => clip.Kind == ClipKind.Shape);
        if (sourceDocument.Name is "VideoCinema" or "VideoSnow")
        {
            Assert.Contains(clips, clip => clip.Kind == ClipKind.Text);
        }
        Assert.DoesNotContain(clips, clip => clip.Kind is ClipKind.Audio or ClipKind.Midi);
        Assert.Equal(10, clips.Max(clip => clip.End), 3);
    }

    [AvaloniaFact]
    public void CategoryComesFromTemplateMetadataEvenWhenTheFileNameMatchesAnotherTemplate()
    {
        var location = Directory.CreateDirectory(Path.Combine(root.FullName, "Templates", "Builtin"));
        var path = Path.Combine(location.FullName, "Builtin.NodeBackdropAurora.nvproj");
        var ordinary = new { FormatVersion = ProjectDocument.CURRENT_VERSION };
        File.WriteAllText(path, JsonSerializer.Serialize(ordinary));
        var music = new { ordinary.FormatVersion, TemplateCategory = "MusicVisualization" };
        File.WriteAllText(Path.Combine(location.FullName, "Other.nvproj"), JsonSerializer.Serialize(music));
        var templates = new LibraryCatalog(root.FullName, root.FullName).ListTemplates();
        Assert.Empty(Assert.Single(templates, entry => entry.Path == path).TemplateCategory);
        Assert.Equal("MusicVisualization", Assert.Single(templates, entry => entry.Name == "Other").TemplateCategory);
    }

    [AvaloniaFact]
    public void CreatingAndSavingACopyKeepsUserNamesEvenWhenTheyMatchIds()
    {
        var catalog = new LibraryCatalog(root.FullName);
        UiLanguage.Use("en-US");
        var entry = catalog.ListTemplates().Single(item => item.Name == UiLanguage.Get("NodeBackdropAurora"));
        var created = catalog.CreateProject(entry, root.FullName, "NodeBackdropAurora");
        var timeline = entry.Name;
        var saved = catalog.SaveTemplate("Builtin.NodeBackdropAurora", created);
        Assert.Empty(saved.TemplateCategory);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(created.Path));
        Assert.False(manifest.RootElement.TryGetProperty("TemplateCategory", out _));

        UiLanguage.Use("ja-JP");
        Assert.NotEqual(timeline, entry.Name);
        var reopened = ProjectStore.Open(created.Path);
        Assert.Equal("NodeBackdropAurora", reopened.Document.Name);
        Assert.Equal(timeline, reopened.Document.TimelineName);
        Assert.Equal("Builtin.NodeBackdropAurora", saved.Name);
        Assert.Equal(timeline, catalog.OpenTemplate(saved).Document.TimelineName);
    }

    public void Dispose()
    {
        UiLanguage.Use(original);
        root.Delete(true);
    }
}
