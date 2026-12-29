using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly HashSet<PropertyReference> expandedDrivers = [];

    private (Button Button, DriverStackView? Stack) AttachDrivers(TimelineRow row, UiLabel title, Grid field, Panel panel)
    {
        var address = new PropertyReference(row.Effect?.Id ?? row.HostId, row.Property!);
        var drivers = (row.Effect?.Drivers ?? row.Clip?.Drivers ?? row.Track.Drivers).GetValueOrDefault(address.Property, []);
        var sequence = Document.Sequence;
        var baked = (row.Effect?.Bakes ?? row.Clip?.Bakes ?? row.Track.Bakes).ContainsKey(address.Property);
        var button = WorkbenchIcon.Button("Link", drivers.Length == 0 ? "DriverAddStep" : "DriverManage", () => Edit(null));
        button.Name = "PropertyDrivers";
        button.Opacity = drivers.Length == 0 ? .65 : 1;
        Grid.SetColumn(button, field.ColumnDefinitions.Count);
        field.ColumnDefinitions.Add(new(GridLength.Auto));
        field.Children.Add(button);

        void Edit(PropertyDriver? driver) => _ = RunAsync(async () =>
        {
            var count = SequenceEditor.VectorChannel(row) is not null ? 2 : 1;
            DriverSource[] Choices() => DriverSources().Where(s => s.Address != address).ToArray();
            async Task<DriverSource[]> Manage(Window owner, Guid? id)
            {
                await ManageMusicAsync(id, owner);
                if (sequence with { Controllers = Document.Sequence.Controllers } == Document.Sequence)
                {
                    sequence = Document.Sequence;
                }
                return Choices();
            }
            var dialog = DriverDialog(title, driver, Choices(), count, next =>
            {
                var list = driver is null ? [.. drivers, next] : drivers.Select(d => d.Id == next.Id ? next : d).ToArray();
                if (sequence != Document.Sequence)
                {
                    throw new InvalidOperationException(UiLanguage.Get("DriverSequenceChanged"));
                }
                expandedDrivers.Add(address);
                SequenceEditor.SetDrivers(row, list);
            }, Manage);
            await dialog.ShowDialog(Window);
        });

        if (drivers.Length == 0 && !baked)
        {
            return (button, null);
        }
        void Change(PropertyDriver[] updated)
        {
            try
            {
                if (sequence != Document.Sequence)
                {
                    throw new InvalidOperationException(UiLanguage.Get("DriverSequenceChanged"));
                }
                SequenceEditor.SetDrivers(row, updated);
            }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                transport.Status = error.Message;
            }
        }
        void Remember(bool open)
        {
            if (open)
            {
                expandedDrivers.Add(address);
            }
            else
            {
                expandedDrivers.Remove(address);
            }
        }
        string Describe(PropertyDriver driver) => driver switch
        {
            { Operation: DriverOperation.Clamp } => $"{driver.Minimum} … {driver.Maximum}",
            { Source: null, ControllerId: null } => driver.Value.ToString(),
            _ => DriverSources().FirstOrDefault(s => s.Matches(driver))?.Label ?? UiLanguage.Get("SequenceMissing")
        };
        var model = new DriverStackViewModel(drivers, expandedDrivers.Contains(address), Remember, Describe, Change, Edit)
        {
            IsBaked = baked, CanBake = drivers.Any(d => d.Enabled),
            Bake = new(() => _ = RunAsync(() => BakeAsync(row, title, address, drivers.Length))),
            EditBake = new(() => _ = RunAsync(() => EditBakeAsync(title, address, SequenceEditor.Now - row.Start))),
            Restore = new(() => _ = RunAsync(() => RestoreDriversAsync(address)))
        };
        var view = new DriverStackView { DataContext = model };
        button.Command = model.Expand;
        button.Classes.Add("primary");
        void Refresh() => model.Update(SequenceEditor.Result(row, out var error), error);
        Refresh();
        FollowPlayhead(view, Refresh);
        view.AttachedToVisualTree += (_, _) =>
        {
            SequenceEditor.FieldPreviewChanged += Refresh;
            SequenceEditor.ResultsChanged += Refresh;
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            SequenceEditor.FieldPreviewChanged -= Refresh;
            SequenceEditor.ResultsChanged -= Refresh;
        };
        panel.Children.Add(view);
        return (button, view);
    }

    private IEnumerable<DriverSource> DriverSources()
    {
        foreach (var source in MusicSources())
        {
            yield return source;
        }
        foreach (var source in ComponentOutputs())
        {
            yield return source;
        }
        var defaults = SequenceEditor.PropertyDefaults().ToLookup(p => p.Key.ObjectId);
        IEnumerable<DriverSource> Channels(string owner, Guid id, Clip? clip)
        {
            var keys = clip is null ? TransformChannels.Properties.AsEnumerable()
                : TransformChannels.Properties.Concat(LayerChannels.Properties(clip));
            foreach (var key in keys)
            {
                var vector = TransformChannels.IsVector(key) || key is "ShadowOffset" or "MaskOffset";
                yield return new($"{owner} · {UiLanguage.Get("Channel" + key)}", vector ? 2 : 1, new(id, key));
            }
        }
        IEnumerable<DriverSource> Inputs(string owner, EffectInstance effect)
        {
            var name = $"{owner} · {SequenceEditor.EffectTitle(effect)}";
            if (effect.Material is not null)
            {
                var keys = defaults[effect.Id].ToDictionary(p => p.Key.Property, p => p.Value.Count);
                foreach (var key in effect.Parameters.Keys)
                {
                    keys[key] = 1;
                }
                foreach (var key in effect.VectorParameters.Keys)
                {
                    keys[key] = 2;
                }
                foreach (var (key, count) in keys)
                {
                    yield return new($"{name} · {key}", count, new(effect.Id, key));
                }
            }
            else if (SequenceEditor.Graph(effect.GraphId) is { } graph)
            {
                foreach (var port in TimelineEditorViewModel.Parameters(graph))
                {
                    var label = TimelineEditorViewModel.ParameterLabel(graph, port);
                    yield return new($"{name} · {label}", port.Type == "Vector2" ? 2 : 1, new(effect.Id, port.Id));
                }
            }
        }

        foreach (var track in Document.Sequence.Tracks)
        {
            if (track.Kind == TrackKind.Group)
            {
                foreach (var source in Channels(track.Name, track.Id, null))
                {
                    yield return source;
                }
            }
            foreach (var effect in track.Effects.Concat(track.Transitions.Select(t => t.Effect)))
            {
                foreach (var source in Inputs(track.Name, effect))
                {
                    yield return source;
                }
            }
            foreach (var clip in track.Clips.Where(c => c.HasPicture))
            {
                var owner = $"{track.Name} / {clip.Name}";
                foreach (var source in Channels(owner, clip.Id, clip))
                {
                    yield return source;
                }
                foreach (var effect in clip.Generator is null ? clip.Effects : clip.Effects.Prepend(clip.Generator))
                {
                    foreach (var source in Inputs(owner, effect))
                    {
                        yield return source;
                    }
                }
            }
        }
    }
}
