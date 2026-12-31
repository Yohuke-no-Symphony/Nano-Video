using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class PickerDialog : Window
{
    internal PickerDialog(string title, string[] items, string accept, double width = 490, bool cancelFirst = false)
    {
        InitializeComponent();
        Title = title;
        Width = width;
        Picker.ItemsSource = items;
        Picker.SelectedIndex = 0;
        UiLanguage.Bind(Accept, ContentControl.ContentProperty, accept);
        Accept.Command = new RelayCommand(() => Close(true));
        Cancel.Command = new RelayCommand(() => Close(false));
        if (cancelFirst)
        {
            Actions.Children.Move(1, 0);
        }
        WindowHeader.Attach(this);
    }
}
