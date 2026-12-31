using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class VideoTimeDrawer : TextBox
{
    public static readonly StyledProperty<string?> DraftProperty =
        AvaloniaProperty.Register<VideoTimeDrawer, string?>(nameof(Draft), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string?> RateProperty =
        AvaloniaProperty.Register<VideoTimeDrawer, string?>(nameof(Rate));

    private readonly Button formats;
    private FrameRate? frameRate;
    private bool updating;
    private string? displayed;
    private string? exact;
    private IPointer? pointer;
    private double origin;
    private int segment;
    private string? original;
    private bool dragging;
    private double step;

    public VideoTimeDrawer()
    {
        FontSize = 12;
        Padding = new(5, 3);
        formats = WorkbenchIcon.Button("ChevronDown", "Time.Format", OpenFormats);
        formats.Focusable = false;
        formats.Padding = new(0);
        formats.Width = formats.Height = 20;
        formats.MinWidth = formats.MinHeight = 0;
        InnerRightContent = formats;
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    // Bind the exact seconds draft. Text is just a projection and may have much lower precision.
    public string? Draft { get => GetValue(DraftProperty); set => SetValue(DraftProperty, value); }
    public string? Rate { get => GetValue(RateProperty); set => SetValue(RateProperty, value); }
    internal NumericDragLabel? Drag { get; set; }
    internal bool SelectingFormat { get; private set; }
    internal VideoTimeFormat Format { get; private set; }

    private bool Supports(VideoTimeFormat format) => format switch
    {
        VideoTimeFormat.Timecode or VideoTimeFormat.Frames => frameRate is not null,
        VideoTimeFormat.DropFrame => frameRate?.SupportsDropFrame == true,
        _ => true
    };

    private void OpenFormats()
    {
        var menu = new MenuFlyout();
        foreach (var format in Enum.GetValues<VideoTimeFormat>().Where(Supports))
        {
            menu.Items.Add(new MenuItem
            {
                Header = UiLanguage.Get("Time." + format),
                Icon = Format == format ? WorkbenchMenu.Icon("Check") : null,
                Command = new RelayCommand(() => SelectFormat(format))
            });
        }
        SelectingFormat = true;
        menu.Closed += (_, _) =>
        {
            SelectingFormat = false;
            Focus();
        };
        menu.ShowAt(formats);
    }

    internal void SelectFormat(VideoTimeFormat format)
    {
        if (!Supports(format))
        {
            return;
        }
        Format = format;
        formats.Content = format switch
        {
            VideoTimeFormat.Frames => "f",
            VideoTimeFormat.Samples => "smp",
            VideoTimeFormat.Seconds => "s",
            VideoTimeFormat.Milliseconds => "ms",
            VideoTimeFormat.Microseconds => "µs",
            _ => WorkbenchMenu.Icon("ChevronDown")
        };
        formats.Width = format == VideoTimeFormat.Samples ? 30 : 20;
        RenderDraft();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (updating)
        {
            return;
        }
        if (change.Property == DraftProperty)
        {
            RenderDraft();
        }
        else if (change.Property == RateProperty)
        {
            VideoFormats.TryParseRate(Rate, out frameRate);
            SelectFormat(Supports(Format) ? Format : VideoTimeFormat.Clock);
        }
        else if (change.Property == TextProperty)
        {
            var text = Text;
            var draft = text == displayed ? exact :
                VideoTime.TryParse(text, Format, frameRate, AudioMix.SAMPLE_RATE, out var value) ? value.ToString() : text;
            updating = true;
            SetCurrentValue(DraftProperty, draft);
            updating = false;
        }
    }

    private static bool Read(string? draft, out double value) =>
        (double.TryParse(draft, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
         double.TryParse(draft, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value);

    internal string InvariantSeconds(double? minimum, double? maximum)
    {
        if (string.IsNullOrWhiteSpace(Draft))
        {
            return "";
        }
        if (!Read(Draft, out var seconds) || seconds < minimum || seconds > maximum)
        {
            throw new InvalidDataException(UiLanguage.Get("Time.Invalid"));
        }
        return seconds.ToString("R", CultureInfo.InvariantCulture);
    }

    private void RenderDraft()
    {
        exact = Draft;
        displayed = exact;
        if (Read(exact, out var seconds))
        {
            try
            {
                displayed = VideoTime.FromSeconds(seconds).Format(Format, frameRate, AudioMix.SAMPLE_RATE);
            }
            catch (OverflowException)
            {
                // A finite seconds draft can be outside the representable frame or sample range.
                displayed = exact;
            }
        }
        updating = true;
        SetCurrentValue(TextProperty, displayed);
        updating = false;
    }

    private int IndexAtCaret()
    {
        if (Text is not { } text || !text.Contains(':'))
        {
            return 0;
        }
        var selection = Math.Min(SelectionStart, SelectionEnd);
        return text.Take(selection).Count(c => c is ':' or ';' or '.');
    }

    private void SelectPart(int index)
    {
        if (Text is not { Length: > 0 } text)
        {
            return;
        }
        var start = 0;
        if (text.Contains(':'))
        {
            for (var i = 0; i < index; i++)
            {
                var next = text.IndexOfAny([':', ';', '.'], start);
                if (next < 0)
                {
                    break;
                }
                start = next + 1;
            }
        }
        var end = text.Contains(':') ? text.IndexOfAny([':', ';', '.'], start) : -1;
        SelectionStart = start;
        SelectionEnd = end < 0 ? text.Length : end;
    }

    private double Increment(int index)
    {
        var frame = frameRate is null ? 0 : VideoTime.FromFrames(1, frameRate).TotalSeconds;
        var sample = VideoTime.FromSamples(1, AudioMix.SAMPLE_RATE).TotalSeconds;
        var unit = Format switch
        {
            VideoTimeFormat.Timecode or VideoTimeFormat.DropFrame or VideoTimeFormat.Frames => frame,
            VideoTimeFormat.Samples => sample,
            VideoTimeFormat.Clock or VideoTimeFormat.Milliseconds => .001,
            VideoTimeFormat.Microseconds => .000001,
            _ => 1
        };
        if (Text is not { } text || !text.Contains(':'))
        {
            return unit;
        }
        return index switch { 0 => 3600, 1 => 60, 2 => 1, _ => unit };
    }

    private double Bounded(double value) => Drag is null ? value : Math.Clamp(value, Drag.Minimum, Drag.Maximum);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (pointer is not null && e.Key == Key.Escape)
        {
            Finish(false);
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Left or Key.Right or Key.Up or Key.Down &&
            !IsReadOnly && Read(Draft, out var seconds))
        {
            var index = IndexAtCaret();
            if (e.Key is Key.Up or Key.Down)
            {
                var value = Bounded(seconds + (e.Key == Key.Up ? 1 : -1) * Increment(index));
                SetCurrentValue(DraftProperty, value.ToString("R"));
            }
            else if (Text?.Contains(':') == true)
            {
                index += e.Key == Key.Left ? -1 : 1;
            }
            else
            {
                base.OnKeyDown(e);
                return;
            }
            SelectPart(index);
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Enter or Key.Escape)
        {
            RenderDraft();
        }
        base.OnKeyDown(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        RenderDraft();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.ClickCount != 1 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            IsReadOnly || !Read(Draft, out _) || Text?.Contains(':') != true)
        {
            return;
        }
        segment = IndexAtCaret();
        SelectPart(segment);
        step = Increment(segment);
        original = Draft;
        pointer = e.Pointer;
        origin = e.GetPosition(TopLevel.GetTopLevel(this)).X;
        pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer != pointer || !Read(original, out var seconds))
        {
            base.OnPointerMoved(e);
            return;
        }
        var ticks = Math.Truncate((e.GetPosition(TopLevel.GetTopLevel(this)).X - origin) / 4);
        if (ticks != 0 && !dragging)
        {
            dragging = true;
            Drag?.Started?.Invoke();
        }
        if (dragging)
        {
            var next = Bounded(seconds + ticks * step);
            if (!Read(Draft, out var current) || current != next)
            {
                SetCurrentValue(DraftProperty, next.ToString("R"));
                SelectPart(segment);
                Drag?.Preview?.Invoke(next);
            }
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            Finish(true);
            e.Handled = true;
        }
        base.OnPointerReleased(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        Finish(false);
        base.OnPointerCaptureLost(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Finish(false);
        base.OnDetachedFromVisualTree(e);
    }

    private void Finish(bool commit)
    {
        if (pointer is not { } active)
        {
            return;
        }
        pointer = null;
        if (active.Captured == this)
        {
            active.Capture(null);
        }
        if (!dragging)
        {
            return;
        }
        dragging = false;
        if (commit && IsEffectivelyEnabled && Draft != original && Read(Draft, out var value))
        {
            Drag?.Completed?.Invoke(value);
        }
        else
        {
            SetCurrentValue(DraftProperty, original);
            Drag?.Canceled?.Invoke();
        }
    }
}
