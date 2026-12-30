using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Workbench.WorkbenchIcon;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TransportBar : UserControl
{
    private static readonly IBrush accent = Brush.Parse("#73D8C1");
    private static readonly IBrush muted = Brush.Parse("#ABB4B9");

    public TransportBar(PlaybackViewModel model, bool preview, Control tools)
    {
        var first = Button("ToStart", "ToStart", () => model.Seek(0));
        var last = Button("ToEnd", "ToEnd", () => model.Seek(model.Range.Duration));
        var previous = Button("Previous", "Previous", () => model.Step(-1));
        var next = Button("Next", "Next", () => model.Step(1));
        var play = Button("Play", "SequencePlay", model.Toggle);
        play.Name = preview ? "PreviewPlay" : "TimelinePlay";
        var icon = (WorkbenchIcon)play.Content!;
        icon.Foreground = accent;
        icon.Width = icon.Height = 20;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
            Children = { first, previous, play, next, last }
        };
        var clock = Text("00:00.000", accent);
        clock.Name = preview ? "PreviewTime" : "TimelineTime";
        clock.FontFamily = new("Menlo, Consolas, monospace");
        clock.Margin = new(9, 0, 0, 0);
        var length = Text("", muted);
        length.FontFamily = clock.FontFamily;
        var beat = Text("", muted);
        beat.Name = "TimelineBeat";
        var source = preview ? null : BeatSourceMenu(model);
        var info = Text("", muted);
        info.Margin = new(8, 0, 6, 0);
        var time = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { clock, length }
        };
        if (source is not null)
        {
            time.Children.Add(source);
            time.Children.Add(beat);
        }
        var panel = new Grid
        {
            ColumnDefinitions = new("Auto,Auto,*,Auto"), Margin = new(5, 0), ClipToBounds = true,
            Children = { buttons, time, info, tools }
        };
        Grid.SetColumn(time, 1);
        Grid.SetColumn(info, 2);
        Grid.SetColumn(tools, 3);
        Content = panel;
        Background = Brush.Parse("#242629");
        Height = 34;

        void Layout()
        {
            var width = Bounds.Width;
            first.IsVisible = last.IsVisible = !preview && width >= 365;
            if (preview)
            {
                // Keep both preview selectors reachable as their localized captions and rates change.
                var available = width - panel.Margin.Left - panel.Margin.Right - tools.DesiredSize.Width;
                previous.IsVisible = next.IsVisible = available >= 90;
                clock.IsVisible = available >= 178;
                info.IsVisible = available >= 282;
            }
            else
            {
                previous.IsVisible = next.IsVisible = width >= 285;
                clock.IsVisible = width >= 365 || width is >= 162 and < 216;
            }
            length.IsVisible = !preview && width >= 506;
            if (source is not null)
            {
                source.IsVisible = width >= 575 && model.BeatTracks.Count > 0 && model.Status.Length == 0;
                beat.IsVisible = source.IsVisible && width >= 750;
            }
        }

        void Refresh()
        {
            play.IsEnabled = model.CanPlay || model.Playing;
            first.IsEnabled = previous.IsEnabled = model.Position > 0;
            last.IsEnabled = next.IsEnabled = model.Position < model.Range.Duration;
            clock.Text = TimelineRange.Format(model.Position);
            length.Text = "/  " + TimelineRange.Format(model.Range.Duration);
            beat.Text = model.Beat;
            if (source?.Content is WorkbenchIcon note)
            {
                note.Foreground = model.BeatTrackId.HasValue ? accent : muted;
            }
            var kind = model.Playing ? "Pause" : "Play";
            if (icon.Kind != kind)
            {
                icon.Kind = kind;
                var key = model.Playing ? "Pause" : "SequencePlay";
                UiLanguage.Bind(play, ToolTip.TipProperty, key);
                UiLanguage.Bind(play, AutomationProperties.NameProperty, key);
            }
            var detail = preview ? model.Dimensions : model.Status;
            info.Text = detail;
            ToolTip.SetTip(info, detail.Length > 0 ? detail : null);
            Layout();
        }
        SizeChanged += (_, _) => Layout();
        if (preview)
        {
            tools.SizeChanged += (_, _) => Layout();
        }
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.Position))
            {
                clock.Text = TimelineRange.Format(model.Position);
                first.IsEnabled = previous.IsEnabled = model.Position > 0;
                last.IsEnabled = next.IsEnabled = model.Position < model.Range.Duration;
            }
            else if (e.PropertyName == nameof(model.Beat))
            {
                beat.Text = model.Beat;
            }
            else
            {
                Refresh();
            }
        };
        Refresh();
    }

    private static Button BeatSourceMenu(PlaybackViewModel model)
    {
        var button = Button("Note", "BeatSource", () => { });
        button.Name = "BeatSource";
        var menu = new MenuFlyout();
        button.Flyout = menu;
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            Add(null, UiLanguage.Get("BeatSourceAuto"));
            for (var i = 0; i < model.BeatTracks.Count; i++)
            {
                var track = model.BeatTracks[i];
                Add(track.Id, $"{i + 1} · {track.Name}");
            }
        };
        return button;

        void Add(Guid? id, string label)
        {
            var icon = id == model.BeatTrackId ? "Check" : id.HasValue ? "Midi" : "Clock";
            var item = WorkbenchMenu.Item(icon, label, () => model.SelectBeatTrack(id));
            item.Tag = id;
            menu.Items.Add(item);
        }
    }

    internal static TextBlock Text(string label, IBrush? color = null) => new()
    {
        Text = label, Foreground = color ?? muted, FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
}
