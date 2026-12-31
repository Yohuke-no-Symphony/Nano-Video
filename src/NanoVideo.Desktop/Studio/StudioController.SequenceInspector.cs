using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void ClearSequenceSelection()
    {
        if (SequenceEditor.Selection != default)
        {
            SequenceEditor.Select(default);
        }
    }

    private bool ShowSequenceProperties(TimelineSelection? target = null)
    {
        var selection = target ?? SequenceEditor.Selection;
        if (selection == default || SequenceEditor.Document != Document)
        {
            return false;
        }
        if (Document.Sequence.Markers.FirstOrDefault(m => m.Id == selection.MarkerId) is { } marker)
        {
            InspectMarker(marker);
            return true;
        }
        if (Document.Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId) is not { } track)
        {
            return false;
        }
        var locked = TimelineProperties.IsLocked(Document.Sequence, track);
        var clip = track.Clips.FirstOrDefault(c => c.Id == selection.ClipId);
        var first = properties.Children.Count;
        if (!editingEffectInput && selection.KeyTime is { } time && SequenceEditor.Channel(selection) is { } row &&
            row.Curve?.KeyAt(time) is { } key)
        {
            InspectKey(row, key);
        }
        else
        {
            if (clip is not null)
            {
                InspectClip(track, clip);
            }
            else
            {
                InspectTrack(track);
            }
            InspectHostComponents(track, clip);
        }
        if (locked || selection.KeyTime.HasValue && SequenceEditor.Channel(selection) is { Locked: true })
        {
            foreach (var child in properties.Children.Skip(first))
            {
                if (child is InspectorCard card)
                {
                    card.LockFields();
                }
                else if (child is MaterialInstanceCard material)
                {
                    material.LockFields();
                }
                else
                {
                    child.IsEnabled = false;
                }
            }
        }
        return true;
    }

    private void InspectMarker(TimelineMarker marker)
    {
        void Update(TimelineMarker changed) => SequenceEditor.Commit(s => TimelineProperties.SetMarker(s, changed));
        Section("Marker", UiLanguage.Resource("Marker" + marker.Kind), DeleteSelection("SequenceDeleteMarker"));
        SequenceText(UiLanguage.Resource("SequenceName"), marker.Name, value => Update(marker with { Name = value }));
        SequenceChoice(UiLanguage.Resource("SequenceType"), marker.Kind, "Marker", kind => Update(marker with
        {
            Kind = kind, Duration = kind == MarkerKind.Region ? Math.Max(marker.Duration, 1) : 0
        }));
        SequenceTime(UiLanguage.Resource("SequenceStart"), marker.Start, value => Update(marker with { Start = value }));
        if (marker.Kind == MarkerKind.Point)
        {
            properties.Children.Add(WorkbenchTemplates.MarkerAlignment(new(Document.Sequence.AlignmentMarkerId == marker.Id,
                value => SequenceEditor.Commit(sequence => TimelineProperties.SetAlignmentMarker(sequence, value ? marker.Id : null)))));
        }
        if (marker.Kind == MarkerKind.Region)
        {
            SequenceTime(UiLanguage.Resource("SequenceDuration"), marker.Duration, value => Update(marker with { Duration = value }));
        }
        var color = InspectorRow.ColorValue($"#{marker.Color:X8}");
        SequenceText(UiLanguage.Resource("SequenceColor"), color.Text!, value => Update(marker with { Color = Color.Parse(value).ToUInt32() }), input: color);
    }

    private void InspectTrack(Track track)
    {
        void Update(Track changed) => SequenceEditor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, _ => changed));
        Section("Layers", UiLanguage.Resource("Sequence" + track.Kind), DeleteSelection("SequenceDeleteTrack"));
        properties.Children.Add(WorkbenchTemplates.TrackInspector(new(
            TextValue(track.Name, value => Update(track with { Name = value })),
            new(track.Locked, value => Update(track with { Locked = value })),
            new(track.Visible, value => Update(track with { Visible = value })),
            new(track.Muted, value => Update(track with { Muted = value })),
            new(track.Solo, value => Update(track with { Solo = value })))));
        InspectChannel(new(track, 0, 0, false, Property: nameof(Track.Volume)), UiLanguage.Resource("ChannelVolume"));
    }

    private void InspectClip(Track track, Clip clip)
    {
        void Update(Clip changed) => SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id, _ => changed));
        Section("Timeline", UiLanguage.Resource("SequenceClip"), DeleteSelection("SequenceDeleteClip"));
        AddSequenceFields(WorkbenchTemplates.ClipInspector(new(
            TextValue(clip.Name, value => Update(clip with { Name = value })),
            TimeValue(clip.Start, value => SequenceEditor.Commit(s =>
                TimelineEdit.Move(s, clip.Id, track.Id, value, SequenceEditor.Ripple, SequenceEditor.Overwrite))),
            TimeValue(clip.Duration, value => SequenceEditor.Commit(s =>
                TimelineEdit.Resize(s, clip.Id, clip.Start, value, false, SequenceEditor.Ripple, SequenceEditor.Overwrite))))));
        if (clip.Kind is ClipKind.Audio or ClipKind.Video or ClipKind.Midi or ClipKind.Composition or ClipKind.Rig)
        {
            AddSequenceNumber(WorkbenchTemplates.ClipSpeed(NumberValue("SequenceSpeed", clip.Speed, value => SequenceEditor.Commit(s =>
                TimelineEdit.Resize(s, clip.Id, clip.Start, clip.Duration * clip.Speed / value, true,
                    SequenceEditor.Ripple, SequenceEditor.Overwrite)))));
        }
        if (clip.Rig is not null)
        {
            AddSequenceNumber(WorkbenchTemplates.RigSource(TimeValue(clip.SourceIn,
                value => Update(clip with { SourceIn = Math.Max(0, value) }))));
        }
        if (clip.HasSound)
        {
            AddSequenceFields(WorkbenchTemplates.SoundInspector(new(
                new(clip.Muted, value => Update(clip with { Muted = value })),
                TimeValue(clip.FadeIn, value => Update(clip with { FadeIn = value })),
                TimeValue(clip.FadeOut, value => Update(clip with { FadeOut = value })))));
            InspectChannel(new(track, 0, 0, false, clip, Property: nameof(Clip.Volume)), UiLanguage.Resource("ChannelVolume"));
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video)
        {
            var focus = SequenceVector(UiLanguage.Resource("SequenceFocus"), clip.Focus,
                v => Update(clip with { Focus = new(Math.Clamp(v.X, 0, 1), Math.Clamp(v.Y, 0, 1)) }), "SequenceFocus");
            VariableBinding(focus, clip.Id, nameof(Clip.Focus));
        }
    }

    private void InspectTransform(Track track, Clip? clip)
    {
        void RenderField(Panel panel, string property, UiLabel label) =>
            InspectChannel(new(track, 0, 0, false, clip, Property: property), label, panel);
        InspectBuiltinEditor(properties, track, clip, null, nameof(ClipTransform), RenderField, () =>
        {
            foreach (var property in TransformChannels.Properties)
            {
                RenderField(properties, property, UiLanguage.Resource("Channel" + property));
            }
        });
        var transform = clip?.Transform ?? track.Transform;
        var blend = SequenceChoice(UiLanguage.Resource("SequenceBlend"), transform.BlendMode, "Blend", mode => SequenceEditor.Commit(s =>
            clip is null ? TimelineProperties.ChangeTrack(s, track.Id, t => t with { Transform = transform with { BlendMode = mode } })
                : TimelineProperties.ChangeClip(s, clip.Id, c => c with { Transform = transform with { BlendMode = mode } })));
        VariableBinding(blend, clip?.Id ?? track.Id, nameof(ClipTransform.BlendMode));
    }

    private void InspectKey(TimelineRow row, Keyframe key)
    {
        void Update(Keyframe next)
        {
            if (next.Time < 0 || next.Time > row.Duration(SequenceEditor.End))
            {
                throw new InvalidOperationException(UiLanguage.Get("SequenceKeyOutside"));
            }
            SequenceEditor.EditKey(row, key.Time, next);
        }
        UiLabel title = row.Label ?? UiLanguage.Resource("SequenceKey");
        if (row.Effect is { } effect && SequenceEditor.Graph(effect.GraphId) is { } graph &&
            TimelineEditorViewModel.Parameters(graph).FirstOrDefault(port => port.Id == row.Property) is { } parameter)
        {
            title = TimelineEditorViewModel.ParameterLabel(graph, parameter);
        }
        else if (row.Effect is null && row.Input is null && row.Property is not null && !RigChannels.IsChannel(row.Property))
        {
            title = UiLanguage.Resource("Channel" + row.Property);
        }
        Section("Curve", title, DeleteSelection("SequenceDeleteKey"));
        SequenceTime(UiLanguage.Resource("SequenceLocal"), key.Time, value => Update(key with { Time = value }));
        if (key.IsVector)
        {
            InspectVectorKey(row, key, Update);
        }
        else
        {
            SequenceNumber(UiLanguage.Resource("SequenceValue"), key.Value, value => Update(key with { Value = value }));
            SequenceChoice(UiLanguage.Resource("SequenceInterpolation"), key.Interpolation, "Interpolation", mode => Update(key with { Interpolation = mode }));
            if (key.Interpolation == InterpolationKind.Cubic)
            {
                SequenceNumber(UiLanguage.Resource("SequenceInTangent"), key.InTangent, value => Update(key with { InTangent = value }));
                SequenceNumber(UiLanguage.Resource("SequenceOutTangent"), key.OutTangent, value => Update(key with { OutTangent = value }));
            }
        }
    }

    private Grid InspectChannel(TimelineRow row, UiLabel title, Panel? panel = null)
    {
        void Write<T>(T value, bool insert, Action<TimelineRow, T, bool> change)
        {
            // Writing an instance keyframe also selects it. Keep the active tab so parameter editing can continue.
            editingEffectInput = row.Effect is not null || row.Input is not null;
            try
            {
                change(row, value, insert);
            }
            finally
            {
                editingEffectInput = false;
            }
        }

        double Time() => Math.Clamp(SequenceEditor.Now - row.Start, 0, row.Duration(SequenceEditor.End));
        Grid grid;
        if (SequenceEditor.VectorChannel(row) is { } fallback)
        {
            PropertyValue Sample() => row.Curve is { Keys.Length: > 0 } curve ? curve.EvaluateValue(Time()) : fallback;
            grid = SequenceChannels(title, Sample(), v => Write(v, false, SequenceEditor.SetVectorChannel), row.Property!,
                v => Write(v, true, SequenceEditor.SetVectorChannel), panel, row.Curve is null ? null : Sample,
                row.Layout(fallback.Count));
        }
        else
        {
            var basis = SequenceEditor.ChannelValue(row);
            double SampleNumber() => AnimationCurve.Sample(row.Curves, row.Property!, Time(), basis);
            grid = SequenceNumber(title, SampleNumber(), number => Write(number, false, SequenceEditor.SetChannel),
                number => Write(number, true, SequenceEditor.SetChannel), panel, row.Curve is null ? null : SampleNumber);
        }
        var bound = VariableBinding(grid, row.Effect?.Id ?? row.HostId, row.Property!, row.Input);
        if (!bound && row.Input?.Drivable != false && (row.Effect is not null || row.Property != nameof(Clip.Volume)))
        {
            AttachDrivers(row, title, grid, panel ?? properties);
        }
        return grid;
    }

    private Button DeleteSelection(string title)
    {
        var pin = buildingInspector;
        return WorkbenchIcon.Button("Trash", title, () =>
        {
            if (pin is not null && !ResolvePinnedSelection(pin))
            {
                return;
            }
            var target = pin?.Selection ?? SequenceEditor.Selection;
            if (target.EffectId.HasValue && !target.KeyTime.HasValue)
            {
                target = new(target.TrackId, target.ClipId);
            }
            if (pin is not null || target != SequenceEditor.Selection)
            {
                SequenceEditor.Select(target);
            }
            SequenceEditor.Delete();
        });
    }

    private Grid SequenceTime(UiLabel title, VideoTime value, Action<double> set, Action<double>? key = null,
        Panel? panel = null, Func<double>? sample = null, double? min = 0, double? max = null, bool asset = false) =>
        AddEntry(title, TimeValue(value, set, key, min, max, asset), panel, sample);

    private InspectorValue TimeValue(VideoTime value, Action<double> set, Action<double>? key = null,
        double? min = 0, double? max = null, bool asset = false)
    {
        double Read(string text)
        {
            if (!VideoTime.TryParse(text, Document.FrameRate, out var time) ||
                time.TotalSeconds < min || time.TotalSeconds > max)
            {
                throw new InvalidOperationException(UiLanguage.Get("Time.Invalid"));
            }
            return time.TotalSeconds;
        }

        return new InspectorValue(value.ToString("R"), text => SubmitValue(text, s => set(Read(s))),
            () => dragDocument is not null, key is null ? null : text => SubmitValue(text, s => key(Read(s))))
        {
            TimeRate = VideoFormats.FormatRate(Document.FrameRate), Number = set, Step = .01,
            Minimum = min ?? double.MinValue, Maximum = max ?? double.MaxValue, IsAsset = asset
        };
    }

    private Grid SequenceNumber(UiLabel title, double value, Action<double> set, Action<double>? key = null,
        Panel? panel = null, Func<double>? sample = null, bool mixed = false)
    {
        var model = NumberValue(title.Value, value, set, key, mixed);
        return AddEntry(title, model, panel, sample);
    }

    private void AddSequenceFields(StackPanel group)
    {
        properties.Children.Add(group);
        foreach (var row in group.Children.OfType<InspectorRow>())
        {
            if (row.Editor is InspectorEntry { DataContext: InspectorValue { Number: not null } model } entry)
            {
                EnableNumberDrag(row, entry, model);
            }
        }
    }

    private void AddSequenceNumber(InspectorRow row)
    {
        properties.Children.Add(row);
        EnableNumberDrag(row, (InspectorEntry)row.Editor!, (InspectorValue)row.DataContext!);
    }

    private void EnableNumberDrag(InspectorRow row, InspectorEntry entry, InspectorValue model)
    {
        if (model.TimeRate is not null)
        {
            entry.ShowTime(model);
        }
        var drag = row.EnableDrag(entry.Input, model.Step);
        if (model.MixedValue is { } initial)
        {
            UiLanguage.Bind(entry.Input, TextBox.PlaceholderTextProperty, "VectorMixed");
            drag.Fallback = () => initial;
        }
        drag.Minimum = model.Minimum;
        drag.Maximum = model.Maximum;
        if (model.IsAsset)
        {
            drag.Completed = number => SubmitValue(number.ToString("R"), _ => model.Number!(number));
        }
        else
        {
            BindSequenceDrag(drag, model.Number!);
        }
    }

    private InspectorValue NumberValue(string label, double value, Action<double> set, Action<double>? key = null,
        bool mixed = false)
    {
        static double Read(string text) => double.TryParse(text, out var result) && double.IsFinite(result) ? result :
            throw new InvalidOperationException(UiLanguage.Get("SequenceInvalidNumber"));
        (double minimum, double maximum) = label switch
        {
            "ChannelOpacity" or "ChannelReveal" or "ChannelStrokeEnd" => (0, 1),
            "ChannelVolume" => (0, double.MaxValue),
            "SequenceSpeed" => (Math.Min(value, .01), double.MaxValue),
            "LayerContentWidth" or "LayerContentHeight" => (1, double.MaxValue),
            "LineHeight" => (.5, 5),
            "ChannelFontSize" => (1, 8192),
            "ChannelTracking" => (-1024, 4096),
            "ChannelRise" => (-8192, 8192),
            "ChannelStrokeWidth" => (0, 2048),
            "ChannelRadius" => (0, 8192),
            "ChannelGlow" => (0, 128),
            "ChannelMaskWidth" or "ChannelMaskHeight" => (0, 32768),
            "ChannelMaskFeather" => (0, 256),
            _ => (double.MinValue, double.MaxValue)
        };
        return new InspectorValue(mixed ? "" : value.ToString("R"),
            text => SubmitValue(text, s => set(Read(s))), () => dragDocument is not null,
            key is null ? null : text => SubmitValue(text, s => key(Read(s))))
        {
            Number = set, Step = Increment(label), Minimum = minimum, Maximum = maximum, MixedValue = mixed ? value : null
        };
    }

    private void SubmitValue(string text, Action<string> change) => _ = RunAsync(() =>
    {
        change(text);
        return Task.CompletedTask;
    });

    private InspectorValue TextValue(string value, Action<string> set, Action<string>? key = null) =>
        new(value, text => SubmitValue(text, set), () => dragDocument is not null,
            key is null ? null : text => SubmitValue(text, key));

    private Grid SequenceText(UiLabel title, string value, Action<string> set, Action<string>? key = null, TextBox? input = null, Panel? panel = null,
        NumericDragLabel? drag = null, Func<double>? sample = null) =>
        AddEntry(title, TextValue(value, set, key), panel, sample, input, drag);

    private Grid AddEntry(UiLabel title, InspectorValue value, Panel? panel, Func<double>? sample,
        TextBox? input = null, NumericDragLabel? drag = null)
    {
        var entry = new InspectorEntry(value, input);
        var row = new InspectorRow(title, entry, drag: drag,
            minimumEditorWidth: entry.Input.InnerLeftContent is null ? 0 : 116);
        if (value.Number is not null)
        {
            EnableNumberDrag(row, entry, value);
        }
        if (sample is not null)
        {
            FollowPlayhead(entry.Input, () => value.Refresh(sample));
        }
        (panel ?? properties).Children.Add(row);
        return entry;
    }

    private InspectorRow SequenceFlag(UiLabel title, bool value, Action<bool> set, Panel? panel = null)
    {
        var row = new InspectorRow(title, WorkbenchTemplates.Toggle(new(value, set)));
        (panel ?? properties).Children.Add(row);
        return row;
    }

    private InspectorRow SequenceChoice<T>(UiLabel title, T value, string prefix, Action<T> set) where T : struct, Enum
    {
        var choices = Enum.GetValues<T>();
        var field = new ComboBox
        {
            ItemsSource = choices.Select(item => Choice(prefix + item)).ToArray(),
            SelectedIndex = Array.IndexOf(choices, value), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        field.SelectionChanged += (_, _) =>
        {
            if (field.SelectedIndex >= 0)
            {
                set(choices[field.SelectedIndex]);
            }
        };
        var row = new InspectorRow(title, field);
        properties.Children.Add(row);
        return row;
    }
}
