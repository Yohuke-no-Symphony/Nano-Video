using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ScriptResourceCopyTests
{
    [Fact]
    public void OnlySelectedDrawInputsChangeAndIdenticalOrdinaryLiteralsAndCommentsStayUntouched()
    {
        var material = Guid.NewGuid();
        var texture = Guid.Parse("b951d43f-ac8f-4110-9a6f-9f4e13e8523f");
        var declared = Guid.NewGuid();
        var shared = Guid.NewGuid();
        string Body(Guid grade, Guid surface, Guid poster) => $$"""
            // @resource   {{poster:B}}
            // frame.Materials.CreateInstance(Guid.Parse("{{material}}"));
            _ = Guid.Parse("{{material}}");
            _ = "// @resource {{declared:B}}"; // @resource {{declared:B}}
            const string input = "{{surface.ToString("N").ToUpperInvariant()}}";
            var draw = frame.Materials.CreateInstance(Guid.ParseExact(@"{{grade:D}}", "D"));
            draw.SetTexture("pattern", new Guid(input));
            return new DrawCommand(0, 0, 1, 1, 1)
            {
                Material = draw, TextStyleId = Guid.Parse("{{shared}}")
            };
            """.ReplaceLineEndings("\r\n");
        var source = Body(material, texture, declared);
        var script = new ScriptAsset(Guid.NewGuid(), "Draw", "Poster", source, []);
        var other = script with { Id = Guid.NewGuid(), Label = "Shared" };
        var project = ProjectDocument.CreateDefault("Cards") with
        {
            Scripts = [script, other],
            Resources = [new(material, "Assets/Grade.nvmat"), new(shared, "Assets/Shared.nvstyle")],
            Assets = [new(texture, AssetKind.Image, "Assets/Pattern.png", false),
                new(declared, AssetKind.Image, "Assets/Poster.png", false)]
        };
        var copies = Copies(script.Id, material, texture, declared);
        var edited = ScriptCopy.RemapResources(project, copies);
        Assert.Equal(Body(copies[material], copies[texture], copies[declared]), edited[script.Id]);
        Assert.Single(edited);
        Assert.Equal(source, script.Source);
        Assert.Equal(source, other.Source);
    }

    [Fact]
    public void ASharedParserDoesNotRewriteUnrelatedCallsInTheSameSource()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        string Source(Guid mask, Guid grade) => $$"""
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Projects;
            namespace NanoVideo.ProjectScripts;
            public sealed class Layer
            {
                private static Guid Read(string text) => Guid.Parse(text);
                public void Evaluate(FrameContext frame)
                {
                    var note = Read("{{first}}");
                    var surface = frame.Materials.CreateInstance(Read("{{grade}}"));
                    surface.SetTexture("mask", Read("{{mask}}"));
                }
            }
            """;
        var script = new ScriptAsset(Guid.NewGuid(), "Draw", "Layer", Source(first, second), []) { Path = "Assets/Layer.cs" };
        var project = ProjectDocument.CreateDefault("Layer") with { Scripts = [script] };
        var copies = Copies(script.Id, first, second);
        var edited = ScriptCopy.RemapResources(project, copies)[script.Id];
        Assert.Equal(Source(copies[first], copies[second]), edited);
        var isolated = ScriptCopy.Isolate(script with { Source = edited }, $"Copy{Guid.NewGuid():N}") with
        {
            Id = copies[script.Id], Path = "Assets/Copy/Layer.cs"
        };
        var references = ResourceReferences.DrawDependencies(project with { Scripts = [script, isolated] }, isolated.Id);
        Assert.Equal(2, references.Count);
        Assert.Contains(copies[first], references);
        Assert.Contains(copies[second], references);
    }

    [Fact]
    public void OnlyACopiedHelperCanChangeItsOwnStyleAndTextureConstants()
    {
        var style = Guid.NewGuid();
        var texture = Guid.NewGuid();
        var grade = Guid.NewGuid();
        string Catalog(Guid title, Guid mask) => $$"""
            namespace NanoVideo.ProjectScripts;
            internal static class Catalog
            {
                public const string Mask = "{{mask:D}}";
                public static System.Guid Title => System.Guid.ParseExact("{{title:N}}", "N");
                public static string Example => "{{style:N}}";
            }
            """;
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Catalog", Catalog(style, texture), [])
        {
            Path = "Assets/Catalog.cs"
        };
        var draw = new ScriptAsset(Guid.NewGuid(), "Draw", "Surface", $$"""
            var selected = frame.Materials.CreateInstance(Guid.Parse("{{grade:D}}"));
            selected.SetTexture("mask", System.Guid.Parse(Catalog.Mask));
            return new DrawCommand(0, 0, 1, 1, 1) { Material = selected, TextStyleId = Catalog.Title };
            """, []);
        var document = ProjectDocument.CreateDefault("Surface") with
        {
            Scripts = [draw, helper],
            Resources = [new(style, "Assets/Title.nvstyle"), new(grade, "Assets/Grade.nvmat")],
            Assets = [new(texture, AssetKind.Image, "Assets/Mask.png", false)]
        };
        var copies = Copies(draw.Id, style, texture);
        Assert.Empty(ScriptCopy.RemapResources(document, copies));
        copies[helper.Id] = helper.Id;
        Assert.Empty(ScriptCopy.RemapResources(document, copies));
        copies[helper.Id] = Guid.NewGuid();
        var updated = ScriptCopy.RemapResources(document, copies);
        Assert.Equal(Catalog(copies[style], copies[texture]), updated[helper.Id]);
        Assert.Single(updated);
        Assert.Equal(Catalog(style, texture), helper.Source);
        copies.Remove(draw.Id);
        Assert.Empty(ScriptCopy.RemapResources(document, copies));
    }

    [Fact]
    public void FreshlyScannedScriptsOnlyRewriteStandaloneDeclarationsWithoutTouchingDynamicLookups()
    {
        var id = Guid.NewGuid();
        string Source(Guid selected) => $$"""
            // @resource {{selected:N}}
            // example: @resource {{id:N}}
            namespace Cards;
            internal class Candidate
            {
                public const string Help = "// @resource {{id:N}}";
                public string[] Keys = ["{{id:N}}"];
                public void Evaluate(NanoVideo.Core.Frames.FrameContext frame)
                {
                    _ = frame.Materials.CreateInstance(System.Guid.Parse(Keys[(int)frame.FrameIndex]));
                }
            }
            """;
        var pending = new ScriptAsset(Guid.NewGuid(), "Code", "Candidate", Source(id), []) { Path = "Assets/Candidate.cs" };
        var project = ProjectDocument.CreateDefault("Candidate") with
        {
            Scripts = [pending], Resources = [new(id, "Assets/Grade.nvmat")]
        };
        var copies = Copies(id, pending.Id);
        Assert.Equal(Source(copies[id]), ScriptCopy.RemapResources(project, copies)[pending.Id]);
        Assert.Empty(ScriptCopy.RemapResources(project, Copies(pending.Id)));
        Assert.Empty(ScriptCopy.RemapResources(project, Copies(id)));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => ScriptCopy.RemapResources(project, copies, cancel.Token));
        Assert.Equal(Source(id), pending.Source);
    }

    private static Dictionary<Guid, Guid> Copies(params Guid[] ids) =>
        ids.ToDictionary(id => id, _ => Guid.NewGuid());

}
