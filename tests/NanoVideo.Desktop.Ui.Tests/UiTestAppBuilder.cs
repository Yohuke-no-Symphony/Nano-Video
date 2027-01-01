using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(NanoVideo.Desktop.Ui.Tests.UiTestAppBuilder))]

namespace NanoVideo.Desktop.Ui.Tests;

public static class UiTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new() { UseHeadlessDrawing = false });
    }
}
