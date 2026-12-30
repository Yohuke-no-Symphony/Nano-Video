using Avalonia.Controls;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class ShaderSelectionWindow : Window
{
    internal ShaderSelectionWindow(ShaderSelectionViewModel model)
    {
        InitializeComponent();
        Header.Connect(this);
        AssetSelectionInteraction.Connect(this, model, Search, Options, Confirm, Dismiss);
    }
}
