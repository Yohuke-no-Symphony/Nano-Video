using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Library;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetPackageRow : ObservableObject
{
    private readonly AssetPackageViewModel owner;
    private AssetPackageOption? option;

    internal AssetPackageRow(AssetPackageViewModel owner, AssetPackageItem file, AssetImportItem? item)
    {
        this.owner = owner;
        File = file;
        Item = item;
        Options = item?.Actions.Select(action => new AssetPackageOption(action)).ToArray() ?? [];
        option = Options.FirstOrDefault();
    }

    internal AssetPackageItem File { get; }
    internal AssetImportItem? Item { get; }
    internal List<AssetPackageRow> Children { get; } = [];
    internal AssetPackageRow? Parent { get; set; }
    internal bool Requested { get; set; }
    internal bool Excluded { get; set; }
    internal bool Expanded { get; private set; } = true;
    public bool Branch => Children.Count > 0;
    public string Arrow => Expanded ? "▾" : "▸";
    public string Name => System.IO.Path.GetFileName(Path);
    public string Path => File.Path;
    public Guid Id => File.Id;
    public bool Available => File.Length >= 0;
    public string Size => File.Kind == "Folder" || !Available ? "" : FormatSize(File.Length);
    public string Icon => File.Kind switch
    {
        "Resource" or "ShaderInclude" => AssetTreeRow.ResourceType(System.IO.Path.GetExtension(Path).ToLowerInvariant()),
        "Script" => "Code",
        _ => File.Kind
    };
    public Thickness Indent => new(Math.Max(0, Path.Count(c => c == '/') - 1) * 16, 0, 0, 0);
    public AssetPackageOption[] Options { get; }
    public bool ShowOptions => Options.Length > 0;

    [ObservableProperty]
    private bool? @checked;
    [ObservableProperty]
    private string detail = "";

    public AssetPackageOption? Option
    {
        get => option;
        set
        {
            if (value != null && SetProperty(ref option, value))
            {
                owner.Choose(this, value.Action != AssetImportAction.Skip, value.Action);
            }
        }
    }

    internal void SetEnabled(bool enabled)
    {
        if (Item == null || (option?.Action != AssetImportAction.Skip) == enabled)
        {
            return;
        }
        SetAction(enabled ? Item.Suggested : AssetImportAction.Skip);
    }

    internal void SetAction(AssetImportAction action)
    {
        SetProperty(ref option, Options.Single(o => o.Action == action), nameof(Option));
    }

    public void Toggle() => owner.Choose(this, Checked != true);

    public void Expand()
    {
        Expanded = !Expanded;
        OnPropertyChanged(nameof(Arrow));
        owner.RefreshTree();
    }

    internal static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1048576 => $"{bytes / 1024d:0.#} KiB",
        < 1073741824 => $"{bytes / 1048576d:0.#} MiB",
        _ => $"{bytes / 1073741824d:0.##} GiB"
    };
}
