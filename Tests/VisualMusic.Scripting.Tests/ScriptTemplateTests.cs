using VisualMusic.Core.Projects;

namespace VisualMusic.Scripting.Tests;

public sealed class ScriptTemplateTests
{
    [Theory]
    [InlineData("Show")]
    [InlineData("MyShow.Visuals_2")]
    [InlineData("Scene.光效")]
    public void NewScriptsUseTheSelectedNamespaceAndAReadableEnglishTemplate(string scriptNamespace)
    {
        var id = Guid.NewGuid();
        var label = ScriptLanguage.NextClassName("Code", []);
        var text = ScriptLanguage.CreateClass("Code", label, id, scriptNamespace);
        var build = ProjectScripts.Compile([new(id, "Code", label, text, [])]);

        Assert.True(ScriptLanguage.IsValidNamespace(scriptNamespace));
        Assert.True(build.Success, build.Message);
        var script = Assert.Single(build.Scripts);
        Assert.Contains($"namespace {scriptNamespace};", text);
        Assert.Contains("public sealed class ComputeNode", text);
        Assert.DoesNotContain(id.ToString("N"), text);
        Assert.Equal($"{scriptNamespace}.ComputeNode", script.TypeName);
        Assert.Equal("Project Scripts/ComputeNode", script.MenuPath);
        Assert.Equal(["Energy", "Result"], script.Ports.Select(port => port.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Example.")]
    [InlineData("Example..Scripts")]
    [InlineData("Example.class")]
    [InlineData("Example.1")]
    [InlineData("Example Visuals")]
    [InlineData("Example/*comment*/")]
    [InlineData("Example;\nclass Surprise {}")]
    public void RejectsInvalidNamespaceSegmentsBeforeGeneratingSource(string scriptNamespace)
    {
        Assert.False(ScriptLanguage.IsValidNamespace(scriptNamespace));
        Assert.Throws<ArgumentException>(() =>
            ScriptLanguage.CreateClass("Draw", "DrawNode", Guid.NewGuid(), scriptNamespace));
    }

    [Fact]
    public void ConsecutiveScriptsAvoidExistingClassAndFileNamesEvenAfterRenames()
    {
        var project = ProjectDocument.CreateDefault("Sample");
        Assert.Equal("VisualMusic.ProjectScripts", project.ScriptNamespace);
        var first = new ScriptAsset(Guid.NewGuid(), "Draw", "Renamed", "public class DrawNode {}", []);
        var second = new ScriptAsset(Guid.NewGuid(), "Draw", "Other", "public class Helper {}", [])
        {
            Path = "Assets/Scripts/drawnode2.cs"
        };
        var name = ScriptLanguage.NextClassName("Draw", [first, second]);
        Assert.Equal("DrawNode3", name);
    }

    [Fact]
    public void LegacyFragmentsCanShareALabelWithoutExposingIdsOrRewritingSavedClasses()
    {
        var a = new ScriptAsset(Guid.NewGuid(), "Code", "Pulse", "return energy;", []);
        var b = a with { Id = Guid.NewGuid() };
        var build = ProjectScripts.Compile([a, b]);
        Assert.True(build.Success, build.Message);
        Assert.Equal(2, build.Scripts.Select(s => s.TypeName).Distinct().Count());
        Assert.All(build.Scripts, item => Assert.DoesNotContain(item.Id.ToString("N"), item.TypeName));
        var saved = a with { Source = ScriptClassSource.Upgrade(a), Path = "Assets/Scripts/Pulse.cs" };
        var upgraded = ScriptClassSource.UpgradeForProject([b, saved]);
        Assert.Equal(saved.Source, upgraded[1]);
        Assert.NotEqual(upgraded[0], upgraded[1]);
    }
}
