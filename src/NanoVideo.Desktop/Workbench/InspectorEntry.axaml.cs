using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class InspectorEntry : Grid
{
    public InspectorEntry()
    {
        InitializeComponent();
        Input = Draft;
    }

    internal InspectorEntry(InspectorValue value, TextBox? custom = null) : this()
    {
        if (custom is not null)
        {
            // Specialized editors own their text bindings and validation.
            Children[0] = Input = custom;
            custom.TextChanging += (_, _) => value.Text = custom.Text ?? "";
            value.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(value.Text) && value.Text != custom.Text)
                {
                    custom.Text = value.Text;
                }
            };
        }
        DataContext = value;
        if (value.AddKey is not null)
        {
            Children.Add(WorkbenchTemplates.KeyButton());
        }
    }

    internal TextBox Input { get; private set; }

    internal void ShowTime(InspectorValue value)
    {
        var drawer = WorkbenchTemplates.Time(value);
        AutomationProperties.SetName(drawer, AutomationProperties.GetName(Input));
        Children[0] = Input = drawer;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Source == Input && DataContext is InspectorValue field)
        {
            if (e.Key == Key.Enter)
            {
                if (field.TimeRate is null || field.Changed)
                {
                    field.Apply.Execute(null);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                field.Reset();
                e.Handled = true;
            }
        }
        base.OnKeyDown(e);
    }
}
