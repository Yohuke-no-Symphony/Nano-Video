using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialInspectorTests
{
    [AvaloniaFact]
    public void SharedPreviewSurvivesReparentingAndReleasesDetachedBitmaps()
    {
        var view = StudioController.PreviewImage((canvas, _) => canvas.Clear(SkiaSharp.SKColors.Cyan));
        var window = new Avalonia.Controls.Window { Content = view };
        try
        {
            window.Show();
            var first = view.Source;
            Assert.Equal(480, first!.Size.Width);
            window.Content = null;
            window.UpdateLayout();
            Assert.Null(view.Source);
            window.Content = view;
            window.UpdateLayout();
            Assert.NotSame(first, view.Source);
            Assert.Equal(180, view.Source!.Size.Height);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void DuplicateRemapsOnlySelfReferencesAndKeepsManualDataIndependent()
    {
        var original = Guid.NewGuid();
        var outside = Guid.NewGuid();
        var effect = new EffectInstance(original, Guid.Empty)
        {
            Material = new(Guid.NewGuid()) { Values = new() { ["tint"] = [.6f, .2f, .8f, 1] } },
            Parameters = new() { ["intensity"] = .7 },
            Drivers = new()
            {
                ["amount"] =
                [
                    new(Guid.NewGuid(), DriverOperation.Add) { Source = new(original, "intensity") },
                    new(Guid.NewGuid(), DriverOperation.Multiply) { Source = new(outside, "Volume") }
                ]
            }
        };
        var copy = MaterialEdits.Duplicate(effect);
        Assert.NotEqual(effect.Id, copy.Id);
        Assert.Equal(new PropertyReference(copy.Id, "intensity"), copy.Drivers["amount"][0].Source);
        Assert.Equal(new PropertyReference(outside, "Volume"), copy.Drivers["amount"][1].Source);
        Assert.NotEqual(effect.Drivers["amount"][0].Id, copy.Drivers["amount"][0].Id);
        copy.Parameters["intensity"] = .1;
        copy.Material!.Values["tint"][0] = .3f;
        Assert.Equal(.7, effect.Parameters["intensity"]);
        Assert.Equal(.6f, effect.Material.Values["tint"][0]);
        Assert.Same(copy.Drivers, MaterialEdits.FollowShared(copy).Drivers);
    }

    [Fact]
    public void TextureSamplerAndTablesResetIndividuallyWithoutMutatingSharedData()
    {
        var texture = Guid.NewGuid();
        var shared = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Textures = new() { ["noise"] = texture },
            Gradients = new() { ["palette"] = [0xFF00FF00, 0xFFFF0000] },
            Curves = new() { ["ramp"] = [new(0, 1), new(1, 0)] },
            Samplers = new() { ["sampling"] = "Point Repeat" },
            RenderQueue = 412
        };
        ShaderProperty[] fields =
        [
            new("noise", "Texture2D", "Noise", "", "texture", [], null, null),
            new("palette", "Texture2D", "Palette", "", "gradient", [], null, null),
            new("ramp", "Texture2D", "Ramp", "", "curve", [], null, null),
            new("sampling", "SamplerState", "Sampling", "", "", [], null, null)
        ];
        foreach (var field in fields)
        {
            var updated = MaterialEdits.RestoreDefault(shared, field);
            Assert.True(MaterialEdits.HasValue(shared, field));
            Assert.False(MaterialEdits.HasValue(updated, field));
            Assert.All(fields.Except([field]), other => Assert.True(MaterialEdits.HasValue(updated, other)));
            Assert.Equal(412, updated.RenderQueue);
        }
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(shared.Id) { Values = new() { ["color"] = [1, 1, 1, 1] } },
            Parameters = new() { ["gain"] = .3 },
            Curves = [new("gain", [new(0, .1)])]
        };
        var replacement = Guid.NewGuid();
        var custom = MaterialEdits.Override(effect, fields[0], shared with { Textures = new() { ["noise"] = replacement } });
        Assert.Equal(replacement, MaterialEdits.Resolve(shared, custom).Textures["noise"]);
        var inherited = MaterialEdits.FollowShared(custom, "noise");
        Assert.Equal(texture, MaterialEdits.Resolve(shared, inherited).Textures["noise"]);
        Assert.True(MaterialEdits.HasOverride(inherited, "color"));
        var reset = MaterialEdits.FollowShared(custom);
        Assert.False(MaterialEdits.HasOverride(reset));
        Assert.Same(effect.Curves, reset.Curves);
        Assert.Empty(effect.Material.Textures);
    }

    [AvaloniaFact]
    public async Task MirrorShowsTheEvaluatedMaterialOnceAndReattachesToTheLatestFrame()
    {
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(material.Id),
            Curves = [new("gain", [new(0, .25), new(1, .75)])]
        };
        var clip = new Clip(Guid.NewGuid(), "Red", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFFFF0000 }, Effects = [effect]
        };
        var document = new ProjectDocument("Mirror", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] },
            Scripts = [new(material.ShaderId, "Shader", "Gain", """
                Texture2D<float4> inputLayer;
                float gain;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    float4 rgba = inputLayer.Load(int3(pos.xy, 0));
                    return float4(rgba.rgb * gain, rgba.a);
                }
                """, []) { Path = "Assets/Gain.hlsl" }],
            Resources = [new(material.Id, "Assets/Gain.nvmat", JsonSerializer.Serialize(material))]
        };
        var token = TestContext.Current.CancellationToken;
        using var pipeline = await FramePipeline.LoadAsync(new(Path.GetFullPath("Mirror.nvproj"), document), token, trusted: true);
        var source = new SkiaFrameView();
        var mirror = new MaterialCompositionView(source, new() { EmptyPreview = "" });
        var window = new Window { Width = 180, Height = 112, Content = mirror };
        try
        {
            await Present(0);
            window.Show();
            Assert.InRange((int)Center().Red, 63, 65);
            await Present(15);
            Assert.InRange((int)Center().Red, 127, 129);
            window.Content = null;
            using var detached = window.CaptureRenderedFrame();
            await Present(30);
            window.Content = mirror;
            Assert.InRange((int)Center().Red, 190, 192);
        }
        finally
        {
            window.Close();
        }

        async Task Present(long index)
        {
            var draw = await pipeline.EvaluateAsync(new(index, document.FrameRate), token);
            source.Present(pipeline.Size, (canvas, _) => draw(canvas));
        }

        SKColor Center()
        {
            using var capture = window.CaptureRenderedFrame();
            using var memory = new MemoryStream();
            capture!.Save(memory, PngBitmapEncoderOptions.Default);
            using var pixels = SKBitmap.Decode(memory.ToArray());
            return pixels.GetPixel(pixels.Width / 2, pixels.Height / 2);
        }
    }

    [AvaloniaFact]
    public async Task InstanceAndSharedResetsPreserveAnimationAndOtherSettings()
    {
        var root = Directory.CreateTempSubdirectory("nv-material-inspector-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader)
        {
            Values = new() { ["amount"] = [.65f], ["offset"] = [.2f, .4f] },
            Passes = [new(shader), new(shader) { Inputs = new() { ["inputLayer"] = 0 } }]
        };
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Material") with
        {
            Scripts = [new(shader, "Shader", "Grade", """
                // @range "Amount" min=0 max=1 default=0.5
                float amount;
                float2 offset;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    return float4(amount, offset, 1.0);
                }
                """, []) { Path = "Assets/Grade.hlsl" }],
            Resources = [new(material.Id, "Assets/Grade.nvmat", JsonSerializer.Serialize(material))]
        });
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var panel = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(panel.DataContext).Editor;
            var effects = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var properties = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            editor.InsertLayer(ClipKind.Text);
            await studio.ResourceCommandAsync("Apply", material.Id);
            var effectId = editor.Selection.EffectId!.Value;
            editor.Commit(sequence => TimelineProperties.ChangeEffect(sequence, effectId, effect => effect with
            {
                Parameters = new() { ["amount"] = .8 },
                VectorParameters = new() { ["offset"] = new(2, 3) },
                Curves = [new("amount", [new(0, 0), new(1, 1)])],
                Material = new(material.Id) { Values = new() { ["amount"] = [.2f] } }
            }));
            EffectInstance Instance() => ProjectReferences.Effects(studio.Document.Sequence).Single(e => e.Id == effectId);
            MaterialAsset Shared() => JsonSerializer.Deserialize<MaterialAsset>(
                studio.Document.Resources.Single(item => item.Id == material.Id).Source)!;
            Button Reset(Control owner, string key)
            {
                using var frame = window.CaptureRenderedFrame();
                return owner.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MaterialReset" && Equals(b.Tag, key));
            }

            window.ShowPanel(WorkbenchPanel.Properties);
            var original = Instance();
            Reset(effects, "amount").Command!.Execute(null);
            Assert.DoesNotContain("amount", Instance().Parameters.Keys);
            Assert.DoesNotContain("amount", Instance().Material!.Values.Keys);
            Assert.Equal(new Vector2(2, 3), Instance().VectorParameters["offset"]);
            Assert.Same(original.Curves, Instance().Curves);
            Assert.False(Reset(effects, "amount").IsEnabled);
            var preview = window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties).Preview;
            Assert.Contains(preview.GetVisualDescendants().OfType<Control>(), c => c.Name == "MaterialComposition");
            var animated = Assert.Single(effects.GetVisualDescendants().OfType<Button>(),
                b => b.Content is WorkbenchIcon { Kind: "Keyframe" } && b.Classes.Contains("primary"));
            Assert.Contains(UiLanguage.Get("MaterialAnimated"), Assert.IsType<string>(ToolTip.GetTip(animated)));
            Reset(effects, "offset").Command!.Execute(null);
            Assert.Empty(Instance().VectorParameters);
            Assert.Equal(.65f, Shared().Values["amount"][0]);

            await studio.ResourceCommandAsync("Open", material.Id);
            var reset = Reset(properties, "amount");
            Assert.Contains(properties.GetVisualDescendants().OfType<TextBox>(), b => b.Text == .65.ToString("R"));
            reset.Command!.Execute(null);
            Assert.DoesNotContain("amount", Shared().Values.Keys);
            Assert.Equal([.2f, .4f], Shared().Values["offset"]);
            Assert.Null(Shared().RenderQueue);
            Assert.Equal(2, Shared().Passes.Length);
            Assert.Equal(0, Shared().Passes[1].Inputs["inputLayer"]);
            Assert.Same(original.Curves, Instance().Curves);

            CheckBox Pass(int index)
            {
                using var frame = window.CaptureRenderedFrame();
                return properties.GetVisualDescendants().OfType<CheckBox>()
                    .Single(b => b.Name == "MaterialPassEnabled" && Equals(b.Tag, index));
            }
            void Toggle(int index)
            {
                var field = Pass(index);
                Assert.True(field.IsEnabled);
                field.IsChecked = !field.IsChecked;
                field.RaiseEvent(new(Button.ClickEvent));
            }
            Assert.False(Pass(0).IsEnabled);
            Toggle(1);
            Assert.False(Shared().Passes[1].Enabled);
            Toggle(0);
            Assert.False(Pass(1).IsEnabled);
            Toggle(0);
            Toggle(1);
            Assert.All(Shared().Passes, stage => Assert.True(stage.Enabled));
            Assert.Equal(0, Shared().Passes[1].Inputs["inputLayer"]);

            void Queue(string number)
            {
                using var frame = window.CaptureRenderedFrame();
                var queue = properties.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "MaterialQueue");
                Assert.Equal(UiLanguage.Get("QueueTrack"), queue.PlaceholderText);
                Assert.True(queue.Focus());
                queue.Text = number;
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            }
            Queue("625");
            Assert.Equal(625, Shared().RenderQueue);
            Assert.All(studio.Document.Sequence.Tracks.SelectMany(track => track.Clips), clip => Assert.Null(clip.QueueSourceId));
            Queue("");
            Assert.Null(Shared().RenderQueue);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }
}
