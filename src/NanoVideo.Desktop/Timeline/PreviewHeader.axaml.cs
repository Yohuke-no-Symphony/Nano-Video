using Avalonia.Controls;
using Avalonia.Input;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class PreviewHeader : UserControl
{
    public PreviewHeader(PlaybackViewModel model, Control owner)
    {
        InitializeComponent();
        DataContext = model;
        var width = owner.Bounds.Width;
        QualityButton.Name = "PreviewQuality";
        var qualities = Selector(QualityButton,
            new[] { PreviewQuality.Full, PreviewQuality.Half, PreviewQuality.Quarter, PreviewQuality.Auto }, model.SelectQuality);
        var rates = Selector(PreviewFrameRate, PreviewFrameRates.Choices, model.SelectPreviewFrameRate);

        void Layout()
        {
            width = owner.Bounds.Width;
            CanvasDimensions.IsVisible = width >= 520;
            SimplifiedPreview.IsVisible = PreviewTransparencyGrid.IsVisible = width >= 310;
            RefreshFrameRate();
            RefreshQuality();
        }

        void RefreshFrameRate()
        {
            var timeline = (double)model.Rate.Numerator / model.Rate.Denominator;
            var selected = model.PreviewFrameRate;
            var effective = selected == 0 ? timeline : Math.Min(timeline, selected);
            var timelineLabel = timeline.ToString("0.###");
            var previewLabel = effective.ToString("0.###");
            foreach (var item in rates.Items.OfType<MenuItem>())
            {
                var value = (int)item.Tag!;
                item.Header = value == 0 ? UiLanguage.Format("PreviewFrameRateFollow", timelineLabel)
                    : value > timeline ? UiLanguage.Format("PreviewFrameRateCapped", value, timelineLabel)
                    : $"{value} fps";
                ((WorkbenchIcon)item.Icon!).Opacity = value == selected ? 1 : 0;
            }
            PreviewFrameRate.Content = width < 330 ? $"{previewLabel} ▾"
                : width >= 475 && effective < timeline ? $"{previewLabel} / {timelineLabel} fps ▾" : $"{previewLabel} fps ▾";
            var description = UiLanguage.Format("PreviewFrameRateTip", previewLabel, timelineLabel);
            ToolTip.SetTip(PreviewFrameRate, description);
            Avalonia.Automation.AutomationProperties.SetHelpText(PreviewFrameRate, description);
        }
        void RefreshQuality()
        {
            string SizeLabel(int divisor)
            {
                var size = new PreviewRender(divisor).RasterSize(new(model.CanvasWidth, model.CanvasHeight));
                return $"{size.Width} × {size.Height}";
            }
            foreach (var item in qualities.Items.OfType<MenuItem>())
            {
                var level = (PreviewQuality)item.Tag!;
                var label = UiLanguage.Get($"Preview{level}");
                var divisor = level switch
                {
                    PreviewQuality.Half => 2,
                    PreviewQuality.Quarter => 4,
                    _ => 1
                };
                item.Header = level == PreviewQuality.Auto ? label : $"{label}    {SizeLabel(divisor)}";
                ((WorkbenchIcon)item.Icon!).Opacity = level == model.Quality ? 1 : 0;
            }
            var selected = UiLanguage.Get($"Preview{model.Quality}");
            var actual = UiLanguage.Get(model.PreviewDivisor switch
            {
                2 => "PreviewHalf", 4 => "PreviewQuarter", _ => "PreviewFull"
            });
            var detail = width >= 350 && model.Quality == PreviewQuality.Auto && model.PreviewDivisor > 1
                ? $"{selected} · {actual}" : selected;
            QualityButton.Content = $"{detail} ▾";
            ToolTip.SetTip(QualityButton, $"{UiLanguage.Get("PreviewQuality")} · {actual}    {SizeLabel(model.PreviewDivisor)}");
        }

        owner.SizeChanged += (_, _) => Layout();
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += Layout;
            Layout();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= Layout;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(model.PreviewFrameRate) or nameof(model.Rate))
            {
                RefreshFrameRate();
            }
            if (e.PropertyName is nameof(model.Dimensions) or nameof(model.Quality) or nameof(model.PreviewDivisor))
            {
                RefreshQuality();
            }
        };
    }

    private static MenuFlyout Selector<T>(Button button, IEnumerable<T> values, Action<T> select)
    {
        var menu = new MenuFlyout();
        button.Flyout = menu;
        // Populate before MenuFlyout creates its first presenter, including keyboard activation.
        foreach (var value in values)
        {
            var item = WorkbenchMenu.Item("Check", "", () => select(value));
            item.Tag = value;
            item.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
                {
                    select(value);
                    menu.Hide();
                    e.Handled = true;
                }
            };
            menu.Items.Add(item);
        }
        return menu;
    }
}
