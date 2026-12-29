using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InstanceAnimation(Panel panel, Clip clip, CompositionField field, CompositionField[] fields)
    {
        var address = field.Address;
        var local = CompositionProperties.Local(clip, address) ?? new(address);
        var manual = local.Value ?? field.Value!.Value;
        var keys = local.Keys ?? field.Keys;
        var drivers = CompositionProperties.Drivers(field.Drivers, local);
        var clock = new CompositionClock(Document, clip, address);
        if (keys.Length != 0 || drivers.Length != 0)
        {
            panel.Children.Add(Label(UiLanguage.Resource("CompositionManual"), 11));
        }
        if (field.Animatable)
        {
            InstanceCurve(panel, clip, address, local, manual, keys, clock);
        }
        if (!field.Drivable)
        {
            return;
        }
        void Edit(Func<CompositionOverride, CompositionOverride> change) => ChangeInstance(clip, address, change);
        var offset = local.Offset ?? new PropertyValue(0, 0, 0, 0, manual.Count);
        var grid = InstanceNumber(panel, UiLanguage.Resource("CompositionOffset"), address.Target.Property, offset,
            amount => Edit(p => p with { Offset = amount }));
        AutomationProperties.SetAutomationId(grid, "CompositionOffset");
        if (local.Offset.HasValue)
        {
            AddRestore(grid, "CompositionResetOffset", () => Edit(p => p with { Offset = null }));
        }
        if (local.Drivers is not null)
        {
            panel.Children.Add(InspectorRow.Description(UiLanguage.Resource("CompositionLocalOrder")));
        }
        var sequence = Document.Sequence;
        var related = fields.Where(f => f.Drivable && f.Value.HasValue &&
            f.Address.InstancePath.AsSpan().SequenceEqual(address.InstancePath)).ToArray();
        var defaults = related.ToDictionary(f => f.Address.Target, f => f.Value!.Value);
        var sources = related.Where(f => f.Address != address).Select(f => new DriverSource(
            $"{f.Owner} · {CompositionFieldPicker.Label(f)}", f.Value!.Value.Count, f.Address.Target))
            .Concat(MusicSources(clock.Context))
            .Concat(ComponentOutputs(clock.Context))
            .ToArray();
        void Commit(PropertyDriver[] updated, bool localOrder)
        {
            if (sequence != Document.Sequence)
            {
                throw new InvalidOperationException(UiLanguage.Get("DriverSequenceChanged"));
            }
            Edit(p => CompositionProperties.ChangeDrivers(p, field.Drivers, updated, localOrder));
        }
        void Change(PropertyDriver[] updated) => _ = RunAsync(async () =>
        {
            var reorder = local.Drivers is null && CompositionProperties.RequiresLocalOrder(field.Drivers, updated);
            if (reorder && await Choose(Window, UiLanguage.Get("CompositionLocalOrder"), UiLanguage.Get("CompositionDriverOrder"),
                UiLanguage.Get("Apply"), UiLanguage.Get("Cancel")) != 1)
            {
                return;
            }
            Commit(updated, reorder);
        });
        void Open(PropertyDriver? step) => _ = RunAsync(async () =>
        {
            var dialog = DriverDialog(CompositionFieldPicker.Label(field), step, sources, manual.Count, next =>
                Commit(step is null ? [.. drivers, next] : drivers.Select(d => d.Id == next.Id ? next : d).ToArray(), false));
            await dialog.ShowDialog(Window);
        });
        var actions = new Grid { ColumnDefinitions = new("*") };
        if (drivers.Length == 0)
        {
            actions.Children.Add(Button(UiLanguage.Resource("DriverAddStep"), () => Open(null)));
        }
        if (local.HasDrivers)
        {
            AddRestore(actions, "CompositionResetDrivers", () => Edit(p => p.InheritDrivers()));
        }
        if (actions.Children.Count != 0)
        {
            panel.Children.Add(actions);
        }
        if (drivers.Length == 0)
        {
            return;
        }
        string Describe(PropertyDriver driver) => driver.Source is null && driver.ControllerId is null
            ? driver.Value.ToString() : sources.FirstOrDefault(s => s.Matches(driver))?.Label ?? UiLanguage.Get("MusicMissing");
        var model = new DriverStackViewModel(drivers, true, _ => { }, Describe, Change, Open);
        var view = new DriverStackView { DataContext = model };
        void Refresh()
        {
            var ready = SequenceEditor.Pipeline?.InstanceResult(sequence, SequenceEditor.Properties(true)!.Time, clip.Id, address);
            if (ready is not null)
            {
                model.Update(ready, null);
                return;
            }
            // 未显示的帧仍允许编辑手工曲线。信号只读取预览已经发布的结果。
            var pending = false;
            var frame = new PropertyFrame(clock.Context.Sequence, clock.Timeline(SequenceEditor.Now),
                id => defaults.TryGetValue(id, out var value) ? value : null, signal =>
                {
                    pending = sources.Any(source => source.Matches(signal.Driver));
                    return null;
                });
            frame.TryEvaluate(address.Target, out var result, out var error, manual);
            model.Update(result, pending ? null : error);
            if (pending)
            {
                model.Result = "—";
            }
        }
        FollowPlayhead(view, Refresh);
        view.AttachedToVisualTree += (_, _) => SequenceEditor.ResultsChanged += Refresh;
        view.DetachedFromVisualTree += (_, _) => SequenceEditor.ResultsChanged -= Refresh;
        panel.Children.Add(view);
    }

    private void InstanceCurve(Panel panel, Clip clip, CompositionAddress address, CompositionOverride local,
        PropertyValue manual, Keyframe[] keys, CompositionClock clock)
    {
        void Save(Keyframe[]? updated) => ChangeInstance(clip, address, p => p with { Keys = updated });
        var title = InspectorRow.Description(UiLanguage.Resource("CompositionCurve", keys.Length));
        var controls = new Grid { ColumnDefinitions = new("*,Auto"), Children = { title } };
        var add = WorkbenchIcon.Button("Keyframe", "SequenceAddKey", () =>
        {
            var time = clock.Local(SequenceEditor.Now);
            var curve = new AnimationCurve(address.Target.Property, keys);
            if (curve.KeyAt(time) is not null)
            {
                return;
            }
            if (manual.Count == 2 && keys.Length > 0)
            {
                Save(curve.InsertVectorKey(time).Keys);
                return;
            }
            var key = manual.Count == 2 ? new Keyframe(time, manual.Vector)
                : new Keyframe(time, keys.Length == 0 ? manual.X : curve.Evaluate(time));
            Save(keys.Append(key).OrderBy(k => k.Time).ToArray());
        });
        add.Name = "CompositionAddKey";
        Grid.SetColumn(add, 1);
        controls.Children.Add(add);
        if (local.Keys is not null)
        {
            AddRestore(controls, "CompositionResetCurve", () => Save(null));
        }
        panel.Children.Add(controls);
        if (keys.Length == 0)
        {
            return;
        }
        var picker = new ComboBox
        {
            Name = "CompositionKey", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = keys.Select(k => $"{k.Time:0.#####} s").ToArray(),
            SelectedIndex = Math.Max(0, Array.FindLastIndex(keys, k => k.Time <= clock.Local(SequenceEditor.Now)))
        };
        var remove = WorkbenchIcon.Button("Trash", "SequenceDeleteKey", () =>
            Save(keys.Where((_, i) => i != picker.SelectedIndex).ToArray()));
        Grid.SetColumn(remove, 1);
        panel.Children.Add(new Grid { ColumnDefinitions = new("*,Auto"), Children = { picker, remove } });
        var body = new StackPanel { Spacing = 5 };
        panel.Children.Add(body);
        void Select()
        {
            if (picker.SelectedIndex < 0)
            {
                return;
            }
            var item = keys[picker.SelectedIndex];
            void Update(Keyframe changed) => Save(keys.Select(k => k == item ? changed : k).OrderBy(k => k.Time).ToArray());
            body.Children.Clear();
            SequenceNumber(UiLanguage.Resource("SequenceLocal"), item.Time, time => Update(item with { Time = time }), panel: body);
            InstanceNumber(body, UiLanguage.Resource("SequenceValue"), address.Target.Property,
                item.IsVector ? new PropertyValue(item.Vector) : new PropertyValue(item.Value),
                value => Update(item.IsVector ? item with { Vector = value.Vector } : item with { Value = value.X }));
            var options = Enum.GetValues<InterpolationKind>();
            var names = options.Select(value => UiLanguage.Get("Interpolation" + value)).ToArray();
            SelectOption(body, UiLanguage.Resource("SequenceInterpolation"), names, Array.IndexOf(options, item.Interpolation),
                index => Update(item with { Interpolation = options[index] }));
            if (item.IsVector)
            {
                SelectOption(body, UiLanguage.Get("SequenceInterpolation") + " Y", names, Array.IndexOf(options, item.InterpolationY),
                    index => Update(item with { InterpolationY = options[index] }));
            }
        }
        picker.SelectionChanged += (_, _) => Select();
        Select();
    }
}
