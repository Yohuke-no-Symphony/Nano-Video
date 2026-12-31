using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Extensions;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ExampleDesktopExtension : IDesktopExtension
{
    public void Register(DesktopExtensionRegistry registry)
    {
        registry.RegisterPreview("Timeline", context => new TextBlock { Name = "NativePreview", Text = context.Asset.Id.ToString() });
        registry.RegisterWindow("tool", "Lab/Sample", context => new ExampleExtensionView { DataContext = context });
        registry.RegisterDrawer(typeof(ClipTransform).FullName!, "Opacity", context =>
            new TextBlock { Name = "NativeOpacity", Text = context.Request.Field });
        registry.RegisterCommand("Lab/Show", context => context.Open("tool", null, false));
    }

    public void Dispose()
    {
    }
}
