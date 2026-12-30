using Avalonia.Controls;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetSelectionWindow : Window
{
    internal AssetSelectionWindow(AssetSelectionViewModel model)
    {
        InitializeComponent();
        Header.Connect(this);
        AssetSelectionInteraction.Connect(this, model, Search, Options, Confirm, Dismiss);
    }
}
