using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task BakeAsync(TimelineRow row, UiLabel title, PropertyReference address, int count)
    {
        if (File is not { } file || row.Locked || TimelineProperties.IsLocked(Document.Sequence, row.Track))
        {
            return;
        }
        if (HasBlockingError)
        {
            throw new InvalidOperationException(CompilationStatus);
        }
        await RequestProjectTrustAsync();
        if (!trust.Allows(Document) || File != file)
        {
            return;
        }
        var duration = row.Duration(SequenceEditor.End);
        var rate = Document.FrameRate;
        var dialog = BakeDialog(title, count, duration, rate.Numerator / (double)rate.Denominator);
        var settings = await dialog.ShowDialog<(double Start, double End, double Rate)?>(Window);
        if (settings is not { } range)
        {
            return;
        }
        if (File != file || !trust.Allows(Document) || HasBlockingError)
        {
            throw new InvalidOperationException(UiLanguage.Get("DriverSequenceChanged"));
        }
        var trusted = trust.IsTrusted;
        var sink = LogSink("Preview");
        var next = await Operations.RunAsync("Tasks.Bake", context => Task.Run(async () =>
        {
            var token = context.CancellationToken;
            using var renderer = await FramePipeline.LoadAsync(file, token, trusted);
            renderer.ScriptLogged += sink;
            var result = await renderer.BakeAsync(address, row.Start, range.Start, range.End, range.Rate,
                token, new BakeProgress(context));
            context.EnterCommit();
            return result;
        }, context.CancellationToken), canCancel: true);
        if (File != file)
        {
            throw new InvalidOperationException(UiLanguage.Get("DriverSequenceChanged"));
        }
        SequenceEditor.Commit(_ => next);
    }

    internal static Window BakeDialog(UiLabel title, int count, double duration, double rate)
    {
        var range = new DriverValueEditor("DriverBakeRange", 2, new(0, duration)) { Name = "BakeRange" };
        var frequency = new DriverValueEditor("DriverBakeFrequency", 1, rate) { Name = "BakeFrequency" };
        var error = BakeError();
        var body = Column(Label(UiLanguage.Resource("DriverBakeNote", title, count)),
            new InspectorRow(UiLanguage.Resource("DriverBakeRange"), range),
            new InspectorRow(UiLanguage.Resource("DriverBakeFrequency"), frequency), error);
        var dialog = Dialog(UiLanguage.Get("DriverBake"), body);
        void Submit()
        {
            try
            {
                var bounds = range.Read();
                var hz = frequency.Read().Scalar;
                if (bounds.X < 0 || bounds.Y <= bounds.X || bounds.Y > duration || hz <= 0 ||
                    Math.Ceiling((bounds.Y - bounds.X) * hz) > Array.MaxLength - 1)
                {
                    throw new InvalidDataException(UiLanguage.Get("DriverBakeInvalid"));
                }
                dialog.Close((bounds.X, bounds.Y, hz));
            }
            catch (InvalidDataException exception)
            {
                error.Text = exception.Message;
                error.IsVisible = true;
            }
        }
        var cancel = Button(UiLanguage.Resource("Cancel"), dialog.Close);
        cancel.IsCancel = true;
        var confirm = Button(UiLanguage.Resource("DriverBake"), Submit, true);
        confirm.Name = "BakeApply";
        confirm.IsDefault = true;
        body.Children.Add(Row(cancel, confirm));
        return dialog;
    }

    private async Task EditBakeAsync(UiLabel title, PropertyReference address, double time)
    {
        var sequence = Document.Sequence;
        var dialog = BakedKeysDialog(title, sequence, address, time);
        if (await dialog.ShowDialog<TimelineSequence?>(Window) is { } result)
        {
            if (sequence != Document.Sequence)
            {
                throw new InvalidOperationException(UiLanguage.Get("DriverSequenceChanged"));
            }
            SequenceEditor.Commit(_ => result);
        }
    }

    internal static Window BakedKeysDialog(UiLabel title, TimelineSequence sequence, PropertyReference address, double time)
    {
        var layers = DriverBake.Get(sequence, address);
        var ranges = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = layers.Select(b => UiLanguage.Format("DriverKeys", b.Range.In, b.Range.Out,
                b.Channels[0].Keys.Length)).ToArray()
        };
        var keys = new ComboBox { Name = "BakeKeys", HorizontalAlignment = HorizontalAlignment.Stretch };
        var at = new DriverValueEditor("DriverKeyAt", 1, time) { Name = "BakeKeyAt" };
        var first = layers[0];
        var value = new DriverValueEditor("DriverAmount", first.Channels.Length, first.Evaluate(first.Range.In))
        {
            Name = "BakeKeyValue"
        };
        var error = BakeError();
        var body = Column(ranges, keys, new InspectorRow(UiLanguage.Resource("DriverKeyAt"), at),
            new InspectorRow(UiLanguage.Resource("DriverAmount"), value), error);
        var dialog = Dialog(UiLanguage.Format("DriverNotice", title, UiLanguage.Get("DriverBaked")), body);
        void Submit(bool remove)
        {
            try
            {
                var position = at.Read().Scalar;
                var layer = layers[ranges.SelectedIndex];
                if (position < layer.Range.In || position > layer.Range.Out ||
                    remove && layer.Channels[0].KeyAt(position) is null)
                {
                    throw new InvalidDataException(UiLanguage.Get("SequenceInvalidKeyframe"));
                }
                dialog.Close(remove ? DriverBake.RemoveKey(sequence, address, position)
                    : DriverBake.SetKey(sequence, address, position, value.Read()));
            }
            catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                error.Text = exception.Message;
                error.IsVisible = true;
            }
        }
        var cancel = Button(UiLanguage.Resource("Cancel"), dialog.Close);
        cancel.IsCancel = true;
        var update = Button(UiLanguage.Resource("DriverKeyEdit"), () => Submit(false), true);
        update.Name = "BakeKeyApply";
        update.IsDefault = true;
        var delete = Button(UiLanguage.Resource("DriverKeyRemove"), () => Submit(true));
        delete.Name = "BakeKeyRemove";
        body.Children.Add(Row(cancel, delete, update));
        keys.SelectionChanged += (_, _) =>
        {
            if (keys.SelectedItem is Keyframe frame && ranges.SelectedIndex >= 0)
            {
                var layer = layers[ranges.SelectedIndex];
                at.SetValue(frame.Time);
                value.SetValue(layer.Evaluate(frame.Time));
                delete.IsEnabled = frame.Time > layer.Range.In && frame.Time < layer.Range.Out;
                error.IsVisible = false;
            }
        };
        ranges.SelectionChanged += (_, _) =>
        {
            if (ranges.SelectedIndex >= 0)
            {
                var frames = layers[ranges.SelectedIndex].Channels[0].Keys;
                keys.ItemsSource = frames;
                keys.SelectedItem = frames.MinBy(frame => Math.Abs(frame.Time - time));
            }
        };
        ranges.SelectedIndex = Enumerable.Range(0, layers.Count).MinBy(i =>
            Math.Abs(Math.Clamp(time, layers[i].Range.In, layers[i].Range.Out) - time));
        return dialog;
    }

    private static TextBlock BakeError() => new()
    {
        TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = Brush.Parse("#E5AC74")
    };

    private async Task RestoreDriversAsync(PropertyReference address)
    {
        var sequence = Document.Sequence;
        if (await Choose(Window, UiLanguage.Get("DriverRestore"), UiLanguage.Get("DriverRestoreNote"),
                UiLanguage.Get("Cancel"), UiLanguage.Get("DriverRestore")) == 2 && sequence == Document.Sequence)
        {
            SequenceEditor.Commit(s => DriverBake.Restore(s, address));
        }
    }
}
