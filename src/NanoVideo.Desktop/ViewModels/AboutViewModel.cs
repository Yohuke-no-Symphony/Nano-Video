using System.Globalization;
using System.Reflection;

namespace NanoVideo.Desktop.ViewModels;

internal sealed class AboutViewModel
{
    public AboutViewModel()
    {
        var assembly = typeof(AboutViewModel).Assembly;
        ProductName = assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;
        Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        CopyrightNotice = string.Create(CultureInfo.InvariantCulture, $"Copyright © {DateTime.Now.Year} yosymph.org.");
    }

    public string ProductName { get; }
    public string Version { get; }
    public string CopyrightNotice { get; }
}
