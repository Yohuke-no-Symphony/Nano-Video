using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SubclipBrowserViewModel : ObservableObject
{
    private readonly SubclipEntry[] all;

    public SubclipBrowserViewModel(ProjectAsset asset, IEnumerable<NamedSubclip> ranges, Guid? preferred,
        double? duration, bool? hasAudio, bool missing)
    {
        Asset = asset;
        Missing = missing;
        all = ranges.Where(item => item.Selection.AssetId == asset.Id)
            .Select(item => new SubclipEntry(item, asset, duration, hasAudio, missing)).ToArray();
        entries = all;
        selected = all.FirstOrDefault(entry => entry.Item.Id == preferred) ?? all.FirstOrDefault();
    }

    public ProjectAsset Asset { get; }
    public string OriginalIcon => AssetIcons.Media(Asset);
    public bool Missing { get; }
    public bool HasItems => Entries.Length > 0;
    public bool HasSelection => Selected is not null;
    public bool CanPreview => Selected?.Available == true;

    [ObservableProperty]
    private string? search;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasItems))]
    private SubclipEntry[] entries;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanPreview))]
    private SubclipEntry? selected;

    partial void OnSearchChanged(string? value)
    {
        var previous = Selected;
        var text = value?.Trim();
        Entries = string.IsNullOrEmpty(text) ? all : all.Where(entry =>
            entry.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Selected = previous is not null && Entries.Contains(previous) ? previous : Entries.FirstOrDefault();
    }
}
