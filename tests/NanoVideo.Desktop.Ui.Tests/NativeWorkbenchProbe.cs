using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.Library;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Scenes;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

/// <summary>Build the native workbench probe separately with -p:NanoVideoNativeCheck=true and supply an empty screenshot directory.</summary>
internal static class NativeWorkbenchProbe
{
    [STAThread]
    private static int Main(string[] args)
    {
        var importsOnly = args is [_, "--native-imports" or "--headless-imports"];
        var pluginOnly = args is [_, "--native-plugin" or "--headless-plugin"];
        var rigOnly = args is [_, "--native-rig" or "--headless-rig"];
        var textOnly = args is [_, "--native-text-timing" or "--headless-text-timing"];
        var nestingOnly = args is [_, "--native-nesting" or "--headless-nesting"];
        var blackboardOnly = args is [_, "--native-blackboard" or "--headless-blackboard"];
        var outputOnly = args is [_, "--native-output" or "--headless-output"];
        var headless = args is [_, "--headless-imports" or "--headless-rig" or "--headless-blackboard" or "--headless-nesting" or "--headless-output" or "--headless-project" or "--headless-source" or "--headless-inspector" or "--headless-components" or "--headless-stack" or "--headless-example" or "--headless-cards"];
        var exampleOnly = args is [_, "--native-example" or "--headless-example"];
        var cardsOnly = args is [_, "--native-cards" or "--headless-cards"];
        var stackOnly = args is [_, "--native-stack" or "--headless-stack"];
        var componentOnly = args is [_, "--native-components" or "--headless-components"];
        var projectOnly = args is [_, "--headless-project" or "--native-project"];
        var sourceOnly = args is [_, "--native-source" or "--headless-source"];
        var inspectorOnly = args is [_, "--native-inspector" or "--headless-inspector"];
        headless |= args is [_, "--headless-text-timing" or "--headless-plugin"];
        if (args.Length != 1 && !pluginOnly && !textOnly && !importsOnly && !rigOnly && !blackboardOnly && !nestingOnly && !outputOnly && !projectOnly && !sourceOnly && !inspectorOnly && !componentOnly && !exampleOnly && !stackOnly && !cardsOnly)
        {
            Console.Error.WriteLine("请指定空的截图目录，可指定 --native-plugin、--native-imports、--native-rig、--native-nesting、--native-blackboard、--native-output、--native-project、--native-source、--native-inspector、--native-components、--native-stack、--native-cards、--native-example 或相应的 --headless-… 模式。");
            return 2;
        }
        var output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(output);
        var folder = Directory.CreateTempSubdirectory("NanoVideo-native-");
        // The full run saves native screenshots in multiple languages. Keep separate deadlines for individual checks and interactions.
        var budget = TimeSpan.FromSeconds(args.Length == 1 ? 150 : 60);
        using var quit = new CancellationTokenSource(budget + TimeSpan.FromSeconds(30));
        using var timeout = new CancellationTokenSource(budget);
        try
        {
            var project = pluginOnly ? PreparePlugin(folder.FullName) :
                textOnly ? PrepareTextTiming(folder.FullName) : rigOnly ? RigEditorFixture.Create(folder.FullName) :
                blackboardOnly ? PrepareBlackboard(folder.FullName) :
                nestingOnly ? PrepareNesting(folder.FullName) : cardsOnly ? PrepareCards(folder.FullName) :
                outputOnly ? PrepareOutput(folder.FullName) : stackOnly ? PrepareStack(folder.FullName) :
                componentOnly ? PrepareComponents(folder.FullName) : Prepare(folder.FullName);
            var app = AppBuilder.Configure<App>();
            if (headless)
            {
                app.UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });
            }
            else
            {
                app.UsePlatformDetect();
            }
            app.SetupWithoutStarting();
            // Skip the desktop lifetime. MainWindow uses an in-memory layout and Attach leaves the recent file list untouched.
            var window = App.CreateMainWindow();
            window.Width = 1600;
            window.Height = cardsOnly ? 1100 : 1020;
            var host = new StudioHost(folder.FullName);
            host.Configure(host.Settings with { OpenScriptsExternally = false });
            var studio = new StudioController(window, host);
            var result = 1;
            window.Opened += async (_, _) =>
            {
                try
                {
                    if (pluginOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CapturePlugin(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (importsOnly)
                    {
                        var source = Path.Combine(project.DirectoryPath, "Assets", "Pulse.mid");
                        File.WriteAllBytes(source, Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00"));
                        project = AssetDatabase.Refresh(project);
                        studio.Attach(project);
                        await CaptureImports(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (textOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureTextTiming(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (rigOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureRig(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (nestingOnly)
                    {
                        studio.PreviewRequested += sample => sample.Presented = backend =>
                            Console.WriteLine($"Preview frame {sample.Index} · {backend}");
                        studio.Attach(project);
                        await CaptureNesting(studio, host, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (blackboardOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureBlackboard(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (outputOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureOutput(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (exampleOnly)
                    {
                        await CaptureExample(studio, host, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (cardsOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureCards(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (stackOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureStack(studio, output, !headless, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (componentOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureComponents(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (inspectorOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureInspector(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (sourceOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        await CaptureSource(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    if (projectOnly)
                    {
                        studio.Attach(project);
                        await host.Tasks.DrainAsync(timeout.Token);
                        studio.OpenGraphFile(project.Document.Graphs.Single().Id);
                        await CreateScript(studio, output, timeout.Token);
                        await CaptureProject(studio, output, timeout.Token);
                        result = 0;
                        return;
                    }
                    await CheckNoteGroups(window, output, timeout.Token);
                    await CaptureSpectrum(studio, host, project, output, timeout.Token);
                    await OpenGenerator(studio, output, timeout.Token);
                    await CaptureClipMenu(window, output, timeout.Token);
                    await VerifyChrome(window, host, output, timeout.Token);
                    await Capture(window, host, project, output, timeout.Token);
                    await CreateScript(studio, output, timeout.Token);
                    await CaptureProject(studio, output, timeout.Token);
                    result = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                }
                finally
                {
                    if (studio.Document != project.Document)
                    {
                        studio.Attach(project);
                    }
                    window.Close();
                    quit.Cancel();
                }
            };
            window.Show();
            Dispatcher.UIThread.MainLoop(quit.Token);
            if (window.IsVisible)
            {
                window.Close();
            }
            return result;
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static ProjectFile PreparePlugin(string folder)
    {
        var file = ProjectCreationService.Create(folder, ProjectDocument.CreateDefault("Plugin"));
        var source = new ScriptAsset(Guid.NewGuid(), "Code", "Palette", """
            using NanoVideo.Scripting;
            [ProjectSettings("Color/Palette")]
            public sealed class PaletteSettings { }
            public sealed class Swatch { }
            """, []) { Path = "Assets/Palette.cs" };
        var build = ProjectScripts.CompileProject([source],
            [new(Guid.NewGuid(), "Assets/Palette.asmdef", """{"name":"Palette"}""")], null, true, projectDirectory: folder);
        File.WriteAllBytes(Path.Combine(file.DirectoryPath, "Assets", "Palette.dll"), build.AssemblyImages.Single().Image.ToArray());
        return AssetDatabase.Refresh(file);
    }

    private static async Task CapturePlugin(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        window.ShowPanel(WorkbenchPanel.Assets);
        var assets = (AssetTreeView)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Assets).Body.Content!;
        assets.Model.TwoColumns = false;
        var id = studio.Document.Resources.Single(r => r.Name == "Palette.dll").Id;
        UiLanguage.Use("zh-CN");
        assets.SelectResource(id);
        await Task.Delay(350, token);
        var binary = assets.Model.Find(id)!;
        if (binary.Children.Single().Name != "PaletteSettings")
        {
            throw new InvalidOperationException("Unexpected plug-in type.");
        }
        assets.Model.Toggle(binary);
        await Task.Delay(180, token);
        var inspector = window.GetVisualDescendants().OfType<PluginInspectorView>().Single(item => item.IsEffectivelyVisible);
        Save(window, output, "plugin.png");
        inspector.FindControl<CheckBox>("PluginShowTypes")!.IsChecked = true;
        await Task.Delay(180, token);
        if (assets.Model.Find(id)!.Children.Count != 2)
        {
            throw new InvalidOperationException("Missing public plug-in type.");
        }
        Save(inspector, output, "plugin-inspector.png");
    }

    private static async Task CaptureImports(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        window.ShowPanel(WorkbenchPanel.Assets);
        var assets = (AssetTreeView)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Assets).Body.Content!;
        var source = studio.Document.Assets.Single(a => a.Kind == AssetKind.Midi && a.Origin is null);
        while (!studio.Document.Assets.Any(item => item.Origin?.ParentId == source.Id))
        {
            await Task.Delay(25, token);
        }
        var child = studio.Document.Assets.Single(item => item.Origin?.ParentId == source.Id);
        foreach (var locale in new[] { "en-US", "ja-JP", "zh-CN" })
        {
            UiLanguage.Use(locale);
            assets.SelectResource(child.Id);
            await Task.Delay(250, token);
            Save(window, output, $"score-{locale}.png");
            assets.SelectResource(source.Id);
            await Task.Delay(250, token);
            Save(window, output, $"import-{locale}.png");
            await studio.Operations.RunAsync("Tasks.RefreshAssets", async context =>
            {
                context.ReportProgress(new("Tasks.IndexAssets", 2, 5, source.Path));
                await Task.Delay(250, token);
                Save(window, output, $"refresh-assets-{locale}.png");
            }, canCancel: true);
        }
        await studio.Operations.RunAsync("Tasks.CompileScripts", async _ =>
        {
            await Task.Delay(250, token);
            Save(window, output, "compiling.png");
        }, restrictEditing: false);
    }

    private static ProjectFile PrepareTextTiming(string folder)
    {
        var path = Path.Combine(folder, "Waveform.wav");
        WriteSignal(path);
        var title = new Clip(Guid.NewGuid(), "Cue", ClipKind.Text, 0, 4)
        {
            Text = new("春风 拂过 湖面")
            {
                Timing = [new(0, 2, 0, 1), new(3, 2, 1, 2), new(6, 2, 2.5, 4)]
            }
        };
        return SourceTestAudio.CreateProject(folder, new ProjectDocument("Text timing", 640, 360, new(24))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Text", TrackKind.Standard) { Clips = [title] }] }
        }, path, 4);
    }

    private static async Task CaptureTextTiming(StudioController studio, string output, CancellationToken token)
    {
        var timeline = (TimelinePanel)studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content!;
        var playback = (PlaybackViewModel)timeline.DataContext!;
        var clip = playback.Editor.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Text is not null);
        var source = new TextTimingViewModel(clip, _ => { }, playback, new() { ShowWaveform = true });
        source.Select(3, 5);
        var window = new TextTimingEditorWindow(source);
        try
        {
            window.Show(studio.Window);
            playback.Seek(1.5);
            foreach (var locale in new[] { "zh-CN", "en-US", "ja-JP" })
            {
                UiLanguage.Use(locale);
                await Task.Delay(550, token);
                if (window.Editor.CueLane.Bounds.Width < 250 || window.Editor.CueStart.Value != 1)
                {
                    throw new InvalidOperationException("Text timing editor failed to lay out or preserve its selection.");
                }
                Save(window, output, $"text-timing-{locale}.png");
            }
            window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
            window.Width = 690;
            await Task.Delay(350, token);
            Save(window, output, "text-timing-light.png");
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task CaptureRig(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        var key = "rig:" + rig.Id.ToString("N");
        async Task WaitForEditor(bool floating = false)
        {
            var control = window.Workbench.Editors[key].DockHost;
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            while (TopLevel.GetTopLevel(control) is not Window host || (host != window) != floating ||
                !control.IsEffectivelyVisible || control.Bounds.Width < 1 || control.Bounds.Height < 1 ||
                control.Bounds.Width > host.ClientSize.Width || control.Bounds.Height > host.ClientSize.Height)
            {
                await Task.Delay(40, token);
            }
        }
        foreach (var (locale, mode) in new[] { ("en-US", 1), ("ja-JP", 2), ("zh-CN", 4) })
        {
            UiLanguage.Use(locale);
            studio.OpenRig(rig);
            var model = studio.RigEditors[rig.Id];
            model.BoneIndex = 1;
            model.Mode = mode;
            await WaitForEditor();
            var tool = window.Workbench.Editors[key];
            if (model.Dirty || model.Binding is null || model.Textures.Count != 1)
            {
                throw new InvalidOperationException($"Invalid editor state in {locale} · {model.Status}");
            }
            Save(tool.DockHost, output, $"rig-{locale}.png");
            if (locale == "zh-CN")
            {
                model.Mode = 2;
                window.UpdateLayout();
                var canvas = tool.DockHost.GetVisualDescendants().OfType<RigCanvas>().Single();
                var size = canvas.Bounds.Size;
                model.ReorderNodes(false, 1, 0);
                window.UpdateLayout();
                var warning = UiLanguage.Get("RigEditor.Siblings");
                if (studio.ConsoleModel.Latest is not { Warning: true } entry || entry.AssetId != rig.Id ||
                    entry.Message != warning || !window.ConsoleStatus.IsVisible || ToolTip.GetTip(canvas) is not null ||
                    size.Width <= 0 || size.Height <= 0 || canvas.Bounds.Size != size ||
                    tool.DockHost.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == warning))
                {
                    throw new InvalidOperationException("The rig editor did not route the reorder warning to the workbench console.");
                }
                Save(window, output, "rig-weight-log.png");
                model.Mode = mode;
            }
        }
        window.Workbench.FloatEditor(key);
        await WaitForEditor(floating: true);
        Save(window.Workbench.Editors[key].DockHost, output, "rig-floating.png");
        window.Workbench.DockEditor(key);
        window.Workbench.CloseEditor(key);
        await studio.ResourceCommandAsync("InsertRig", rig.Id);
        window.ShowPanel(WorkbenchPanel.Preview);
        await Task.Delay(350, token);
        var properties = (ScrollViewer)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Body.Content!;
        properties.ScrollToEnd();
        await Task.Delay(100, token);
        Save(window, output, "rig-inspector.png");
    }

    private static async Task CaptureExample(StudioController studio, StudioHost host, string output, CancellationToken token)
    {
        host.Configure(host.Settings with { Workspace = host.DirectoryPath });
        var window = studio.Window;
        var model = new NewProjectViewModel(host, ProjectDocument.CreateDefault("Demo"), null, false);
        var setup = new NewProjectDialog(model);
        try
        {
            setup.Show(window);
            setup.Templates.SelectedItem = model.Choices.Single(item => item.Example);
            foreach (var locale in new[] { "en-US", "ja-JP", "zh-CN" })
            {
                UiLanguage.Use(locale);
                await Task.Delay(130, token);
                if (setup.Thumbnail.Source is null || !setup.IncludeCode.IsEffectivelyVisible || !model.CanCreate)
                {
                    throw new InvalidDataException(model.Error);
                }
                Save(setup, output, $"create-example-{locale}.png");
            }
        }
        finally
        {
            setup.Close();
        }
        var file = await model.CreateAsync() ?? throw new InvalidDataException(model.Error);
        studio.Attach(file);
        window.ShowPanel(WorkbenchPanel.Assets);
        window.ShowPanel(WorkbenchPanel.Timeline);
        window.ShowPanel(WorkbenchPanel.Preview);
        var tools = window.Workbench.Tools.ToDictionary(item => item.Panel, item => item.Body.Content);
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var playback = (PlaybackViewModel)timeline.DataContext!;
        var assets = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
        foreach (var item in file.Document.Timelines.Where(t => t.Sequence.Tracks.Any(track =>
            track.Clips.Any(clip => clip.CompositionId.HasValue))))
        {
            await studio.SwitchTimelineAsync(item.Id);
            await host.Tasks.DrainAsync(token);
            await WaitForPreview(timeline, token);
            var track = studio.Document.Sequence.Tracks.First(t => t.Clips.Any(c => c.CompositionId.HasValue));
            var clip = track.Clips.First(c => c.CompositionId.HasValue);
            assets.SelectResource(item.Id);
            playback.Editor.Select(new(track.Id, clip.Id));
            playback.Seek(2);
            await Task.Delay(400, token);
            Save(window, output, $"studio-{item.Name}.png");
        }
    }

    private static ProjectFile PrepareCards(string folder)
    {
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Tint", """
            Texture2D<float4> inputLayer;
            // @color "Tint"
            float4 tintColor;
            // @range "Amount" min=0 max=1 default=0.75
            float amount;
            float4 PSMain(float4 pos : SV_Position) : SV_Target
            {
                float4 color = inputLayer.Load(int3(pos.xy, 0));
                return lerp(color, color * tintColor, amount);
            }
            """, []) { Path = "Assets/Tint.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id)
        {
            Values = new() { ["tintColor"] = [.36f, .94f, .88f, 1] }
        };
        EffectInstance Create(EffectRole role) => ComponentCatalog.Get(role).Create(Guid.NewGuid());
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 6)
        {
            Text = new("STARDUST") { FontSize = 72, Color = 0xFFF3F8FF },
            Mask = new() { Width = 720, Height = 240, Feather = 10 },
            Effects =
            [
                Create(EffectRole.TextMotion) with { Enabled = false },
                Create(EffectRole.PositionMotion),
                Create(EffectRole.MaterialEffect) with { Material = new(material.Id) }
            ]
        };
        var project = ProjectCreationService.Create(folder, new ProjectDocument("Cards", 960, 540, new(30))
        {
            Scripts =
            [
                shader, shader with
                {
                    Id = Guid.NewGuid(), Label = "Mirror", Path = "Assets/Mirror.hlsl",
                    Source = shader.Source.Replace("color * tintColor", "color * tintColor.gbra")
                }
            ],
            Graphs = [ShaderGraphs.Create("Surface")],
            Resources = [new(material.Id, "Assets/Aurora.nvmat", JsonSerializer.Serialize(material))],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [title] }] }
        });
        var trust = new ScriptTrust();
        trust.Open(folder, project.Path);
        trust.Grant(true);
        return project;
    }

    private static async Task CaptureCards(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        var timeline = (TimelinePanel)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        var track = studio.Document.Sequence.Tracks.Single();
        var clip = track.Clips.Single();
        await WaitForPreview(timeline, token);
        window.ShowPanel(WorkbenchPanel.Properties);
        var tool = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
        var viewer = (ScrollViewer)tool.Body.Content!;
        tool.DockHost.Background = window.FindResource(window.ActualThemeVariant, "WorkbenchBackground") as Avalonia.Media.IBrush;
        InspectorCard[] Cards() => viewer.GetVisualDescendants().OfType<InspectorCard>().ToArray();
        MaterialInstanceCard Material() => viewer.GetVisualDescendants().OfType<MaterialInstanceCard>().Single();
        async Task ShowStack()
        {
            for (var i = 0; i < 30 && !viewer.GetVisualDescendants().OfType<MaterialInstanceCard>().Any(); i++)
            {
                await Task.Delay(60, token);
            }
            if (!viewer.GetVisualDescendants().OfType<MaterialInstanceCard>().Any())
            {
                var labels = viewer.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);
                throw new InvalidOperationException($"Missing material on {editor.Selection}: {string.Join(" / ", labels)}");
            }
            foreach (var card in Cards())
            {
                card.IsExpanded = false;
            }
            Material().IsExpanded = true;
            await Task.Delay(160, token);
            var top = Cards().First().TranslatePoint(default, (Control)viewer.Content!)!.Value.Y;
            viewer.Offset = new(0, top);
            await Task.Delay(150, token);
        }

        foreach (var locale in new[] { "en-US", "ja-JP", "zh-CN" })
        {
            UiLanguage.Use(locale);
            editor.Select(new(track.Id, clip.Id));
            await Task.Delay(180, token);
            await ShowStack();
            if (!Material().GetVisualDescendants().OfType<MaterialParameterRow>().Any())
            {
                throw new InvalidOperationException("Missing live material editor.");
            }
            Save(tool.DockHost, output, $"cards-{locale}.png");
        }
        var shader = Material().GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(p => p.Picker.Name == "MaterialShader");
        shader.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AssetPreviewField")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(160, token);
        var assets = (AssetTreeView)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content!;
        var ping = assets.Tree.GetVisualDescendants().OfType<Grid>().Single(grid => grid.Classes.Contains("pinged"));
        if (ping.DataContext is not AssetTreeRow { Name: "Tint.hlsl" } target || !shader.IsEffectivelyVisible ||
            window.OwnedWindows.OfType<ShaderSelectionWindow>().Any())
        {
            throw new InvalidOperationException("Shader ping changed the inspector or missed the asset.");
        }
        Save(window, output, "cards-ping.png");
        assets.Model.TwoColumns = true;
        assets.Ping(target);
        await Task.Delay(160, token);
        Save(assets, output, "cards-ping-tiles.png");
        assets.Model.TwoColumns = false;
        shader.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BrowseAsset")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(180, token);
        var dialog = window.OwnedWindows.OfType<ShaderSelectionWindow>().Single();
        var choices = (ShaderSelectionViewModel)dialog.DataContext!;
        var next = choices.Matches.Single(c => c.Name == "Mirror.hlsl");
        choices.Selected = next;
        await Task.Delay(240, token);
        bool SamplesReady() => dialog.GetVisualDescendants().OfType<AssetThumbnail>()
            .Count(sample => sample.Source is not null && sample.IsEffectivelyVisible) == 2;
        for (var i = 0; i < 35 && (choices.Busy || !SamplesReady()); i++)
        {
            await Task.Delay(60, token);
        }
        if (!SamplesReady() || !choices.CanChoose || choices.Parameters.Length == 0)
        {
            throw new InvalidOperationException("Missing Shader preview.");
        }
        WindowHeaderAssertions.Check(dialog);
        Save(dialog, output, "cards-shader.png");
        dialog.Confirm.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(360, token);
        await ShowStack();
        Save(tool.DockHost, output, "cards-switched.png");
        var previous = choices.Matches.Single(c => c.Name == "Tint.hlsl");
        foreach (var (action, expected) in new[] { ("Undo", previous.Id), ("Redo", next.Id), ("Undo", previous.Id) })
        {
            var command = window.Commands.Single(c => c.Id == action);
            await ((IAsyncRelayCommand)command.Command).ExecuteAsync(null);
            await Task.Delay(180, token);
            var source = studio.Document.Resources.Single(r => r.Extension == ".nvmat").Source;
            if (JsonSerializer.Deserialize<MaterialAsset>(source)?.ShaderId != expected)
            {
                throw new InvalidOperationException($"Shader history failed on {action}.");
            }
        }
        var materialCard = Cards().Single(c => c.Id == clip.Effects.Last().Id);
        Material().IsExpanded = false;
        materialCard.IsExpanded = true;
        await Task.Delay(160, token);
        var locate = materialCard.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MaterialShowInstance");
        locate.Command!.Execute(null);
        await Task.Delay(160, token);
        if (!Material().IsExpanded)
        {
            throw new InvalidOperationException("Material slot did not reveal the matching instance.");
        }
        viewer.Offset = new(0, materialCard.TranslatePoint(default, (Control)viewer.Content!)!.Value.Y);
        await Task.Delay(140, token);
        Save(tool.DockHost, output, "cards-material.png");
        await ShowStack();
        var mask = Cards().Single(card => card.Slot == "Mask");
        var trigger = mask.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorCardMenu");
        var menu = (MenuFlyout)trigger.Flyout!;
        menu.ShowAt(trigger);
        await Task.Delay(180, token);
        var down = menu.Items.OfType<MenuItem>().Single(item => item.Name == "InspectorMoveDown");
        Save(down.GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single(), output, "cards-menu.png");
        menu.Hide();
        down.Command!.Execute(null);
        await Task.Delay(180, token);
        await ShowStack();
        if (Cards()[3].Slot != "Mask" || Cards()[0].Slot != "Transform")
        {
            throw new InvalidOperationException("Component menu failed to reorder cards.");
        }
        Cards()[3].IsExpanded = true;
        await Task.Delay(180, token);
        Save(tool.DockHost, output, "cards-reordered.png");
        await ShowStack();
        tool.DockHost.Width = 232;
        await Task.Delay(180, token);
        await ShowStack();
        Save(tool.DockHost, output, "cards-narrow.png");
    }

    private static ProjectFile PrepareNesting(string folder)
    {
        var point = new TimelineMarker(Guid.NewGuid(), "切点", 1, MarkerKind.Point);
        var ribbon = new Clip(Guid.NewGuid(), "彩带", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xE737D6AE, GradientEnd = 0x904387F6, Radius = 24 },
            Transform = new() { Rotation = 20 }, Box = new(225, 810),
            Curves = [new("Position", [new(0, new Vector2(-740, 0)), new(2, new Vector2(740, 0))])]
        };
        var file = ProjectCreationService.Create(folder, new ProjectDocument("彩带转场", 960, 540, new(30))
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "彩带", TrackKind.Standard) { Clips = [ribbon] }],
                Markers = [point], AlignmentMarkerId = point.Id
            }
        });
        var nested = file.Document;
        foreach (var name in new[] { "节目包装", "主视频" })
        {
            var clip = new Clip(Guid.NewGuid(), nested.TimelineName, ClipKind.Composition, 0, 2)
            {
                CompositionId = nested.TimelineId, SourceDuration = 2
            };
            nested = TimelineFiles.Create(nested, name) with
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "转场", TrackKind.Standard) { Clips = [clip] }] }
            };
        }
        return ProjectStore.Persist(file with { Document = nested });
    }

    private static async Task CaptureNesting(StudioController studio, StudioHost host, string output, CancellationToken token)
    {
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var preview = (PreviewPanel)tools[WorkbenchPanel.Preview]!;
        var transport = (PlaybackViewModel)timeline.DataContext!;
        var editor = transport.Editor;
        window.ShowPanel(WorkbenchPanel.Preview);
        await host.Tasks.DrainAsync(token);
        await WaitForPreview(timeline, token);
        // A usable timeline can precede the first layout of the docked preview toolbar.
        while (!preview.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                   .Any(button => button.Name == "PreviewTransparencyGrid" && button.IsEffectivelyVisible))
        {
            await Task.Delay(40, token);
        }
        var grid = preview.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(button => button.Name == "PreviewTransparencyGrid");
        var root = studio.Document.TimelineId;
        UiLanguage.Use("zh-CN");
        for (var depth = 0; depth <= 2; depth++)
        {
            await host.Tasks.DrainAsync(token);
            await WaitForPreview(timeline, token);
            Assert.Equal(depth, editor.Ancestors.Length);
            transport.Seek(1);
            if (depth == 0)
            {
                grid.IsChecked = true;
            }
            Assert.True(transport.TransparencyGrid);
            if (depth == 2)
            {
                break;
            }
            var track = editor.Sequence.Tracks.Single();
            var clip = track.Clips.Single();
            editor.Select(new(track.Id, clip.Id));
            await Task.Delay(260, token);
            Save(window, output, $"nesting-{depth}.png");
            editor.EnterComposition(clip.CompositionId!.Value);
        }
        foreach (var locale in new[] { "ja-JP", "en-US", "zh-CN" })
        {
            UiLanguage.Use(locale);
            editor.Select(new(MarkerId: editor.Sequence.AlignmentMarkerId));
            await Task.Delay(260, token);
            Assert.Equal(2, timeline.GetVisualDescendants().OfType<Button>().Count(item => item.Name == "CompositionParent"));
            Save(window, output, $"nesting-marker-{locale}.png");
        }
        grid.IsChecked = false;
        await Task.Delay(160, token);
        Save(window, output, "nesting-background.png");
        editor.ReturnToComposition(root);
        await host.Tasks.DrainAsync(token);
        await WaitForPreview(timeline, token);
        Assert.Equal(root, studio.Document.TimelineId);
        Assert.Equal(1, transport.Position);
        Assert.Equal(editor.Sequence.Tracks[0].Clips[0].Id, editor.Selection.ClipId);
        Assert.False(studio.Modified);
    }

    private static ProjectFile PrepareBlackboard(string folder)
    {
        var title = new Clip(Guid.NewGuid(), "Main title", ClipKind.Text, 0, 3) { Text = new("Cut") };
        var value = new TimelineVariable(Guid.NewGuid(), "Intensity", BlackboardKind.Number, new() { Value = .85 });
        var color = new TimelineVariable(Guid.NewGuid(), "Ink", BlackboardKind.Color, new() { Value = 0xBE74DFBE });
        var offset = new TimelineVariable(Guid.NewGuid(), "Position", BlackboardKind.Vector2, new() { Value = new(24, 12) });
        var label = new TimelineVariable(Guid.NewGuid(), "Title", BlackboardKind.String, new() { Text = "Sequence" });
        var source = ProjectCreationService.Create(folder, new ProjectDocument("Transition", 1280, 720, new(30))
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Text", TrackKind.Standard) { Clips = [title] }],
                Blackboard = new()
                {
                    Variables = [value, color, offset, label],
                    Bindings =
                    [
                        new(value.Id, new(new(title.Id, "Opacity"))),
                        new(color.Id, new(new(title.Id, "Color"))),
                        new(offset.Id, new(new(title.Id, "Position"))),
                        new(label.Id, new(new(title.Id, "Content")))
                    ]
                }
            }
        });
        var clip = new Clip(Guid.NewGuid(), "Transition", ClipKind.Composition, 0, 3)
        {
            CompositionId = source.Document.TimelineId, BlackboardInputs = new() { [value.Id] = new() { Value = .72 } }
        };
        var global = new TimelineVariable(Guid.NewGuid(), "Caption", BlackboardKind.String, new() { Text = "Meet again" });
        var parent = TimelineFiles.Create(source.Document, "Programme") with
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Opening", TrackKind.Standard) { Clips = [clip] }],
                Blackboard = new()
                {
                    Variables = [global], Bindings = [new(global.Id, new(new(clip.Id, TimelineBlackboard.Key(label.Id))))]
                }
            }
        };
        return ProjectStore.Persist(source with { Document = parent });
    }

    private static async Task CaptureBlackboard(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        var tool = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
        tool.DockHost.Background = window.FindResource(window.ActualThemeVariant, "WorkbenchBackground") as Avalonia.Media.IBrush;
        var inspector = (ScrollViewer)tool.Body.Content!;
        var timeline = (TimelinePanel)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        var parentId = studio.Document.TimelineId;
        var track = studio.Document.Sequence.Tracks.Single();
        var clip = track.Clips.Single();
        var childId = clip.CompositionId!.Value;
        foreach (var locale in new[] { "ja-JP", "en-US", "zh-CN" })
        {
            UiLanguage.Use(locale);
            Assert.True(await studio.SwitchTimelineAsync(childId));
            await WaitForPreview(timeline, token);
            editor.ClearSelection();
            window.ShowPanel(WorkbenchPanel.Properties);
            await Task.Delay(160, token);
            inspector.UpdateLayout();
            var section = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorSection>(), s => s.Name == "TimelineBlackboard");
            section.IsExpanded = true;
            section.BringIntoView();
            await Task.Delay(130, token);
            var variables = section.GetVisualDescendants().OfType<TextBox>().Where(box => box.Name == "TimelineVariableName").ToArray();
            Assert.Equal(4, variables.Length);
            Assert.All(variables, item => Assert.True(item.Bounds.Width >= 30));
            Save(tool.DockHost, output, $"blackboard-{locale}.png");
            Assert.True(await studio.SwitchTimelineAsync(parentId));
            await WaitForPreview(timeline, token);
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            await Task.Delay(180, token);
            var cards = inspector.GetVisualDescendants().OfType<InspectorCard>().ToArray();
            cards.Single(card => card.Slot == "Transform").IsExpanded = false;
            var inputs = cards.Single(card => card.Slot == "Content");
            inputs.IsExpanded = true;
            inputs.BringIntoView();
            await Task.Delay(120, token);
            Assert.Single(inputs.GetVisualDescendants().OfType<Button>(), b => b.Name == "BoundVariable");
            Save(tool.DockHost, output, $"public-inputs-{locale}.png");
        }
    }

    private static ProjectFile PrepareStack(string folder)
    {
        var title = new Clip(Guid.NewGuid(), "片头标题", ClipKind.Text, 0, 6)
        {
            Text = new("星 河    /    STARDUST") { FontSize = 76, Color = 0xFFF3F8FF }
        };
        var background = new Clip(Guid.NewGuid(), "夜空", ClipKind.Shape, 0, 6)
        {
            Shape = new() { Fill = 0xFF13192C, GradientEnd = 0xFF364B7C }
        };
        var assets = new[] { "暮色", "晨曦" }.Select((name, index) =>
        {
            var path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, name)).FullName, "Sky.png");
            using var picture = SKSurface.Create(new SKImageInfo(720, 420));
            var sky = index == 0 ? new SKColor(45, 54, 100) : new SKColor(169, 89, 104);
            using var shader = SKShader.CreateLinearGradient(new(0, 0), new(0, 420),
                [sky, new SKColor(237, 176, 135)], null, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { IsAntialias = true, Shader = shader };
            var canvas = picture.Canvas;
            canvas.DrawPaint(paint);
            paint.Shader = null;
            paint.Color = new(255, 227, 189);
            canvas.DrawCircle(500 - index * 290, 170, 73, paint);
            for (var layer = 0; layer < 3; layer++)
            {
                using var mountain = new SKPath();
                mountain.MoveTo(0, 420);
                for (var x = 0; x <= 720; x += 15)
                {
                    mountain.LineTo(x, (float)(235 + layer * 53 + 39 * Math.Sin(x * .015 + layer * 4) + 8 * Math.Cos(x * .05)));
                }
                mountain.LineTo(720, 420);
                mountain.Close();
                paint.Color = new((byte)(105 - layer * 35), (byte)(88 - layer * 23), (byte)(122 - layer * 26));
                canvas.DrawPath(mountain, paint);
            }
            using var image = picture.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
            return new ProjectAsset(Guid.NewGuid(), AssetKind.Image, path);
        }).ToArray();
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontAssetId = DefaultFonts.SerifId, FontSize = 76 });
        return FixtureMedia.Create(folder, new ProjectDocument("组件与粒子", 1280, 720, new(30))
        {
            Assets = assets,
            Resources = [new(style.Id, "Assets/片头.nvstyle", JsonSerializer.Serialize(style))],
            Graphs = [ShaderGraphs.Create("星光材质"), LogicGraphs.Create(GraphKind.Property, "标题透明度"),
                VfxGraphs.Create("星尘发射器")],
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "标题", TrackKind.Standard) { Clips = [title] },
                    new(Guid.NewGuid(), "背景", TrackKind.Standard) { Clips = [background] }
                ]
            }
        });
    }

    private static async Task CaptureStack(StudioController studio, string output, bool native, CancellationToken token)
    {
        UiLanguage.Use("zh-CN");
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var transport = (PlaybackViewModel)timeline.DataContext!;
        var editor = transport.Editor;
        var track = studio.Document.Sequence.Tracks[0];
        var clip = track.Clips.Single();
        var tree = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
        await WaitForPreview(timeline, token);
        editor.Select(new(track.Id, clip.Id));
        window.ShowPanel(WorkbenchPanel.Properties);

        var inspector = (ScrollViewer)tools[WorkbenchPanel.Properties]!;
        var inspectorTool = window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties);
        inspectorTool.DockHost.Background = window.FindResource(window.ActualThemeVariant, "WorkbenchBackground") as Avalonia.Media.IBrush;
        InspectorCard Card(string slot) => inspector.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Slot == slot);
        foreach (var locale in new[] { "ja-JP", "en-US", "zh-CN" })
        {
            UiLanguage.Use(locale);
            editor.Select(new(track.Id, clip.Id));
            await Task.Delay(40, token);
            while (!inspector.GetVisualDescendants().OfType<InspectorCard>().Any(card => card.Slot == "Transform") ||
                !inspector.GetVisualDescendants().OfType<InspectorCard>().Any(card => card.Slot == "Content" &&
                    card.GetVisualDescendants().OfType<VectorEditor>().Any()))
            {
                await Task.Delay(40, token);
            }
            Card("Transform").IsExpanded = false;
            var size = Card("Content").GetVisualDescendants().OfType<VectorEditor>().First();
            inspector.Offset = default;
            await Task.Delay(150, token);
            CheckSizeAxes(size);
            Save(inspectorTool.DockHost, output, $"stack-content-{locale}.png");
            var narrow = await Browse("ContentSource");
            narrow.Width = narrow.MinWidth;
            await Task.Delay(160, token);
            WindowHeaderAssertions.Check(narrow);
            var options = (AssetSelectionViewModel)narrow.DataContext!;
            Assert.Equal(UiLanguage.Get("LayerText"), options.Selected?.Name);
            Assert.True(narrow.Search.Focus());
            Press(narrow, Key.Down);
            Assert.Equal("Shape", options.Selected?.BuiltinId);
            Press(narrow, Key.Up);
            Assert.Equal("Text", options.Selected?.BuiltinId);
            await Task.Delay(100, token);
            Save(narrow, output, $"stack-picker-narrow-{locale}.png");
            Press(narrow, Key.Escape);
            await Task.Delay(100, token);
            Assert.Equal(clip.Text!.Content, Current().Text?.Content);
        }
        static void Press(AssetSelectionWindow window, Key key) =>
            window.Search.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });

        AssetReferencePicker Field(string name) => Card("Content").GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(item => item.Picker.Name == name);

        async Task<AssetSelectionWindow> Browse(string field)
        {
            var picker = Field(field);
            var browse = picker.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "BrowseAsset");
            browse.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(300, token);
            var selection = window.OwnedWindows.OfType<AssetSelectionWindow>().Single();
            WindowHeaderAssertions.Check(selection);
            return selection;
        }
        async Task WaitForImage(AssetSelectionWindow selection)
        {
            var image = selection.FindControl<AssetThumbnail>("LargePreview")!;
            var option = Assert.IsType<ListBoxItem>(selection.Options.ContainerFromItem(selection.Options.SelectedItem!));
            var thumbnail = option.GetVisualDescendants().OfType<AssetThumbnail>().Single();
            for (var i = 0; i < 40 && (image.Source is null || thumbnail.Source is null); i++)
            {
                await Task.Delay(60, token);
            }
            Assert.NotNull(image.Source);
            Assert.NotNull(thumbnail.Source);
        }
        var dialog = await Browse("ContentSource");
        var model = (AssetSelectionViewModel)dialog.DataContext!;
        Assert.Equal("Text", model.Selected?.BuiltinId);
        Assert.Equal(UiLanguage.Get("LibraryBuiltIn"), model.Matches[0].GroupTitle);
        Assert.True(dialog.TypeFilter.IsEffectivelyVisible);
        dialog.Options.SelectedItem = model.Matches.First(item => item.Type == "Image");
        await WaitForImage(dialog);
        Save(dialog, output, "stack-asset-picker.png");
        dialog.Options.SelectedItem = model.Matches.Single(item => item.Kind == AssetChoiceKind.Clear);
        dialog.Confirm.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(200, token);
        Clip Current() => studio.Document.Sequence.Tracks[0].Clips.Single();
        Assert.Equal(ClipKind.Empty, Current().Kind);
        dialog = await Browse("ContentSource");
        dialog.Search.Text = "t:Text";
        await Task.Delay(150, token);
        Assert.Equal("Text", Assert.Single(((AssetSelectionViewModel)dialog.DataContext!).Matches).BuiltinId);
        Save(dialog, output, "stack-select-text.png");
        Press(dialog, Key.Enter);
        await Task.Delay(200, token);
        Assert.Equal(ClipKind.Text, Current().Kind);
        Assert.Contains(Card("Content").GetVisualDescendants().OfType<TextBox>(), box => box.Name == "StyleContent");
        dialog = await Browse("InspectorTextStyle");
        Assert.False(dialog.TypeFilter.IsEffectivelyVisible);
        var style = Assert.Single(((AssetSelectionViewModel)dialog.DataContext!).Matches, item => !item.IsAction);
        Assert.Equal("TextStyle", style.Type);
        dialog.Options.SelectedItem = style;
        await WaitForImage(dialog);
        Save(dialog, output, "stack-select-style.png");
        dialog.Confirm.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(180, token);
        Assert.Equal(style.Id, Current().Text?.StyleId);
        dialog = await Browse("StyleProjectFont");
        Assert.False(dialog.TypeFilter.IsEffectivelyVisible);
        var fonts = (AssetSelectionViewModel)dialog.DataContext!;
        Assert.Equal(DefaultFonts.SerifId, fonts.Selected?.Id);
        Assert.Equal(AssetChoiceKind.Inherit, fonts.Matches[^1].Kind);
        dialog.Options.SelectedItem = fonts.Matches.Single(item => item.Id == DefaultFonts.SansId);
        await WaitForImage(dialog);
        Save(dialog, output, "stack-select-font.png");
        dialog.Confirm.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(180, token);
        Assert.Equal(DefaultFonts.SansId, Current().Text?.FontAssetId);
        var undo = (IAsyncRelayCommand)window.Commands.Single(item => item.Id == "Undo").Command;
        await undo.ExecuteAsync(null);
        Assert.DoesNotContain(nameof(TextStyle.FontAssetId), Current().Text!.Overrides);
        await undo.ExecuteAsync(null);
        Assert.Null(Current().Text?.StyleId);
        await undo.ExecuteAsync(null);
        Assert.Equal(ClipKind.Empty, Current().Kind);
        await undo.ExecuteAsync(null);
        Assert.Equal(clip.Text!.Content, Current().Text?.Content);
        await Task.Delay(120, token);
        if (native)
        {
            await CheckFontDrop();
        }

        async Task CheckFontDrop()
        {
            window.ShowPanel(WorkbenchPanel.Assets);
            var target = tree.Model.Find(style.Id!.Value)!;
            tree.Ping(target);
            await Task.Delay(180, token);
            var temp = Directory.CreateTempSubdirectory("NanoVideo-FontDrop-");
            try
            {
                var source = Path.Combine(temp.FullName, "Title.ttf");
                File.Copy(DefaultFonts.PathFor(DefaultFonts.SerifId)!, source);
                using var file = await window.StorageProvider.TryGetFileFromPathAsync(new Uri(source));
                Assert.NotNull(file);
                using var files = new DataTransfer();
                files.Add(DataTransferItem.CreateFile(file));
                var list = tree.Tree;
                Assert.True(list.IsEffectivelyVisible);
                var item = Assert.IsType<ListBoxItem>(list.ContainerFromItem(target));
                var center = item.TranslatePoint(new Rect(item.Bounds.Size).Center, list)!.Value;
                var import = new DragEventArgs(DragDrop.DropEvent, files, list, center, KeyModifiers.None);
                Assert.Equal(source, Assert.Single(AssetTreeView.DroppedPaths(import)));
                list.RaiseEvent(import);
                Assert.Equal(DragDropEffects.Copy, import.DragEffects);
                await studio.Operations.DrainAsync();
                var font = Assert.Single(studio.Document.Resources, item => item.IsFont && item.Name == file.Name);
                File.Move(source, source + ".moved");
                var path = AssetDisk.Resolve(studio.File!.DirectoryPath, font.Path);
                Assert.True(File.Exists(path));
                Assert.True(File.Exists(path + ".meta"));
                editor.Select(new(track.Id, clip.Id));
                window.ShowPanel(WorkbenchPanel.Properties);
                await Task.Delay(180, token);
                var row = tree.Model.Find(font.Id);
                Assert.NotNull(row);
                using var data = new DataTransfer();
                data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
                var picker = Field("StyleProjectFont");
                var drop = new DragEventArgs(DragDrop.DropEvent, data, picker, default, KeyModifiers.None);
                picker.RaiseEvent(drop);
                Assert.Equal(DragDropEffects.Copy, drop.DragEffects);
                await studio.Operations.DrainAsync();
                Assert.Equal(font.Id, Current().Text?.FontAssetId);
                await Task.Delay(150, token);
                var selection = await Browse("StyleProjectFont");
                Assert.Equal(font.Id, ((AssetSelectionViewModel)selection.DataContext!).Selected?.Id);
                await WaitForImage(selection);
                Save(selection, output, "stack-imported-font.png");
                Press(selection, Key.Escape);
                await Task.Delay(100, token);
                await undo.ExecuteAsync(null);
                Assert.Equal(clip.Text!.FontAssetId, Current().Text?.FontAssetId);
                await Task.Delay(120, token);
            }
            finally
            {
                temp.Delete(true);
            }
        }

        var add = (Button)inspectorTool.Footer.Content!;
        var flyout = (Flyout)add.Flyout!;
        flyout.ShowAt(add);
        await Task.Delay(220, token);
        var choices = (ComponentBrowser)flyout.Content!;
        Save(choices, output, "stack-component-menu.png");
        flyout.Hide();
        await Task.Delay(120, token);
        Card("Content").IsExpanded = false;
        async Task<EffectInstance> Add(EffectRole role)
        {
            await Task.Delay(120, token);
            var button = window.GetVisualDescendants().OfType<Button>()
                .First(item => item.Name == "ComponentAdd" && item.IsEffectivelyVisible);
            var browser = (ComponentBrowser)((Flyout)button.Flyout!).Content!;
            browser.Open();
            browser.Activate(browser.Choices.Single(entry => entry.Id == "Add" + role));
            await Task.Delay(120, token);
            var instance = studio.Document.Sequence.Tracks[0].Clips[0].Effects.Single(e => e.Role == role);
            if (editor.Selection.EffectId != instance.Id)
            {
                throw new InvalidOperationException($"Component selection did not follow {role}.");
            }
            return instance;
        }

        await Add(EffectRole.PositionMotion);
        await Add(EffectRole.TextMotion);
        Save(window, output, "stack-motion.png");
        var slot = await Add(EffectRole.VisualEffect);
        Assert.Equal(Guid.Empty, slot.GraphId);
        var slotCard = inspector.GetVisualDescendants().OfType<InspectorCard>()
            .Single(card => card.Slot == "Effect" && card.Id == slot.Id);
        Assert.DoesNotContain(slotCard.GetVisualDescendants().OfType<Button>(), item => item.Name == "CreateComponentGraph");
        var slotMenu = slotCard.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "InspectorCardMenu");
        Save(window, output, "stack-empty-slot.png");
        foreach (var card in inspector.GetVisualDescendants().OfType<InspectorCard>().ToArray())
        {
            card.IsExpanded = false;
        }
        await Task.Delay(180, token);
        Save(inspectorTool.DockHost, output, "stack-components-folded.png");
        Card("Transform").IsExpanded = true;
        slotMenu.BringIntoView();
        var create = await CheckMenu("ComponentCreateGraph", "stack-create-graph.png", slotMenu);
        create.Command!.Execute(null);
        var graphDialog = Assert.Single(window.OwnedWindows.OfType<NameDialog>());
        graphDialog.Model.Text = "Slot graph";
        graphDialog.Close(true);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await studio.Operations.DrainAsync();
        var created = Assert.Single(studio.Document.Graphs, graph => graph.Name == "Slot graph");
        Assert.Equal(GraphKind.Vfx, created.Kind);
        Assert.Equal(created.Id, Current().Effects.Single(effect => effect.Id == slot.Id).GraphId);
        var snow = VfxPresets.All[0];
        var bound = studio.SetReference(studio.Document, slot.Id, nameof(EffectInstance.GraphId), snow.Id);
        editor.Commit(_ => bound.Sequence);
        window.ShowPanel(WorkbenchPanel.Preview);
        await Task.Delay(350, token);
        await WaitForPreview(timeline, token);
        transport.Seek(2);
        await Task.Delay(550, token);
        var toggle = window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(item => item.Name == "SimplifiedPreview" && item.IsEffectivelyVisible);
        if (toggle.IsChecked == true || transport.ShowingSimplified)
        {
            throw new InvalidOperationException("Playback must start with full precision.");
        }
        toggle.IsChecked = true;
        if (!transport.SimplifiedPreview || transport.ShowingSimplified)
        {
            throw new InvalidOperationException("A paused frame must remain precise.");
        }
        Save(window, output, "stack-particles.png");
        studio.OpenGraphFile(snow.Id);
        await Task.Delay(250, token);
        var view = (GraphEditorView)tools[WorkbenchPanel.Graph]!;
        if (view.IsEnabled || view.Canvas.Mode != GraphKind.Vfx)
        {
            throw new InvalidOperationException("A built-in graph must be read-only.");
        }
        Save(window, output, "stack-vfx.png");
        tree.SelectResource(snow.Id);
        await CheckCard(snow.Id, "VfxAsset");
        Save(inspectorTool.DockHost, output, "stack-vfx-preset-asset.png");
        await CheckMenu("GraphCopyEdit", "stack-vfx-preset-menu.png");
        var emission = snow.Graph.Nodes.First(item => item.Kind == "VfxEmit");
        var details = inspector.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Id == emission.Id)
            .GetVisualDescendants().OfType<Button>().Single(button => button.Name == "VfxOpenNode");
        if (!details.IsEffectivelyEnabled || !details.IsEffectivelyVisible)
        {
            throw new InvalidOperationException("The preset node inspection action is unavailable.");
        }
        details.Command!.Execute(null);
        await CheckCard(emission.Id, emission.Kind);
        if (view.IsEnabled || inspector.GetVisualDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyEnabled && !box.IsReadOnly))
        {
            throw new InvalidOperationException("Preset node fields must remain read-only.");
        }
        Save(inspectorTool.DockHost, output, "stack-vfx-preset.png");
        await CheckMenu("GraphCopyEdit", "stack-vfx-node-menu.png");
        Card(emission.Kind).GetVisualDescendants().OfType<Button>().Single(button => button.Name == "VfxCloseNode")
            .Command!.Execute(null);
        await CheckCard(snow.Id, "VfxAsset");
        studio.OpenGraphFile(studio.Document.Graphs.Single(g => g.Kind == GraphKind.Shader).Id);
        await Task.Delay(250, token);
        var stages = view.GetVisualDescendants().OfType<ComboBox>().Single(item => item.Name == "ShaderStageFilter");
        stages.SelectedIndex = 3;
        if (!view.IsEnabled || !stages.IsEffectivelyVisible || view.Canvas.ShaderStage != ShaderGraphStage.Compute)
        {
            throw new InvalidOperationException("Shader stage selection failed.");
        }
        Save(window, output, "stack-shader.png");
        stages.SelectedIndex = 0;
        foreach (var (kind, target, assetSlot, nodeSlot, name) in new[]
                 {
                     (GraphKind.Shader, "ShaderTexture", "ShaderStages", "ShaderNode", "shader"),
                     (GraphKind.Vfx, "VfxEmit", "VfxAsset", "VfxEmit", "vfx")
                 })
        {
            var graph = studio.Document.Graphs.Single(item => item.Kind == kind && item.Id != created.Id);
            studio.OpenGraphFile(graph.Id);
            var node = graph.Graph.Nodes.Single(item => item.Kind == target);
            view.SelectNode(node.Id);
            await CheckCard(node.Id, nodeSlot);
            tree.SelectResource(graph.Id);
            await CheckCard(graph.Id, assetSlot);
            Save(inspectorTool.DockHost, output, $"stack-{name}-asset.png");
            view.SelectNode(node.Id);
            await CheckCard(node.Id, nodeSlot);
            if (inspector.GetVisualDescendants().OfType<InspectorCard>().Any(card => card.Id == graph.Id))
            {
                throw new InvalidOperationException($"The {kind} file inspector is still visible after reselecting a node.");
            }
            Save(inspectorTool.DockHost, output, $"stack-{name}-node.png");

            if (kind == GraphKind.Shader)
            {
                var expose = await CheckMenu("ShaderExposeTexture", "stack-shader-input-menu.png");
                expose.Command!.Execute(null);
                await CheckCard(node.Id, "ShaderInput");
            }
            else
            {
                var draw = graph.Graph.Nodes.Single(item => item.Kind == "VfxDraw");
                view.SelectNode(draw.Id);
                await CheckCard(draw.Id, draw.Kind);
            }
            var field = kind == GraphKind.Shader ? "ShaderInputTexture" : "Vfx_texture";
            AssetReferencePicker Texture() => inspector.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(item => item.Picker.Name == field);
            Texture().BringIntoView();
            await Task.Delay(100, token);
            var image = studio.Document.Assets.First(item => item.Kind == AssetKind.Image);
            using var data = new DataTransfer();
            data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, tree.Model.Find(image.Id)!));
            var drop = new DragEventArgs(DragDrop.DropEvent, data, Texture(), default, KeyModifiers.None);
            Texture().RaiseEvent(drop);
            await Task.Delay(200, token);
            var edited = studio.Document.Graphs.Single(item => item.Id == graph.Id);
            var textureId = kind == GraphKind.Shader
                ? ShaderGraphs.Compile(edited).Material.Textures[ShaderGraphs.UniformName(edited.Graph.Nodes.Single(item => item.Id == node.Id))]
                : VfxGraphs.Compile(edited, []).Evaluate(0).TextureId;
            if (drop.DragEffects != DragDropEffects.Copy || textureId != image.Id ||
                Texture().Tag is not AssetReferenceField reference || reference.AssetId != image.Id)
            {
                throw new InvalidOperationException($"Dropping the texture failed for {kind}.");
            }
            Texture().BringIntoView();
            var thumbnail = Texture().GetVisualDescendants().OfType<AssetThumbnail>().Single();
            for (var i = 0; i < 30 && thumbnail.Source is null; i++)
            {
                await Task.Delay(60, token);
            }
            if (thumbnail.Source is null)
            {
                throw new InvalidOperationException($"The {kind} texture field did not load its thumbnail.");
            }
            await Task.Delay(100, token);
            Save(inspectorTool.DockHost, output, $"stack-{name}-texture.png");
        }

        async Task<MenuItem> CheckMenu(string key, string fileName, Button? trigger = null)
        {
            trigger ??= inspector.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorMenu");
            if (!trigger.IsEffectivelyVisible || !trigger.IsEffectivelyEnabled ||
                inspector.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, UiLanguage.Get(key))))
            {
                throw new InvalidOperationException($"Expected {key} only in the inspector menu.");
            }
            var menu = (MenuFlyout)trigger.Flyout!;
            menu.ShowAt(trigger);
            try
            {
                await Task.Delay(180, token);
                var item = menu.Items.OfType<MenuItem>().Single(entry => entry.Name == key);
                if (!item.IsEffectivelyVisible || !item.IsEffectivelyEnabled || !Equals(item.Header, UiLanguage.Get(key)))
                {
                    throw new InvalidOperationException($"Menu command {key} is unavailable.");
                }
                item.Focus(NavigationMethod.Directional);
                await Task.Delay(90, token);
                Save(item.GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single(), output, fileName);
                return item;
            }
            finally
            {
                menu.Hide();
            }
        }

        async Task CheckCard(Guid id, string slot)
        {
            await Task.Delay(200, token);
            inspector.Offset = default;
            window.UpdateLayout();
            if (!inspector.IsEffectivelyVisible || Card(slot).Id != id)
            {
                throw new InvalidOperationException($"The inspector did not follow {slot}.");
            }
        }
    }

    private static void CheckSizeAxes(VectorEditor editor)
    {
        CheckAxisLayout(editor);
        if (editor.XLabel.Text != "X" || editor.YLabel.Text != "Y")
        {
            throw new InvalidOperationException($"Unexpected size axes: {editor.XLabel.Text}, {editor.YLabel.Text}");
        }
    }

    private static void CheckAxisLayout(VectorEditor editor)
    {
        foreach (var axis in editor.Labels)
        {
            if (axis.Bounds.Width < 1 || axis.Bounds.Right > axis.Input.Bounds.Left || axis.Input.Bounds.Right > editor.Bounds.Right - editor.Bounds.Left + 1)
            {
                throw new InvalidOperationException($"Axis {axis.Text}: {axis.Bounds}, {axis.Input.Bounds}, {editor.Bounds}");
            }
        }
    }

    private static ProjectFile PrepareComponents(string folder)
    {
        var id = Guid.NewGuid();
        var source = ScriptLanguage.CreateClass("Component", "Pulse", id)
            .Replace("public double Energy { get; set; }",
                """
                public double Energy { get; set; }
                [Input("sound", "音频来源", ObjectKind = ComponentObjectKind.AudioSource)] public System.Guid Sound { get; set; }
                [Input("at", "触发时间", 350.74133333333333)] public VideoTime At { get; set; }
                [Input("direction", "方向", 1, 2, 3)] public Vector3 Direction { get; set; }
                """)
            .Replace("\"Gain\"", "\"强度\"").Replace("\"Energy\"", "\"节拍\"").Replace("\"Scale\"", "\"标题缩放\"");
        var script = new ScriptAsset(id, "Code", "Pulse", source, []) { Path = "Assets/夜航/Pulse.cs" };
        var toolId = Guid.NewGuid();
        var tool = new ScriptAsset(toolId, "Code", "Chapters",
            ScriptLanguage.CreateClass("EditorTool", "Chapters", toolId).Replace("Project Scripts/Chapters", "夜航/生成章节标题"), [])
        {
            Path = "Assets/夜航/Chapters.cs"
        };
        var clock = new MusicController(Guid.NewGuid(), "主歌") { Beats = BeatMap.Manual(120, 0, 36) };
        var clip = new Clip(Guid.NewGuid(), "主标题", ClipKind.Text, 0, 350.74133333333333)
        {
            Text = new("夜 航    /    NIGHT FLIGHT") { FontSize = 64 }
        };
        var path = Path.Combine(folder, "原声.wav");
        WriteSignal(path);
        var project = SourceTestAudio.CreateProject(folder, new ProjectDocument("夜航", 1280, 720, new(60))
        {
            Sequence = new()
            {
                Controllers = [clock], Tracks = [new(Guid.NewGuid(), "标题", TrackKind.Standard) { Clips = [clip] }],
                Markers = Enumerable.Range(1, 12).Select(i => new TimelineMarker(Guid.NewGuid(),
                    $"第 {i:D2} 章", (i - 1) * 3, MarkerKind.Chapter)).ToArray()
            },
            Scripts = [script, tool]
        }, path, 4);
        var trust = new ScriptTrust();
        trust.Open(folder, project.Path);
        trust.Grant(true);
        return project;
    }

    private static async Task CaptureComponents(StudioController studio, string output, CancellationToken token)
    {
        UiLanguage.Use("zh-CN");
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var assets = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        var track = studio.Document.Sequence.Tracks[0];
        var clip = track.Clips.Single();
        var script = studio.Document.Scripts.Single(s => s.Label == "Pulse");
        await WaitForPreview(timeline, token);
        editor.Select(new(track.Id, clip.Id));
        window.ShowPanel(WorkbenchPanel.Assets);
        assets.SelectScript(script.Id);
        await Task.Delay(150, token);
        var context = assets.CreateContextMenu();
        var attach = context.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("ComponentAttach")));
        attach.Command!.Execute(null);
        await Task.Delay(160, token);
        var component = studio.Document.Sequence.Tracks[0].Clips[0].Components.Single();
        var music = studio.Document.Sequence.Controllers.Single();
        editor.Commit(s =>
        {
            var bound = NanoVideo.Timeline.ComponentEdits.Change(s, clip.Id, component.Id, c => c with
            {
                Parameters = new() { ["gain"] = .12 },
                Objects = new() { ["sound"] = s.Tracks[1].Id },
                Music = new()
                {
                    ["energy"] = new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = music.Id, Output = "Pulse" }
                }
            });
            return NanoVideo.Timeline.PropertyBindings.Set(bound, new(clip.Id, "Scale"),
                [new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "scale" }]);
        });
        window.ShowPanel(WorkbenchPanel.Timeline);
        window.ShowPanel(WorkbenchPanel.Preview);
        await WaitForPreview(timeline, token);
        // The previous frame may still be playable while the attached script is compiling.
        while (editor.ComponentValue(component.Id, "scale") is not { Count: 2 })
        {
            token.ThrowIfCancellationRequested();
            await Task.Delay(40, token);
            await WaitForPreview(timeline, token);
        }
        var button = window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "ComponentEnabled" && b.IsEffectivelyVisible);
        var inspector = button.GetVisualAncestors().OfType<ScrollViewer>().First();
        inspector.Background = window.FindResource(window.ActualThemeVariant, "WorkbenchBackground") as Avalonia.Media.IBrush;
        var direction = inspector.GetVisualDescendants().OfType<VectorEditor>().Single(vector => vector.Labels.Count == 3);
        inspector.ScrollToEnd();
        await Task.Delay(180, token);
        CheckAxisLayout(direction);
        Save(window, output, "component-studio.png");
        Save(inspector, output, "component-inputs.png");
        await CheckTimeAndSource(studio, inspector, output, token);
        var tool = studio.Document.Scripts.Single(s => s.Label == "Chapters");
        var running = studio.ResourceCommandAsync("RunTool", tool.Id);
        while (!window.OwnedWindows.OfType<EditorReviewWindow>().Any())
        {
            if (running.IsCompleted)
            {
                await running;
                throw new InvalidDataException("Tool returned without opening its review.");
            }
            await Task.Delay(40, token);
        }
        var dialog = window.OwnedWindows.OfType<EditorReviewWindow>().Single();
        var review = (EditorReviewViewModel)dialog.DataContext!;
        review.Selected = review.Items[4];
        while (review.Loading)
        {
            await Task.Delay(40, token);
        }
        if (review.Error is not null || review.Image is null || studio.Document.Sequence.Tracks.Length != 2)
        {
            throw new InvalidDataException(review.Error ?? "Pending changes were applied before confirmation.");
        }
        await Task.Delay(180, token);
        Save(dialog, output, "chapter-review.png");
        dialog.Close(true);
        await running;
        await WaitForPreview(timeline, token);
        editor.Seek(review.Seconds);
        await Task.Delay(550, token);
        if (studio.Document.Sequence.Tracks[0].Clips.Length != 12)
        {
            throw new InvalidDataException("Chapter titles were not applied.");
        }
        Save(window, output, "chapter-results.png");
    }

    private static async Task CheckTimeAndSource(StudioController studio, ScrollViewer inspector, string output,
        CancellationToken token)
    {
        var window = studio.Window;
        var document = studio.Document;
        var fields = inspector.GetVisualDescendants().OfType<AssetReferencePicker>().ToArray();
        var source = fields.Single(field => field.Picker.Name == "ComponentObject");
        Assert.Single(fields, field => field.Picker.Name == "ComponentMusicSource");
        var times = inspector.GetVisualDescendants().OfType<VideoTimeDrawer>()
            .Where(time => time.Text == "00:05:50.741").ToArray();
        Assert.True(times.Length >= 2);
        var original = times[^1].Draft;
        foreach (var format in new[] { VideoTimeFormat.Timecode, VideoTimeFormat.Samples, VideoTimeFormat.Clock })
        {
            times[^1].SelectFormat(format);
            Assert.Equal(original, times[^1].Draft);
        }
        var browse = source.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BrowseAsset");
        browse.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(200, token);
        var picker = window.OwnedWindows.OfType<AssetSelectionWindow>().Single();
        var options = Assert.IsType<AssetSelectionViewModel>(picker.DataContext);
        Assert.True(options.ShowSources);
        Assert.Equal(1, options.SourceIndex);
        Assert.Equal(document.Sequence.Tracks[1].Id, options.Selected?.Id);
        picker.Width = picker.MinWidth;
        await Task.Delay(150, token);
        Save(picker, output, "source-timeline.png");
        options.SourceIndex = 0;
        await Task.Delay(150, token);
        Assert.Contains(options.Matches, choice => choice.Id == document.Assets.Single().Id);
        Save(picker, output, "source-project.png");
        picker.Close();
        await Task.Delay(120, token);
        Assert.Same(document, studio.Document);
        var width = inspector.Width;
        inspector.Width = 245;
        inspector.Offset = default;
        await Task.Delay(200, token);
        Save(inspector, output, "time-narrow.png");
        inspector.Width = width;
        inspector.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorPin").Command!.Execute(null);
        await Task.Delay(240, token);
        var pin = window.Workbench.Inspectors.Single();
        var floating = (Window)TopLevel.GetTopLevel(pin.Body)!;
        var pinned = pin.Body.GetVisualDescendants().OfType<VideoTimeDrawer>().Last(t => t.Text == "00:05:50.741");
        pinned.BringIntoView();
        await Task.Delay(150, token);
        Save(floating, output, "time-pinned.png");
        window.Workbench.CloseInspector(pin);
        Assert.Same(document, studio.Document);
    }

    private static async Task CaptureInspector(StudioController studio, string output, CancellationToken token)
    {
        UiLanguage.Use("zh-CN");
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var inspector = (ScrollViewer)tools[WorkbenchPanel.Properties]!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        await WaitForPreview(timeline, token);
        editor.InsertLayer(ClipKind.Text);
        var id = editor.Selection.ClipId!.Value;
        editor.ChangeText(id, "夜 航   /   NIGHT FLIGHT");
        editor.Commit(s => NanoVideo.Timeline.TimelineProperties.ChangeClip(s, id, c => c with
        {
            Name = "主标题",
            Transform = c.Transform with { Scale = new(.8, .8) },
            Drivers = new()
            {
                ["Scale"] =
                [
                    new(Guid.NewGuid(), DriverOperation.Multiply) { Value = 1.2 },
                    new(Guid.NewGuid(), DriverOperation.Add) { Value = .1 }
                ]
            }
        }));
        window.ShowPanel(WorkbenchPanel.Preview);
        window.ShowPanel(WorkbenchPanel.Timeline);
        window.ShowPanel(WorkbenchPanel.Properties);
        await WaitForPreview(timeline, token);
        await Task.Delay(300, token);
        void Action(string name) => inspector.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name).Command!.Execute(null);
        Action("InspectorPin");
        await Task.Delay(210, token);
        var pin = window.Workbench.Inspectors.Single();
        var text = pin.Body.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "StyleContent");
        text.Focus();
        text.SelectionStart = 0;
        text.SelectionEnd = 1;
        await Task.Delay(120, token);
        pin.Body.Background = window.FindResource(window.ActualThemeVariant, "WorkbenchBackground") as Avalonia.Media.IBrush;
        var floating = (Window)TopLevel.GetTopLevel(pin.Body)!;
        WindowHeaderAssertions.Check(floating);
        Assert.Equal(pin.Title, floating.Title);
        Save(floating, output, "inspector-floating.png");
        Save(pin.Body, output, "inspector-typography.png");
        DriverStackView Stack() => inspector.GetVisualDescendants().OfType<DriverStackView>().Single();
        DriverStackViewModel State() => (DriverStackViewModel)Stack().DataContext!;
        State().Expand.Execute(null);
        inspector.Background = pin.Body.Background;
        await Task.Delay(270, token);
        if (State().Result != new PropertyValue(1.06, 1.06).ToString() || !text.IsEffectivelyVisible)
        {
            throw new InvalidDataException("Driver result or pinned inspector unavailable.");
        }
        Save(window, output, "inspector-studio.png");
        Save(inspector, output, "inspector-drivers.png");
        State().Steps[1].Earlier.Execute(null);
        await Task.Delay(220, token);
        if (State().Result != new PropertyValue(1.08, 1.08).ToString() || !State().Expanded)
        {
            throw new InvalidDataException("Driver order was not applied.");
        }
        State().Steps[0].Edit.Execute(null);
        await Task.Delay(210, token);
        var dialog = window.OwnedWindows.Single(w => w.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "DriverApply"));
        WindowHeaderAssertions.Check(dialog);
        Save(dialog, output, "inspector-input.png");
        dialog.Close();
        State().Bake!.Execute(null);
        await Task.Delay(230, token);
        var bake = window.OwnedWindows.Single(w => w.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "BakeApply"));
        Save(bake, output, "inspector-bake.png");
        bake.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BakeApply").Command!.Execute(null);
        while (inspector.GetVisualDescendants().OfType<DriverStackView>().SingleOrDefault()?.DataContext
            is not DriverStackViewModel { IsBaked: true })
        {
            if (window.OwnedWindows.Any(w => w.Title == UiLanguage.Get("ActionFailed")))
            {
                throw new InvalidDataException("Bake failed in the live inspector.");
            }
            await Task.Delay(70, token);
        }
        State().EditBake!.Execute(null);
        await Task.Delay(220, token);
        var keys = window.OwnedWindows.Single(w => w.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "BakeKeyApply"));
        Save(keys, output, "inspector-keys.png");
        keys.Close();
        window.Workbench.CloseInspector(pin);
    }

    private static async Task CaptureSource(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var panel = (SourcePreviewView)tools[WorkbenchPanel.Source]!;
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var program = (PlaybackViewModel)timeline.DataContext!;
        var source = panel.Model;
        var asset = studio.Document.Assets.Single(a => a.Kind == AssetKind.Audio);
        await WaitForPreview(timeline, token);
        program.Seek(1.25);
        var original = program.Position;
        var audioTrack = studio.Document.Sequence.Tracks[^1];
        program.Editor.Select(new(audioTrack.Id, audioTrack.Clips[0].Id));
        var layout = window.Workbench.Capture();
        await studio.OpenSourceAsync(asset);
        source.Spectrum = true;
        source.MarkIn(3.5);
        source.MarkOut(9.5);
        studio.SaveSubclip("环境声 · 前奏");
        source.Seek(6.25);
        await Task.Delay(900, token);
        if (!source.HasSource || !panel.IsKeyboardFocusWithin || source.Playing || program.Position != original ||
            TopLevel.GetTopLevel((PreviewPanel)tools[WorkbenchPanel.Preview]!) != window ||
            !string.IsNullOrWhiteSpace(source.Error))
        {
            throw new InvalidOperationException($"素材预览没有正确打开。{source.Error} · {panel.Bounds} · {window.FocusManager.GetFocusedElement()}");
        }
        Save(window, output, "source-studio.png");
        foreach (var pack in UiLanguage.Packs)
        {
            UiLanguage.Use(pack.LanguageID);
            await Task.Delay(200, token);
            Save(panel, output, $"source-monitor-{pack.LanguageID}.png");
        }
        UiLanguage.Use("zh-CN");
        window.Workbench.Apply(layout);
        window.Width = 980;
        await Task.Delay(300, token);
        await studio.OpenSourceAsync(asset, studio.Document.Subclips.Single());
        await Task.Delay(450, token);
        if (TopLevel.GetTopLevel((PreviewPanel)tools[WorkbenchPanel.Preview]!) == window || !panel.IsKeyboardFocusWithin)
        {
            throw new InvalidOperationException("窄窗口应使用合成与素材两个标签。");
        }
        Save(window, output, "source-tabs.png");
        window.Workbench.Float(WorkbenchPanel.Source);
        await Task.Delay(450, token);
        if (!window.Workbench.IsFloating(WorkbenchPanel.Source) || source.Selection?.In != 3.5)
        {
            throw new InvalidOperationException("素材浮窗没有保留选段。");
        }
        Save(panel, output, "source-floating.png");
        window.Workbench.Dock(WorkbenchPanel.Source);
        await studio.OpenSourceAsync(asset);
        source.MarkIn(.25);
        source.MarkOut(1.625);
        studio.SaveSubclip("入场");
        var unavailable = new NamedSubclip(Guid.NewGuid(), "替换前 · 尾声", new(asset.Id, source.Duration + 1, source.Duration + 3));
        studio.Edit(ProjectSubclips.Add(studio.Document, unavailable));
        source.Select(unavailable);
        foreach (var pack in UiLanguage.Packs)
        {
            UiLanguage.Use(pack.LanguageID);
            await Task.Delay(180, token);
            if (source.Selection is not null || panel.NewLayer.IsEffectivelyEnabled || !panel.Resume.IsEffectivelyVisible)
            {
                throw new InvalidOperationException("失效选段不应继续使用上一个选段。");
            }
            Save(panel, output, $"source-unavailable-{pack.LanguageID}.png");
            panel.Names.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(240, token);
            if (studio.SubclipFlyout?.Content is not SubclipBrowser browser || !browser.Filter.IsKeyboardFocusWithin ||
                browser.Model.Selected?.Item != unavailable || browser.Preview.IsEffectivelyEnabled || !browser.Remove.IsEffectivelyEnabled)
            {
                throw new InvalidOperationException("失效选段必须仍可在素材列表内管理。");
            }
            Save(browser, output, $"source-subclips-{pack.LanguageID}.png");
            studio.SubclipFlyout.Hide();
            await Task.Delay(160, token);
        }
        UiLanguage.Use("zh-CN");
        panel.Resume.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (source.Selection is not { In.TotalSeconds: .25, Out.TotalSeconds: 1.625 })
        {
            throw new InvalidOperationException("返回临时选段后未保留入出点。");
        }
    }

    private static async Task CheckNoteGroups(MainWindow owner, string output, CancellationToken token)
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/Layers.mid");
        string[] tracks = ["Lead A", "Lead B", "Harmony 1", "Harmony 2", "Pulse", "Effects", "Texture"];
        NoteGroupDefinition lead = new(Guid.NewGuid(), "Lead") { Color = 0xFF63D5B8, MatchNames = ["Lead"] };
        NoteGroupDefinition harmony = new(Guid.NewGuid(), "Harmony") { MatchNames = ["Harmony"] };
        NoteGroupDefinition rhythm = new(Guid.NewGuid(), "Rhythm") { MatchNames = ["Pulse"] };
        var scheme = new NoteGroupScheme(Guid.NewGuid(), "Layers") { Groups = [lead, harmony, rhythm] };
        var language = UiLanguage.Current;
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                var model = new TrackGroupViewModel(scheme, [asset], (_, _) => Task.FromResult((tracks, Array.Empty<string>())));
                var dialog = new TrackGroupWindow(model);
                try
                {
                    var pending = dialog.ShowDialog<NoteGroupScheme?>(owner);
                    await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
                    var view = dialog.GetVisualDescendants().OfType<TrackGroupView>().Single();
                    var selector = view.Tracks.GetVisualDescendants().OfType<ComboBox>()
                        .Single(box => box.DataContext is TrackGroupRow row && row.Number == "06");
                    selector.SelectedIndex = 3;
                    await Task.Delay(120, token);
                    if (view.NameBox.Text != lead.Name || !selector.IsEffectivelyVisible ||
                        selector.Bounds.Width < 100 || !view.SaveButton.IsEffectivelyVisible)
                    {
                        throw new InvalidOperationException("分组面板未显示轨道或分组属性。");
                    }
                    if (!dialog.IsVisible || pending.IsCompleted)
                    {
                        throw new InvalidOperationException($"分组窗口意外关闭 · {pack.LanguageID}");
                    }
                    Save(dialog, output, $"note-groups-{pack.LanguageID}.png");
                    view.SaveButton.Command!.Execute(null);
                    var saved = await pending.WaitAsync(token);
                    if (saved?.Assignments.Single().GroupIds[5] != rhythm.Id)
                    {
                        throw new InvalidOperationException("分组面板没有保留手动分配。");
                    }
                }
                finally
                {
                    if (dialog.IsVisible)
                    {
                        dialog.Close();
                    }
                }
                await Task.Delay(200, token);
            }
        }
        finally
        {
            UiLanguage.Use(language);
        }
    }

    private static async Task OpenGenerator(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        var timeline = window.GetVisualDescendants().OfType<TimelinePanel>().Single();
        var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        var row = editor.Rows.First(r => r.IsTrack && r.Track.Clips.Any(c => c.Generator is not null));
        var clip = row.Track.Clips.First(c => c.Generator is not null);
        var x = TimelineBoard.HEADER + editor.Range.Pixel(clip.Start + clip.Duration / 2, board.Bounds.Width - TimelineBoard.HEADER);
        var center = board.TranslatePoint(new(x, row.Top + row.Height / 2 - board.Offset), window)!.Value;
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var up = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);
        for (var click = 1; click <= 2; click++)
        {
            board.RaiseEvent(new PointerPressedEventArgs(board, pointer, window, center, 0, down, KeyModifiers.None, click));
            board.RaiseEvent(new PointerReleasedEventArgs(board, pointer, window, center, 0, up, KeyModifiers.None, MouseButton.Left));
        }
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
        if (editor.Selection != new TimelineSelection(row.Track.Id, clip.Id) || !editor.SelectedClips.Contains(clip.Id) ||
            !window.GetVisualDescendants().OfType<GraphEditorView>().Any(view => view.IsEffectivelyVisible) ||
            !window.GetVisualDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyVisible && box.Text == clip.Name))
        {
            throw new InvalidOperationException("双击生成片段后未同时显示节点图、片段选中框和片段属性。");
        }
        Save(window, output, "native-clip-graph.png");
        await CheckVectorInspector(studio, editor, output, token);
        window.ShowPanel(WorkbenchPanel.Properties);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
        var effects = (ScrollViewer)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Body.Content!;
        if (!effects.IsEffectivelyVisible || !effects.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Name == "InspectorCardMenu" && button.IsEffectivelyVisible)
                .Select(button => button.Flyout).OfType<MenuFlyout>()
                .Any(menu => menu.Items.OfType<MenuItem>().Any(item => item.Name == "SequenceEditEffect")))
        {
            throw new InvalidOperationException("检查器的组件菜单未显示当前片段的生成图编辑命令。");
        }
        Save(window, output, "native-effects.png");
        var graph = window.GetVisualDescendants().OfType<GraphEditorView>().Single();
        var toggle = graph.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(button => button.Name == "BlackboardToggle");
        toggle.IsChecked = true;
        await Task.Delay(120, token);
        if (!graph.Blackboard.IsEffectivelyVisible ||
            !graph.Blackboard.GetVisualDescendants().OfType<TextBox>().Any(box => box.Text == "漂移速度"))
        {
            throw new InvalidOperationException("黑板未显示生成图的输入。");
        }
        Save(window, output, "native-blackboard.png");
        toggle.IsChecked = false;
        window.ShowPanel(WorkbenchPanel.Properties);
    }

    private static async Task CheckVectorInspector(StudioController studio, TimelineEditorViewModel editor,
        string output, CancellationToken token)
    {
        var window = studio.Window;
        var panel = (ScrollViewer)window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Body.Content!;
        var axes = panel.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Slot == "Transform")
            .GetVisualDescendants().OfType<VectorEditor>().ToArray();
        if (axes.Length != 3 || axes.Any(pair => pair.XLabel.Bounds.Width < 12 || pair.YLabel.Bounds.Width < 12))
        {
            throw new InvalidOperationException("变换面板未显示位置、缩放和锚点的分量标签。");
        }
        axes[0].BringIntoView();
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
        var background = panel.Background;
        var width = panel.Width;
        try
        {
            panel.Background = (Avalonia.Media.IBrush)panel.FindResource(panel.ActualThemeVariant, "WorkbenchBackground")!;
            Save(panel, output, "vector-inspector.png");
            panel.Width = 210;
            panel.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            if (axes.Any(pair => pair.Children.OfType<TextBox>().Any(field => field.Bounds.Width < 38)))
            {
                throw new InvalidOperationException("窄栏未保留分量输入区域。");
            }
            Save(panel, output, "vector-inspector-narrow.png");
        }
        finally
        {
            panel.Width = width;
            panel.Background = background;
            panel.UpdateLayout();
        }
        window.ShowPanel(WorkbenchPanel.Preview);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
        var view = window.GetVisualDescendants().OfType<PreviewPanel>().Single()
            .GetVisualDescendants().OfType<SkiaFrameView>().Single();
        byte[] Pixels()
        {
            using var capture = new RenderTargetBitmap(PixelSize.FromSize(view.Bounds.Size, 1));
            capture.Render(view);
            using var stream = new MemoryStream();
            capture.Save(stream, PngBitmapEncoderOptions.Default);
            using var bitmap = SKBitmap.Decode(stream.ToArray());
            return bitmap.Bytes;
        }
        var source = Pixels();
        var pipeline = editor.Pipeline;
        var label = axes[0].XLabel;
        var box = axes[0].Children.OfType<TextBox>().First();
        var original = box.Text;
        var before = editor.Document;
        var start = label.TranslatePoint(new Rect(label.Bounds.Size).Center, window)!.Value;
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        label.RaiseEvent(new PointerPressedEventArgs(label, pointer, window, start, 0, down, KeyModifiers.None, 1));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await AwaitPreview(() => label.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, label, pointer,
            window, start.WithX(start.X + 96), 1, down, KeyModifiers.None)));
        if (editor.Document != before || box.Text == original)
        {
            throw new InvalidOperationException("拖动位置标签时未生成独立预览草稿。");
        }
        if (Pixels().SequenceEqual(source))
        {
            throw new InvalidOperationException("位置拖动期间的预览像素未改变。");
        }
        Console.WriteLine($"Vector drag to captured frame including PNG round trip · {watch.Elapsed.TotalMilliseconds:F1} ms");
        Save(window, output, "vector-drag.png");
        await AwaitPreview(() => pointer.Capture(null));
        if (editor.Document != before || box.Text != original || pipeline != editor.Pipeline || !Pixels().SequenceEqual(source))
        {
            throw new InvalidOperationException($"失去指针捕获后位置未恢复。Document={editor.Document == before}, " +
                $"input={box.Text == original}, pipeline={pipeline == editor.Pipeline}, pixels={Pixels().SequenceEqual(source)}");
        }
        window.ShowPanel(WorkbenchPanel.Graph);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
        Console.WriteLine($"Vector inspector · {panel.Bounds.Size} · drag and cancel passed");

        async Task AwaitPreview(Action change)
        {
            // Dragging coalesces inputs. Wait for the matching composition before sampling pixels to avoid reading an invalidated blank frame.
            PreviewSample? latest = null;
            void Observe(PreviewSample sample) => latest = sample;
            studio.PreviewRequested += Observe;
            try
            {
                change();
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                while (latest is null || latest.Submitted == 0)
                {
                    await Task.Delay(5, limit.Token);
                }
                await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Render, limit.Token);
            }
            finally
            {
                studio.PreviewRequested -= Observe;
            }
        }
    }

    private static async Task VerifyChrome(MainWindow window, StudioHost host, string output, CancellationToken token)
    {
        await Task.Delay(350, token);
        if (OperatingSystem.IsMacOS() && window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } handle)
        {
            var lights = MacCaption.Measure(handle.Handle);
            var origin = window.MenuBar.TranslatePoint(default, window)!.Value;
            var center = origin.Y + window.MenuBar.Bounds.Height / 2;
            Console.WriteLine($"AppKit buttons {lights} center={lights.Center.Y}; menu={origin.X},{center}");
            if (lights.Width <= 0 || origin.X < lights.Right || Math.Abs(lights.Center.Y - center) > 1)
            {
                throw new InvalidOperationException("macOS 标题栏菜单和窗口按钮没有对齐。");
            }
        }
        window.Commands.Single(command => command.Id == "About").Command.Execute(null);
        var about = window.OwnedWindows.OfType<AboutWindow>().Single();
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                await Task.Delay(120, token);
                WindowHeaderAssertions.Check(about);
                Save(about, output, $"about-{pack.LanguageID}.png");
            }
        }
        finally
        {
            about.Close();
            UiLanguage.Use("zh-CN");
        }
        var settings = new PreferencesWindow(host, window.Commands);
        try
        {
            settings.Show(window);
            await Task.Delay(120, token);
            Save(settings, output, "preferences-zh.png");
            UiLanguage.Use("en-US");
            settings.Pages.SelectedIndex = 2;
            await Task.Delay(120, token);
            Save(settings, output, "shortcuts-en.png");
            UiLanguage.Use("ja-JP");
            settings.Pages.SelectedIndex = 1;
            await Task.Delay(120, token);
            Save(settings, output, "editors-ja.png");
        }
        finally
        {
            settings.Close();
            UiLanguage.Use("zh-CN");
        }
    }

    private static ProjectFile PrepareOutput(string folder)
    {
        var title = new Clip(Guid.NewGuid(), "主标题", ClipKind.Text, 0, 4)
        {
            Text = new("夜 航    /    NIGHT FLIGHT") { FontSize = 68, Color = 0xFFF2FFFE }
        };
        var plate = new Clip(Guid.NewGuid(), "渐变底板", ClipKind.Shape, 0, 4)
        {
            Box = new(920, 210),
            Shape = new() { Fill = 0xED164355, GradientEnd = 0xD13A847B, Radius = 36 }
        };
        var signal = Path.Combine(folder, "测试信号.wav");
        WriteSignal(signal);
        return SourceTestAudio.CreateProject(folder, new ProjectDocument("夜航", 1280, 720, new(24))
        {
            TimelineName = "片头标题", Range = new(0, 4),
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "文字", TrackKind.Standard) { Clips = [title] },
                    new(Guid.NewGuid(), "底板", TrackKind.Standard) { Clips = [plate] }
                ]
            }
        }, signal, 16);
    }

    private static async Task CaptureOutput(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        await WaitForPreview((TimelinePanel)tools[WorkbenchPanel.Timeline]!, token);
        window.ShowPanel(WorkbenchPanel.Assets);
        var assets = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
        UiLanguage.Use("zh-CN");
        await Execute("TimelineSettings");
        await Task.Delay(150, token);
        Save(window, output, "timeline.png");
        var inspector = window.GetVisualDescendants().OfType<TimelineSettingsView>().Single(v => v.IsEffectivelyVisible);
        CheckSizeAxes(inspector.GetVisualDescendants().OfType<VectorEditor>().Single());
        Save(inspector, output, "inspector.png");
        var menu = (MenuFlyout)assets.CreateButton.Flyout!;
        menu.ShowAt(assets.CreateButton);
        try
        {
            await Task.Delay(180, token);
            Save(TopLevel.GetTopLevel(menu.Items.OfType<MenuItem>().First())!, output, "create.png");
        }
        finally
        {
            menu.Hide();
        }
        foreach (var pack in UiLanguage.Packs)
        {
            UiLanguage.Use(pack.LanguageID);
            var pending = Execute("Export");
            await Task.Delay(180, token);
            var dialog = window.OwnedWindows.OfType<ExportWindow>().Single();
            var fields = dialog.GetVisualDescendants().OfType<ExportOptionsView>().Single();
            fields.PresetField.SelectedItem = "ProRes 4444 · Alpha";
            fields.ScaleField.Text = "150";
            fields.RateField.Text = "60";
            await Task.Delay(250, token);
            while (dialog.PreviewMessage.Text == UiLanguage.Get("PreparingFrame"))
            {
                await Task.Delay(40, token);
            }
            if (!string.IsNullOrEmpty(dialog.PreviewMessage.Text) || !dialog.ExportButton.IsEnabled ||
                fields.ContainerField.SelectedItem as string != "MOV" || fields.AudioField.SelectedIndex != 0 ||
                dialog.Settings is not { Alpha: true, Geometry.Width: 1920, FrameRate.Numerator: 60 })
            {
                throw new InvalidDataException($"Export preview failed · {dialog.PreviewMessage.Text}");
            }
            CheckSizeAxes(fields.GetVisualDescendants().OfType<VectorEditor>().Single());
            Save(dialog, output, $"export-{pack.LanguageID}.png");
            var picture = fields.GetVisualDescendants().OfType<InspectorSection>().First();
            picture.IsExpanded = false;
            await Task.Delay(120, token);
            if (fields.SizeFields.IsEffectivelyVisible || !fields.CodecField.IsEffectivelyVisible || !fields.AudioField.IsEffectivelyVisible)
            {
                throw new InvalidOperationException("Export sections did not fold independently.");
            }
            Save(dialog, output, $"folded-{pack.LanguageID}.png");
            picture.IsExpanded = true;
            dialog.UpdateLayout();
            dialog.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Content is ExportOptionsView).ScrollToEnd();
            await Task.Delay(120, token);
            Save(dialog, output, $"encoding-{pack.LanguageID}.png");
            if (pack.LanguageID == "zh-CN")
            {
                fields.ScaleField.Text = "25";
                fields.RangeModeField.SelectedIndex = 2;
                fields.EndField.Text = 0.25.ToString();
                var destination = dialog.OutputPath.Text!;
                var document = studio.Document;
                dialog.ExportButton.RaiseEvent(new(Button.ClickEvent));
                while (window.OwnedWindows.Count == 0)
                {
                    await Task.Delay(40, token);
                }
                var result = window.OwnedWindows.Single();
                if (result.Title != UiLanguage.Get("ExportComplete") || !File.Exists(destination) ||
                    studio.Document != document)
                {
                    throw new InvalidDataException(string.Join(" ", result.GetVisualDescendants()
                        .OfType<TextBlock>().Select(text => text.Text)));
                }
                Console.WriteLine($"Exported {Path.GetFileName(destination)} · {new FileInfo(destination).Length} bytes");
                result.Close(1);
            }
            else
            {
                dialog.Close(false);
            }
            await pending.WaitAsync(token);
        }

        Task Execute(string id) => ((IAsyncRelayCommand)window.Commands.Single(c => c.Id == id).Command).ExecuteAsync(null);
    }

    private static ProjectFile Prepare(string folder)
    {
        var catalog = new LibraryCatalog(folder);
        var entry = catalog.ListTemplates().Single(item => item.BuiltIn && item.Name == "极光雪岭");
        var project = catalog.CreateProject(entry, folder, "极光雪岭");
        var path = Path.Combine(folder, "宽带噪声.wav");
        WriteSignal(path);
        project = AssetCatalog.Import(project, path);
        var sequence = project.Document.Sequence;
        var audio = new Track(Guid.NewGuid(), "测试信号", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "宽带噪声", ClipKind.Audio, 0, 16) { AssetId = project.Document.Assets.Last().Id }]
        };
        var graph = project.Document.Graphs.Single();
        var input = graph.Graph.Nodes.Single(node => node.Kind == "Audio");
        var speed = Subgraphs.Port(true, "漂移速度", "Number", 30, 360, .68);
        var source = Subgraphs.Port(true, "前景", "Layer", 30, 470);
        var sink = graph.Graph.Nodes.Single(node => node.Kind == "GraphOutput");
        var link = graph.Graph.Connections.Single(edge => edge.To == sink.Id);
        var transform = NodeCatalog.Create("Transform", sink.X, sink.Y);
        var offset = Subgraphs.Port(true, "画面偏移", "Vector2", sink.X - 220, sink.Y + 320, new Vector2(0, 0));
        var backdrop = graph.Graph.Nodes.Single(node => node.Kind == "Backdrop");
        graph = graph with
        {
            Graph = new([.. graph.Graph.Nodes.Where(n => n != sink), speed, offset, source, transform, sink with { X = sink.X + 230 }],
                [.. graph.Graph.Connections.Where(edge => edge != link), new(speed.Id, "value", backdrop.Id, "motion"),
                    link with { To = transform.Id, Input = "input" }, new(offset.Id, "value", transform.Id, "position"),
                    new(transform.Id, "layer", sink.Id, link.Input)])
        };
        var track = sequence.Tracks.Single();
        var clip = track.Clips.Single();
        var generator = clip.Generator! with { Bindings = new() { [input.Id.ToString("N")] = audio.Id } };
        var visual = track with { Clips = [clip with { Generator = generator }] };
        project = project with
        {
            Document = project.Document with { Graphs = [graph], Sequence = sequence with { Tracks = [visual, audio] } }
        };
        ProjectStore.Save(project);
        return ProjectStore.Open(project.Path);
    }

    private static void WriteSignal(string path)
    {
        const int RATE = 48000;
        const int SAMPLES = RATE * 16;
        using var writer = new BinaryWriter(File.Create(path), Encoding.ASCII);
        writer.Write("RIFF"u8);
        writer.Write(36 + SAMPLES * 4);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(RATE);
        writer.Write(RATE * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(SAMPLES * 4);
        var random = new Random(712);
        var low = 0d;
        for (var i = 0; i < SAMPLES; i++)
        {
            var t = i / (double)RATE;
            var noise = random.NextDouble() * 2 - 1;
            low += .08 * (noise - low);
            var gain = .48 + .23 * Math.Sin(t * 1.48) + .18 * Math.Cos(t * 3.8) + .088 * Math.Sin(t * 13);
            var value = (short)(short.MaxValue * Math.Clamp(gain * (1.57 * low + .17 * noise), -1, 1));
            writer.Write(value);
            writer.Write(value);
        }
    }

    private static async Task Capture(MainWindow window, StudioHost host, ProjectFile project, string output, CancellationToken token)
    {
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var editor = (GraphEditorView)tools[WorkbenchPanel.Graph]!;
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var model = (PlaybackViewModel)timeline.DataContext!;
        var library = (LibraryView)tools[WorkbenchPanel.Library]!;
        await WaitForPreview(timeline, token);
        model.Seek(6.275);
        var backdrop = project.Document.Graphs.Single().Graph.Nodes.Single(node => node.Kind == "Backdrop");
        editor.SelectNode(backdrop.Id);
        editor.Canvas.Fit();
        window.ShowPanel(WorkbenchPanel.Preview);
        await Task.Delay(280, token);
        if (Math.Abs(model.Position - 6.275) > .0001 || model.Range.Duration != 16 ||
            !editor.SelectedIds.Contains(backdrop.Id) || model.Status.Length != 0)
        {
            throw new InvalidDataException($"轨道、跳转或节点选择未生效。{model.Status}");
        }
        Console.WriteLine($"UI {window.ClientSize} @ {window.RenderScaling} · {model.Position:F3}/{model.Range.Duration}s");
        Save(window, output, "native-assets.png");
        await VerifyTaskCenter(window, host, project, output, token);
        window.ShowPanel(WorkbenchPanel.Library);
        await Task.Delay(180, token);
        library.Kinds.SelectedIndex = 1;
        library.ResourcesList.SelectedItem = library.ResourcesList.Items.OfType<LibraryEntry>()
            .First(item => item.Name == project.Document.Name);
        library.ResourcesList.ScrollIntoView(library.ResourcesList.SelectedItem);
        await Task.Delay(220, token);
        Save(window, output, "native.png");
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                var setup = new NewProjectDialog(new NewProjectViewModel(host, project.Document, null, false));
                try
                {
                    setup.Show(window);
                    await Task.Delay(160, token);
                    CheckSizeAxes(setup.FormatEditor.GetVisualDescendants().OfType<VectorEditor>().Single());
                    if (setup.Title != pack.Strings["NewProjectTitle"] ||
                        !Equals(setup.Submit.Content, pack.Strings["CreateProject"]) ||
                        !window.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == pack.Strings["PortMotion"]) ||
                        !window.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Content, pack.Strings["Properties"])) ||
                        !library.Origin.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == pack.Strings["LibraryAll"]) ||
                        !window.GetVisualDescendants().OfType<ComboBox>().SelectMany(c => c.GetVisualDescendants())
                            .OfType<TextBlock>().Any(b => b.Text == pack.Strings[NodeLabels.OperationId("Backdrop", "Aurora")]))
                    {
                        throw new InvalidOperationException($"Missing localization in {pack.LanguageID}");
                    }
                    var videoSection = setup.Section("VideoEffects");
                    var musicSection = setup.Section("MusicVisualization");
                    var videos = setup.ChoiceList("VideoEffects");
                    var visualizers = setup.ChoiceList("MusicVisualization");
                    if (setup.Sections.Values.Any(section => section.IsExpanded || section.BodyHost.IsVisible))
                    {
                        throw new InvalidOperationException("Template categories should start collapsed.");
                    }
                    Save(setup, output, $"new-project-{pack.LanguageID}.png");
                    videoSection.InspectorSectionToggle.Focus(NavigationMethod.Directional);
                    videoSection.InspectorSectionToggle.RaiseEvent(new KeyEventArgs
                    {
                        RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right
                    });
                    Assert.True(videoSection.IsExpanded);
                    var video = videos.Items.OfType<ProjectChoice>()
                        .Single(item => item.Name == pack.Strings["VideoSnow"]);
                    videos.SelectedItem = video;
                    while (setup.Thumbnail.Source is null)
                    {
                        token.ThrowIfCancellationRequested();
                        await Task.Delay(25, token);
                    }
                    Save(setup, output, $"new-video-{pack.LanguageID}.png");
                    var size = setup.ClientSize;
                    setup.Width = setup.MinWidth;
                    setup.Height = setup.MinHeight;
                    await Task.Delay(150, token);
                    Assert.True(musicSection.InspectorSectionToggle.Focus(NavigationMethod.Directional));
                    Assert.False(musicSection.IsExpanded);
                    Assert.Same(video, videos.SelectedItem);
                    Assert.True(setup.PreviewBox.IsEffectivelyVisible && setup.Submit.IsEnabled);
                    var viewport = setup.PreviewDetails.FindAncestorOfType<ScrollViewer>()!;
                    var bottom = setup.PreviewDetails.TranslatePoint(new(0, setup.PreviewDetails.Bounds.Height), viewport);
                    Assert.True(bottom?.Y <= viewport.Bounds.Height, $"Clipped preview in {pack.LanguageID}.");
                    Save(setup, output, $"new-video-narrow-{pack.LanguageID}.png");
                    videoSection.IsExpanded = false;
                    musicSection.InspectorSectionToggle.RaiseEvent(new KeyEventArgs
                    {
                        RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right
                    });
                    Assert.True(musicSection.IsExpanded);
                    setup.Width = size.Width;
                    setup.Height = size.Height;
                    visualizers.SelectedItem = visualizers.Items.OfType<ProjectChoice>()
                        .Single(item => item.Name == pack.Strings["NodeBackdropAurora"]);
                    while (setup.Thumbnail.Source is null)
                    {
                        token.ThrowIfCancellationRequested();
                        await Task.Delay(25, token);
                    }
                    await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
                    if (!visualizers.IsEffectivelyVisible || !setup.PreviewBox.IsEffectivelyVisible ||
                        !setup.Submit.IsEnabled || setup.Templates.SelectedItem is not null || videos.SelectedItem is not null)
                    {
                        throw new InvalidOperationException($"Template selection failed in {pack.LanguageID}.");
                    }
                    Save(setup, output, $"new-template-{pack.LanguageID}.png");
                    if (pack.LanguageID != "zh-CN")
                    {
                        Save(window, output, $"workbench-{pack.LanguageID}.png");
                    }
                }
                finally
                {
                    setup.Close();
                }
                window.ShowPanel(WorkbenchPanel.Graph);
                await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
                var energy = editor.Canvas.Scene.Socket(backdrop.Id, "energy", false);
                if (!editor.Canvas.IsEffectivelyVisible || energy?.Label != pack.Strings["PortEnergy"])
                {
                    throw new InvalidOperationException($"Graph port in {pack.LanguageID}: {energy?.Label}");
                }
                Save(window, output, $"graph-{pack.LanguageID}.png");
                window.ShowPanel(WorkbenchPanel.Preview);
            }
        }
        finally
        {
            UiLanguage.Use("zh-CN");
        }

        window.ShowPanel(WorkbenchPanel.Graph);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
        editor.Canvas.ShowPalette(editor.Canvas);
        try
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            if (editor.Canvas.Palette?.Content is not NodePalette { IsEffectivelyVisible: true } palette)
            {
                throw new InvalidOperationException("节点库未显示。");
            }
            Save((Control?)TopLevel.GetTopLevel(palette) ?? palette, output, "native-palette.png");
        }
        finally
        {
            editor.Canvas.Palette?.Hide();
        }
    }

    private static async Task CaptureSpectrum(StudioController studio, StudioHost host, ProjectFile project,
        string output, CancellationToken token)
    {
        var window = studio.Window;
        var captured = false;
        host.Tasks.Changed += CaptureStage;
        try
        {
            studio.Attach(project);
            await host.Tasks.DrainAsync(token);
            if (!captured)
            {
                throw new InvalidOperationException("频谱分析未在预览面板显示实际进度。");
            }
        }
        finally
        {
            host.Tasks.Changed -= CaptureStage;
        }

        void CaptureStage(object? sender, EventArgs args)
        {
            if (captured || host.Tasks.GetSnapshots().FirstOrDefault()?.Progress is not
                { Stage: "ComputingSpectrum", Fraction: >= .8 and < 1 } progress)
            {
                return;
            }
            // Let the UI consume the real frame count before the next progress report replaces it.
            Dispatcher.UIThread.Invoke(() =>
            {
                var preview = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
                var bar = preview.GetVisualDescendants().OfType<ProgressBar>().Single();
                window.UpdateLayout();
                var indicator = bar.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_Indicator");
                if (bar.IsEffectivelyVisible && !bar.IsIndeterminate && bar.Value == progress.Fraction &&
                    Math.Abs(indicator.Bounds.Width - bar.Bounds.Width * bar.Value) <= 1)
                {
                    Save(window, output, "preview-spectrum.png");
                    captured = true;
                }
            }, DispatcherPriority.Background, token);
        }
    }

    private static async Task VerifyTaskCenter(MainWindow window, StudioHost host, ProjectFile project,
        string output, CancellationToken token)
    {
        var task = host.Tasks.Submit(new StudioTask("VideoExport", context =>
        {
            var progress = new MediaTaskProgress(context);
            progress.Report(new SpectrumProgress(SpectrumStage.Transforming, 98, 100));
            return Task.Delay(Timeout.Infinite, context.CancellationToken);
        }, $"{project.Document.Name}.mp4") { Resources = [project.Path] });
        var queued = host.Tasks.Submit(new StudioTask("Tasks.BackupProject", _ => Task.CompletedTask,
            project.Document.Name) { Resources = [project.Path] });
        var popup = (Flyout)window.TaskCenter.TasksButton.Flyout!;
        try
        {
            window.TaskCenter.ShowTasks();
            var content = (Control)popup.Content!;
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                await Task.Delay(150, token);
                var bars = content.GetVisualDescendants().OfType<ProgressBar>().Where(b => b.IsEffectivelyVisible).ToArray();
                var labels = content.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
                    .Select(t => t.Text).ToArray();
                if (!popup.IsOpen || bars.Length != 2 || !bars.Any(b => b is { IsIndeterminate: false, Value: .98 }) ||
                    !bars.Any(b => b.IsIndeterminate) || !labels.Contains(pack.Strings["Tasks.Queued"]) ||
                    !labels.Contains(pack.Strings["Tasks.Title"]) || !labels.Contains(pack.Strings["Tasks.History"]) ||
                    !labels.Contains(pack.Strings["Tasks.Current"]) ||
                    !labels.Contains(pack.Strings["ComputingSpectrum"]) || !labels.Contains("98%") ||
                    !labels.Contains(pack.Strings["Tasks.Succeeded"]))
                {
                    throw new InvalidOperationException($"Unexpected task list for {pack.LanguageID}: {string.Join(", ", labels)}");
                }
                Save((Control?)TopLevel.GetTopLevel(content) ?? content, output, $"tasks-{pack.LanguageID}.png");
            }
        }
        finally
        {
            popup.Hide();
            queued.RequestCancel();
            task.RequestCancel();
            await host.Tasks.DrainAsync(token);
            UiLanguage.Use("zh-CN");
        }
    }

    private static async Task WaitForPreview(TimelinePanel timeline, CancellationToken token)
    {
        var model = (PlaybackViewModel)timeline.DataContext!;
        while (!model.CanPlay || model.Editor.Rows.Count == 0)
        {
            if (model.HasPreviewDetails || model.CanRetryPreview)
            {
                throw new InvalidDataException(model.EmptyPreview);
            }
            await Task.Delay(40, token);
        }
    }

    private static async Task CreateScript(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        window.ShowPanel(WorkbenchPanel.Assets);
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var assets = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
        var editor = (CodeEditorView)tools[WorkbenchPanel.Code]!;
        var count = studio.CurrentGraph.Nodes.Length;
        var scriptCount = studio.Document.Scripts.Length;
        assets.Model.Selected = assets.Model.Visible.Single(row => row.Id == AssetFolders.Root);
        await Task.Delay(160, token);
        var menu = (MenuFlyout)assets.CreateButton.Flyout!;
        menu.ShowAt(assets.CreateButton);
        try
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            if (!menu.IsOpen || !assets.CreateButton.IsEffectivelyVisible)
            {
                throw new InvalidOperationException("脚本创建菜单未显示。");
            }
            var shaders = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("ProjectShader")));
            shaders.IsSubMenuOpen = true;
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            Save(window, output, "native-project-menu.png");
            var option = shaders.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("ProjectShaderFilter")));
            option.Command!.Execute(null);
        }
        finally
        {
            menu.Hide();
        }
        await WaitForPreview((TimelinePanel)tools[WorkbenchPanel.Timeline]!, token);
        await Task.Delay(500, token);
        if (studio.Document.Scripts.Length != scriptCount + 1 || studio.CurrentGraph.Nodes.Length != count)
        {
            throw new InvalidOperationException("新建脚本应只创建素材，不能自动插入节点。");
        }
        var script = studio.Document.Scripts[^1];
        var source = editor.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Single();
        if (script.Kind != "Shader" || assets.Model.Selected?.Id != script.Id || !source.IsEffectivelyVisible ||
            source.Text != script.Source || string.IsNullOrEmpty(script.Source))
        {
            throw new InvalidOperationException("脚本、素材目录与编辑器未同步。");
        }
        Save(window, output, "native-script.png");
        var context = assets.CreateContextMenu();
        var add = context.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("AddToGraph")));
        context.Open(assets.Tree);
        try
        {
            var create = context.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("ProjectOpenWith")));
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            create.IsSubMenuOpen = true;
            await Task.Delay(120, token);
            Save(context, output, "menu-asset.png");
            var child = create.Items.OfType<MenuItem>().First();
            Save(TopLevel.GetTopLevel(child)!, output, "menu-script.png");
        }
        finally
        {
            context.Close();
        }
        add.Command!.Execute(null);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
        var node = studio.CurrentGraph.Nodes[^1];
        if (studio.CurrentGraph.Nodes.Length != count + 1 || studio.Document.Scripts.Length != scriptCount + 1 ||
            node.Id == script.Id || node.ScriptId != script.Id || node.Source != script.Source ||
            !node.Ports.SequenceEqual(script.Ports))
        {
            throw new InvalidOperationException("显式添加的节点未引用所选脚本。");
        }
    }

    private static async Task CaptureProject(StudioController studio, string output, CancellationToken token)
    {
        var window = studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var assets = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
        var timeline = (TimelinePanel)tools[WorkbenchPanel.Timeline]!;
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        var styles = (ScrollViewer)tools[WorkbenchPanel.Styles]!;
        assets.Model.TwoColumns = true;
        assets.Model.Navigate(AssetFolders.Root);
        assets.Model.ThumbnailSize = 32;
        editor.InsertLayer(ClipKind.Text);
        var clip = editor.Selection;
        editor.ChangeText(clip.ClipId!.Value, "Aurora  ·  极光雪岭");
        await studio.ResourceCommandAsync("NewStyle", null);
        var preset = studio.Document.Resources.Single(item => item.Extension == ".nvstyle");
        var shader = studio.Document.Scripts.Last(script => script.Kind == "Shader");
        await studio.ResourceCommandAsync("NewMaterial", shader.Id);
        editor.Select(default);
        editor.Select(clip);
        await studio.ResourceCommandAsync("Apply", preset.Id);
        await WaitForPreview(timeline, token);
        window.ShowPanel(WorkbenchPanel.Assets);
        window.ShowPanel(WorkbenchPanel.Preview);
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                assets.SelectResource(preset.Id);
                window.ShowPanel(WorkbenchPanel.Properties);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded, token);
                var primary = window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties).Preview;
                if (!primary.GetVisualDescendants().OfType<TextBox>().Any(field => field.Name == "InspectorStyleSample"))
                {
                    throw new InvalidOperationException($"Style asset inspector missing · {pack.LanguageID}");
                }
                // Selecting a file inspects the style. Reselect the clip before editing individual title characters.
                editor.Select(default);
                editor.Select(clip);
                window.ShowPanel(WorkbenchPanel.Styles);
                window.ShowPanel(WorkbenchPanel.Timeline);
                await Task.Delay(220, token);
                var content = styles.GetVisualDescendants().OfType<TextBox>().Single(item => item.Name == "StyleContent");
                content.Focus();
                content.SelectionStart = 0;
                content.SelectionEnd = 6;
                await Task.Delay(120, token);
                if (!assets.Folders.IsEffectivelyVisible || !assets.Tree.IsEffectivelyVisible ||
                    !content.IsEffectivelyVisible || assets.Model.Selected?.Id != preset.Id || content.SelectedText != "Aurora")
                {
                    throw new InvalidOperationException($"Project / text selection missing · {pack.LanguageID}");
                }
                Save(window, output, $"project-styles-{pack.LanguageID}.png");
                Save(assets, output, $"project-panel-{pack.LanguageID}.png");
                // Restore the inherited workbench background when rendering the entire scrollable region independently.
                var fields = (Panel)styles.Content!;
                var background = fields.Background;
                try
                {
                    fields.Background ??= window.FindResource(window.ActualThemeVariant, "WorkbenchBackground") as Avalonia.Media.IBrush;
                    Save(fields, output, $"project-typography-{pack.LanguageID}.png");
                }
                finally
                {
                    fields.Background = background;
                }
                var before = studio.Document;
                var selection = new TextSelectionModel(editor, clip.ClipId);
                selection.Edit(layer => TextStyles.Change(layer, new() { Bold = true, Italic = true, Color = 0xFF78D7C8 },
                    ["Bold", "Italic", "Color"], 0, 1));
                await Task.Delay(120, token);
                var selected = fields.GetVisualDescendants().OfType<TextBox>().Single(item => item.Name == "StyleContent");
                var bold = fields.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                    .Single(item => item.Name == "StyleBold");
                var italic = fields.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                    .Single(item => item.Name == "StyleItalic");
                void CaptureRow<T>(string state) where T : Control
                {
                    var row = fields.GetVisualDescendants().OfType<T>().Single().FindAncestorOfType<InspectorRow>()!;
                    var brush = row.Background;
                    try
                    {
                        row.Background = fields.Background;
                        Save(row, output, $"project-{state}-{pack.LanguageID}.png");
                    }
                    finally
                    {
                        row.Background = brush;
                    }
                }
                try
                {
                    fields.Background ??= window.FindResource(window.ActualThemeVariant, "WorkbenchBackground") as Avalonia.Media.IBrush;
                    selected.Focus();
                    selected.SelectionStart = 0;
                    selected.SelectionEnd = 1;
                    await Task.Delay(80, token);
                    if (!selected.IsFocused || bold.IsChecked != true || italic.IsChecked != true)
                    {
                        throw new InvalidOperationException($"Selected character format lost · {pack.LanguageID}");
                    }
                    Save(fields, output, $"project-typography-first-{pack.LanguageID}.png");
                    CaptureRow<TextFormatBar>("format-first");
                    CaptureRow<TextAnchorPicker>("anchor-center");
                    selected.SelectionEnd = 6;
                    await Task.Delay(80, token);
                    if (!selected.IsFocused || bold.IsChecked is not null || italic.IsChecked is not null ||
                        selected.SelectedText != "Aurora")
                    {
                        throw new InvalidOperationException($"Mixed character format lost · {pack.LanguageID}");
                    }
                    Save(fields, output, $"project-typography-mixed-{pack.LanguageID}.png");
                    CaptureRow<TextFormatBar>("format-mixed");
                    fields.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "StyleRestoreColor").Command!.Execute(null);
                    var restored = TextStyles.At(selection.Clips.Single().Clip.Text!, 0);
                    if (!restored.Bold || !restored.Italic || restored.Color == 0xFF78D7C8)
                    {
                        throw new InvalidOperationException($"Character color did not reset independently · {pack.LanguageID}");
                    }
                    await Dispatcher.UIThread.InvokeAsync(fields.UpdateLayout, DispatcherPriority.Loaded, token);
                    fields.GetVisualDescendants().OfType<RadioButton>().Single(item => item.Name == "AnchorBottomLeft")
                        .Command!.Execute(null);
                    await Dispatcher.UIThread.InvokeAsync(fields.UpdateLayout, DispatcherPriority.Loaded, token);
                    var picker = fields.GetVisualDescendants().OfType<TextAnchorPicker>().Single();
                    var position = picker.GetVisualDescendants().OfType<RadioButton>().Single(item => item.IsChecked == true);
                    if (position.Name != "AnchorBottomLeft" || picker.Position.Text != UiLanguage.Get(position.Name))
                    {
                        throw new InvalidOperationException($"Anchor and paragraph position differ · {pack.LanguageID}");
                    }
                    CaptureRow<TextAnchorPicker>("anchor-bottom-left");
                }
                finally
                {
                    fields.Background = background;
                    studio.Edit(before);
                }
                var missing = new ProjectResource(Guid.NewGuid(), "Assets/Aurora.ttf") { Missing = true };
                studio.Edit(before with { Resources = [.. before.Resources, missing] });
                window.ShowPanel(WorkbenchPanel.Console);
                await studio.RefreshDiagnosticsAsync();
                var issue = studio.ConsoleModel.Rows.Single(row => row.AssetId == missing.Id);
                studio.ConsoleModel.Selected = issue;
                assets.Model.Search = "t:Shader";
                await studio.LocateConsoleAsync(issue, "Asset");
                await Task.Delay(220, token);
                if (!window.Workbench.IsVisible(WorkbenchPanel.Console) || assets.Model.Selected?.Id != missing.Id ||
                    assets.Model.Search is not null)
                {
                    throw new InvalidOperationException($"Console asset navigation failed · {pack.LanguageID}");
                }
                Save(window, output, $"project-console-{pack.LanguageID}.png");
                studio.Edit(before);
            }
            await CaptureAssetDependencies(studio, assets, preset.Id, output, token);
        }
        finally
        {
            UiLanguage.Use("zh-CN");
        }
    }

    private static async Task CaptureAssetDependencies(StudioController studio, AssetTreeView assets, Guid styleId,
        string output, CancellationToken token)
    {
        var window = studio.Window;
        window.ShowPanel(WorkbenchPanel.Assets);
        assets.SelectResource(studio.Document.TimelineId);
        var count = assets.Model.Selected!.Dependencies.Count;
        var command = assets.CreateContextMenu().Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, UiLanguage.Format("ProjectDependencies", count)));
        command.Command!.Execute(null);
        var dependencies = window.Workbench.Editors.Single(pair => pair.Value.Body.Content is AssetDependencyWindow);
        var browser = (AssetDependencyWindow)dependencies.Value.Body.Content!;
        foreach (var pack in UiLanguage.Packs)
        {
            UiLanguage.Use(pack.LanguageID);
            await Task.Delay(180, token);
            if (!browser.IsEffectivelyVisible || browser.RelatedAssets.Items.Count != count ||
                dependencies.Value.Title != UiLanguage.Get("AssetDependencies.Title"))
            {
                throw new InvalidOperationException($"Asset dependencies missing · {pack.LanguageID}");
            }
            Save(browser, output, $"project-dependencies-{pack.LanguageID}.png");
            if (pack.LanguageID == "zh-CN")
            {
                Save(window, output, "project-asset-dependencies.png");
            }
        }
        window.Workbench.FloatEditor(dependencies.Key);
        assets.SelectResource(styleId);
        if (((AssetDependencyViewModel)browser.DataContext!).Target?.Asset.Id != styleId)
        {
            throw new InvalidOperationException("Floating dependency window did not follow the style selection.");
        }
        assets.ReferencesButton.RaiseEvent(new(Button.ClickEvent));
        await Task.Delay(180, token);
        if (browser.Direction.SelectedIndex != 1 || !browser.RelatedAssets.Items.OfType<AssetDependencyItem>()
            .Any(row => row.Asset.Id == studio.Document.TimelineId))
        {
            throw new InvalidOperationException("The style's references did not include the current timeline.");
        }
        var floating = Assert.IsType<FloatingWorkbenchWindow>(TopLevel.GetTopLevel(browser));
        floating.Width = floating.MinWidth;
        floating.Height = 250;
        foreach (var pack in UiLanguage.Packs)
        {
            UiLanguage.Use(pack.LanguageID);
            await Task.Delay(180, token);
            Assert.Equal(UiLanguage.Get("AssetDependencies.Title"), floating.Title);
            Assert.Equal(1, browser.Direction.SelectedIndex);
            var tab = Assert.IsType<TabItem>(browser.Direction.Items[1]);
            Assert.True(tab.TranslatePoint(new Point(tab.Bounds.Width, 0), browser)!.Value.X <= browser.Bounds.Width);
            Save(floating, output, $"project-references-floating-{pack.LanguageID}.png");
        }
        window.Workbench.DockEditor(dependencies.Key);
        window.Workbench.CloseEditor(dependencies.Key);
    }

    private static async Task CaptureClipMenu(MainWindow window, string output, CancellationToken token)
    {
        var timeline = window.GetVisualDescendants().OfType<TimelinePanel>().Single();
        var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
        var editor = ((PlaybackViewModel)timeline.DataContext!).Editor;
        var row = editor.Rows.First(r => r.IsTrack && r.Track.Clips.Any(c => c.HasPicture));
        var clip = row.Track.Clips.First(c => c.HasPicture);
        var menu = board.CreateContextMenu(row, clip, clip.Start + clip.Duration / 2);
        menu.ShowAt(board);
        try
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded, token);
            var split = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, UiLanguage.Get("SequenceSplit")));
            split.Focus(Avalonia.Input.NavigationMethod.Directional);
            await Task.Delay(120, token);
            Save(TopLevel.GetTopLevel(split)!, output, "menu-clip.png");
        }
        finally
        {
            menu.Hide();
        }
    }

    private static void Save(Control control, string directory, string file)
    {
        control.UpdateLayout();
        var size = control.Bounds.Size;
        var scale = control is MainWindow ? Math.Max(1, 1520 / size.Width) : 2;
        using var capture = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new(96 * scale, 96 * scale));
        capture.Render(control);
        using var memory = new MemoryStream();
        capture.Save(memory, PngBitmapEncoderOptions.Default);
        if (control is MainWindow window && file is "native-assets.png" or "native.png")
        {
            var preview = window.GetVisualDescendants().OfType<PreviewPanel>().Single()
            .GetVisualDescendants().OfType<SkiaFrameView>().Single();
            var offset = preview.TranslatePoint(default, window)!.Value;
            using var pixels = SKBitmap.Decode(memory.ToArray());
            var colors = new HashSet<SKColor>();
            for (var y = 2; y < preview.Bounds.Height; y += 4)
            {
                for (var x = 2; x < preview.Bounds.Width; x += 4)
                {
                    colors.Add(pixels.GetPixel((int)((offset.X + x) * scale), (int)((offset.Y + y) * scale)));
                }
            }
            if (colors.Count < 256)
            {
                throw new InvalidOperationException($"工作台预览未完成绘制，只有 {colors.Count} 种颜色。");
            }
            Console.WriteLine($"Preview {preview.Bounds.Size} · {colors.Count} sampled colors");
        }
        using var target = new FileStream(Path.Combine(directory, file), FileMode.CreateNew);
        memory.Position = 0;
        memory.CopyTo(target);
        Console.WriteLine($"{file} · {capture.PixelSize}");
    }
}
