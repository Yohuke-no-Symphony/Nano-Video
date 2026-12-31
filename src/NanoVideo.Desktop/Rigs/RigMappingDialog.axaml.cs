using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigMappingDialog : Window
{
    public RigMappingDialog(RigMappingViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Apply.Command = new RelayCommand(() => Close(true));
        Cancel.Command = new RelayCommand(() => Close(false));
        WindowHeader.Attach(this);
    }
}
