using Avalonia.Controls;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private const string ASSET_DEPENDENCIES = "asset-dependencies";
    private AssetDependencyViewModel? assetDependencies;

    private void InitializeAssetDependencies()
    {
        Opened += () =>
        {
            Window.Workbench.CloseEditor(ASSET_DEPENDENCIES, force: true);
            if (Window.Workbench.SavedEditors.Contains(ASSET_DEPENDENCIES))
            {
                // The first change publishes the new project's asset index.
                Changed += RestoreAssetDependencies;
            }
        };
        assets.DependenciesRequested += (id, references) => OpenAssetDependencies(id, references);
        assets.Model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(AssetTreeViewModel.DetailRow))
            {
                assetDependencies?.Refresh();
            }
        };
    }

    private void AddAssetDependencyMenu(List<(string Path, Action Focus, Action? Create)> commands)
    {
        var title = UiLanguage.Get("AssetDependencies.Title");
        commands.Add((title, () => OpenAssetDependencies(), null));
        if (Window.Workbench.Editors.TryGetValue(ASSET_DEPENDENCIES, out var tool))
        {
            tool.Title = title;
            if (TopLevel.GetTopLevel(tool.Body) is FloatingWorkbenchWindow floating)
            {
                floating.ShowTitle();
            }
        }
    }

    private void RestoreAssetDependencies()
    {
        Changed -= RestoreAssetDependencies;
        var state = workspace.Recall(ASSET_DEPENDENCIES, null)?.Split(':');
        if (state is [var key, "0" or "1"] && Guid.TryParseExact(key, "N", out var id))
        {
            OpenAssetDependencies(id, state[1] == "1");
        }
        else
        {
            OpenAssetDependencies();
        }
        Window.Workbench.RestoreEditors();
    }

    private void OpenAssetDependencies(Guid? id = null, bool? showReferences = null)
    {
        assetDependencies ??= new(assets.Model, target =>
        {
            Window.ShowPanel(WorkbenchPanel.Assets);
            assets.FollowReference(target);
        });
        if (id.HasValue || !assetDependencies.HasTarget)
        {
            assetDependencies.Show(id ?? assets.Model.DetailRow?.Id, showReferences);
        }
        Window.Workbench.OpenEditor(ASSET_DEPENDENCIES, UiLanguage.Get("AssetDependencies.Title"),
            () => new AssetDependencyWindow { DataContext = assetDependencies }, closed: () => assetDependencies = null);
    }
}
