using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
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
        var dialog = BakeDialog(title, count, duration, rate.Numerator / (double)rate.Denominator, rate);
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

    internal static Window BakeDialog(UiLabel title, int count, VideoTime duration, double rate, FrameRate? frameRate = null)
    {
        var body = new BakeRangeView();
        UiLanguage.Bind(body.Note, TextBlock.TextProperty, "DriverBakeNote", title, count);
        var range = body.BakeRange;
        range.ConfigureTime("DriverBakeRange", frameRate, VideoTime.Zero, duration);
        var frequency = body.BakeFrequency;
        frequency.Configure("DriverBakeFrequency", 1, rate);
        var error = body.Error;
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
        body.Cancel.Command = new RelayCommand(dialog.Close);
        body.BakeApply.Command = new RelayCommand(Submit);
        return dialog;
    }

    private async Task EditBakeAsync(UiLabel title, PropertyReference address, double time)
    {
        var sequence = Document.Sequence;
        var dialog = BakedKeysDialog(title, sequence, address, time, Document.FrameRate);
        if (await dialog.ShowDialog<TimelineSequence?>(Window) is { } result)
        {
            if (sequence != Document.Sequence)
            {
                throw new InvalidOperationException(UiLanguage.Get("DriverSequenceChanged"));
            }
            SequenceEditor.Commit(_ => result);
        }
    }

    internal static Window BakedKeysDialog(UiLabel title, TimelineSequence sequence, PropertyReference address, VideoTime time,
        FrameRate? frameRate = null)
    {
        var layers = DriverBake.Get(sequence, address);
        var body = new BakeKeyView();
        var ranges = body.Ranges;
        ranges.ItemsSource = layers.Select(b => UiLanguage.Format("DriverKeys", VideoTime.FromSeconds(b.Range.In).Format(),
            VideoTime.FromSeconds(b.Range.Out).Format(),
            b.Channels[0].Keys.Length)).ToArray();
        var keys = body.BakeKeys;
        keys.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Keyframe>((key, _) =>
            new TextBlock { Text = key.Time.Format() });
        var at = body.BakeKeyAt;
        at.ConfigureTime("DriverKeyAt", frameRate, time);
        var first = layers[0];
        var value = body.BakeKeyValue;
        value.Configure("DriverAmount", first.Channels.Length, first.Evaluate(first.Range.In));
        var error = body.Error;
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
        body.Cancel.Command = new RelayCommand(dialog.Close);
        body.BakeKeyApply.Command = new RelayCommand(() => Submit(false));
        var delete = body.BakeKeyRemove;
        delete.Command = new RelayCommand(() => Submit(true));
        keys.SelectionChanged += (_, _) =>
        {
            if (keys.SelectedItem is Keyframe frame && ranges.SelectedIndex >= 0)
            {
                var layer = layers[ranges.SelectedIndex];
                at.SetValue(frame.Time.TotalSeconds);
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
