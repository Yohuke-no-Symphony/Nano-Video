using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class NameDialog : Window
{
    public NameDialog(string title, string text, double width, string accept = "Ok", UiLabel? intro = null,
        UiLabel? detail = null, UiLabel? option = null, bool requireText = false)
    {
        InitializeComponent();
        Title = title;
        Width = width;
        Model = new() { Text = text, RequireText = requireText };
        DataContext = Model;
        if (intro is { } heading)
        {
            heading.Bind(Intro, TextBlock.TextProperty);
            Intro.IsVisible = true;
        }
        if (detail is { } hint)
        {
            hint.Bind(Detail, TextBlock.TextProperty);
            Detail.IsVisible = true;
        }
        if (option is { } toggle)
        {
            toggle.Bind(Option, ContentControl.ContentProperty);
            Option.IsVisible = true;
        }
        UiLanguage.Bind(Accept, ContentControl.ContentProperty, accept);
        Accept.Command = new RelayCommand(() => Close(true));
        Cancel.Command = new RelayCommand(() => Close(false));
        WindowHeader.Attach(this);
        Opened += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }

    public NameDialogViewModel Model { get; }
}
