using Avalonia.Headless.XUnit;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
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
        Assert.Equal(8, templates.Count);
        Assert.Equal(8, groups.Count);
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
                    var track = Assert.Single(document.Sequence.Tracks);
                    Assert.Equal(name, track.Name);
                    Assert.Equal(name, Assert.Single(track.Clips).Name);
                    var asset = Assert.Single(document.Graphs);
                    Assert.Equal(name, asset.Name);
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

    [AvaloniaFact]
    public void CreatingAndSavingACopyKeepsUserNamesEvenWhenTheyMatchIds()
    {
        var catalog = new LibraryCatalog(root.FullName);
        UiLanguage.Use("en-US");
        var entry = catalog.ListTemplates().Single(item => item.Name == UiLanguage.Get("NodeBackdropAurora"));
        var created = catalog.CreateProject(entry, root.FullName, "NodeBackdropAurora");
        var timeline = entry.Name;
        var saved = catalog.SaveTemplate("Builtin.NodeBackdropAurora", created);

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
