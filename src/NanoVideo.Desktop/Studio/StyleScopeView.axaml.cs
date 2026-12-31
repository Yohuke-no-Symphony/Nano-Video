using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StyleScopeView : UserControl
{
    public StyleScopeView(Action restore)
    {
        InitializeComponent();
        StyleRevertAll.Command = new RelayCommand(restore);
    }
}
