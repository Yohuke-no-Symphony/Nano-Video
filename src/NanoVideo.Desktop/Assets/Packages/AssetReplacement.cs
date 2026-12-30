using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Library;
using NanoVideo.Core.Assets;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetReplacement(AssetPackageReference reference, AssetInfo[] assets, Action changed) : ObservableObject
{
    private int index;

    public string Path => reference.Path;
    public Guid Id => reference.Id;
    public Guid Value => index == 0 ? Guid.Empty : assets[index - 1].Id;
    public string[] Options { get; } = ["—", .. assets.Select(item => item.Path!)];
    public int Index
    {
        get => index;
        set
        {
            if (value >= 0 && SetProperty(ref index, value))
            {
                changed();
            }
        }
    }
}
