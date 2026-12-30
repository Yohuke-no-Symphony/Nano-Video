using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class NativeInspectorExample
{
    internal static async Task VerifyAsync(StudioController studio, StudioHost host, TimelineEditorViewModel editor,
        ScrollViewer panel, Action<Control, string> capture, CancellationToken token)
    {
        UiLanguage.Use("zh-CN");
        using var reader = new StreamReader(typeof(NativeInspectorExample).Assembly.GetManifestResourceStream("InspectorApi.md")!);
        var source = await reader.ReadToEndAsync(token);
        var scripts = source.Split("```csharp").Skip(1).Select(part =>
        {
            var text = part.Split("```")[0].Trim();
            var type = text.Split(["public sealed class ", "public enum "], StringSplitOptions.None)[1]
                .Split([' ', '\n', '\r', ':'])[0];
            return new ScriptAsset(Guid.NewGuid(), "Code", type, text, []) { Path = $"Assets/{type}.cs" };
        }).ToArray();
        var script = scripts.Single(item => item.Label == "PulseSignal");
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Parameters = new() { ["gain"] = .38, ["energy"] = 1 }
        };
        var layer = new Clip(Guid.NewGuid(), "脉冲示例", ClipKind.Shape, 0, 4) { Shape = new(), Components = [component] };
        var track = new Track(Guid.NewGuid(), "图形", TrackKind.Standard) { Clips = [layer] };
        var project = ProjectCreationService.Create(host.DirectoryPath, new ProjectDocument("Inspector API", 320, 180, new(60))
        {
            Scripts = scripts, Sequence = new() { Tracks = [track] }
        });
        var trust = new ScriptTrust();
        trust.Open(host.DirectoryPath, project.Path);
        trust.Grant(true);
        try
        {
            studio.Attach(project);
            await host.Tasks.DrainAsync(token);
            Assert.Null(studio.CompilationStatus);
            editor.Select(new(track.Id, layer.Id));
            studio.Window.ShowPanel(WorkbenchPanel.Properties);
            panel.Width = 320;
            panel.Background = Avalonia.Media.Brush.Parse("#1B1E20");
            await Capture("InspectorAction-half", "api-transform");
            await Click("InspectorAction-half");
            await Until(() => Current().Transform.Opacity == .5);
            await Capture("InspectorReset-gain", "api-script");
            await Click("InspectorAction-gentle");
            await Until(() => Instance().Parameters["gain"].Scalar == .18);
            await Click("InspectorAction-EnableParts");
            await Until(() => Instance().Fields?.Values.GetValueOrDefault("mode")?.Value == "Custom");
            await Click("InspectorAdd-parts");
            await Until(() => Instance().Fields?.Lists.GetValueOrDefault("parts")?.Length == 1);
            var row = Assert.Single(Instance().Fields!.Lists["parts"]);
            var path = $"parts/{row:N}/weight";
            await Until(() => Find("InspectorAction-half").Length == 2);
            await Click("InspectorAction-half", 1);
            await Until(() => Instance().Parameters.TryGetValue(path, out var weight) && weight.Scalar == .5);
            await Until(() => editor.ComponentValue(component.Id, "light")?.Scalar == .09);
            await Capture("InspectorReset-" + path, "api-list");
            Console.WriteLine($"opacity={Current().Transform.Opacity} gain={Instance().Parameters["gain"].Scalar} " +
                $"weight={Instance().Parameters[path].Scalar} light={editor.ComponentValue(component.Id, "light")?.Scalar} " +
                $"requests={studio.InspectorRequests}");
        }
        finally
        {
            trust.Revoke();
        }

        Clip Current() => studio.Document.Sequence.Tracks.Single().Clips.Single();
        ScriptComponent Instance() => Current().Components.Single();
        Control[] Find(string id) => panel.GetVisualDescendants().OfType<Control>().Where(control =>
            control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control) == id).ToArray();
        async Task Until(Func<bool> predicate)
        {
            while (!predicate())
            {
                token.ThrowIfCancellationRequested();
                studio.Window.UpdateLayout();
                await Task.Delay(25, token);
            }
        }
        async Task Click(string command, int index = 0)
        {
            await Until(() => Find(command).Length > index);
            var button = Assert.IsType<Button>(Find(command)[index]);
            Assert.True(button.IsEffectivelyEnabled);
            button.Command!.Execute(null);
        }
        async Task Capture(string command, string name)
        {
            await Until(() => Find(command).Length > 0);
            studio.Window.UpdateLayout();
            var target = Find(command)[0];
            var point = target.TranslatePoint(default, panel)!.Value;
            var margin = name == "api-script" ? 126 : panel.Viewport.Height * .5;
            panel.Offset = new(0, Math.Clamp(panel.Offset.Y + point.Y - margin, 0,
                Math.Max(0, panel.Extent.Height - panel.Viewport.Height)));
            await Task.Delay(170, token);
            var top = target.TranslatePoint(default, panel)!.Value.Y;
            Assert.InRange(top, 0, panel.Viewport.Height - target.Bounds.Height);
            capture(panel, name);
        }
    }
}
