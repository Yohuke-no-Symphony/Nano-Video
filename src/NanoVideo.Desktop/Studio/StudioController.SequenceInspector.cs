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

    private bool ShowSequenceProperties()
    {
        var selection = SequenceEditor.Selection;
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
        if (selection.KeyTime is { } time && SequenceEditor.Channel(selection) is { } row &&
            row.Curve?.Keys.FirstOrDefault(k => Math.Abs(k.Time - time) < 1e-7) is { } key)
        {
            InspectKey(row, key);
        }
        else if (TimelineProperties.Instances(track).FirstOrDefault(e => e.Id == selection.EffectId) is { } effect)
        {
            InspectEffect(track, clip, effect, track.Transitions.FirstOrDefault(t => t.Id == selection.TransitionId));
        }
        else if (clip is not null)
        {
            InspectClip(track, clip);
        }
        else
        {
            InspectTrack(track);
        }
        if (locked)
        {
            foreach (var child in properties.Children.Skip(first))
            {
                child.IsEnabled = false;
            }
            var owner = Document.Sequence.Hierarchy(track).Last(t => t.Locked);
            properties.Children.Add(Button("解锁轨道", () => SequenceEditor.Commit(s =>
                TimelineProperties.ChangeTrack(s, owner.Id, t => t with { Locked = false }))));
        }
        return true;
    }

    private void InspectMarker(TimelineMarker marker)
    {
        void Update(TimelineMarker changed) => SequenceEditor.Commit(s => TimelineProperties.SetMarker(s, changed));
        Section("Marker", UiLanguage.Get("Marker" + marker.Kind), DeleteSelection("删除标记"));
        SequenceText("名称", marker.Name, value => Update(marker with { Name = value }));
        SequenceChoice("类型", marker.Kind, "Marker", kind => Update(marker with
        {
            Kind = kind, Duration = kind == MarkerKind.Region ? Math.Max(marker.Duration, 1) : 0
        }));
        SequenceNumber("开始时间", marker.Start, value => Update(marker with { Start = value }));
        if (marker.Kind == MarkerKind.Region)
        {
            SequenceNumber("时长", marker.Duration, value => Update(marker with { Duration = value }));
        }
        var color = InspectorRow.ColorValue($"#{marker.Color:X8}");
        SequenceText("颜色", color.Text!, value => Update(marker with { Color = Color.Parse(value).ToUInt32() }), input: color);
    }

    private void InspectTrack(Track track)
    {
        void Update(Track changed) => SequenceEditor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, _ => changed));
        Section("Layers", TimelineEditorViewModel.TrackName(track.Kind), DeleteSelection("删除空轨道"));
        SequenceText("名称", track.Name, value => Update(track with { Name = value }));
        SequenceFlag("锁定轨道", track.Locked, value => Update(track with { Locked = value }));
        SequenceFlag("显示", track.Visible, value => Update(track with { Visible = value }));
        SequenceFlag("静音", track.Muted, value => Update(track with { Muted = value }));
        SequenceFlag("独听", track.Solo, value => Update(track with { Solo = value }));
        InspectChannel(new(track, 0, 0, false, Property: nameof(Track.Volume)), UiLanguage.Get("ChannelVolume"));
        if (track.Kind == TrackKind.Group)
        {
            InspectTransform(track, null);
        }
    }

    private void InspectClip(Track track, Clip clip)
    {
        void Update(Clip changed) => SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id, _ => changed));
        Section("Timeline", "片段", DeleteSelection("删除片段"));
        InspectLayer(track, clip);
        InspectComposition(track, clip);
        SequenceText("名称", clip.Name, value => Update(clip with { Name = value }));
        SequenceNumber("开始时间", clip.Start, value => SequenceEditor.Commit(s =>
            TimelineEdit.Move(s, clip.Id, track.Id, value, SequenceEditor.Ripple, SequenceEditor.Overwrite)));
        SequenceNumber("时长", clip.Duration, value => SequenceEditor.Commit(s =>
            TimelineEdit.Resize(s, clip.Id, clip.Start, value, false, SequenceEditor.Ripple, SequenceEditor.Overwrite)));
        if (clip.Kind is ClipKind.Audio or ClipKind.Video or ClipKind.Midi or ClipKind.Composition)
        {
            SequenceNumber("播放速率", clip.Speed, value => SequenceEditor.Commit(s =>
                TimelineEdit.Resize(s, clip.Id, clip.Start, clip.Duration * clip.Speed / value, true,
                    SequenceEditor.Ripple, SequenceEditor.Overwrite)));
        }
        if (clip.HasSound)
        {
            SequenceFlag("静音", clip.Muted, value => Update(clip with { Muted = value }));
            SequenceNumber("淡入", clip.FadeIn, value => Update(clip with { FadeIn = value }));
            SequenceNumber("淡出", clip.FadeOut, value => Update(clip with { FadeOut = value }));
            InspectChannel(new(track, 0, 0, false, clip, Property: nameof(Clip.Volume)), UiLanguage.Get("ChannelVolume"));
        }
        if (clip.Kind == ClipKind.Video && clip.IncludeAudio)
        {
            properties.Children.Add(Button("分离音频", () => SequenceEditor.Extract(clip.Id)));
        }
        if (clip.Kind is ClipKind.Image or ClipKind.Video)
        {
            SequenceNumber("焦点 X", clip.FocusX, v => Update(clip with { FocusX = Math.Clamp(v, 0, 1) }));
            SequenceNumber("焦点 Y", clip.FocusY, v => Update(clip with { FocusY = Math.Clamp(v, 0, 1) }));
        }
        if (clip.HasPicture)
        {
            InspectTransform(track, clip);
        }
    }

    private void InspectTransform(Track track, Clip? clip)
    {
        Section("Screen", "基础变换", WorkbenchIcon.Button("Plus", "添加变换特效",
            () => SequenceEditor.AddTransform(clip?.Id ?? track.Id)));
        foreach (var property in TransformChannels.Properties)
        {
            InspectChannel(new(track, 0, 0, false, clip, Property: property), UiLanguage.Get("Channel" + property));
        }
        var transform = clip?.Transform ?? track.Transform;
        SequenceChoice("混合模式", transform.BlendMode, "Blend", mode => SequenceEditor.Commit(s =>
            clip is null ? TimelineProperties.ChangeTrack(s, track.Id, t => t with { Transform = transform with { BlendMode = mode } })
                : TimelineProperties.ChangeClip(s, clip.Id, c => c with { Transform = transform with { BlendMode = mode } })));
        var instances = clip?.Effects ?? track.Effects;
        if (instances.Length != 0 || clip?.Generator is not null)
        {
            Section("Effect", "特效");
            foreach (var effect in clip?.Generator is { } generator ? instances.Reverse().Append(generator) : instances.Reverse())
            {
                var graph = SequenceEditor.Graph(effect.GraphId);
                var select = Button(graph?.Name ?? "丢失的特效", () => SequenceEditor.Select(new(track.Id, clip?.Id, effect.Id)));
                select.HorizontalAlignment = HorizontalAlignment.Stretch;
                properties.Children.Add(select);
            }
        }
    }

    private void InspectKey(TimelineRow row, Keyframe key)
    {
        void Update(Keyframe next)
        {
            if (next.Time < 0 || next.Time > row.Duration(SequenceEditor.End))
            {
                throw new InvalidOperationException(UiLanguage.Translate("关键帧超出范围"));
            }
            SequenceEditor.EditKey(row, key.Time, next);
        }
        Section("Curve", row.Label ?? "关键帧", DeleteSelection("删除关键帧"));
        SequenceNumber("局部时间", key.Time, value => Update(key with { Time = value }));
        SequenceNumber("数值", key.Value, value => Update(key with { Value = value }));
        SequenceChoice("插值", key.Interpolation, "Interpolation", mode => Update(key with { Interpolation = mode }));
        if (key.Interpolation == InterpolationKind.Cubic)
        {
            SequenceNumber("入切线", key.InTangent, value => Update(key with { InTangent = value }));
            SequenceNumber("出切线", key.OutTangent, value => Update(key with { OutTangent = value }));
        }
        properties.Children.Add(Button("返回片段或轨道", () => SequenceEditor.Select(new(row.Track.Id, row.Clip?.Id))));
    }

    private void InspectChannel(TimelineRow row, string title)
    {
        var time = Math.Clamp(SequenceEditor.Now - row.Start, 0, row.Duration(SequenceEditor.End));
        var value = row.Curve?.Evaluate(time) ?? SequenceEditor.ChannelValue(row);
        SequenceNumber(title, value, number => SequenceEditor.SetChannel(row, number, false),
            number => SequenceEditor.SetChannel(row, number, true));
    }

    private Button DeleteSelection(string title) => WorkbenchIcon.Button("Trash", title, SequenceEditor.Delete);

    private void SequenceNumber(string title, double value, Action<double> set, Action<double>? key = null)
    {
        static double Read(string text) => double.TryParse(text, out var result) && double.IsFinite(result) ? result :
            throw new InvalidOperationException(UiLanguage.Translate("请输入有效数字"));
        SequenceText(title, value.ToString("G12"), text => set(Read(text)), key is null ? null : text => key(Read(text)));
    }

    private void SequenceText(string title, string value, Action<string> set, Action<string>? key = null, TextBox? input = null)
    {
        input ??= new TextBox { Text = value, MinWidth = 36, FontSize = 12, Padding = new(5, 3) };
        void Submit(Action<string> change) => _ = RunAsync(() =>
        {
            change(input.Text?.Trim() ?? "");
            return Task.CompletedTask;
        });
        var apply = WorkbenchIcon.Button("Check", "应用", () => Submit(set));
        apply.IsVisible = false;
        input.TextChanged += (_, _) => apply.IsVisible = input.Text != value;
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Submit(set);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                input.Text = value;
                e.Handled = true;
            }
        };
        var grid = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Children = { input, apply } };
        Grid.SetColumn(apply, 1);
        if (key is not null)
        {
            var add = WorkbenchIcon.Button("Keyframe", "添加关键帧", () => Submit(key));
            Grid.SetColumn(add, 2);
            grid.Children.Add(add);
        }
        properties.Children.Add(new InspectorRow(UiLanguage.Translate(title), grid));
    }

    private void SequenceFlag(string title, bool value, Action<bool> set)
    {
        var field = new CheckBox { IsChecked = value };
        field.Click += (_, _) => set(field.IsChecked == true);
        properties.Children.Add(new InspectorRow(UiLanguage.Translate(title), field));
    }

    private void SequenceChoice<T>(string title, T value, string prefix, Action<T> set) where T : struct, Enum
    {
        var choices = Enum.GetValues<T>();
        var field = new ComboBox
        {
            ItemsSource = choices.Select(item => UiLanguage.Get(prefix + item)).ToArray(),
            SelectedIndex = Array.IndexOf(choices, value), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        field.SelectionChanged += (_, _) =>
        {
            if (field.SelectedIndex >= 0)
            {
                set(choices[field.SelectedIndex]);
            }
        };
        properties.Children.Add(new InspectorRow(UiLanguage.Translate(title), field));
    }
}
