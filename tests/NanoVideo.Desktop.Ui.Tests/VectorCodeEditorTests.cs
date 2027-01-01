using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AvaloniaEdit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VectorCodeEditorTests
{
    [Fact]
    public void ExternalShaderEditsRefreshUniformPortsAndReportInvalidChanges()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            const string SOURCE = "float2 offset; float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return float4(offset, 0, 1); }";
            var script = ScriptSource.Decode("movement.hlsl", SOURCE);
            var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("External") with
            {
                Scripts = [script]
            });
            var path = ScriptWorkspace.SourceFile(file, script.Id);
            File.WriteAllText(path, SOURCE.Replace("offset", "pivot"));
            var changed = Assert.Single(ScriptWorkspace.ReadChanges(file));
            Assert.Equal("pivot", Assert.Single(changed.Ports, port => port.Type == "Vector2").Id);
            File.WriteAllText(path, "float2 ;");
            Assert.Contains("HLSL", Assert.Throws<InvalidDataException>(() => ScriptWorkspace.ReadChanges(file)).Message);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void ReflectedShaderColorsAndDirectionsPreserveChannelTypesDefaultsAndEditedLiterals()
    {
        const string SOURCE = """
            // @color "颜色" default=#FF804000
            float4 pigment;
            // @vector "方向" default=(0.25,0,0.5)
            float3 direction;
            float4 PSMain(float4 position : SV_Position) : SV_Target { return pigment + float4(direction, 0); }
            """;
        var script = ScriptSource.Decode("lighting.hlsl", SOURCE);
        var color = Assert.Single(script.Ports, p => p.Type == "Vector4");
        var vector = Assert.Single(script.Ports, p => p.Type == "Vector3");
        Assert.Equal("color", color.Widget);
        Assert.Equal("颜色", color.Name);
        Assert.Equal(new PropertyValue(128 / 255f, 64 / 255f, 0, 1), color.ExtendedDefaultValue);
        var node = NodeCatalog.Create("Shader", 0, 0) with { Source = SOURCE, Ports = script.Ports };
        Assert.Equal(new PropertyValue(.25, 0, .5), NodeInputs.Channels(node, vector));
        var changed = NodeInputs.WithChannels(node, vector.Id, "(0.5, 1, 0)");
        Assert.Equal(new PropertyValue(.5, 1, 0), NodeInputs.Channels(changed, vector));
        Assert.Equal(node.Settings, NodeInputs.WithChannels(changed, vector.Id, "").Settings);
        Assert.Throws<InvalidDataException>(() => NodeInputs.WithChannels(node, vector.Id, "1,2"));
        Assert.Throws<InvalidDataException>(() => NodeInputs.WithChannels(node, color.Id, "1,NaN,0,1"));
        var version = ScriptVersion.Compile([script], TestContext.Current.CancellationToken);
        Assert.True(version.Success);
        Assert.Equal(color, Assert.Single(version.ForEditor(script.Id).Ports, p => p.Id == color.Id).ToNodePort());
    }

    [Fact]
    public void ImportAndCompileDiscoverShaderUniformsAndPreserveTheirLabels()
    {
        const string SOURCE = """
            float2 anchor;
            float2 offset;
            float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return float4(anchor + offset, 0, 1); }
            """;
        var script = ScriptSource.Decode("movement.hlsl", SOURCE);
        Assert.Equal("offset", Assert.Single(script.Ports, port => port.Type == "Vector2").Id);
        var renamed = script with
        {
            Ports = script.Ports.Select(p => p.Id == "offset" ? p with { Name = "偏移" } : p).ToArray()
        };
        var version = ScriptVersion.Compile([renamed], TestContext.Current.CancellationToken);
        Assert.True(version.Success);
        Assert.Equal("偏移", Assert.Single(version.ForEditor(script.Id).Ports).Name);
        var broken = ScriptVersion.Compile([renamed with { Source = "float2 ;" }], TestContext.Current.CancellationToken);
        Assert.False(broken.Success);
        Assert.Equal(renamed.Ports, broken.Scripts[0].Ports);
        var updated = ScriptSource.Decode("movement.hlsl", SOURCE.Replace("offset", "sourcePosition"), existing: renamed);
        Assert.Equal(script.Id, updated.Id);
        Assert.Equal("sourcePosition", Assert.Single(updated.Ports, port => port.Type == "Vector2").Id);
    }

    [AvaloniaFact]
    public async Task ShaderEditorAddsUniformAndReconcilesAfterDirectEdits()
    {
        var editor = new CodeEditorView();
        var window = new Window { Width = 810, Height = 460, Content = editor };
        try
        {
            window.Show();
            VisualNode? applied = null;
            editor.Applied += value => applied = value;
            var shader = NodeCatalog.Create("Shader", 0, 0);
            editor.Edit(shader);
            Assert.True(await editor.ApplyAsync());
            Click(editor, "TogglePorts");
            window.UpdateLayout();
            Click(editor, "AddVectorUniform");
            Assert.True(await editor.ApplyAsync());
            Assert.NotNull(applied);
            var port = Assert.Single(applied.Ports, p => p.Type == "Vector2");
            Assert.Contains($"float2 {port.Id};", applied.Source);
            Field<TextEditor>(editor, "ScriptSource").Text = shader.Source;
            Assert.True(await editor.ApplyAsync());
            Assert.Equal(shader.Ports, applied.Ports);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task VectorPortPanelEditsBothComponentsAndValidatesBothBounds()
    {
        var editor = new CodeEditorView();
        var window = new Window { Width = 810, Height = 460, Content = editor };
        try
        {
            window.Show();
            VisualNode? applied = null;
            editor.Applied += value => applied = value;
            editor.Edit(NodeCatalog.Create("Code", 0, 0) with { Source = ScriptLanguage.DefaultSource("Code") });
            Assert.True(await editor.ApplyAsync());
            Click(editor, "TogglePorts");
            window.UpdateLayout();
            Click(editor, "AddVectorInput");
            Assert.True(await editor.ApplyAsync());
            window.UpdateLayout();
            Assert.NotNull(applied);
            var input = Assert.Single(applied.Ports, p => p.Type == "Vector2");
            Assert.True(Assert.Single(editor.GetVisualDescendants().OfType<VectorEditor>()).IsEffectivelyVisible);
            Field<TextBox>(editor, "PortDefaultX").Text = "-2.5";
            Field<TextBox>(editor, "PortDefaultY").Text = "12";
            Field<TextBox>(editor, "PortMinimum").Text = "-3";
            Field<TextBox>(editor, "PortMaximum").Text = "7";
            Assert.False(await editor.ApplyAsync());
            Field<TextBox>(editor, "PortDefaultY").Text = "6.5";
            Assert.True(await editor.ApplyAsync());
            Assert.Equal(new Vector2(-2.5, 6.5), Assert.Single(applied.Ports, p => p.Id == input.Id).VectorDefaultValue);
            Click(editor, "AddVectorOutput");
            Assert.True(await editor.ApplyAsync());
            Assert.Single(applied.Ports, p => p.IsOutput && p.Type == "Vector2");
            Click(editor, "AddVector3Input");
            Assert.True(await editor.ApplyAsync());
            window.UpdateLayout();
            var triple = Assert.Single(applied.Ports, p => p.Type == "Vector3");
            Field<TextBox>(editor, "PortDefaultZ").Text = "8";
            Field<TextBox>(editor, "PortMinimum").Text = "-3";
            Field<TextBox>(editor, "PortMaximum").Text = "7";
            Assert.False(await editor.ApplyAsync());
            Field<TextBox>(editor, "PortDefaultZ").Text = "3.5";
            Assert.True(await editor.ApplyAsync());
            Assert.Equal(new PropertyValue(0, 0, 3.5), Assert.Single(applied.Ports, p => p.Id == triple.Id).ExtendedDefaultValue);
            Click(editor, "AddVector3Output");
            Assert.True(await editor.ApplyAsync());
            Assert.Single(applied.Ports, p => p.IsOutput && p.Type == "Vector3");
        }
        finally
        {
            window.Close();
        }
    }

    private static T Field<T>(Control editor, string name) where T : Control =>
        editor.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Control editor, string name) =>
        Field<Button>(editor, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
