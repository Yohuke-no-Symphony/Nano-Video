using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Music;

internal sealed partial class MusicEditorWindow : Window
{
    public MusicEditorWindow(MusicEditorViewModel model)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model;
        model.ScopeChanged += UpdateScope;
        model.CursorChanged += UpdateCursor;
        Scope.Failed += model.Report;
        UpdateScope();
        Closed += (_, _) =>
        {
            model.ScopeChanged -= UpdateScope;
            model.CursorChanged -= UpdateCursor;
            Scope.Failed -= model.Report;
            Scope.Dispose();
            model.Dispose();
        };
    }

    private MusicEditorViewModel Model => (MusicEditorViewModel)DataContext!;

    private void UpdateScope()
    {
        Scope.Show(Model.Preview);
        Scope.SetRange(Model.Range.Start, Model.Range.Start + Model.Range.Span, false);
        UpdateCursor();
    }

    private void UpdateCursor()
    {
        Scope.SetPlayhead(Model.Position, 0, Model.Duration);
        Lane.InvalidateVisual();
    }

    private void Confirm(object? sender, RoutedEventArgs e)
    {
        if (Model.CanSave)
        {
            Close(true);
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Source is TextBox)
        {
            return;
        }
        if (e.Key is Key.Z && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                Model.Redo();
            }
            else
            {
                Model.Undo();
            }
        }
        else if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None)
        {
            Model.Toggle();
        }
        else if (e.Key is Key.Delete or Key.Back && Model.OnBeat)
        {
            Model.RemoveBeat();
        }
        else
        {
            return;
        }
        e.Handled = true;
    }
}
