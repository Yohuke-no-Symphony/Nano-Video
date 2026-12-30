using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Metadata;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class InspectorSection : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<InspectorSection, string>(nameof(Title), "");

    public InspectorSection()
    {
        InitializeComponent();
        InspectorSectionToggle.IsCheckedChanged += (_, _) =>
        {
            Refresh();
            ExpansionChanged?.Invoke(IsExpanded);
        };
        InspectorSectionToggle.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                IsExpanded = e.Key == Key.Right;
                e.Handled = true;
            }
        };
        Refresh();
    }

    public InspectorSection(UiLabel title, Control body, UiLabel? summary = null, bool expanded = false,
        Control? action = null) : this()
    {
        title.Bind(this, TitleProperty);
        summary?.Bind(InspectorSectionSummary, TextBlock.TextProperty);
        InspectorSectionSummary.IsVisible = summary.HasValue;
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            Header.Children.Add(action);
            Grid.SetColumn(InspectorSectionSummary, 1);
            Grid.SetRow(InspectorSectionSummary, 1);
            InspectorSectionSummary.FontSize = 11;
            title.Bind(Caption, ToolTip.TipProperty);
            summary?.Bind(InspectorSectionSummary, ToolTip.TipProperty);
        }
        Body = body;
        IsExpanded = expanded;
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    [Content]
    public Control? Body
    {
        get => (Control?)BodyHost.Content;
        set => BodyHost.Content = value;
    }

    public bool IsExpanded
    {
        get => InspectorSectionToggle.IsChecked == true;
        set => InspectorSectionToggle.IsChecked = value;
    }

    public event Action<bool>? ExpansionChanged;

    private void Refresh()
    {
        Arrow.RenderTransform = new RotateTransform(IsExpanded ? 90 : 0);
        BodyHost.IsVisible = IsExpanded;
    }
}
