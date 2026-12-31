using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Metadata;

namespace NanoVideo.Desktop.Workbench;

public sealed partial class InspectorSection : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<InspectorSection, string>(nameof(Title), "");
    public static readonly StyledProperty<string?> SummaryProperty =
        AvaloniaProperty.Register<InspectorSection, string?>(nameof(Summary));
    public static readonly StyledProperty<Control?> BodyProperty =
        AvaloniaProperty.Register<InspectorSection, Control?>(nameof(Body));
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<InspectorSection, bool>(nameof(IsExpanded), defaultBindingMode: BindingMode.TwoWay);

    public InspectorSection()
    {
        InitializeComponent();
        InspectorSectionToggle.IsCheckedChanged += (_, _) =>
            SetCurrentValue(IsExpandedProperty, InspectorSectionToggle.IsChecked == true);
        InspectorSectionToggle.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                SetCurrentValue(IsExpandedProperty, e.Key == Key.Right);
                e.Handled = true;
            }
        };
        Refresh();
    }

    internal InspectorSection(UiLabel title, Control body, UiLabel? summary = null, bool expanded = false,
        Control? action = null) : this()
    {
        Body = body;
        Configure(title, summary, expanded, action);
    }

    internal void Configure(UiLabel title, UiLabel? summary, bool expanded, Control? action)
    {
        title.Bind(this, TitleProperty);
        summary?.Bind(InspectorSectionSummary, TextBlock.TextProperty);
        InspectorSectionSummary.IsVisible = summary.HasValue;
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            Header.Children.Add(action);
            StackSummary();
            title.Bind(Caption, ToolTip.TipProperty);
            summary?.Bind(InspectorSectionSummary, ToolTip.TipProperty);
        }
        IsExpanded = expanded;
    }

    private void StackSummary()
    {
        Grid.SetColumn(InspectorSectionSummary, 1);
        Grid.SetRow(InspectorSectionSummary, 1);
        InspectorSectionSummary.FontSize = 11;
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Summary
    {
        get => GetValue(SummaryProperty);
        set => SetValue(SummaryProperty, value);
    }

    [Content]
    public Control? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public event Action<bool>? ExpansionChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BodyProperty)
        {
            BodyHost.Content = Body;
        }
        else if (change.Property == SummaryProperty)
        {
            StackSummary();
            InspectorSectionSummary.Text = Summary;
            InspectorSectionSummary.IsVisible = !string.IsNullOrEmpty(Summary);
        }
        else if (change.Property == IsExpandedProperty)
        {
            InspectorSectionToggle.IsChecked = IsExpanded;
            Refresh();
            ExpansionChanged?.Invoke(IsExpanded);
        }
    }

    private void Refresh()
    {
        Arrow.RenderTransform = new RotateTransform(IsExpanded ? 90 : 0);
        BodyHost.IsVisible = IsExpanded;
    }
}
