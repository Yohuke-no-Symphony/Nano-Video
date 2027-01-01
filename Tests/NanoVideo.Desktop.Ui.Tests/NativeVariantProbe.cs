using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Compositions;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Variants;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class NativeVariantProbe
{
    [STAThread]
    public static int Main(string[] args)
    {
        var inspectors = args is [_, "--editor-windows" or "--inspectors" or "--inspector-api" or "--headless-inspectors"]
            or [_, "--editor-windows", _];
        if (args.Length != 1 && !inspectors)
        {
            Console.Error.WriteLine("Specify the screenshot directory.");
            return 2;
        }
        var output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(output);
        var root = Directory.CreateTempSubdirectory("nv-native-variant-");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var exit = 1;
        try
        {
            var app = AppBuilder.Configure<App>();
            if (args is [_, "--headless-inspectors"])
            {
                app.UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });
            }
            else
            {
                app.UsePlatformDetect();
            }
            app.SetupWithoutStarting();
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    if (args is [_, "--editor-windows", ..])
                    {
                        await NativeEditorWindowProbe.Capture(root.FullName, output, stop.Token, args.ElementAtOrDefault(2));
                        exit = 0;
                        return;
                    }
                    if (inspectors)
                    {
                        await CaptureInspectors(root.FullName, output, stop.Token, args[1] == "--inspector-api");
                        exit = 0;
                        return;
                    }
                    var (file, update) = await VariantReviewProject.CreateAsync(root.FullName);
                    var placement = await VariantReviewProject.CreateAsync(Path.Combine(root.FullName, "position"), insert: true);
                    foreach (var language in new[] { "zh-CN", "en-US", "ja-JP" })
                    {
                        UiLanguage.Use(language);
                        await Capture(file, update, output, language, stop.Token);
                        await CaptureResources(file.Document, output, language, stop.Token);
                    }
                    UiLanguage.Use("zh-CN");
                    await Capture(placement.File, placement.Update, output, "position", stop.Token);
                    await CaptureOutput(file, output, stop.Token);
                    exit = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                }
                finally
                {
                    stop.Cancel();
                }
            });
            Dispatcher.UIThread.MainLoop(stop.Token);
            return exit;
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static async Task CaptureInspectors(string root, string output, CancellationToken token, bool apiOnly)
    {
        var window = App.CreateMainWindow();
        window.Width = 1600;
        window.Height = 1020;
        var host = new StudioHost(root);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var project = ProjectCreationService.Create(root, ProjectDocument.CreateDefault("Inspector"));
        try
        {
            window.Show();
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            studio.Attach(project);
            await host.Tasks.DrainAsync(token);
            await Task.Delay(480, token);
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
            var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
            var primary = (ScrollViewer)tools[WorkbenchPanel.Properties]!;
            var inspector = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
            if (apiOnly)
            {
                await NativeInspectorExample.VerifyAsync(studio, host, editor, primary, SaveView, token);
                return;
            }
            var assets = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
            editor.InsertLayer(ClipKind.Text);
            editor.ChangeText(editor.Selection.ClipId!.Value, "Autumn");
            var title = editor.Selection;
            await studio.ResourceCommandAsync("NewStyle", null);
            var style = studio.Document.Resources.Single(r => r.Extension == ".nvstyle");
            editor.InsertLayer(ClipKind.Shape);
            var shape = editor.Selection;
            foreach (var language in new[] { "zh-CN", "en-US", "ja-JP" })
            {
                UiLanguage.Use(language);
                inspector.DockHost.Width = 264;
                inspector.DockHost.Background = Avalonia.Media.Brush.Parse("#1B1E20");
                assets.SelectResource(style.Id);
                window.ShowPanel(WorkbenchPanel.Properties);
                await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
                await Task.Delay(360, token);
                SavePanel("style-" + language);
                if (!inspector.Preview.GetVisualDescendants().OfType<TextBox>().Any(t => t.Name == "InspectorStyleSample") ||
                    primary.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text == style.Name) != 1)
                {
                    throw new InvalidOperationException(string.Join(", ", primary.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
                }
                editor.Select(shape);
                await Task.Delay(180, token);
                var queue = primary.GetVisualDescendants().OfType<InspectorSection>().Single(s => s.Name == "InspectorQueue");
                if (queue.IsExpanded)
                {
                    throw new InvalidOperationException(queue.Name);
                }
                SavePanel("clip-" + language);
                queue.IsExpanded = true;
                primary.UpdateLayout();
                queue.BringIntoView();
                await Task.Delay(100, token);
                SavePanel("queue-" + language);
                editor.Select(title);
                await Task.Delay(180, token);
                ComboBox Selector() => primary.GetVisualDescendants().OfType<AssetReferencePicker>()
                    .Single(field => field.Picker.Name == "InspectorTextStyle").Picker;
                Selector().SelectedIndex = 1;
                await Task.Delay(180, token);
                if (Selector().SelectedIndex != 1)
                {
                    throw new InvalidOperationException(Selector().Name);
                }
                Selector().BringIntoView();
                await Task.Delay(100, token);
                SavePanel("reference-" + language);
            }
            var components = ComponentProbeProject.Create(root);
            var trust = new ScriptTrust();
            trust.Open(root, components.Path);
            trust.Grant(true);
            UiLanguage.Use("zh-CN");
            studio.Attach(components);
            await host.Tasks.DrainAsync(token);
            var effects = (ScrollViewer)tools[WorkbenchPanel.Properties]!;
            var track = components.Document.Sequence.Tracks.Single();
            var clip = track.Clips.Single();
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            inspector.DockHost.Width = 320;
            effects.Background = Avalonia.Media.Brush.Parse("#1B1E20");
            var component = clip.Components.Single();
            while (editor.CurrentComponentFrame(component.Id) is null)
            {
                await Task.Delay(100, token);
            }
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded, token);
            var debug = effects.GetVisualDescendants().OfType<InspectorSection>().Single(s => s.Name == "ComponentDebug");
            debug.IsExpanded = true;
            debug.BringIntoView();
            await Task.Delay(200, token);
            var trace = (ComponentTraceViewModel)debug.GetVisualDescendants().OfType<ComponentTraceView>().Single().DataContext!;
            var liveOutput = effects.GetVisualDescendants().OfType<TextBlock>()
                .Single(field => Avalonia.Automation.AutomationProperties.GetAutomationId(field) == "ComponentOutput-value");
            var symbols = debug.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "CopySymbols");
            if (!trace.Values.Contains("PID", StringComparison.Ordinal) || !trace.Values.Contains("24", StringComparison.Ordinal) ||
                liveOutput.Text != "24" || !symbols.IsVisible || symbols.Bounds.Width < 72 || !File.Exists(trace.Symbols))
            {
                throw new InvalidOperationException(trace.Values + Environment.NewLine + liveOutput.Text);
            }
            SaveView(effects, "component-zh-CN");
            trust.Revoke();
            var accepted = await InspectorFileTests.InspectFilesAndDropAsync(studio, host, root, SaveView, token);
            inspector.DockHost.Width = double.NaN;
            var sample = studio.Document.Scripts.Single(script => script.Kind == "Code");
            window.ShowPanel(WorkbenchPanel.Assets);
            assets.Model.TwoColumns = true;
            assets.Model.Rename(assets.Model.Find(studio.Document.TimelineId)!, "片头");
            assets.SelectResource(sample.Id);
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded, token);
            await Task.Delay(200, token);
            SaveView(assets, "asset-browser");
            SaveView(window, "workbench");
            var shader = studio.Document.Scripts.Single(script => script.Path == "Assets/Layer.hlsl");
            assets.SelectResource(shader.Id);
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded, token);
            SavePanel("references");
            await File.WriteAllTextAsync(Path.Combine(output, "inspector-drop.json"),
                System.Text.Json.JsonSerializer.Serialize(accepted), token);

            void SavePanel(string name)
            {
                SaveView(inspector.DockHost, name);
            }
            void SaveView(Control view, string name)
            {
                view.UpdateLayout();
                using var capture = new RenderTargetBitmap(PixelSize.FromSize(view.Bounds.Size, 1));
                capture.Render(view);
                using var stream = File.Create(Path.Combine(output, "inspector-" + name + ".png"));
                capture.Save(stream, PngBitmapEncoderOptions.Default);
            }
        }
        finally
        {
            studio.Attach(project);
            window.Close();
        }
    }

    private static async Task CaptureResources(ProjectDocument document, string output, string name, CancellationToken token)
    {
        var track = document.Sequence.Tracks[0];
        var instance = track.Clips[0];
        var graph = new GraphAsset(Guid.NewGuid(), "色彩校正", new([], [])) { Kind = GraphKind.Filter, Path = "Assets/色彩校正.nvgraph" };
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/巡演标志.png");
        var layer = new Clip(Guid.NewGuid(), "标志", ClipKind.Image, 0, 8)
        {
            AssetId = asset.Id, Effects = [new(Guid.NewGuid(), graph.Id)]
        };
        var logo = new Track(Guid.NewGuid(), "图形", TrackKind.Standard) { Clips = [layer] };
        var current = document with
        {
            Graphs = [graph], Assets = [asset],
            Timelines = document.Timelines.Select(t => t.Id != instance.CompositionId ? t :
                t with { Sequence = t.Sequence with { Tracks = [logo, .. t.Sequence.Tracks] } }).ToArray()
        };
        foreach (var copy in new[] { false, true })
        {
            var model = new CompositionResourceViewModel(current, [instance.Id], track.Id, copy ? instance.Id : null, "Assets");
            var window = new CompositionResourceWindow(model);
            try
            {
                window.Show();
                await model.Ready.WaitAsync(token);
                if (!model.CanCreate)
                {
                    throw new InvalidOperationException(model.Message);
                }
                await Task.Delay(150, token);
                var mode = copy ? "detach" : "extract";
                Save(window, output, $"{mode}-{name}");
                if (copy)
                {
                    model.Deep = true;
                    await model.Ready.WaitAsync(token);
                    if (!model.CanCreate || model.Plan?.CreatedFiles.Length != 2)
                    {
                        throw new InvalidOperationException(model.Message);
                    }
                    window.Width = 388;
                    await Task.Delay(150, token);
                    Save(window, output, $"{mode}-{name}-deep");
                }
            }
            finally
            {
                window.Close();
            }
        }
    }

    private static async Task Capture(ProjectFile file, CompositionUpdate update, string output, string name, CancellationToken token)
    {
        var window = new VariantUpdateWindow(file, update, 1.5, false);
        try
        {
            window.Show();
            await window.Model.PreviewReady.WaitAsync(token);
            await Task.Delay(220, token);
            if (window.Model.Before is null || window.Model.After is null || window.Model.CanApply)
            {
                throw new InvalidOperationException(window.Model.Message);
            }
            Save(window, output, name);
            window.Width = 700;
            window.Height = 528;
            await Task.Delay(240, token);
            Save(window, output, name + "-narrow");
            window.Model.ChooseCommand.Execute(name == "position" ? VariantChoice.PlaceAfter : VariantChoice.Source);
            await window.Model.PreviewReady.WaitAsync(token);
            if (!window.Model.CanApply || window.Model.HasMessage)
            {
                throw new InvalidOperationException(window.Model.Message);
            }
            await Task.Delay(120, token);
            Save(window, output, name + "-resolved");
        }
        finally
        {
            window.Close();
            await window.Cleanup;
        }
    }

    private static async Task CaptureOutput(ProjectFile file, string output, CancellationToken token)
    {
        var versions = new ProjectVersions(file);
        var result = await CompositionVariants.RefreshOutputAsync(file, token);
        var version = await versions.SaveAsync(ProjectVersions.OutputReference(file.Document.TimelineId), token: token);
        foreach (var language in new[] { "en-US", "ja-JP", "zh-CN" })
        {
            UiLanguage.Use(language);
            var model = await OutputVersionViewModel.InspectAsync(file, result, true, false, token);
            if (!model.CanExport || !model.CanResolve || model.VersionId != version.Id)
            {
                throw new InvalidOperationException(model.Description);
            }
            var window = new OutputVersionWindow(model);
            try
            {
                window.Show();
                await Task.Delay(220, token);
                Save(window, output, $"output-{language}");
                window.Width = window.MinWidth;
                window.GetVisualDescendants().OfType<Expander>().Single(section =>
                    Equals(section.Header, UiLanguage.Get("VersionDependencies"))).IsExpanded = true;
                await Task.Delay(180, token);
                Save(window, output, $"output-narrow-{language}");
            }
            finally
            {
                window.Close();
            }
        }
    }

    private static void Save(Window window, string directory, string name)
    {
        window.UpdateLayout();
        using var capture = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1));
        capture.Render(window);
        using var stream = File.Create(Path.Combine(directory, $"p5-variant-update-{name}.png"));
        capture.Save(stream, PngBitmapEncoderOptions.Default);
    }
}
