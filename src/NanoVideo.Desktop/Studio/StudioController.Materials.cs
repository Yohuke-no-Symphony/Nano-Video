using System.Globalization;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectMaterial(ProjectResource resource) => InspectSharedResource(resource);

    private void BuildMaterial(ProjectResource resource, InspectorHeader header)
    {
        var asset = ReadMaterial(resource);
        void Save(MaterialAsset next)
        {
            if (dragDocument is not null)
            {
                return;
            }
            SaveInspectorResource(resource, JsonSerializer.Serialize(next, resourceJson));
        }
        properties.Children.Clear();
        var row = assets.Model.Find(asset.Id);
        properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("ProjectReferenceCount", row?.References ?? 0)));
        var shaders = Document.Scripts.Where(s => s.Kind == "Shader" && !s.Missing).ToArray();
        var names = shaders.Select(s => s.Path ?? s.Label).ToArray();
        var graphs = Document.Graphs.Where(g => g.Kind == GraphKind.Shader && g.HasTimelineOutput && asset.Passes.Length == 0).ToArray();
        var sourceGraph = graphs.FirstOrDefault(g => g.Id == asset.ShaderId);
        var path = File?.Path;
        void AddMaterialAction(string icon, string key, Action action)
        {
            header.AddMenu(icon, key, () =>
            {
                if (closing || Operations.IsEditingRestricted || dragDocument is not null ||
                    File?.Path != path || !Document.Resources.Contains(resource))
                {
                    return;
                }
                action();
            });
        }

        if (sourceGraph is not null)
        {
            AddMaterialAction("Graph", "OpenGraph", () =>
            {
                if (Definition(sourceGraph.Id)?.Kind == GraphKind.Shader)
                {
                    OpenGraphFile(sourceGraph.Id);
                }
            });
        }
        else if (row is { ReadOnly: false, Missing: false, ParentId: { } folder })
        {
            if (shaders.Length == 0 && graphs.Length == 0)
            {
                // A pinned material still owns its folder when another asset is selected.
                AddMaterialAction("Shader", "ProjectShader", () => _ = RunAsync(() => CreateScriptAsync("Shader", folder)));
            }
            AddMaterialAction("Plus", "MaterialAddPass", () => Save(asset with { Passes = [.. asset.Passes, new(Guid.Empty)] }));
        }

        var mainShader = DescribeReference(Document, asset.Id, nameof(MaterialAsset.ShaderId));
        properties.Children.Add(new InspectorRow("Shader", ReferencePicker(mainShader,
            [.. shaders.Select((shader, i) => ((Guid?)shader.Id, names[i])),
                .. graphs.Select(g => ((Guid?)g.Id, g.Name))], asset.ShaderId, "MaterialShader")));
        IReadOnlyList<string>[]? passSlots = null;
        HashSet<string> hidden = [];
        try
        {
            using var program = LoadMaterial(asset);
            passSlots = Enumerable.Range(0, asset.Passes.Length).Select(program.InputSlots).ToArray();
            hidden = program.Properties.Where(p => p.Widget == "hide").Select(p => p.Name).ToHashSet();
            if (ProjectReferences.Effects(Document.Sequence).Any(e => e.Material?.MaterialId == asset.Id))
            {
                properties.Children.Add(new MaterialCompositionView(preview, transport));
            }
            else
            {
                ShowMaterialSample(resource);
            }
            MaterialFields(asset, program, properties, (_, next) => Save(next), property => Save(MaterialEdits.RestoreDefault(asset, property)),
                (setting, target) => Save(setting.Change(asset, target)));
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException or IOException)
        {
            properties.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
        }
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
            PassSwitch(asset, index, enabled => Stage(stage with { Enabled = enabled }));
            var shaderField = new AssetReferenceField(asset.Id, $"PassShader.{index}", ["Shader"], stage.ShaderId, true);
            properties.Children.Add(new InspectorRow("Shader", ReferencePicker(shaderField,
                [(null, UiLanguage.Get("MaterialAutomatic")), .. shaders.Select((shader, n) => ((Guid?)shader.Id, names[n]))],
                stage.ShaderId == Guid.Empty ? null : stage.ShaderId, "MaterialPassShader")));
            SequenceNumber(UiLanguage.Resource("ChannelScale"), stage.Scale, v => Stage(stage with { Scale = v > 0 ? v : 1 }));
            var available = Enumerable.Range(0, index).Where(n => asset.IsEnabled(asset.Passes[n])).ToArray();
            string[] sources = [UiLanguage.Get("MaterialAutomatic"), UiLanguage.Get("MaterialOriginal"),
                .. available.Select(n => UiLanguage.Format("MaterialStage", n + 1))];
            var slots = passSlots?[index] ?? stage.Inputs.Keys.ToArray();
            foreach (var name in slots.Where(name => !hidden.Contains(name)))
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
            if (asset.IsEnabled(stage))
            {
                foreach (var name in stage.Inputs.Keys.Except(slots))
                {
                    var clear = WorkbenchIcon.Button("Trash", "Delete", () =>
                    {
                        var inputs = new Dictionary<string, int>(stage.Inputs);
                        inputs.Remove(name);
                        Stage(stage with { Inputs = inputs });
                    });
                    clear.Name = "MaterialPassRemoveInput";
                    clear.Tag = name;
                    properties.Children.Add(new InspectorRow(name, Row(
                        InspectorRow.Description(UiLanguage.Resource("MaterialUnmatchedTitle")), clear)));
                }
            }
            var advanced = new StackPanel { Spacing = 5 };
            properties.Children.Add(new InspectorSection(UiLanguage.Resource("MaterialAdvanced"), advanced));
            SequenceText("VS", stage.VertexEntry ?? "", v => Stage(stage with { VertexEntry = v.Length > 0 ? v : null }), panel: advanced);
            SequenceText("PS", stage.PixelEntry, v => Stage(stage with { PixelEntry = v }), panel: advanced);
            SequenceText("CS", stage.ComputeEntry ?? "", v => Stage(stage with { ComputeEntry = v.Length > 0 ? v : null }), panel: advanced);
            SequenceText("Keyword", stage.EnabledBy ?? "", v => Stage(stage with { EnabledBy = v }), panel: advanced);
            if (!string.IsNullOrWhiteSpace(stage.VertexEntry))
            {
                SequenceNumber(UiLanguage.Resource("ShaderMeshColumns"), stage.MeshColumns,
                    v => Stage(stage with { MeshColumns = checked((int)Math.Max(0, v)) }), panel: advanced);
                SequenceNumber(UiLanguage.Resource("ShaderMeshRows"), stage.MeshRows,
                    v => Stage(stage with { MeshRows = checked((int)Math.Max(0, v)) }), panel: advanced);
            }
            if (!string.IsNullOrWhiteSpace(stage.ComputeEntry))
            {
                SequenceNumber(UiLanguage.Resource("PortCount"), stage.ElementCount,
                    v => Stage(stage with { ElementCount = checked((int)Math.Max(0, v)) }), panel: advanced);
            }
        }
        Section("Effect", UiLanguage.Resource("MaterialSettings"));
        SequenceText("Keywords", string.Join(" ", asset.Keywords), value => Save(asset with { Keywords = value.Split(' ', StringSplitOptions.RemoveEmptyEntries) }));
        SequenceNumber(UiLanguage.Resource("ChannelOpacity"), asset.Opacity, v => Save(asset with { Opacity = Math.Clamp(v, 0, 1) }));
        SelectOption(properties, UiLanguage.Resource("MaterialBlend"), Enum.GetNames<BlendMode>(), (int)asset.Blend,
            i => Save(asset with { Blend = (BlendMode)i }));
        var queue = new TextBox { Name = "MaterialQueue", Text = asset.RenderQueue?.ToString() ?? "" };
        UiLanguage.Bind(queue, TextBox.PlaceholderTextProperty, "QueueTrack");
        SequenceText(UiLanguage.Resource("MaterialQueue"), queue.Text, v =>
            Save(asset with { RenderQueue = v == "" ? null : int.Parse(v) }), input: queue);
    }

    private void ShowMaterialSample(ProjectResource resource)
    {
        properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("MaterialSample")));
        if (!trust.Allows(Document))
        {
            properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("InspectorPreviewUntrusted")));
            return;
        }
        if (File is { } file && assets.Model.Find(resource.Id) is { } row)
        {
            properties.Children.Add(new AssetThumbnail
            {
                Name = "MaterialSample", DecodeWidth = 480, Height = 146, Stretch = Stretch.Uniform,
                DataContext = new AssetChoice(0, resource.Id, resource.Name, resource.Path, row.Icon,
                    Preview: MaterialPreview(file, resource, row, 180))
            });
        }
    }

    private static byte[] DrawMaterialSample(ProjectDocument document, MaterialProgram program,
        Dictionary<string, SKImage> textures, SKSizeI size)
    {
        using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
        surface.Canvas.Clear(new SKColor(29, 32, 38));
        using var source = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
        source.Canvas.Clear(new SKColor(27, 29, 35));
        var radius = Math.Min(size.Width, size.Height) * .405f;
        var center = new SKPoint(size.Width / 2f, size.Height / 2f);
        using var light = SKShader.CreateRadialGradient(
            new(center.X - radius * .4f, center.Y - radius * .42f), radius * 1.5f,
            [new SKColor(238, 248, 249), new SKColor(112, 177, 179), new SKColor(31, 57, 66)],
            [0f, .45f, 1f], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = light, IsAntialias = true };
        source.Canvas.DrawCircle(center, radius, paint);
        using var input = source.Snapshot();
        program.Draw(surface.Canvas, size, new(0, document.FrameRate), input, input, new Dictionary<string, float[]>(), textures, .5f);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private void PassSwitch(MaterialAsset asset, int index, Action<bool> toggle)
    {
        var stage = asset.Passes[index];
        var field = new CheckBox { Name = "MaterialPassEnabled", Tag = index, IsChecked = stage.Enabled };
        var consumer = Array.FindIndex(asset.Passes, p => asset.IsEnabled(p) && p.Inputs.ContainsValue(index));
        var source = stage.Inputs.Values.FirstOrDefault(n => n >= 0 &&
            (n >= index || !asset.IsEnabled(asset.Passes[n])), -1);
        var reason = stage.Enabled && consumer >= 0 ? UiLanguage.Resource("MaterialPassDependency", consumer + 1, index + 1) :
            !stage.Enabled && source >= 0 ? UiLanguage.Resource("MaterialPassDependency", index + 1, source + 1) : (UiLabel?)null;
        field.IsEnabled = reason is null;
        field.Click += (_, _) => toggle(field.IsChecked == true);
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceEnable"), field, reason));
        if (reason is { } message)
        {
            properties.Children.Add(InspectorRow.Description(message));
        }
    }

    private void InspectMaterialInstance(Track track, Clip? clip, EffectInstance effect, MaterialInstance material)
    {
        void Update(Func<EffectInstance, EffectInstance> edit) =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, edit));
        string[] overrides = [];
        var follow = WorkbenchIcon.Button("Refresh", "MaterialFollowAll",
            () => Update(e => overrides.Aggregate(e, (current, name) => MaterialEdits.FollowShared(current, name))));
        follow.Name = "MaterialFollowAll";
        follow.IsEnabled = false;
        UiLanguage.Bind(follow, ToolTip.TipProperty, () => $"{UiLanguage.Get("MaterialFollowAll")}\n{UiLanguage.Get("MaterialKeepKeys")}");
        var duplicate = WorkbenchIcon.Button("Copy", "MaterialDuplicate", () =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffects(s, clip?.Id ?? track.Id,
                list => [.. list, MaterialEdits.Duplicate(effect)])));
        duplicate.Name = "MaterialDuplicate";
        duplicate.IsVisible = !ComponentCatalog.Get(effect.Role).DisallowMultiple;
        var actions = Row(ResourceButton("MaterialEditShared", "Open", material.MaterialId), follow, duplicate);
        actions.Spacing = 4;
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        effects.Children.Add(actions);
        if (effect.Role is EffectRole.ContentMaterial or EffectRole.MaterialEffect)
        {
            MaterialSlot(effects, effect.Id, nameof(MaterialInstance.MaterialId), "InspectorMaterial");
        }
        else
        {
            var materialField = new AssetReferenceField(effect.Id, nameof(MaterialInstance.MaterialId), ["Material"], material.MaterialId, false)
            {
                Locked = TimelineProperties.IsLocked(Document.Sequence, track)
            };
            var choices = Document.Resources.Where(item => !item.Missing && item.Extension == ".nvmat");
            effects.Children.Add(new InspectorRow(UiLanguage.Resource("ProjectMaterial"),
                ReferencePicker(materialField, choices.Select(item => ((Guid?)item.Id, item.Name)).ToArray(),
                    material.MaterialId, "InspectorMaterial")));
        }
        effects.Children.Add(new MaterialCompositionView(preview, transport));
        SequenceNumber(UiLanguage.Resource("SequenceLocal"), effect.Start, v => Update(e => e with { Start = v }), panel: effects);
        SequenceNumber(UiLanguage.Resource("SequenceDuration"), effect.Duration ?? (clip?.Duration ?? SequenceEditor.End) - effect.Start,
            v => Update(e => e with { Duration = v }), panel: effects);
        if (Document.Resources.FirstOrDefault(r => !r.Missing && r.Id == material.MaterialId) is not { } item)
        {
            effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceMissing")));
            return;
        }
        try
        {
            var asset = ReadMaterial(item);
            using var program = LoadMaterial(asset);
            overrides = MaterialFields(asset, program, effects,
                (property, next) => Update(e => MaterialEdits.Override(e, property, next)),
                property => Update(e => MaterialEdits.FollowShared(e, property.Name)),
                (setting, target) => Update(e => setting.Change(e, target)),
                new(track, 0, 0, false, clip, effect));
            follow.IsEnabled = overrides.Length > 0;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            effects.Children.Add(new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap });
        }
    }

    private void EditTable(MaterialAsset asset, Panel panel, Action<MaterialAsset> save, ShaderProperty property,
        Grid? actions = null)
    {
        var name = property.Name;
        void AddPoint(Action append)
        {
            var button = WorkbenchIcon.Button("Plus", "MaterialTableAddPoint", append);
            button.Name = "MaterialTableAddPoint";
            button.Tag = name;
            UiLanguage.Bind(button, AutomationProperties.NameProperty,
                () => $"{property.Title} · {UiLanguage.Get("MaterialTableAddPoint")}");
            if (actions is null)
            {
                Section("Effect", property.Title, button, panel);
                return;
            }
            Grid.SetColumn(button, actions.ColumnDefinitions.Count);
            actions.ColumnDefinitions.Add(new(GridLength.Auto));
            actions.Children.Add(button);
        }
        if (property.Widget == "gradient")
        {
            var colors = asset.Gradients.GetValueOrDefault(name) ?? [0xFF000000, 0xFFFFFFFF];
            void Save(uint[] changed) => save(asset with { Gradients = new(asset.Gradients) { [name] = changed } });
            AddPoint(() => Save([.. colors, 0xFFFFFFFF]));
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
        AddPoint(() =>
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
        });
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

    private string[] MaterialFields(MaterialAsset shared, MaterialProgram program, Panel target,
        Action<ShaderProperty, MaterialAsset> commit, Action<ShaderProperty> reset,
        Action<MaterialSetting, string?> recover, TimelineRow? row = null)
    {
        var effect = row?.Effect;
        var asset = effect is null ? shared : MaterialEdits.Resolve(shared, effect, program);
        var saved = MaterialSetting.Saved(shared, effect);
        var byName = program.Properties.ToDictionary(p => p.Name);
        var editable = program.Properties.Where(p => p.Widget != "hide" && (!p.IsTextureSlot || program.UsesTexture(p.Name)))
            .ToArray();
        var stale = saved.Where(s => !byName.TryGetValue(s.Name, out var field) || !s.Matches(field)).ToArray();
        if (stale.Length != 0)
        {
            Section("Warning", UiLanguage.Resource("MaterialUnmatchedTitle"), panel: target);
            target.Children.Add(Label(UiLanguage.Resource("MaterialUnmatchedHint"), 12));
            var occupied = saved.Select(s => s.Name).ToHashSet();
            foreach (var setting in stale)
            {
                var candidates = editable.Where(p => setting.Matches(p) && !occupied.Contains(p.Name)).ToArray();
                var inUse = effect is not null && setting.Referenced(Document, effect.Id);
                target.Children.Add(new MaterialRecoveryRow(setting, candidates, inUse, name => recover(setting, name)));
            }
        }
        var reserved = stale.Select(s => s.Name).ToHashSet();
        List<string> overrides = [];
        foreach (var group in editable.GroupBy(p => p.Group))
        {
            if (group.Key.Length != 0)
            {
                Section("Effect", group.Key, panel: target);
            }
            foreach (var property in group)
            {
                var name = property.Name;
                var title = property.Title;
                // 同一名称在旧格式里只能保存一组数值。先处理旧值，再开放新字段，避免覆盖。
                var conflict = reserved.Contains(name);
                var modified = !conflict && (effect is null ? MaterialEdits.HasValue(asset, property) : MaterialEdits.HasOverride(effect, name));
                if (modified && effect is not null)
                {
                    overrides.Add(name);
                }
                var fieldRow = new MaterialParameterRow(property, effect is not null, modified, () => reset(property))
                {
                    IsEnabled = !conflict
                };
                target.Children.Add(fieldRow);
                var panel = fieldRow.Editor;
                void Save(MaterialAsset next) => commit(property, next);
                if (property.Type == "Texture2D" && property.Widget is "gradient" or "curve")
                {
                    EditTable(asset, panel, Save, property, effect is null ? null : fieldRow.Actions);
                    continue;
                }
                if (property.Type == "Texture2D")
                {
                    var items = Document.Assets.Where(a => a.Kind is AssetKind.Image or AssetKind.Video).ToArray();
                    var own = effect?.Material?.Textures ?? shared.Textures;
                    var unbound = UiLanguage.Get("SequenceUnbound");
                    var source = items.FirstOrDefault(a => a.Id == shared.Textures.GetValueOrDefault(name))?.Name ?? unbound;
                    var first = effect is null ? unbound : $"{UiLanguage.Get("MaterialFollow")} · {source}";
                    var local = own.TryGetValue(name, out var ownId);
                    Guid? current = asset.Textures.TryGetValue(name, out var value) ? value : null;
                    var reference = new AssetReferenceField(effect?.Id ?? shared.Id, "Textures." + name, ["Image", "Video"], current, true)
                    {
                        InheritedFrom = effect is null ? null : shared.Id,
                        IsOverride = effect is not null && local,
                        Locked = row is not null && TimelineProperties.IsLocked(Document.Sequence, row.Track)
                    };
                    var picker = ReferencePicker(reference, [(null, first), .. items.Select(a => ((Guid?)a.Id, a.Name))],
                        local ? ownId : null, "InspectorTexture");
                    panel.Children.Add(new InspectorRow(title, picker));
                    continue;
                }
                if (property.Type == "SamplerState")
                {
                    string[] modes = ["Linear Clamp", "Linear Repeat", "Linear Mirror", "Point Clamp", "Point Repeat", "Point Mirror"];
                    var inherited = RuntimeEffectPass.SamplerMode(shared.Samplers.GetValueOrDefault(name, name));
                    if (effect is null)
                    {
                        SelectOption(panel, title, modes, Array.IndexOf(modes, inherited),
                            i => Save(asset with { Samplers = new(asset.Samplers) { [name] = modes[i] } }));
                    }
                    else
                    {
                        var mode = effect.Material!.Samplers?.GetValueOrDefault(name) is { } selected
                            ? RuntimeEffectPass.SamplerMode(selected) : null;
                        SelectOption(panel, title, [$"{UiLanguage.Get("MaterialFollow")} · {inherited}", .. modes],
                            Array.IndexOf(modes, mode) + 1, i =>
                            {
                                var samplers = new Dictionary<string, string>(asset.Samplers);
                                if (i == 0)
                                {
                                    samplers.Remove(name);
                                }
                                else
                                {
                                    samplers[name] = modes[i - 1];
                                }
                                Save(asset with { Samplers = samplers });
                            });
                    }
                    continue;
                }
                var data = asset.Values.TryGetValue(name, out var savedValue) && property.AcceptsValue(savedValue.Length)
                    ? savedValue : property.Defaults;
                // Preserve the float's shortest round-trip form when the numeric editor widens it to double.
                double Number(int index) => double.Parse(data[index].ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                void Write(params float[] values) => Save(asset with { Values = new(asset.Values) { [name] = values } });
                void AddChannel(TimelineRow channel)
                {
                    var editors = InspectChannel(channel, title, panel);
                    if (channel.Curve?.Keys.Length > 0)
                    {
                        var button = editors.Children.OfType<Button>().Single(b => b.Content is WorkbenchIcon { Kind: "Keyframe" });
                        button.Classes.Add("primary");
                        UiLanguage.Bind(button, ToolTip.TipProperty,
                            () => $"{UiLanguage.Get("MaterialAnimated")} · {UiLanguage.Get("SequenceAddKey")}");
                        UiLanguage.Bind(button, AutomationProperties.NameProperty,
                            () => $"{title} · {UiLanguage.Get("MaterialAnimated")} · {UiLanguage.Get("SequenceAddKey")}");
                    }
                }
                if (data.Length is 2 or 3)
                {
                    var value = PropertyValue.From(data);
                    if (row is not null && !conflict)
                    {
                        AddChannel(row with { Property = name, DefaultVector = value });
                    }
                    else
                    {
                        SequenceChannels(title, value, v => Write(v.ToFloats()), name, panel: panel);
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
                    else if (row is not null && !conflict)
                    {
                        AddChannel(row with { Property = name, DefaultValue = Number(0) });
                    }
                    else
                    {
                        SequenceNumber(title, Number(0), v =>
                        {
                            var value = Math.Clamp((float)v, property.Minimum ?? float.MinValue, property.Maximum ?? float.MaxValue);
                            Write(property.Type is "uint" or "int" ? MathF.Round(value) : value);
                        }, panel: panel);
                    }
                }
                else if (name.EndsWith("_ST", StringComparison.Ordinal) && data.Length == 4)
                {
                    SequenceVector(title + " · " + UiLanguage.Get("MaterialTiling"), new(Number(0), Number(1)),
                        v => Write((float)v.X, (float)v.Y, data[2], data[3]), name, panel: panel);
                    SequenceVector(title + " · " + UiLanguage.Get("MaterialOffset"), new(Number(2), Number(3)),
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
                        SequenceNumber($"{title} [{index}]", Number(i), v =>
                        {
                            var copy = data.ToArray();
                            copy[index] = (float)v;
                            Write(copy);
                        }, panel: panel);
                    }
                }
                if (row is not null && !conflict && data.Length == 4 && property.IsNumeric)
                {
                    // 一个颜色或纹理变换共用一条驱动栈，保留各分量和原有的专用编辑器。
                    AttachDrivers(row with { Property = name }, title, fieldRow.Actions, target, PropertyValue.From(data));
                }
            }
        }
        return [.. overrides];
    }
}
