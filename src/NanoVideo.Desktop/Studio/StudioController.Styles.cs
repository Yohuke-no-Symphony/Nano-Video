using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    private WorkbenchTool StylesTool => Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Styles);
    private TextSelectionModel textSelection = null!;
    private string sampleText = "NanoVideo  Aa";
    private FontResolver? styleFonts;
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
        Window.Workbench.InspectorLayoutChanged += RefreshStyles;
        Opened += () =>
        {
            editingStyle = null;
            styleFonts?.Dispose();
            styleFonts = null;
        };
        Window.Closed += (_, _) => styleFonts?.Dispose();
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

    private string? StyleFont(Guid id) => AssetCatalog.ResolveFont(Document, File?.DirectoryPath, id);

    internal int RequireFontFace(ProjectDocument document, Guid? font, double value)
    {
        if (value < 0 || value > int.MaxValue || value != Math.Truncate(value) ||
            AssetCatalog.ResolveFont(document, File?.DirectoryPath, font) is not { } path || !FontResolver.IsValid(path, (int)value))
        {
            throw new InvalidOperationException(UiLanguage.Get("InspectorInvalidFont"));
        }
        return (int)value;
    }

    private static void DrawStyle(SKCanvas canvas, SKSizeI size, TextStyle style, string sample, FontResolver fonts)
    {
        var preview = TextStyles.Apply(new(sample), style with
        {
            WrapMode = 0, ShrinkToFit = true, ReferenceWidth = 0, ReferenceHeight = 0,
            MarginLeft = 0, MarginRight = 0, MarginVertical = 0
        });
        TextPass.Draw(canvas, SKRect.Create(22, 8, size.Width - 44, size.Height - 16), preview, fonts: fonts);
    }

    private Control StyleSample(TextStyle style)
    {
        var sample = sampleText;
        var field = new TextBox
        {
            Name = "InspectorStyleSample", Text = sample, TextWrapping = TextWrapping.NoWrap,
            TextAlignment = TextAlignment.Center, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Opacity = 0
        };
        UiLanguage.Bind(field, AutomationProperties.NameProperty, "StyleSample");
        var result = new Grid { Height = 62, Focusable = true, IsTabStop = false, Children = { field } };
        void Render()
        {
            if (result.Children.Count > 1)
            {
                result.Children.RemoveAt(0);
            }
            result.Children.Insert(0, PreviewImage((canvas, size) =>
                DrawStyle(canvas, size, style, sample, styleFonts ??= new(StyleFont)), transparent: true));
        }
        Render();
        field.GotFocus += (_, _) =>
        {
            field.Opacity = 1;
            field.SelectAll();
        };
        field.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                if (e.Key == Key.Escape)
                {
                    field.Text = sample;
                }
                result.Focus();
                e.Handled = true;
            }
        };
        field.LostFocus += (_, _) =>
        {
            field.Opacity = 0;
            sampleText = sample = (field.Text ?? "").ReplaceLineEndings(" ");
            Render();
        };
        return result;
    }

    private void EditStyleResource(ProjectResource item) => InspectSharedResource(item);

    private void RefreshStyles()
    {
        StylesTool.Preview.Content = null;
        if (!Window.Workbench.IsVisible(WorkbenchPanel.Styles))
        {
            styles.Children.Clear();
            return;
        }
        BuildStyles(null, styles, editingStyle);
    }

    private void BuildStyles(PinnedInspector? pin, StackPanel styles, Guid? resource)
    {
        var textSelection = pin?.Text ?? this.textSelection;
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
        if (pin is null && resource is null && MultipleSelectionHeader() is { } header &&
            (SequenceEditor.SelectedKeys.Count > 1 || textSelection.Clips.Length != SequenceEditor.SelectedClips.Count))
        {
            styles.Children.Add(header);
            return;
        }
        var presets = Document.Resources.Where(r => !r.Missing && r.Extension == ".nvstyle").ToArray();
        var selected = textSelection.Clips;
        var single = selected.Length == 1;
        var clip = single ? selected[0].Clip : null;
        var asset = presets.FirstOrDefault(r => r.Id == resource);
        var locked = asset is null && selected.Any(pair => TimelineProperties.IsLocked(Document.Sequence, pair.Track));
        styles.IsEnabled = !locked;
        if (asset is null && selected.Length != 0)
        {
            var ids = selected.Select(pair => pair.Clip.Text!.StyleId).Distinct().ToArray();
            var linked = ids.Length == 1 ? ids[0] : null;
            var target = new AssetReferenceField(clip?.Id ?? Guid.Empty, nameof(TextLayer.StyleId), ["TextStyle"], linked, true)
            {
                Locked = locked
            };
            var picker = ReferencePicker(target, [(null, UiLanguage.Get("InspectorNoAsset")),
                .. presets.Select(style => ((Guid?)style.Id, style.Name))], linked, "InspectorTextStyle",
                single ? null : id => EditText(text => ApplyTextReference(Document, text, id)), ids.Length > 1);
            styles.Children.Add(new InspectorRow(UiLanguage.Resource("ProjectTextStyle"), picker));
        }
        if (asset is null && selected.Length == 0)
        {
            styles.Children.Add(InspectorRow.Description(UiLanguage.Resource("StyleSelectText")));
            return;
        }
        TextStyle current;
        try
        {
            current = asset is null ? textSelection.Current() : ReadStyle(asset);
            if (asset is not null)
            {
                var tool = styles == this.styles ? StylesTool : pin?.Tool ?? MainInspector;
                tool.ShowPreview(StyleSample(current));
                styles.Children.Add(InspectorRow.Description(UiLanguage.Resource("ProjectReferenceCount",
                    assets.Model.Find(asset.Id)?.References ?? 0)));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or ArgumentException)
        {
            styles.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
            return;
        }
        var formats = new TextFormatBar();
        var fonts = new StackPanel { Spacing = 6 };
        var character = new StackPanel { Spacing = 6 };
        var paragraphAnimation = new List<Control>();
        var characterAnimation = new List<Control>();
        var local = asset is null && textSelection.Local;
        var mixed = asset is null && selected.Length > 1
            ? TextStyles.MixedFields(selected.Select(pair => TextStyles.Resolve(pair.Clip.Text!, Document.Resources)))
            : [];
        HashSet<string> paragraph = asset is null
            ? [.. selected.SelectMany(pair => pair.Clip.Text!.Overrides)] : [];
        var overridden = paragraph;
        void Restore(string[]? fields)
        {
            var selection = local && (fields is null || fields.All(TextStyles.CharacterField));
            EditText(t => TextStyles.Revert(t, Document.Resources, fields, selection ? textSelection.Start : 0,
                selection ? textSelection.End : 0));
        }
        bool Overridden(string name) => (TextStyles.CharacterField(name) ? overridden : paragraph)
            .Any(field => RestoreKey(field) == name);
        Button Reset(string name)
        {
            var reset = WorkbenchIcon.Button("Undo", "TimelineRevert", () => Restore(RestoreFields(name)));
            reset.Name = "StyleRestore" + name;
            reset.Classes.Add("styleOverride");
            reset.IsVisible = Overridden(name);
            UiLanguage.Bind(reset, ToolTip.TipProperty, () => StyleRestoreLabel(name));
            UiLanguage.Bind(reset, AutomationProperties.NameProperty, () => StyleRestoreLabel(name));
            return reset;
        }
        bool Bind(Control row, string name) => clip is not null && asset is null && !local && VariableBinding(row, clip.Id, name);
        void ResetNumber(Grid grid, string name)
        {
            if (Overridden(name))
            {
                InspectorRow.InsertAction(grid, Reset(name));
            }
        }
        var formatActions = new Dictionary<string, Button>();
        var range = InspectorRow.Description(single ? UiLanguage.Resource("InspectorWholeText") :
            UiLanguage.Resource("StyleMultiple", selected.Length));
        var restore = new Button { Classes = { "tool" }, Name = "StyleRestoreMenu", Content = WorkbenchMenu.Icon("Undo") };
        var revertAll = Button(UiLanguage.Resource("StyleRevertAll"), () => Restore(null));
        revertAll.Name = "StyleRevertAll";
        void UpdateScope()
        {
            var label = single ? UiLanguage.Get(local ? "InspectorTextSelection" : "InspectorWholeText")
                : UiLanguage.Format("StyleMultiple", selected.Length);
            range.SetCurrentValue(TextBlock.TextProperty, label);
            range.SetCurrentValue(ToolTip.TipProperty, label);
            foreach (var control in paragraphAnimation.Concat(characterAnimation))
            {
                control.IsVisible = !local;
            }
            foreach (var (field, reset) in formatActions)
            {
                reset.IsVisible = Overridden(field);
            }
            revertAll.IsVisible = restore.IsVisible = overridden.Count != 0;
            restore.Flyout = restore.IsVisible ? StyleRestoreMenu(overridden, Restore) : null;
            var tip = UiLanguage.Format("StyleRestoreField", label);
            ToolTip.SetTip(restore, tip);
            AutomationProperties.SetName(restore, tip);
        }
        if (asset is null && clip?.Text is { } layer)
        {
            var field = new TextBox
            {
                Name = "StyleContent", Text = layer.Content, AcceptsReturn = true, MinHeight = 56, MaxHeight = 148,
                TextWrapping = TextWrapping.Wrap, SelectionStart = Math.Clamp(textSelection.Start, 0, layer.Content.Length),
                SelectionEnd = Math.Clamp(textSelection.End, 0, layer.Content.Length)
            };
            var resolved = TextStyles.Resolve(layer, Document.Resources);
            (current, mixed, overridden) = textSelection.ReadSelection(resolved);
            if (!local)
            {
                overridden = [.. layer.Overrides];
            }
            field.PropertyChanged += (_, e) =>
            {
                if (field.IsFocused && (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty))
                {
                    textSelection.Start = field.SelectionStart;
                    textSelection.End = field.SelectionEnd;
                    var next = textSelection.ReadSelection(resolved);
                    var selectedRange = textSelection.Start != textSelection.End;
                    if (!selectedRange)
                    {
                        next.Fields.UnionWith(layer.Overrides);
                    }
                    var changed = current != next.Style || !mixed.SetEquals(next.Mixed) || !overridden.SetEquals(next.Fields);
                    if (local == selectedRange && !changed)
                    {
                        return;
                    }
                    var resample = local != selectedRange && clip.Curves.Any(c => LayerChannels.Supports(c.Property));
                    (current, mixed, overridden) = next;
                    local = selectedRange;
                    UpdateScope();
                    formats.Refresh();
                    RefreshFont();
                    if (changed || resample)
                    {
                        RefreshCharacters();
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
            var textRow = new InspectorRow(UiLanguage.Resource("LayerContent"), field);
            styles.Children.Add(textRow);
            VariableBinding(textRow, clip.Id, nameof(TextLayer.Content));
        }
        if (asset is null)
        {
            UpdateScope();
            Grid.SetColumn(restore, 1);
            Grid.SetColumn(revertAll, 2);
            styles.Children.Add(new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 4, Children = { range, restore, revertAll } });
        }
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
        void AttachTextDrivers(TimelineRow row, Grid grid, Panel panel)
        {
            var (button, stack) = AttachDrivers(row, UiLanguage.Resource("Channel" + row.Property), grid, panel);
            var controls = panel == styles ? paragraphAnimation : characterAnimation;
            void Add(Control control)
            {
                control.IsVisible = !local;
                controls.Add(control);
            }
            Add(button);
            if (stack is not null)
            {
                Add(stack);
            }
            foreach (var key in grid.Children.OfType<Button>().Where(b => b.Content is WorkbenchIcon { Kind: "Keyframe" }))
            {
                Add(key);
            }
        }
        void Number(string name, double value, Func<double, TextStyle> update, Panel? panel = null)
        {
            panel ??= character;
            var row = TextChannel(name);
            double Sample() => row is null || local && TextStyles.CharacterField(name) ? value :
                AnimationCurve.Sample(row.Curves, name, SequenceEditor.Now - row.Start, value);
            var grid = SequenceNumber(UiLanguage.Resource("Channel" + name), Sample(), v =>
            {
                if (row?.Curve is not null && (!local || !TextStyles.CharacterField(name)))
                {
                    SequenceEditor.SetChannel(row, v, false);
                }
                else
                {
                    Change(update(v), name);
                }
            }, row is null ? null : v => SequenceEditor.SetChannel(row, v, true), panel,
                row?.Curve is null || mixed.Contains(name) ? null : Sample, mixed.Contains(name));
            ResetNumber(grid, name);
            if (!Bind(grid, name) && row is not null)
            {
                AttachTextDrivers(row, grid, panel);
            }
        }
        void ColorField(string name, uint value, Func<uint, TextStyle> update)
        {
            var input = InspectorRow.ColorValue($"#{value:X8}");
            if (mixed.Contains(name))
            {
                input.Text = "";
                input.PlaceholderText = UiLanguage.Get("VectorMixed");
            }
            var grid = SequenceText(UiLanguage.Resource("Style" + name), input.Text!, v => Change(update(Color.Parse(v).ToUInt32()), name),
                input: input, panel: character);
            ResetNumber(grid, name);
            Bind(grid, name);
        }
        Section("TextLayer", UiLanguage.Resource("StyleTypography"), panel: styles);
        styles.Children.Add(fonts);
        void Format(string field, Func<TextStyle, bool> read, Func<bool, TextStyle> update)
        {
            var reset = Reset(field);
            formatActions.Add(field, reset);
            var control = formats.Add("Style" + field, () => mixed.Contains(field) ? null : read(current), v => Change(update(v), field), reset);
            if (clip is not null && asset is null && Document.Sequence.Blackboard.Bound(new(clip.Id, field)) is not null)
            {
                control.IsEnabled = reset.IsEnabled = false;
            }
        }
        Format(nameof(current.Bold), s => s.Bold, v => current with { Bold = v });
        Format(nameof(current.Italic), s => s.Italic, v => current with { Italic = v });
        Format(nameof(current.Underline), s => s.Underline, v => current with { Underline = v });
        Format(nameof(current.Strike), s => s.Strike, v => current with { Strike = v });
        var formatRow = new InspectorRow(UiLanguage.Resource("StyleFormat"), formats);
        styles.Children.Add(formatRow);
        if (clip is not null && asset is null && !local)
        {
            VariableGroup(formatRow, styles, clip.Id, (nameof(current.Bold), "StyleBold"), (nameof(current.Italic), "StyleItalic"),
                (nameof(current.Underline), "StyleUnderline"), (nameof(current.Strike), "StyleStrike"));
        }
        styles.Children.Add(character);
        void RefreshFont()
        {
            fonts.Children.Clear();
            var font = current.FontAssetId;
            var inherited = local ? clip?.Id : asset is null
                ? selected.Select(pair => pair.Clip.Text!.StyleId).FirstOrDefault(id => id.HasValue) : null;
            var overridesFont = Overridden(nameof(TextStyle.FontAssetId));
            var target = new AssetReferenceField(asset?.Id ?? clip?.Id ?? Guid.Empty, nameof(TextStyle.FontAssetId),
                ["Font"], font, true)
            {
                Locked = locked, InheritedFrom = inherited, IsOverride = overridesFont && (single ||
                    selected.All(pair => pair.Clip.Text!.Overrides.Contains(nameof(TextStyle.FontAssetId))))
            };
            var fallback = inherited.HasValue ? UiLanguage.Get("StyleInheritFont") :
                $"{UiLanguage.Get("StyleDefaultFont")} · {DefaultFonts.Describe(DefaultFonts.SansId)!.Name}";
            var picker = ReferencePicker(target, [(null, fallback),
                .. DefaultFonts.Choices(Document).Select(item => ((Guid?)item.Id, item.Name))], font, "StyleProjectFont",
                asset is null && (local || !single) ? id => EditText(layer => TextStyles.SetFont(layer, id, Document.Resources,
                    local ? textSelection.Start : 0, local ? textSelection.End : 0)) : null, mixed.Contains(nameof(TextStyle.FontAssetId)));
            var fontRow = new InspectorRow(UiLanguage.Resource("StyleProjectFont"), picker);
            if (overridesFont)
            {
                fontRow.AddAction(Reset(nameof(TextStyle.FontAssetId)));
            }
            fonts.Children.Add(fontRow);
            Bind(fontRow, nameof(TextStyle.FontAssetId));
            if (!mixed.Contains(nameof(TextStyle.FontAssetId)))
            {
                var face = SequenceNumber(UiLanguage.Resource("StyleFaceIndex"), current.FaceIndex,
                    value => Change(current with { FontAssetId = font, FaceIndex = RequireFontFace(Document, font, value) },
                        nameof(TextStyle.FontAssetId), nameof(TextStyle.FaceIndex)), panel: fonts,
                    mixed: mixed.Contains(nameof(TextStyle.FaceIndex)));
                Bind(face, nameof(TextStyle.FaceIndex));
                if (overridesFont)
                {
                    var reset = Reset(nameof(TextStyle.FontAssetId));
                    reset.Name = "StyleRestoreFaceIndex";
                    InspectorRow.InsertAction(face, reset);
                }
            }
            var weight = SequenceNumber(UiLanguage.Resource("StyleFontWeight"), current.Weight,
                value => Change(current with { Weight = (int)Math.Clamp(value, 1, 1000) }, nameof(TextStyle.Weight)),
                panel: fonts, mixed: mixed.Contains(nameof(TextStyle.Weight)));
            ResetNumber(weight, nameof(TextStyle.Weight));
            Bind(weight, nameof(TextStyle.Weight));
        }
        void RefreshCharacters()
        {
            characterAnimation.Clear();
            character.Children.Clear();
            Number("FontSize", current.FontSize, v => current with { FontSize = Math.Clamp(v, 1, 8192) });
            Number("Tracking", current.Tracking, v => current with { Tracking = Math.Clamp(v, -1024, 4096) });
            Section("Effect", UiLanguage.Resource("StylePaint"), panel: character);
            ColorField("Color", current.Color, value => current with { Color = value });
            ColorField("Outline", current.Outline, value => current with { Outline = value });
            Number("OutlineWidth", current.OutlineWidth, v => current with { OutlineWidth = Math.Clamp(v, 0, 2048) });
            Number("FillBlur", current.FillBlur, v => current with { FillBlur = Math.Clamp(v, 0, 256) });
            Number("OutlineBlur", current.OutlineBlur, v => current with { OutlineBlur = Math.Clamp(v, 0, 256) });
            Section("Layers", UiLanguage.Resource("StyleShadow"), panel: character);
            ColorField("ShadowColor", current.ShadowColor, value => current with { ShadowColor = value });
            var shadow = TextChannel("ShadowOffset");
            Vector2 SampleShadow() => shadow is null || local ? current.ShadowOffset :
                AnimationCurve.SampleVector(shadow.Curves, "ShadowOffset", SequenceEditor.Now - shadow.Start, current.ShadowOffset);
            var shadowGrid = SequenceVector(UiLanguage.Resource("ChannelShadowOffset"), SampleShadow(),
                v =>
                {
                    if (shadow?.Curve is not null && !local)
                    {
                        SequenceEditor.SetVectorChannel(shadow, v, false);
                    }
                    else
                    {
                        Change(current with { ShadowOffset = v }, "ShadowOffset");
                    }
                }, "ShadowOffset",
                shadow is null ? null : v => SequenceEditor.SetVectorChannel(shadow, v, true), character, shadow?.Curve is null ? null : SampleShadow);
            ResetNumber(shadowGrid, nameof(TextStyle.ShadowOffset));
            if (!Bind(shadowGrid, nameof(TextStyle.ShadowOffset)) && shadow is not null)
            {
                AttachTextDrivers(shadow, shadowGrid, character);
            }
            Number("ShadowBlur", current.ShadowBlur, v => current with { ShadowBlur = Math.Clamp(v, 0, 256) });
        }
        RefreshFont();
        RefreshCharacters();
        Section("Layers", UiLanguage.Resource("StyleWholeParagraph"), panel: styles);
        int? anchor = mixed.Overlaps([nameof(current.Alignment), nameof(current.VerticalAlignment)])
            ? null : current.VerticalAlignment * 3 + (int)current.Alignment;
        var horizontal = clip is not null && asset is null && Document.Sequence.Blackboard.Bound(new(clip.Id, nameof(current.Alignment))) is not null;
        var vertical = clip is not null && asset is null && Document.Sequence.Blackboard.Bound(new(clip.Id, nameof(current.VerticalAlignment))) is not null;
        var align = new TextAnchorPicker(anchor, index => Change(current with
        {
            Alignment = horizontal ? current.Alignment : (ParagraphAlign)(index % 3),
            VerticalAlignment = vertical ? current.VerticalAlignment : index / 3
        }, nameof(current.Alignment), nameof(current.VerticalAlignment))) { IsEnabled = !horizontal || !vertical };
        var anchorRow = new InspectorRow(UiLanguage.Resource("ChannelAnchor"), align, UiLanguage.Resource("StyleWholeOnly"));
        anchorRow.AddAction(Reset(nameof(TextStyle.Alignment)));
        styles.Children.Add(anchorRow);
        if (clip is not null && asset is null)
        {
            VariableGroup(anchorRow, styles, clip.Id, (nameof(current.Alignment), "BoardHorizontal"),
                (nameof(current.VerticalAlignment), "BoardVertical"));
        }
        Number("MarginLeft", current.MarginLeft, v => current with { MarginLeft = v }, styles);
        Number("MarginRight", current.MarginRight, v => current with { MarginRight = v }, styles);
        Number("MarginVertical", current.MarginVertical, v => current with { MarginVertical = v }, styles);
        Number("LineHeight", current.LineHeight, v => current with { LineHeight = Math.Clamp(v, .5, 5) }, styles);
        var wrap = SelectOption(styles, UiLanguage.Resource("StyleWrap"), [UiLanguage.Get("StyleManual"), UiLanguage.Get("StyleNatural"), UiLanguage.Get("StyleGrapheme")],
            current.WrapMode, i => Change(current with { WrapMode = i }, "WrapMode"));
        wrap.AddAction(Reset(nameof(TextStyle.WrapMode)));
        Bind(wrap, nameof(TextStyle.WrapMode));
        var shrink = SequenceFlag(UiLanguage.Resource("StyleShrink"), current.ShrinkToFit,
            value => Change(current with { ShrinkToFit = value }, "ShrinkToFit"), styles);
        shrink.AddAction(Reset(nameof(TextStyle.ShrinkToFit)));
        Bind(shrink, nameof(TextStyle.ShrinkToFit));
        Section("Screen", UiLanguage.Resource("StyleResolution"), panel: styles);
        Number(nameof(current.ReferenceWidth), current.ReferenceWidth, v => current with { ReferenceWidth = Math.Max(0, v) }, styles);
        Number(nameof(current.ReferenceHeight), current.ReferenceHeight, v => current with { ReferenceHeight = Math.Max(0, v) }, styles);
        Number(nameof(current.Match), current.Match, v => current with { Match = Math.Clamp(v, 0, 1) }, styles);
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

    private static string RestoreKey(string field) => field switch
    {
        nameof(TextStyle.VerticalAlignment) => nameof(TextStyle.Alignment),
        nameof(TextStyle.Family) or nameof(TextStyle.FaceIndex) => nameof(TextStyle.FontAssetId),
        _ => field
    };

    private static string[] RestoreFields(string field) => field == nameof(TextStyle.Alignment)
        ? [field, nameof(TextStyle.VerticalAlignment)] : [field];

    private static string StyleRestoreLabel(string field)
    {
        var key = field switch
        {
            "FontAssetId" => "StyleProjectFont",
            "Weight" => "StyleFontWeight",
            "Width" => "StyleFontWidth",
            "Alignment" or "VerticalAlignment" => "ChannelAnchor",
            "WrapMode" => "StyleWrap",
            "ShrinkToFit" => "StyleShrink",
            "FaceIndex" or "Bold" or "Italic" or "Underline" or "Strike" or "Color" or "Outline" or "ShadowColor" => "Style" + field,
            _ => "Channel" + field
        };
        return UiLanguage.Format("StyleRestoreField", UiLanguage.Get(key));
    }

    private static MenuFlyout StyleRestoreMenu(HashSet<string> fields, Action<string[]> restore)
    {
        var menu = new MenuFlyout();
        foreach (var field in fields.Select(RestoreKey).Distinct())
        {
            var action = WorkbenchMenu.Item("Undo", StyleRestoreLabel(field), () =>
                restore(RestoreFields(field)));
            action.Name = "StyleReset" + field;
            menu.Items.Add(action);
        }
        return menu;
    }
}
