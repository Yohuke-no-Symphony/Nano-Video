using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Metadata;

namespace NanoVideo.Desktop.Workbench;

internal sealed class DeferredPanel : Decorator
{
    public static readonly StyledProperty<bool> ActiveProperty =
        AvaloniaProperty.Register<DeferredPanel, bool>(nameof(Active));

    public DeferredPanel()
    {
        IsVisible = false;
    }

    public bool Active
    {
        get => GetValue(ActiveProperty);
        set => SetValue(ActiveProperty, value);
    }

    [Content]
    public IDataTemplate? Body
    {
        get;
        set
        {
            field = value;
            EnsureChild();
        }
    }

    public event Action<Control>? Created;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActiveProperty)
        {
            EnsureChild();
            IsVisible = Active;
        }
    }

    private void EnsureChild()
    {
        // Keep the same controls and their local editing state across mode switches.
        if (Active && Child is null && Body is not null)
        {
            var child = Body.Build(DataContext) ?? throw new InvalidOperationException(nameof(Body));
            Created?.Invoke(child);
            Child = child;
        }
    }
}
