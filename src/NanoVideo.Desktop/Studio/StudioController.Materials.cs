using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectMaterial(ProjectResource resource)
    {
        var asset = ReadMaterial(resource);
        void Save(MaterialAsset next)
        {
            if (dragDocument is not null)
            {
                return;
            }
            SaveInspectorResource(resource, JsonSerializer.Serialize(next, resourceJson));
            if (Document.Resources.FirstOrDefault(r => r.Id == asset.Id) is { } updated && updated != resource)
            {
                InspectMaterial(updated);
            }
        }
        properties.Children.Clear();
        Window.ShowPanel(WorkbenchPanel.Properties);
        Section("Effect", resource.Name, ResourceButton("ProjectApply", "Apply", asset.Id));
        var shaders = Document.Scripts.Where(s => s.Kind == "Shader" && !s.Missing).ToArray();
        var names = shaders.Select(s => s.Path ?? s.Label).ToArray();
        SelectOption(properties, "Shader", names, Array.FindIndex(shaders, s => s.Id == asset.ShaderId),
            index => Save(asset with { ShaderId = shaders[index].Id }));
        if (shaders.Length == 0)
        {
            properties.Children.Add(Button(UiLanguage.Resource("ProjectShader"),
                () => _ = RunAsync(() => CreateScriptAsync("Shader", assets.Model.CurrentFolder))));
        }
        string[] textureNames = [];
        try
        {
            using var program = LoadMaterial(asset);
            textureNames = program.Properties.Where(p => p.Type == "Texture2D" && p.Widget is not ("curve" or "gradient" or "hide"))
                .Select(p => p.Name).ToArray();
            properties.Children.Add(PreviewImage((canvas, size) =>
            {
                using var source = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
                source.Canvas.Clear(new SKColor(27, 29, 35));
                using var paint = new SKPaint { Color = new(75, 191, 182), IsAntialias = true };
                source.Canvas.DrawCircle(192, 90, 66, paint);
                paint.Color = new(221, 151, 85);
                source.Canvas.DrawRoundRect(245, 47, 86, 86, 12, 12, paint);
                using var input = source.Snapshot();
                Dictionary<string, SKImage> textures = [];
                try
                {
                    foreach (var (key, id) in asset.Textures)
                    {
                        if (File is { } file && Document.Assets.FirstOrDefault(a => a.Id == id && a.Kind == AssetKind.Image) is { } item &&
                            SKImage.FromEncodedData(AssetCatalog.Resolve(file, item)) is { } texture)
                        {
                            textures[key] = texture;
                        }
                    }
                    program.Draw(canvas, size, new(0, Document.FrameRate), input, input, new Dictionary<string, float[]>(), textures, .5f);
                }
                finally
                {
                    foreach (var image in textures.Values)
                    {
                        image.Dispose();
                    }
                }
            }));
            MaterialFields(asset, program, properties, Save);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException or IOException)
        {
            properties.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
        }
        Section("Layers", "Pass", Button(UiLanguage.Resource("MaterialAddPass"), () =>
            Save(asset with { Passes = [.. asset.Passes, new(Guid.Empty)] })));
        for (var i = 0; i < asset.Passes.Length; i++)
        {
            var index = i;
            var stage = asset.Passes[i];
            void Stage(MaterialPass changed)
            {
                var passes = asset.Passes.ToArray();
                passes[index] = changed;
                Save(asset with { Passes = passes });
            }
            Section("Shader", UiLanguage.Resource("MaterialStage", index + 1), WorkbenchIcon.Button("Trash", "Delete", () =>
                Save(asset with
                {
                    Passes = asset.Passes.Where((_, n) => n != index).Select(p => p with
                    {
                        Inputs = p.Inputs.Where(pair => pair.Value != index)
                            .ToDictionary(pair => pair.Key, pair => pair.Value > index ? pair.Value - 1 : pair.Value)
                    }).ToArray()
                })));
            SequenceFlag(UiLanguage.Resource("SequenceEnable"), stage.Enabled, enabled => Stage(stage with { Enabled = enabled }));
            SelectOption(properties, "Shader", [UiLanguage.Get("Automatic"), .. names],
                Array.FindIndex(shaders, s => s.Id == stage.ShaderId) + 1,
                n => Stage(stage with { ShaderId = n == 0 ? Guid.Empty : shaders[n - 1].Id }));
            SequenceNumber(UiLanguage.Resource("ChannelScale"), stage.Scale, v => Stage(stage with { Scale = v > 0 ? v : 1 }));
            var available = Enumerable.Range(0, index).Where(n => asset.IsEnabled(asset.Passes[n])).ToArray();
            string[] sources = [UiLanguage.Get("Automatic"), UiLanguage.Get("MaterialOriginal"),
                .. available.Select(n => UiLanguage.Format("MaterialStage", n + 1))];
            foreach (var name in new[] { "inputLayer", "inputLayerB" }.Concat(textureNames).Concat(stage.Inputs.Keys).Distinct())
            {
                var title = name switch
                {
                    "inputLayer" => UiLanguage.Get("MaterialLayer"),
                    "inputLayerB" => UiLanguage.Get("MaterialSecond"),
                    _ => name
                };
                var current = !stage.Inputs.TryGetValue(name, out var previous) ? 0 :
                    previous == -1 ? 1 : Array.IndexOf(available, previous) is var n && n >= 0 ? n + 2 : -1;
                SelectOption(properties, title, sources, current, choice =>
                {
                    var inputs = new Dictionary<string, int>(stage.Inputs);
                    if (choice == 0)
                    {
                        inputs.Remove(name);
                    }
                    else
                    {
                        inputs[name] = choice == 1 ? -1 : available[choice - 2];
                    }
                    Stage(stage with { Inputs = inputs });
                });
            }
            var advanced = new StackPanel { Spacing = 5 };
            properties.Children.Add(new Expander
            {
                Header = UiLanguage.Get("MaterialAdvanced"), Content = advanced, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
            });
            SequenceText("VS", stage.VertexEntry ?? "", v => Stage(stage with { VertexEntry = v.Length > 0 ? v : null }), panel: advanced);
            SequenceText("PS", stage.PixelEntry, v => Stage(stage with { PixelEntry = v }), panel: advanced);
            SequenceText("CS", stage.ComputeEntry ?? "", v => Stage(stage with { ComputeEntry = v.Length > 0 ? v : null }), panel: advanced);
            SequenceText("Keyword", stage.EnabledBy ?? "", v => Stage(stage with { EnabledBy = v }), panel: advanced);
        }
        Section("Effect", UiLanguage.Resource("MaterialSettings"));
        SequenceText("Keywords", string.Join(" ", asset.Keywords), value => Save(asset with { Keywords = value.Split(' ', StringSplitOptions.RemoveEmptyEntries) }));
        SequenceNumber(UiLanguage.Resource("ChannelOpacity"), asset.Opacity, v => Save(asset with { Opacity = Math.Clamp(v, 0, 1) }));
        SelectOption(properties, UiLanguage.Resource("MaterialBlend"), Enum.GetNames<BlendMode>(), (int)asset.Blend,
            i => Save(asset with { Blend = (BlendMode)i }));
        SequenceText("Render Queue", asset.RenderQueue?.ToString() ?? "", v => Save(asset with { RenderQueue = v == "" ? null : int.Parse(v) }));
    }

    private void InspectMaterialInstance(Track track, Clip? clip, EffectInstance effect, MaterialInstance material)
    {
        void Update(Func<EffectInstance, EffectInstance> edit) =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, edit));
        SequenceFlag(UiLanguage.Resource("SequenceEnable"), effect.Enabled, v => Update(e => e with { Enabled = v }), effects);
        SequenceNumber(UiLanguage.Resource("SequenceLocal"), effect.Start, v => Update(e => e with { Start = v }), panel: effects);
        SequenceNumber(UiLanguage.Resource("SequenceDuration"), effect.Duration ?? (clip?.Duration ?? SequenceEditor.End) - effect.Start,
            v => Update(e => e with { Duration = v }), panel: effects);
        if (effect.Duration.HasValue)
        {
            effects.Children.Add(Button(UiLanguage.Resource("SequenceExtend"), () => Update(e => e with { Duration = null })));
        }
        var row = new WrapPanel();
        row.Children.Add(ResourceButton("ProjectMaterial", "Open", material.MaterialId));
        row.Children.Add(Button(UiLanguage.Resource("BlackboardReset"), () => Update(e => e with
        {
            Material = new(material.MaterialId), Parameters = [], VectorParameters = [], Curves = []
        })));
        row.Children.Add(Button(UiLanguage.Resource("SequenceDuplicate"), () =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffects(s, clip?.Id ?? track.Id,
                list => [.. list, effect with { Id = Guid.NewGuid() }]))));
        effects.Children.Add(row);
        if (Document.Resources.FirstOrDefault(r => !r.Missing && r.Id == material.MaterialId) is not { } item)
        {
            effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceMissing")));
            return;
        }
        try
        {
            var asset = ReadMaterial(item);
            using var program = LoadMaterial(asset);
            var values = new Dictionary<string, float[]>(asset.Values);
            var textures = new Dictionary<string, Guid>(asset.Textures);
            foreach (var pair in material.Values)
            {
                values[pair.Key] = pair.Value;
            }
            foreach (var pair in material.Textures)
            {
                textures[pair.Key] = pair.Value;
            }
            MaterialFields(asset with { Values = values, Textures = textures }, program, effects, next =>
            {
                var instance = material with { Values = new(material.Values), Textures = new(material.Textures) };
                foreach (var pair in next.Values.Where(p => !values.ContainsKey(p.Key) || p.Value != values[p.Key]))
                {
                    instance.Values[pair.Key] = pair.Value;
                }
                foreach (var pair in next.Textures.Where(p => textures.GetValueOrDefault(p.Key) != p.Value))
                {
                    instance.Textures[pair.Key] = pair.Value;
                }
                foreach (var key in textures.Keys.Except(next.Textures.Keys))
                {
                    instance.Textures.Remove(key);
                }
                Update(e => e with { Material = instance });
            }, new(track, 0, 0, false, clip, effect));
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            effects.Children.Add(new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap });
        }
    }

    private void EditTable(MaterialAsset asset, Panel panel, Action<MaterialAsset> save, ShaderProperty property)
    {
        var name = property.Name;
        if (property.Widget == "gradient")
        {
            var colors = asset.Gradients.GetValueOrDefault(name) ?? [0xFF000000, 0xFFFFFFFF];
            void Save(uint[] changed) => save(asset with { Gradients = new(asset.Gradients) { [name] = changed } });
            Section("Effect", property.Title, Button("+", () => Save([.. colors, 0xFFFFFFFF])), panel);
            for (var i = 0; i < colors.Length; i++)
            {
                var index = i;
                var input = InspectorRow.ColorValue($"#{colors[index]:X8}");
                var field = SequenceText($"{100d * i / (colors.Length - 1):0.#}%", input.Text!, v =>
                {
                    var updated = colors.ToArray();
                    updated[index] = Color.Parse(v).ToUInt32();
                    Save(updated);
                }, input: input, panel: panel);
                if (colors.Length > 2)
                {
                    var drop = WorkbenchIcon.Button("Trash", "Delete", () => Save(colors.Where((_, n) => n != index).ToArray()));
                    Grid.SetColumn(drop, 2);
                    field.Children.Add(drop);
                }
            }
            return;
        }
        var keys = asset.Curves.GetValueOrDefault(name) ?? [new Keyframe(0, 0), new Keyframe(1, 1)];
        void SetCurve(Keyframe[] next)
        {
            if (next.Select(k => k.Time).Distinct().Count() == next.Length)
            {
                save(asset with { Curves = new(asset.Curves) { [name] = next.OrderBy(k => k.Time).ToArray() } });
            }
        }
        Section("Effect", property.Title, Button("+", () =>
        {
            if (keys.Length < 2)
            {
                SetCurve([new(0, 0), new(1, 1)]);
                return;
            }
            var curve = new AnimationCurve(name, keys);
            var pair = keys.Zip(keys.Skip(1)).MaxBy(k => k.Second.Time - k.First.Time);
            var time = (pair.First.Time + pair.Second.Time) / 2;
            SetCurve([.. keys, new(time, curve.Evaluate(time))]);
        }), panel);
        for (var i = 0; i < keys.Length; i++)
        {
            var index = i;
            var field = SequenceVector($"#{i + 1}", new(keys[i].Time, keys[i].Value), value =>
            {
                var next = keys.ToArray();
                next[index] = next[index] with { Time = Math.Clamp(value.X, 0, 1), Value = Math.Clamp(value.Y, 0, 1) };
                SetCurve(next);
            }, name, panel: panel);
            if (keys.Length > 2)
            {
                var drop = WorkbenchIcon.Button("Trash", "Delete", () => SetCurve(keys.Where((_, n) => n != index).ToArray()));
                Grid.SetColumn(drop, 2);
                field.Children.Add(drop);
            }
        }
    }

    private void MaterialFields(MaterialAsset asset, MaterialProgram program, Panel panel, Action<MaterialAsset> save, TimelineRow? row = null)
    {
        foreach (var group in program.Properties.Where(p => p.Widget != "hide").GroupBy(p => p.Group))
        {
            if (group.Key.Length != 0)
            {
                Section("Effect", group.Key, panel: panel);
            }
            foreach (var property in group)
            {
                var name = property.Name;
                var title = property.Title;
                if (property.Type == "Texture2D" && property.Widget is "gradient" or "curve" && row is null)
                {
                    EditTable(asset, panel, save, property);
                    continue;
                }
                if (property.Type == "Texture2D")
                {
                    var items = Document.Assets.Where(a => a.Kind is AssetKind.Image or AssetKind.Video).ToArray();
                    SelectOption(panel, title, [UiLanguage.Get("SequenceUnbound"), .. items.Select(a => a.Name)],
                        Array.FindIndex(items, a => a.Id == asset.Textures.GetValueOrDefault(name)) + 1, n =>
                        {
                            var textures = new Dictionary<string, Guid>(asset.Textures);
                            if (n == 0)
                            {
                                textures.Remove(name);
                            }
                            else
                            {
                                textures[name] = items[n - 1].Id;
                            }
                            save(asset with { Textures = textures });
                        });
                    continue;
                }
                if (property.Type == "SamplerState")
                {
                    if (row is null)
                    {
                        string[] modes = ["Linear Clamp", "Linear Repeat", "Linear Mirror", "Point Clamp", "Point Repeat", "Point Mirror"];
                        SelectOption(panel, title, modes, Array.IndexOf(modes, asset.Samplers.GetValueOrDefault(name, modes[0])),
                            i => save(asset with { Samplers = new(asset.Samplers) { [name] = modes[i] } }));
                    }
                    continue;
                }
                var data = asset.Values.GetValueOrDefault(name, property.Defaults);
                void Write(params float[] values) => save(asset with { Values = new(asset.Values) { [name] = values } });
                if (data.Length == 2)
                {
                    var value = new Vector2(data[0], data[1]);
                    if (row is not null)
                    {
                        InspectChannel(row with { Property = name, DefaultVector = value }, title, panel);
                    }
                    else
                    {
                        SequenceVector(title, value, v => Write((float)v.X, (float)v.Y), name, panel: panel);
                    }
                }
                else if (data.Length == 1)
                {
                    if (property.Widget == "enum" && property.Options.Length > 0)
                    {
                        SelectOption(panel, title, property.Options, (int)data[0], n => Write(n));
                    }
                    else if (property.Widget is "toggle" or "bool")
                    {
                        SequenceFlag(title, data[0] != 0, v => Write(v ? 1 : 0), panel);
                    }
                    else if (row is not null)
                    {
                        InspectChannel(row with { Property = name, DefaultValue = data[0] }, title, panel);
                    }
                    else
                    {
                        SequenceNumber(title, data[0], v =>
                        {
                            var value = Math.Clamp((float)v, property.Minimum ?? float.MinValue, property.Maximum ?? float.MaxValue);
                            Write(property.Type is "uint" or "int" ? MathF.Round(value) : value);
                        }, panel: panel);
                    }
                }
                else if (name.EndsWith("_ST", StringComparison.Ordinal) && data.Length == 4)
                {
                    SequenceVector(title + " · " + UiLanguage.Get("MaterialTiling"), new(data[0], data[1]),
                        v => Write((float)v.X, (float)v.Y, data[2], data[3]), name, panel: panel);
                    SequenceVector(title + " · " + UiLanguage.Get("MaterialOffset"), new(data[2], data[3]),
                        v => Write(data[0], data[1], (float)v.X, (float)v.Y), name, panel: panel);
                }
                else if (property.Widget == "color" && data.Length == 4)
                {
                    byte Channel(int index) => (byte)Math.Clamp(Math.Round(data[index] * 255), 0, 255);
                    var field = InspectorRow.ColorValue($"#{Channel(3):X2}{Channel(0):X2}{Channel(1):X2}{Channel(2):X2}");
                    SequenceText(title, field.Text!, v =>
                    {
                        var color = Color.Parse(v);
                        Write(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
                    }, input: field, panel: panel);
                }
                else
                {
                    for (var i = 0; i < data.Length; i++)
                    {
                        var index = i;
                        SequenceNumber($"{title} [{index}]", data[i], v =>
                        {
                            var copy = data.ToArray();
                            copy[index] = (float)v;
                            Write(copy);
                        }, panel: panel);
                    }
                }
            }
        }
    }
}
