using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class InspectorDocumentationTests
{
    [Theory]
    [InlineData("InspectorApi.md")]
    [InlineData("InspectorApi.zh-CN.md")]
    public async Task PublishedExamplesCompileAndAffectTheSameInstance(string resource)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var token = deadline.Token;
        using var reader = new StreamReader(typeof(InspectorDocumentationTests).Assembly.GetManifestResourceStream(resource)!);
        var document = await reader.ReadToEndAsync(token);
        var sources = document.Split("```csharp").Skip(1).Select((part, i) =>
            new ScriptAsset(Guid.NewGuid(), "Code", $"Example{i}", part.Split("```")[0].Trim(), [])
            {
                Path = $"Assets/Example{i}.cs"
            }).ToArray();
        var build = ProjectScripts.Compile(sources, token);
        Assert.True(build.Success, build.Message);
        var schema = Assert.Single(build.Components).Value;
        var list = schema.Inputs.Single(field => field.Id == "parts");
        var child = Guid.NewGuid();
        var component = ComponentValues.Insert(new(Guid.NewGuid(), schema.ScriptId), list, child) with
        {
            Parameters = new() { ["energy"] = 1 }
        };
        var owner = Guid.NewGuid();
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var timeout = TimeSpan.FromSeconds(10);

        async Task Apply(Func<InspectorBinding, InspectorRequest> requestFor)
        {
            var binding = InspectorBinding.ForScript(schema, component, owner);
            var request = requestFor(binding);
            var response = await worker.InspectAsync(request, timeout, true, token);
            Assert.True(response.Success, string.Join(", ", response.Diagnostics.Select(error => error.Message)));
            component = binding.Apply(component, request, response.Inspector!);
        }

        await Apply(binding => binding.Request(build.Inspectors.Editor(schema.TypeName), action: "gentle"));
        await Apply(binding => binding.Request(null, action: "EnableParts", buttonSource: schema.ScriptId));
        await Apply(binding => binding.Drawers(build.Inspectors)
            .Single(request => request.Field == $"parts/{child:N}/weight") with { Action = "half" });
        Assert.Equal("Custom", component.Fields!.Values["mode"].Value);
        var inputs = new ComponentInputs(component.Id, owner) { Fields = component.Fields, Parameters = component.Parameters };
        var result = await worker.ExecuteComponentAsync(schema.ScriptId, new FrameContext(0, new(60)), inputs,
            timeout, true, token);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(error => error.Message)));
        Assert.Equal(.09, result.ComponentOutputs["light"].Scalar, 8);
    }
}
