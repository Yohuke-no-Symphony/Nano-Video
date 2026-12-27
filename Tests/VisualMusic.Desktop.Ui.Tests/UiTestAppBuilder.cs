using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(VisualMusic.Desktop.Ui.Tests.UiTestAppBuilder))]

namespace VisualMusic.Desktop.Ui.Tests;

public static class UiTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new() { UseHeadlessDrawing = false });
    }
}
