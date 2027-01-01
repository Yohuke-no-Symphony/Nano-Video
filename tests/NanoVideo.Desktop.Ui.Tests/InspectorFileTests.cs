using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorFileTests
{
    [AvaloniaFact]
    public async Task FileChangesReplaceThePreviewAndOnlyAnAcceptedDropOverridesTheTexture()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("nv-inspector-files-");
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var window = App.CreateMainWindow();
        window.Width = 1600;
        window.Height = 1020;
        var studio = new StudioController(window, host);
        try
        {
            window.Show();
            await InspectFilesAndDropAsync(studio, host, root.FullName, null, token);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(token);
            root.Delete(true);
        }
    }

    internal static async Task<AssetReferenceField> InspectFilesAndDropAsync(StudioController studio, StudioHost host, string root,
        Action<Control, string>? save, CancellationToken token)
    {
        var file = await CreateAsync(root, token);
        var window = studio.Window;
        studio.Attach(file);
        await host.Tasks.DrainAsync(token);
        var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var assets = (AssetTreeView)tools[WorkbenchPanel.Assets]!;
        var inspector = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
        var panel = inspector.DockHost;
        var editor = ((PlaybackViewModel)((TimelinePanel)tools[WorkbenchPanel.Timeline]!).DataContext!).Editor;
        window.ShowPanel(WorkbenchPanel.Assets);
        window.ShowPanel(WorkbenchPanel.Properties);
        var project = studio.Document;
        var track = project.Sequence.Tracks.Single();
        var clip = track.Clips.Single();
        var effect = clip.Effects.Single();
        var image = project.Assets.Single(asset => asset.Kind == AssetKind.Image);
        var audio = project.Assets.Single(asset => asset.Kind == AssetKind.Audio);
        var material = project.Resources.Single(item => item.Extension == ".nvmat");
        var targets = project.Assets.Select(a => a.Id).Concat(project.Resources.Select(r => r.Id))
            .Concat(project.Scripts.Select(s => s.Id)).Append(project.TimelineId).Append(project.Graphs.Single().Id)
            .Append(AssetFolders.Root).Append(image.Id);
        panel.Background = Brush.Parse("#1B1E20");
        foreach (var width in new[] { 264, 380 })
        {
            panel.Width = width;
            foreach (var id in targets)
            {
                var row = Assert.IsType<AssetTreeRow>(assets.Model.Find(id));
                assets.SelectResource(id);
                await Render();
                Assert.Equal(row.DisplayName, Title(panel));
                Assert.DoesNotContain(inspector.Body.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == UiLanguage.Get("CodePassed"));
                if (row.References > 0)
                {
                    var references = Assert.Single(inspector.Body.GetVisualDescendants().OfType<Button>(),
                        button => button.Name == "InspectorReferences");
                    Assert.Equal(UiLanguage.Format("ProjectReferenceCount", row.References), ToolTip.GetTip(references));
                }
                foreach (var (key, count) in new[]
                    { ("ProjectDependencies", row.Dependencies.Count), ("ProjectReferences", row.ReferencedBy.Count) })
                {
                    if (count == 0)
                    {
                        continue;
                    }
                    var trigger = panel.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorMenu");
                    var menu = Assert.IsType<MenuFlyout>(trigger.Flyout);
                    var link = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == key);
                    Assert.NotNull(link.Command);
                    Assert.Empty(link.Items);
                    Assert.Equal(UiLanguage.Format(key, count), link.Header);
                }
                Assert.Empty(inspector.Body.GetVisualDescendants().OfType<InspectorMediaPreview>());
                var previews = inspector.Preview.GetVisualDescendants().OfType<InspectorMediaPreview>();
                if (row.Asset is not null && !row.Missing)
                {
                    var media = Assert.Single(previews);
                    Assert.Equal(id, media.Tag);
                    Assert.Contains(media.Metadata, inspector.Body.GetVisualDescendants());
                }
                else
                {
                    Assert.Empty(previews);
                }
                if (row is { Missing: false, Type: "TextStyle" or "Font" })
                {
                    Assert.Single(inspector.Preview.GetVisualDescendants().OfType<TextBox>(), box => box.Name == "InspectorStyleSample");
                }
                if (row.Script || row.Type == "Include" || row.Resource?.IsTextAsset == true)
                {
                    var source = Assert.Single(inspector.Preview.GetVisualDescendants().OfType<TextEditor>());
                    Assert.True(source.IsReadOnly);
                    var expected = row.Script ? project.Scripts.Single(s => s.Id == id).Source :
                        row.Resource!.IsText ? row.Resource.Source : File.ReadAllText(row.FilePath!);
                    using var load = CancellationTokenSource.CreateLinkedTokenSource(token);
                    load.CancelAfter(TimeSpan.FromSeconds(4));
                    while (source.Text.Length == 0)
                    {
                        await Task.Delay(10, load.Token);
                    }
                    Assert.Equal(expected, source.Text);
                    Assert.True(source.Bounds.Height > 0);
                    var colors = source.TextArea.TextView.LineTransformers;
                    if (row.Extension is ".hlsl" or ".hlsli")
                    {
                        Assert.Contains(colors, item => item is CodeColorizer { IsShader: true });
                    }
                    else if (row.Extension is ".cs" or ".json" or ".xml" or ".md")
                    {
                        Assert.Contains(colors, item => item is PreviewColorizer);
                    }
                    else if (row.Extension == ".txt")
                    {
                        Assert.DoesNotContain(colors, item => item is PreviewColorizer or CodeColorizer);
                    }
                }
                if (row.Missing || row.Name == "Broken.hlsl")
                {
                    var notice = Assert.Single(inspector.Body.GetVisualDescendants().OfType<InspectorNotice>(),
                        control => control.Name == "InspectorError");
                    if (row.Script)
                    {
                        var fields = Assert.IsType<StackPanel>(notice.Parent);
                        var entry = Assert.Single(fields.Children.OfType<InspectorRow>(),
                            field => field.Title == UiLanguage.Get("InspectorEntry"));
                        Assert.True(fields.Children.IndexOf(entry) < fields.Children.IndexOf(notice));
                    }
                }
                if (row.Extension is ".cs" or ".txt" or ".otc" or ".json" or ".xml" or ".md" || row.Name == "Broken.hlsl")
                {
                    save?.Invoke(panel, $"file-{row.Extension[1..]}-{width}");
                }
            }
            Assert.False(studio.OutputTrusted);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            while (!panel.GetVisualDescendants().OfType<Image>().Any(view => view.Source is not null))
            {
                await Task.Delay(30, deadline.Token);
            }
            Assert.Equal(image.Name, Title(panel));
            await Render();
            Assert.Contains(inspector.Body.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "96 × 54");
            Assert.True(inspector.Preview.Bounds.Top >= inspector.Body.Bounds.Bottom);
            Assert.Equal(panel.Bounds.Height, inspector.Preview.Bounds.Bottom, 1);
            save?.Invoke(panel, $"file-image-{width}");
            var section = Assert.IsType<InspectorSection>(inspector.Preview.Content);
            var expandedHeight = inspector.Body.Bounds.Height;
            section.IsExpanded = false;
            await Render();
            Assert.True(inspector.Body.Bounds.Height > expandedHeight);
            section.IsExpanded = true;
            assets.Tree.SelectedItems!.Add(assets.Model.Find(audio.Id)!);
            assets.Tree.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space, Handled = true });
            await Render();
            Assert.Equal(UiLanguage.Format("ProjectSelectionCount", 2), Title(panel));
            Assert.Null(inspector.Preview.Content);
            Assert.Empty(panel.GetVisualDescendants().OfType<InspectorMediaPreview>());
            assets.SelectResource(material.Id);
            await Render();
            Assert.Single(inspector.Preview.GetVisualDescendants().OfType<MaterialCompositionView>());
            save?.Invoke(panel, $"file-material-{width}");
            editor.Select(default);
            editor.Select(new(track.Id, clip.Id, effect.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            await Render();
            var picker = Texture(panel);
            var hint = picker.GetVisualDescendants().OfType<Border>().Single(view => view.Name == "AssetDropHint");
            var original = studio.Document;
            Assert.Equal(DragDropEffects.None, Drag(DragDrop.DragOverEvent, audio.Id));
            await Render();
            Assert.True(hint.IsVisible);
            save?.Invoke(panel, $"hover-refused-{width}");
            Assert.Equal(DragDropEffects.None, Drag(DragDrop.DropEvent, audio.Id));
            Assert.False(hint.IsVisible);
            Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DragOverEvent, image.Id));
            await Render();
            Assert.True(hint.IsVisible);
            save?.Invoke(panel, $"hover-ready-{width}");
            Drag(DragDrop.DragLeaveEvent, image.Id);
            Assert.False(hint.IsVisible);
            Assert.Same(original, studio.Document);
            if (width == 380)
            {
                Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DropEvent, image.Id));
                await Render();
                var target = studio.DescribeReference(studio.Document, effect.Id, "Textures.pattern");
                Assert.Equal(image.Id, target.AssetId);
                Assert.True(target.IsOverride);
                Assert.Same(original.Resources, studio.Document.Resources);
                var pin = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorPin");
                pin.Command!.Execute(null);
                await Render();
                var frozen = Assert.Single(window.Workbench.Inspectors);
                while (!frozen.Body.GetVisualDescendants().OfType<AssetReferencePicker>()
                    .Any(field => field.Picker.Name == "InspectorTexture" && field.Bounds.Width > 0))
                {
                    await Task.Delay(25, deadline.Token);
                    await Render();
                }
                assets.SelectResource(audio.Id);
                await Render();
                Assert.Equal(audio.Name, Title(panel));
                Assert.Equal(image.Id, ((AssetReferenceField)Texture(frozen.Body).Tag!).AssetId);
                Assert.Single(frozen.Preview.GetVisualDescendants().OfType<MaterialCompositionView>());
                Assert.Equal(audio.Id, Assert.Single(inspector.Preview.GetVisualDescendants().OfType<InspectorMediaPreview>()).Tag);
                frozen.Body.Background = panel.Background;
                save?.Invoke(frozen.DockHost, "texture-pinned");
                window.Workbench.CloseInspector(frozen);
                Assert.Null(frozen.Preview.Content);
            }

            DragDropEffects Drag(RoutedEvent<DragEventArgs> routed, Guid id)
            {
                using var data = new DataTransfer();
                data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, assets.Model.Find(id)!));
                var args = new DragEventArgs(routed, data, picker, default, KeyModifiers.None);
                picker.RaiseEvent(args);
                return args.DragEffects;
            }
        }
        var accepted = studio.DescribeReference(studio.Document, effect.Id, "Textures.pattern");
        studio.Attach(file);
        return accepted;

        static string? Title(Control body) => body.GetVisualDescendants().OfType<TextBlock>()
            .SingleOrDefault(label => label.Name == "InspectorTitle")?.Text;

        static AssetReferencePicker Texture(Control body) => body.GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(field => field.Picker.Name == "InspectorTexture");

        async Task Render()
        {
            if (save is null)
            {
                Dispatcher.UIThread.RunJobs();
            }
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded, token);
            foreach (var popup in window.OwnedWindows)
            {
                popup.UpdateLayout();
            }
        }
    }

    private static async Task<ProjectFile> CreateAsync(string root, CancellationToken token)
    {
        ProjectAsset Asset(AssetKind kind, string name) => new(Guid.NewGuid(), kind, Path.Combine(root, name));
        var image = Asset(AssetKind.Image, "Card.png");
        var video = Asset(AssetKind.Video, "Motion.mkv");
        var audio = Asset(AssetKind.Audio, "Silence.wav");
        var midi = Asset(AssetKind.Midi, "Clock.mid");
        using (var bitmap = new SKBitmap(96, 54))
        {
            bitmap.Erase(new(24, 108, 116));
            using var canvas = new SKCanvas(bitmap);
            using var paint = new SKPaint { Color = new(244, 196, 110), IsAntialias = true };
            canvas.DrawCircle(56, 24, 13, paint);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(image.Path, png.ToArray());
        }
        await InspectorFixtures.MakeVideo(video.Path, true, token);
        using (var writer = new BinaryWriter(File.Create(audio.Path)))
        {
            writer.Write("RIFF"u8);
            writer.Write(16036);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(8000);
            writer.Write(16000);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(16000);
            writer.Write(new byte[16000]);
        }
        File.WriteAllBytes(midi.Path, Convert.FromHexString("4D546864000000060000000101E04D54726B0000000400FF2F00"));
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var style = new TextStyleAsset(Guid.NewGuid(), new());
        var script = Guid.NewGuid();
        var layer = new Clip(Guid.NewGuid(), "Artwork", ClipKind.Shape, 0, 1)
        {
            Shape = new(), Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }]
        };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [layer] };
        var file = FixtureMedia.Create(root, new ProjectDocument("InspectorFiles", 320, 180, new(30))
        {
            Assets = [image, video, audio, midi],
            Graphs = [new(Guid.NewGuid(), "Generator", new([], []))],
            Scripts =
            [
                new(script, "Code", "Sample", ScriptLanguage.CreateClass("Component", "Sample", script), []) { Path = "Assets/Sample.cs" },
                new(material.ShaderId, "Shader", "Layer", """
                    Texture2D<float4> pattern;
                    float4 PSMain() : SV_Target { return pattern.Load(int3(0, 0, 0)); }
                    """, []) { Path = "Assets/Layer.hlsl" },
                new(Guid.NewGuid(), "Shader", "Broken", "float4 PSMain() : SV_Target { return ; }", []) { Path = "Assets/Broken.hlsl" }
            ],
            Resources =
            [
                new(material.Id, "Assets/Card.nvmat", JsonSerializer.Serialize(material)),
                new(style.Id, "Assets/Title.nvstyle", JsonSerializer.Serialize(style)),
                new(Guid.NewGuid(), "Assets/Common.hlsli", "float scale;")
            ],
            Sequence = new() { Tracks = [track] }
        });
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Title.otc");
        InspectorFixtures.WriteFont(Path.Combine(file.DirectoryPath, font.Path));
        var unknown = new ProjectResource(Guid.NewGuid(), "Assets/Readme.xyz");
        File.WriteAllText(Path.Combine(file.DirectoryPath, unknown.Path), "Inspector");
        var samples = new Dictionary<string, string>
        {
            ["Notes.txt"] = "Inspector 文本",
            ["Data.json"] = """{"value": true}""",
            ["Layout.xml"] = """<root id="1"/>""",
            ["Readme.md"] = "# Inspector"
        };
        var files = samples.Select(pair => new ProjectResource(Guid.NewGuid(), "Assets/" + pair.Key)).ToArray();
        foreach (var sample in files)
        {
            File.WriteAllText(Path.Combine(file.DirectoryPath, sample.Path), samples[sample.Name]);
        }
        var missing = new ProjectResource(Guid.NewGuid(), "Assets/Missing.ttf") { Missing = true };
        return file with { Document = file.Document with { Resources = [.. file.Document.Resources, font, unknown, .. files, missing] } };
    }
}
