using NanoVideo.Application.Library;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed record AssetPackageOption(AssetImportAction Action)
{
    public override string ToString() => UiLanguage.Get("AssetPackageAction" + Action);
}
