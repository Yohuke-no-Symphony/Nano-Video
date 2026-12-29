using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private readonly StackPanel styles = new() { Margin = new(12), Spacing = 6 };
    private TextSelectionModel textSelection = null!;
    private string sampleText = "NanoVideo  Aa";
    private FontFamilyIndex? fontFamilies;
    private Guid? editingStyle;

    private void InitializeStyles()
    {
        textSelection = new(SequenceEditor);
        Window.SetPanel(WorkbenchPanel.Styles, new ScrollViewer { Content = styles });
        SequenceEditor.SelectionChanged += () =>
        {
            textSelection.Start = textSelection.End = 0;
            editingStyle = null;
            RefreshStyles();
        };
        Changed += RefreshStyles;
        Opened += () => editingStyle = selectedStyle = null;
        RefreshStyles();
        InitializeInspectors();
    }

    private void RequireTextSelection()
    {
        if (textSelection.Clips.Length == 0)
        {
            throw new InvalidOperationException(UiLanguage.Get("StyleSelectText"));
        }
    }

    private void ChangeTextSelection(Func<TextLayer, TextLayer> change)
    {
        RequireTextSelection();
        editingStyle = null;
        textSelection.Edit(change);
    }

    private TextStyle CurrentStyle() => Document.Resources.FirstOrDefault(r => r.Id == editingStyle && !r.Missing) is { } item
        ? ReadStyle(item) : textSelection.Current();

    private static TextStyle ReadStyle(ProjectResource preset) =>
        JsonSerializer.Deserialize<TextStyleAsset>(preset.Source)?.Style ?? throw new InvalidDataException(preset.Path);

    private string? StyleFont(Guid id) =>
        File is { } file && Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing &&
            r.Extension is ".ttf" or ".otf" or ".ttc") is { } resource ? AssetDisk.Resolve(file.DirectoryPath, resource.Path) : null;

    private void DrawStyle(SKCanvas canvas, SKSizeI size, TextStyle style)
    {
        var preview = TextStyles.Apply(new(sampleText), style with
        {
            ShrinkToFit = true, ReferenceWidth = 0, ReferenceHeight = 0, MarginLeft = 0, MarginRight = 0, MarginVertical = 0
        });
        TextPass.Draw(canvas, SKRect.Create(8, 8, size.Width - 16, size.Height - 16), preview, StyleFont);
    }

    private void EditStyleResource(ProjectResource item) => InspectSharedResource(item);

    private void RefreshStyles() => BuildStyles(null, styles, editingStyle);

    private void BuildStyles(PinnedInspector? pin, StackPanel styles, Guid? resource)
    {
        var textSelection = pin?.Text ?? this.textSelection;
        void Refresh()
        {
            if (pin is not null)
            {
                RefreshPinned(pin);
            }
            else
            {
                RefreshStyles();
                if (styles == mainProperties)
                {
                    InspectSelection();
                }
            }
        }
        void EditText(Func<TextLayer, TextLayer> change)
        {
            if (pin is null)
            {
                ChangeTextSelection(change);
            }
            else
            {
                textSelection.Edit(change);
            }
        }

        var focused = styles.IsKeyboardFocusWithin
            ? TopLevel.GetTopLevel(styles)?.FocusManager.GetFocusedElement() as ToggleButton : null;
        styles.Children.Clear();
        var presets = Document.Resources.Where(r => !r.Missing && r.Extension == ".nvstyle").ToArray();
        var selected = textSelection.Clips;
        var single = selected.Length == 1;
        var clip = single ? selected[0].Clip : null;
        var asset = presets.FirstOrDefault(r => r.Id == resource);
        var active = asset ?? presets.FirstOrDefault(r => r.Id == (pin is null ? selectedStyle : pin.SelectedStyle)) ??
            presets.FirstOrDefault(r => r.Id == clip?.Text?.StyleId) ?? presets.FirstOrDefault();
        if (presets.Length != 0 && asset is null)
        {
            SelectOption(styles, UiLanguage.Resource("ProjectTextStyle"), presets.Select(p => p.Name).ToArray(),
                Array.IndexOf(presets, active), i =>
                {
                    if (pin is null)
                    {
                        selectedStyle = presets[i].Id;
                    }
                    else
                    {
                        pin.SelectedStyle = presets[i].Id;
                    }
                    Refresh();
                });
        }
        var actions = new WrapPanel();
        if (active is not null && selected.Length != 0)
        {
            Control Apply(string key, bool link) => Button(UiLanguage.Resource(key), () => _ = RunAsync(() =>
            {
                var preset = ReadStyle(active);
                EditText(t => TextStyles.Apply(t, preset, link ? active.Id : null));
                return Task.CompletedTask;
            }));
            actions.Children.Add(Apply("Apply", false));
            actions.Children.Add(Apply("StyleLink", true));
        }
        actions.Children.Add(Button(UiLanguage.Resource("SaveAs"), () => _ = RunAsync(() =>
        {
            var style = asset is null ? textSelection.Current() : ReadStyle(asset);
            var created = CreateResource(UiLanguage.Get("ProjectTextStyle"), ".nvstyle",
                key => JsonSerializer.Serialize(new TextStyleAsset(key, style), resourceJson));
            selectedStyle = created.Id;
            EditStyleResource(created);
            return Task.CompletedTask;
        })));
        if (active is not null && asset is null)
        {
            actions.Children.Add(ResourceButton("StyleManage", "Open", active.Id));
        }
        styles.Children.Add(actions);
        if (asset is null && selected.Length == 0)
        {
            styles.Children.Add(InspectorRow.Description(UiLanguage.Resource("StyleSelectText")));
            return;
        }
        TextStyle current;
        try
        {
            current = asset is null ? textSelection.Current() : ReadStyle(asset);
            if (active is not null)
            {
                var preview = ReadStyle(active);
                var thumbnail = PreviewImage((canvas, size) => DrawStyle(canvas, size, preview));
                thumbnail.MaxHeight = 62;
                styles.Children.Add(thumbnail);
                SequenceText(UiLanguage.Resource("StyleSample"), sampleText, value =>
                {
                    sampleText = value;
                    Refresh();
                }, panel: styles);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or ArgumentException)
        {
            styles.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
            return;
        }
        var formats = new TextFormatBar();
        var characters = current;
        var wholeTextControls = new List<Control>();
        void RefreshTextScope()
        {
            var whole = textSelection.Start == textSelection.End;
            foreach (var control in wholeTextControls)
            {
                control.IsVisible = whole;
            }
        }
        if (asset is not null)
        {
            var back = pin is null ? Button(UiLanguage.Resource("InspectorTextReturn"), () =>
            {
                editingStyle = null;
                inspectedResource = null;
                RefreshStyles();
                InspectSelection();
            }) : null;
            Section("Edit", asset.Name, back, styles);
        }
        else if (clip?.Text is { } layer)
        {
            if (layer.StyleId is { } linked)
            {
                var preset = presets.FirstOrDefault(r => r.Id == linked);
                Section("Link", preset?.Name ?? UiLanguage.Get("SequenceMissing"), Button(UiLanguage.Resource("StyleDetach"),
                    () => EditText(t => TextStyles.Resolve(t, Document.Resources) with { StyleId = null, Overrides = [] })), styles);
                foreach (var name in layer.Overrides)
                {
                    styles.Children.Add(Button($"{name} ↶", () => EditText(t =>
                        t with { Overrides = t.Overrides.Where(f => f != name).ToArray() })));
                }
            }
            var field = new TextBox
            {
                Name = "StyleContent", Text = layer.Content, AcceptsReturn = true, MinHeight = 56, MaxHeight = 148,
                TextWrapping = TextWrapping.Wrap, SelectionStart = Math.Clamp(textSelection.Start, 0, layer.Content.Length),
                SelectionEnd = Math.Clamp(textSelection.End, 0, layer.Content.Length)
            };
            var resolved = layer.Runs.Length == 0 ? null : TextStyles.Resolve(layer, Document.Resources);
            var range = InspectorRow.Description(UiLanguage.Resource(textSelection.Local ? "InspectorTextSelection" : "InspectorWholeText"));
            field.PropertyChanged += (_, e) =>
            {
                if (field.IsFocused && (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty))
                {
                    textSelection.Start = field.SelectionStart;
                    textSelection.End = field.SelectionEnd;
                    RefreshTextScope();
                    range.Text = UiLanguage.Get(textSelection.Start == textSelection.End ? "InspectorWholeText" : "InspectorTextSelection");
                    if (resolved is not null)
                    {
                        characters = textSelection.Start == textSelection.End ? resolved
                            : TextStyles.At(resolved, Math.Min(textSelection.Start, textSelection.End));
                        formats.Refresh();
                    }
                }
            };
            field.LostFocus += (_, _) =>
            {
                if (field.Text != layer.Content && Document.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.Id == clip.Id && c.Text == layer))
                {
                    SequenceEditor.ChangeText(clip.Id, field.Text ?? "");
                }
            };
            styles.Children.Add(field);
            var clear = Button(UiLanguage.Resource("StyleClearRange"), () => EditText(t =>
                textSelection.Local ? TextStyles.Clear(t, textSelection.Start, textSelection.End) : t with { Runs = [] }));
            Grid.SetColumn(clear, 1);
            styles.Children.Add(new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { range, clear } });
        }
        else
        {
            styles.Children.Add(InspectorRow.Description(UiLanguage.Resource("StyleMultiple", selected.Length)));
        }
        HashSet<string> mixed = asset is null && selected.Length > 1
            ? TextStyles.MixedFields(selected.Select(pair => TextStyles.Resolve(pair.Clip.Text!, Document.Resources)))
            : [];
        void Change(TextStyle next, params string[] names)
        {
            if (asset is null)
            {
                textSelection.Change(next, names);
            }
            else if (dragDocument is null)
            {
                SaveInspectorResource(asset, JsonSerializer.Serialize(new TextStyleAsset(asset.Id, next), resourceJson));
            }
        }
        TimelineRow? TextChannel(string name)
        {
            if (clip is null || asset is not null || !LayerChannels.Properties(clip).Contains(name))
            {
                return null;
            }
            var track = selected[0].Track;
            return new(track, 0, 0, TimelineProperties.IsLocked(Document.Sequence, track), clip, Property: name);
        }
        void AttachTextDrivers(TimelineRow? row, Grid grid)
        {
            if (row is null)
            {
                return;
            }
            var (button, stack) = AttachDrivers(row, UiLanguage.Resource("Channel" + row.Property), grid, styles);
            wholeTextControls.Add(button);
            if (stack is not null)
            {
                wholeTextControls.Add(stack);
            }
            wholeTextControls.AddRange(grid.Children.OfType<Button>().Where(b => b.Content is WorkbenchIcon { Kind: "Keyframe" }));
        }
        void Number(string name, double value, Func<double, TextStyle> update)
        {
            var row = TextChannel(name);
            double Sample() => row is null || textSelection.Local ? value :
                AnimationCurve.Sample(row.Curves, name, SequenceEditor.Now - row.Start, value);
            var grid = SequenceNumber(UiLanguage.Resource("Channel" + name), Sample(), v =>
            {
                if (row?.Curve is not null && !textSelection.Local)
                {
                    SequenceEditor.SetChannel(row, v, false);
                }
                else
                {
                    Change(update(v), name);
                }
            }, row is null ? null : v => SequenceEditor.SetChannel(row, v, true), styles, row?.Curve is null ? null : Sample, mixed.Contains(name));
            AttachTextDrivers(row, grid);
        }
        void ColorField(string name, uint value, Func<uint, TextStyle> update)
        {
            var input = InspectorRow.ColorValue($"#{value:X8}");
            if (mixed.Contains(name))
            {
                input.Text = "";
                input.PlaceholderText = UiLanguage.Get("VectorMixed");
            }
            SequenceText(UiLanguage.Resource("Style" + name), input.Text!, v => Change(update(Color.Parse(v).ToUInt32()), name),
                input: input, panel: styles);
        }
        Section("Screen", UiLanguage.Resource("StyleResolution"), panel: styles);
        Number(nameof(current.ReferenceWidth), current.ReferenceWidth, v => current with { ReferenceWidth = Math.Max(0, v) });
        Number(nameof(current.ReferenceHeight), current.ReferenceHeight, v => current with { ReferenceHeight = Math.Max(0, v) });
        Number(nameof(current.Match), current.Match, v => current with { Match = Math.Clamp(v, 0, 1) });
        Section("TextLayer", UiLanguage.Resource("StyleTypography"), panel: styles);
        FontPicker(styles, current, Change, mixed);
        void Format(string field, Func<TextStyle, bool> read, Func<bool, TextStyle> update)
        {
            formats.Add("Style" + field, () => mixed.Contains(field) ? null : read(characters), v => Change(update(v), field));
        }
        Format(nameof(current.Bold), s => s.Bold, v => current with { Bold = v });
        Format(nameof(current.Italic), s => s.Italic, v => current with { Italic = v });
        Format(nameof(current.Underline), s => s.Underline, v => current with { Underline = v });
        Format(nameof(current.Strike), s => s.Strike, v => current with { Strike = v });
        styles.Children.Add(new InspectorRow(UiLanguage.Resource("StyleFormat"), formats));
        Number("FontSize", current.FontSize, v => current with { FontSize = Math.Clamp(v, 1, 8192) });
        Number("Tracking", current.Tracking, v => current with { Tracking = Math.Clamp(v, -1024, 4096) });
        Number("LineHeight", current.LineHeight, v => current with { LineHeight = Math.Clamp(v, .5, 5) });
        SelectOption(styles, UiLanguage.Resource("StyleWrap"), [UiLanguage.Get("StyleManual"), UiLanguage.Get("StyleNatural"), UiLanguage.Get("StyleGrapheme")],
            current.WrapMode, i => Change(current with { WrapMode = i }, "WrapMode"));
        SequenceFlag(UiLanguage.Resource("StyleShrink"), current.ShrinkToFit, value => Change(current with { ShrinkToFit = value }, "ShrinkToFit"), styles);
        Section("Effect", UiLanguage.Resource("StylePaint"), panel: styles);
        ColorField("Color", current.Color, value => current with { Color = value });
        ColorField("Outline", current.Outline, value => current with { Outline = value });
        Number("OutlineWidth", current.OutlineWidth, v => current with { OutlineWidth = Math.Clamp(v, 0, 2048) });
        Number("FillBlur", current.FillBlur, v => current with { FillBlur = Math.Clamp(v, 0, 256) });
        Number("OutlineBlur", current.OutlineBlur, v => current with { OutlineBlur = Math.Clamp(v, 0, 256) });
        Section("Layers", UiLanguage.Resource("StyleShadow"), panel: styles);
        ColorField("ShadowColor", current.ShadowColor, value => current with { ShadowColor = value });
        var shadow = TextChannel("ShadowOffset");
        Vector2 SampleShadow() => shadow is null || textSelection.Local ? current.ShadowOffset :
            AnimationCurve.SampleVector(shadow.Curves, "ShadowOffset", SequenceEditor.Now - shadow.Start, current.ShadowOffset);
        var shadowGrid = SequenceVector(UiLanguage.Resource("ChannelShadowOffset"), SampleShadow(),
            v =>
            {
                if (shadow?.Curve is not null && !textSelection.Local)
                {
                    SequenceEditor.SetVectorChannel(shadow, v, false);
                }
                else
                {
                    Change(current with { ShadowOffset = v }, "ShadowOffset");
                }
            }, "ShadowOffset",
            shadow is null ? null : v => SequenceEditor.SetVectorChannel(shadow, v, true), styles, shadow?.Curve is null ? null : SampleShadow);
        AttachTextDrivers(shadow, shadowGrid);
        RefreshTextScope();
        Number("ShadowBlur", current.ShadowBlur, v => current with { ShadowBlur = Math.Clamp(v, 0, 256) });
        Section("Layers", UiLanguage.Resource("StyleLayout"), panel: styles);
        int? anchor = mixed.Overlaps([nameof(current.Alignment), nameof(current.VerticalAlignment)])
            ? null : current.VerticalAlignment * 3 + (int)current.Alignment;
        var align = new TextAnchorPicker(anchor, index => Change(current with
        {
            Alignment = (ParagraphAlign)(index % 3), VerticalAlignment = index / 3
        }, nameof(current.Alignment), nameof(current.VerticalAlignment)));
        styles.Children.Add(new InspectorRow(UiLanguage.Resource("ChannelAnchor"), align));
        Number("MarginLeft", current.MarginLeft, v => current with { MarginLeft = v });
        Number("MarginRight", current.MarginRight, v => current with { MarginRight = v });
        Number("MarginVertical", current.MarginVertical, v => current with { MarginVertical = v });
        if (focused?.Name is { } key)
        {
            // Editing rebuilds the inspector. Keep keyboard navigation in the same control.
            Control group = focused is RadioButton ? align : formats;
            var method = focused.Classes.Contains(":focus-visible") ? NavigationMethod.Directional : NavigationMethod.Pointer;
            Dispatcher.UIThread.Post(() =>
            {
                if (TopLevel.GetTopLevel(group) is { } root && root.FocusManager.GetFocusedElement() is null)
                {
                    group.GetVisualDescendants().OfType<ToggleButton>().FirstOrDefault(b => b.Name == key)?.Focus(method);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void FontPicker(Panel styles, TextStyle style, Action<TextStyle, string[]> change, HashSet<string> mixed)
    {
        var fonts = Document.Resources.Where(r => r.Extension is ".ttf" or ".otf" or ".ttc").ToArray();
        if (fonts.Length > 0)
        {
            SelectOption(styles, UiLanguage.Resource("StyleProjectFont"), [UiLanguage.Get("StyleSystemFont"), .. fonts.Select(f => f.Name)],
                mixed.Contains("FontAssetId") ? -1 : Array.FindIndex(fonts, f => f.Id == style.FontAssetId) + 1, index =>
                    change(style with { FontAssetId = index == 0 ? null : fonts[index - 1].Id, FaceIndex = 0 }, ["FontAssetId", "FaceIndex"]));
        }
        if (style.FontAssetId is { } fontId && !mixed.Contains("FontAssetId"))
        {
            SequenceNumber(UiLanguage.Resource("StyleFaceIndex"), style.FaceIndex, value =>
                change(style with { FaceIndex = Math.Max(0, (int)value) }, ["FaceIndex"]), panel: styles);
            if (StyleFont(fontId) is null)
            {
                styles.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceMissing")));
            }
            return;
        }
        fontFamilies ??= new();
        var family = new AutoCompleteBox
        {
            Name = "StyleFamily", MinimumPrefixLength = 0, TextFilter = fontFamilies.Matches,
            ItemsSource = fontFamilies.Names.OrderByDescending(s => s == style.Family).ToArray(),
            Text = mixed.Overlaps(["Family", "FontAssetId"]) ? "" : style.Family,
            PlaceholderText = mixed.Overlaps(["Family", "FontAssetId"]) ? UiLanguage.Get("VectorMixed") : UiLanguage.Get("StyleSystemFont"),
            ItemTemplate = new FuncDataTemplate<string>((value, _) =>
                new TextBlock { Text = value, FontFamily = new FontFamily(value!), FontSize = 15 })
        };
        family.SelectionChanged += (_, _) =>
        {
            if (family.SelectedItem is string name && (name != style.Family || mixed.Overlaps(["Family", "FontAssetId"])))
            {
                change(style with { Family = name, FaceIndex = 0, FontAssetId = null }, ["Family", "FaceIndex", "FontAssetId"]);
            }
        };
        styles.Children.Add(new InspectorRow(UiLanguage.Resource("LayerFamily"), family));
        using var variants = SKFontManager.Default.GetFontStyles(style.Family.Length == 0 ? SKTypeface.Default.FamilyName : style.Family);
        List<(string Name, int Weight, int Width, bool Italic)> list = [];
        for (var index = 0; index < variants.Count; index++)
        {
            using var face = variants.CreateTypeface(index);
            if (face is not null)
            {
                var name = variants.GetStyleName(index);
                list.Add((string.IsNullOrWhiteSpace(name) ? $"{face.FontWeight} · {face.FontWidth} · {face.FontSlant}" : name,
                    face.FontWeight, face.FontWidth, face.IsItalic));
            }
        }
        if (list.Count > 1)
        {
            SelectOption(styles, UiLanguage.Resource("StyleVariant"), list.Select(v => v.Name).ToArray(),
                mixed.Overlaps(["Weight", "Width", "Italic"]) ? -1 : list.FindIndex(f => f.Weight == style.Weight && f.Width == style.Width && f.Italic == style.Italic),
                i => change(style with { Weight = list[i].Weight, Width = list[i].Width, Italic = list[i].Italic, Bold = false },
                    ["Weight", "Width", "Italic", "Bold"]));
        }
    }
}
