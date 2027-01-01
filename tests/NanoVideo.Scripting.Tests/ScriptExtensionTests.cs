using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class ScriptExtensionTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);
    private const string DATA = """
        using System;
        using System.Collections.Generic;
        using NanoVideo.Scripting;
        using NanoVideo.Core.Projects;
        using NanoVideo.Core.Assets;

        [CreateAssetMenu("Examples/Palette", Id = "sample.palette", Icon = "Assets/Icon.png", Order = 5)]
        public sealed class Palette : DataAsset
        {
            [Input("title", "Title")] public string Caption { get; set; } = "";
            [Input("colors", "Colors")] public List<Swatch> PaletteColors { get; set; } = [];
            [Input("link", "Link")] public AssetRef<Palette> Parent { get; set; }
            [Input("origin", "Origin")] public Vector2 Position { get; set; }
            [Input("flags", "Flags")] public bool[] Flags { get; set; } = [];
        }

        [Serializable]
        public sealed class Swatch
        {
            [Input("color", "Color")] public uint Tint { get; set; }
            [Input("mode", "Mode")] public Day Time { get; set; }
        }
        public enum Day { Morning, Noon }
        """;
    private const string EDITOR = """
        using NanoVideo.Scripting;
        using NanoVideo.Core.Assets;

        [ScriptedImporter(3, "pal", Id = "pal")]
        public sealed class PaletteImporter : ScriptedImporter
        {
            [Input("prefix", "Prefix")] public string Prefix { get; set; } = "";
            public override void OnImportAsset(AssetImportContext context)
            {
                context.DependsOnSourceAsset("Assets/original");
                context.ReportProgress(.6, "palette");
                var palette = new Palette
                {
                    Caption = Prefix + context.ReadAllText(),
                    PaletteColors = [new Swatch { Tint = 32, Time = Day.Noon }],
                    Position = new(4,5), Flags = [true], Parent = new(context.SourceId)
                };
                context.AddObjectToAsset("data", palette);
                context.AddMedia("cover", "png", [1,2,3]);
                context.AddObjectToAsset("score", context.BuiltInScore);
                context.SetMainObject("data");
            }
        }

        public static class PaletteMenu
        {
            [MenuItem("Assets/Create/Palette", priority: 2, Shortcut = "Ctrl+Shift+P")]
            private static void Create(MenuCommand command)
            {
                command.CreateAsset("Assets/child.nvasset", new Palette { Caption = "Child" });
            }

            [MenuItem("Assets/Create/Palette", true)]
            public static bool Validate(MenuCommand command) => command.Context.HasValue;

            [MenuItem("CONTEXT/Palette/Rename")]
            public static void Rename(MenuCommand command)
            {
                var id = command.Context.Value;
                var data = command.AssetDatabase.LoadAsset<Palette>(id);
                data.Caption += "!";
                command.SaveAsset(id, data);
            }
        }
        """;

    private static ScriptAsset Asset(string path, string source) => new(Guid.NewGuid(), "Code", path, source, []) { Path = path };

    [Fact]
    public async Task MetadataAndWorkerRoundTripNestedDataAndReportImporterDependencies()
    {
        var scripts = new[] { Asset("Assets/Palette.cs", DATA), Asset("Assets/Editor/Import.cs", EDITOR) };
        var first = ProjectScripts.Compile(scripts);
        Assert.True(first.Success, first.Message);
        var build = ProjectScripts.Compile(scripts);
        var schema = Assert.Single(build.DataAssets).Value;
        Assert.Equal("sample.palette", schema.Id);
        Assert.Equal("Assets/Icon.png", schema.Icon);
        Assert.Equal("Examples/Palette", schema.MenuPath);
        Assert.Equal(["String", "List", "Object", "Vector2", "List"], schema.Fields.Select(field => field.Type));
        Assert.Equal(["Color", "Enum"], schema.Fields[1].Children![0].Children!.Select(field => field.Type));
        Assert.Equal(".pal", Assert.Single(Assert.Single(build.Importers).Value.Extensions));
        Assert.Equal(3, build.MenuItems.Count);
        var dependency = Guid.NewGuid();
        var reader = new AssetReader(new([new(dependency, "original", AssetType.Resource, "Assets/original",
            Guid.Empty, "Assets")], []));
        var request = new AssetImportRequest("pal", Guid.NewGuid(), "Assets/file.PAL", "Hi"u8.ToArray(),
            JsonSerializer.SerializeToElement(new { prefix = "*" })) { BuiltInScore = new() };
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        Assert.False((await worker.ImportAsync(request, timeout, false)).Success);
        var reports = new List<(double, string)>();
        var result = await worker.ImportAsync(request, timeout, true, assets: reader,
            progress: (fraction, text) => reports.Add((fraction, text)));
        Assert.True(result.Success, result.Diagnostics.FirstOrDefault()?.Message);
        Assert.NotEqual(Environment.ProcessId, result.WorkerProcessId);
        Assert.Equal((.6, "palette"), Assert.Single(reports));
        Assert.Equal(dependency, Assert.Single(result.Import!.Dependencies));
        var data = Assert.Single(result.Import.Objects, item => item.IsMain).Data!;
        Assert.Equal("sample.palette", data.TypeId);
        Assert.Equal("*Hi", data.Data.GetProperty("title").GetString());
        Assert.Equal("Noon", data.Data.GetProperty("colors")[0].GetProperty("mode").GetString());
        Assert.Equal(32U, data.Data.GetProperty("colors")[0].GetProperty("color").GetUInt32());
        Assert.Equal(request.SourceId, data.Data.GetProperty("link").GetProperty("Id").GetGuid());
        Assert.Equal(4, data.Data.GetProperty("origin").GetProperty("X").GetInt32());
        var inspector = new DataAssetFields(Guid.NewGuid(), schema, data.Data);
        Assert.True(JsonElement.DeepEquals(data.Data, inspector.Write(inspector.Component)));
        var defaults = DataAssetFields.Defaults(schema.Fields);
        Assert.Empty(defaults.GetProperty("colors").EnumerateArray());
        Assert.Equal(Guid.Empty, defaults.GetProperty("link").GetProperty("Id").GetGuid());
        Assert.Equal(".png", result.Import.Objects[1].Extension);
        Assert.Equal(EventScoreAsset.TYPE_ID, result.Import.Objects[2].Data!.TypeId);

        var snapshot = EditorSnapshot.From(ProjectDocument.CreateDefault("Sample"), 1);
        var create = new MenuRequest("Assets/Create/Palette");
        var denied = await worker.ExecuteMenuAsync(create, snapshot, new(), timeout, true);
        Assert.False(denied.MenuEnabled);
        Assert.Null(denied.Changes);
        var accepted = await worker.ExecuteMenuAsync(create with { Context = dependency }, snapshot, new(), timeout, true);
        Assert.True(accepted.Success, accepted.Diagnostics.FirstOrDefault()?.Message);
        var item = Assert.Single(accepted.Changes!.AssetEdits);
        Assert.Equal("Child", DataAssetDocument.Parse(item.Text)!.Data.GetProperty("title").GetString());
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data with { Icon = "Image" });
        var assets = new AssetReader(new([new(item.Id, "child", AssetType.DataAsset, item.Path, Guid.Empty, "Assets")
            { DataType = data.TypeId }], []), input => new(bytes.AsSpan((int)input.Offset, input.Count).ToArray(), bytes.Length));
        var edit = await worker.ExecuteMenuAsync(new("CONTEXT/Palette/Rename", item.Id), snapshot, new(), timeout, true,
            assets: assets);
        Assert.True(edit.Success, edit.Diagnostics.FirstOrDefault()?.Message);
        var updated = DataAssetDocument.Parse(Assert.Single(edit.Changes!.AssetEdits).Text);
        Assert.Equal("Image", updated!.Icon);
        Assert.Equal("*Hi!", updated.Data.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("AssetScripts.md")]
    [InlineData("AssetScripts.zh-CN.md")]
    public async Task PublishedExamplesCompileAndProduceTheDocumentedMainAsset(string resource)
    {
        using var stream = typeof(ScriptExtensionTests).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        var sources = (await reader.ReadToEndAsync()).Split("```csharp").Skip(1).Select((part, i) =>
            Asset(i < 2 ? $"Assets/Example{i}.cs" : $"Assets/Editor/Example{i}.cs", part.Split("```")[0].Trim())).ToArray();
        var build = ProjectScripts.Compile(sources);
        Assert.True(build.Success, build.Message);
        var importer = Assert.Single(build.Importers).Value;
        var settings = DataAssetFields.Defaults(importer.Fields);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var result = await worker.ImportAsync(new(importer.Id, Guid.NewGuid(), "Assets/Spring.palette",
            "Spring"u8.ToArray(), settings), timeout, true);
        Assert.True(result.Success, result.Diagnostics.FirstOrDefault()?.Message);
        var main = Assert.Single(result.Import!.Objects, item => item.IsMain);
        Assert.Equal("demo.palette", main.Data!.TypeId);
        Assert.Equal("Theme Spring", main.Data.Data.GetProperty("title").GetString());
        Assert.Equal("fallback", Assert.Single(result.Import.Objects, item => !item.IsMain).Key);
    }

    [Fact]
    public async Task CustomEditorAndNestedDrawerEditDataWithoutLosingUnknownFields()
    {
        var extension = Asset("Assets/Editor/Editors.cs", """
            using NanoVideo.Scripting;
            [CustomEditor(typeof(Palette))]
            public sealed class PaletteInspector : IInspectorEditor
            {
                public void Build(InspectorContext ui)
                {
                    if (ui.Button("rename", "Rename"))
                    {
                        ui.Set("title", "New title");
                    }
                }
            }

            [PropertyDrawer(typeof(Swatch), nameof(Swatch.Time))]
            public sealed class TimeDrawer : IInspectorEditor
            {
                public void Build(InspectorContext ui)
                {
                    ui.Default();
                    if (ui.Button("noon", "Noon"))
                    {
                        ui.Set(ui.Property!, "Noon");
                    }
                }
            }
            """);
        var scripts = ProjectScripts.Compile([Asset("Assets/Palette.cs", DATA), extension]);
        Assert.True(scripts.Success, scripts.Message);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(scripts);
        var schema = Assert.Single(scripts.DataAssets).Value;
        var original = JsonSerializer.SerializeToElement(new
        {
            future = "preserve",
            colors = new[] { new { mode = "Morning", nestedFuture = true }, new { mode = "Noon", nestedFuture = false } }
        });
        var id = Guid.NewGuid();
        var state = new DataAssetFields(id, schema, original);
        var action = state.Binding.Request(scripts.Inspectors.Editor(schema.TypeName), action: "rename");
        var result = await worker.InspectAsync(action, timeout, true);
        Assert.True(result.Success, result.Diagnostics.FirstOrDefault()?.Message);
        var renamed = state.Write(state.Binding.Apply(state.Component, action, result.Inspector!));
        state = new(id, schema, renamed);
        var drawer = state.Binding.Drawers(scripts.Inspectors).First() with { Action = "noon" };
        var change = await worker.InspectAsync(drawer, timeout, true);
        Assert.True(change.Success, change.Diagnostics.FirstOrDefault()?.Message);
        var updated = state.Binding.Apply(state.Component, drawer, change.Inspector!);
        var first = ComponentValues.Items(updated.Fields, "colors")[0];
        var moved = state.Write(ComponentValues.Move(updated, schema.Fields[1], first, 1));
        Assert.Equal("New title", moved.GetProperty("title").GetString());
        Assert.Equal("preserve", moved.GetProperty("future").GetString());
        Assert.Equal("Noon", moved.GetProperty("colors")[1].GetProperty("mode").GetString());
        Assert.True(moved.GetProperty("colors")[1].GetProperty("nestedFuture").GetBoolean());
        Assert.False(moved.GetProperty("colors")[0].GetProperty("nestedFuture").GetBoolean());
    }

    [Fact]
    public async Task InvalidImporterOutputsCannotEscapeAndCompanionImportsCanKeepTheBuiltInMain()
    {
        var source = Asset("Assets/Editor/Extensions.cs", """
            using NanoVideo.Core.Assets;
            using NanoVideo.Scripting;

            [ScriptedImporter(1, "item")]
            public sealed class Import : ScriptedImporter
            {
                public override void OnImportAsset(AssetImportContext context)
                {
                    context.AddObjectToAsset("a", new EventScoreAsset());
                    switch (context.ReadAllText())
                    {
                        case "duplicate":
                            context.AddObjectToAsset("a", new EventScoreAsset());
                            break;
                        case "invalid":
                            context.AddMedia("b", "../source", []);
                            break;
                        case "missing":
                            return;
                        case "wrong":
                            context.SetMainObject("b");
                            break;
                    }
                    context.SetMainObject("a");
                }
            }

            [ScriptedImporter(1, "mid", Preprocess = true)]
            public sealed class Companion : ScriptedImporter
            {
                public override void OnImportAsset(AssetImportContext context)
                {
                    context.AddObjectToAsset("alternate", context.BuiltInScore);
                }
            }
            """);
        var build = ProjectScripts.Compile([source]);
        Assert.True(build.Success, build.Message);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        foreach (var text in new[] { "duplicate", "invalid", "missing", "wrong" })
        {
            var request = new AssetImportRequest("Import", Guid.NewGuid(), "Assets/sample.item",
                System.Text.Encoding.UTF8.GetBytes(text));
            var denied = await worker.ImportAsync(request, timeout, true);
            Assert.False(denied.Success);
            Assert.Null(denied.Import);
        }
        var companion = await worker.ImportAsync(new("Companion", Guid.NewGuid(), "Assets/example.mid", [])
        {
            BuiltInScore = new() { TrackNames = ["Score"] }
        }, timeout, true);
        Assert.True(companion.Success, companion.Diagnostics.FirstOrDefault()?.Message);
        var child = Assert.Single(companion.Import!.Objects);
        Assert.False(child.IsMain);
        Assert.Equal("Score", Assert.Single(child.Data!.Read<EventScoreAsset>().TrackNames));
    }

    [Fact]
    public void InvalidDeclarationsReportOnlyTheirOwners()
    {
        var bad = Asset("Assets/Editor/Bad.cs", """
            using NanoVideo.Scripting;
            [CreateAssetMenu("Bad")] public class InvalidAsset { }
            [ScriptedImporter(1, "x")] public class InvalidImporter { }
            public class InvalidCommand
            {
                [MenuItem("Tools/Bad")] public void Bad() { }
            }
            """);
        var build = ProjectScripts.Compile([bad]);
        Assert.False(build.Success);
        foreach (var id in new[] { "VM2050", "VM2051", "VM2052" })
        {
            Assert.Contains(build.Diagnostics, item => item.Id == id && item.ScriptId == bad.Id && item.Line > 0);
        }
    }
}
