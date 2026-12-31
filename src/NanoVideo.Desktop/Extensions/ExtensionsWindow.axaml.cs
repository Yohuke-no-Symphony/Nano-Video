using Avalonia.Controls;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Extensions;

internal sealed partial class ExtensionsWindow : Window
{
    public ExtensionsWindow()
    {
        InitializeComponent();
        WindowHeader.Attach(this);
    }

    internal Task Show(Window owner, DesktopExtensions extensions)
    {
        DataContext = new ExtensionsViewModel(extensions,
            async () => (await StudioUi.Pick(this, UiLanguage.Get("DesktopExtensionInstall"), false, "extension.json")).FirstOrDefault(),
            async detail => await StudioUi.Choose(this, UiLanguage.Get("DesktopExtensions"),
                $"{UiLanguage.Get("DesktopExtensionPrompt")}\n{detail}", UiLanguage.Get("Cancel"),
                UiLanguage.Get("DesktopExtensionEnable")) == 2);
        return ShowDialog(owner);
    }
}
