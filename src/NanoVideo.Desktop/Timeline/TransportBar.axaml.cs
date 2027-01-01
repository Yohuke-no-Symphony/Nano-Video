using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;
using Avalonia.Metadata;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TransportBar : UserControl
{
    private static IBrush AccentBrush => WorkbenchTheme.Brush("WorkbenchAccent");
    private static IBrush MutedBrush => WorkbenchTheme.Brush("WorkbenchMuted");

    public TransportBar()
    {
        InitializeComponent();
    }

    [Content]
    public Control? Tools
    {
        get => (Control?)ToolsHost.Content;
        set => ToolsHost.Content = value;
    }

    internal void Attach(PlaybackViewModel model, bool preview)
    {
        PlayButton.Name = preview ? "PreviewPlay" : "TimelinePlay";
        Clock.Name = preview ? "PreviewTime" : "TimelineTime";
        var source = preview ? null : BeatSource;
        WorkbenchTheme.Watch(this, Refresh);
        if (preview)
        {
            TimeFields.Children.Remove(BeatSource);
            TimeFields.Children.Remove(TimelineBeat);
        }
        else
        {
            ConfigureBeatSource(model);
        }

        void Layout()
        {
            var width = Bounds.Width;
            First.IsVisible = Last.IsVisible = !preview && width >= 365;
            if (preview)
            {
                // Keep both preview selectors reachable as their localized captions and rates change.
                var available = width - LayoutGrid.Margin.Left - LayoutGrid.Margin.Right - ToolsHost.DesiredSize.Width;
                Previous.IsVisible = Next.IsVisible = available >= 90;
                Clock.IsVisible = available >= 178;
                Info.IsVisible = available >= 282;
            }
            else
            {
                Previous.IsVisible = Next.IsVisible = width >= 285;
                Clock.IsVisible = width >= 365 || width is >= 162 and < 216;
            }
            LengthLabel.IsVisible = !preview && width >= 506;
            if (source is not null)
            {
                source.IsVisible = width >= 575 && model.BeatTracks.Count > 0 && model.Status.Length == 0;
                TimelineBeat.IsVisible = source.IsVisible && width >= 750;
            }
        }

        void Refresh()
        {
            PlayButton.IsEnabled = model.CanPlay || model.Playing;
            First.IsEnabled = Previous.IsEnabled = model.Position > 0;
            Last.IsEnabled = Next.IsEnabled = model.Position < model.Range.Duration;
            Clock.Text = TimelineRange.Format(model.Position);
            LengthLabel.Text = "/  " + TimelineRange.Format(model.Range.Duration);
            if (source?.Content is WorkbenchIcon note)
            {
                note.Foreground = model.BeatTrackId.HasValue ? AccentBrush : MutedBrush;
            }
            var kind = model.Playing ? "Pause" : "Play";
            if (PlayIcon.Kind != kind)
            {
                PlayIcon.Kind = kind;
                var key = model.Playing ? "Pause" : "SequencePlay";
                UiLanguage.Bind(PlayButton, ToolTip.TipProperty, key);
                UiLanguage.Bind(PlayButton, AutomationProperties.NameProperty, key);
            }
            var detail = preview ? model.Dimensions : model.Status;
            Info.Text = detail;
            ToolTip.SetTip(Info, detail.Length > 0 ? detail : null);
            Layout();
        }
        SizeChanged += (_, _) => Layout();
        if (preview)
        {
            ToolsHost.SizeChanged += (_, _) => Layout();
        }
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.Position))
            {
                Clock.Text = TimelineRange.Format(model.Position);
                First.IsEnabled = Previous.IsEnabled = model.Position > 0;
                Last.IsEnabled = Next.IsEnabled = model.Position < model.Range.Duration;
            }
            else if (e.PropertyName != nameof(model.Beat))
            {
                Refresh();
            }
        };
        Refresh();
    }

    private void ConfigureBeatSource(PlaybackViewModel model)
    {
        var menu = new MenuFlyout();
        BeatSource.Flyout = menu;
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
        Text = label, Foreground = color ?? MutedBrush, FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
}
