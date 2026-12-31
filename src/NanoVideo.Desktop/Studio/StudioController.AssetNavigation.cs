using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ProjectFile? inspectorAssetFile;
    private Task<AssetReader>? inspectorAssets;

    private Task<AssetReader>? InspectorAssets()
    {
        if (File is not { } file)
        {
            return null;
        }
        if (!ReferenceEquals(file, inspectorAssetFile) || inspectorAssets is null || inspectorAssets.IsFaulted)
        {
            inspectorAssetFile = file;
            inspectorAssets = Task.Run(() => ScriptAssetsSession.Create(file));
        }
        return inspectorAssets;
    }

    internal Guid[] SelectedAssetIds => assets.SelectedIds;
    internal Guid? ActiveAssetId => assets.Model.Selected?.Id;
    internal Guid ActiveFolderId => assets.Model.CurrentFolder;

    private Action ObserveAssetPings(FramePipeline source, CancellationToken lifetime)
    {
        var project = ProjectId;
        var generation = trust.Generation;
        var seen = new HashSet<Guid>();
        Guid? pending = null;
        var active = false;
        source.AssetPingRequested += id =>
        {
            lock (seen)
            {
                if (!seen.Add(id))
                {
                    return;
                }
            }
            Dispatcher.UIThread.Post(() => Dispatch(id));
        };
        // A candidate pipeline can render its first frame before it replaces the current preview.
        return () =>
        {
            active = true;
            if (pending is { } id)
            {
                Dispatch(id);
            }
        };

        void Dispatch(Guid id)
        {
            if (!active)
            {
                pending = id;
            }
            else if (!lifetime.IsCancellationRequested && pipeline == source && project == ProjectId &&
                generation == trust.Generation && trust.IsTrusted)
            {
                TryPingAsset(id);
            }
        }
    }

    internal bool TryPingAsset(Guid id)
    {
        if (Closing || assets.Model.Find(id) is not { } row)
        {
            return false;
        }
        Window.Workbench.Show(WorkbenchPanel.Assets, focus: false);
        assets.Ping(row);
        return true;
    }

    internal bool SelectAssets(Guid[] ids)
    {
        if (Closing || ids.Distinct().Count() != ids.Length)
        {
            return false;
        }
        var rows = ids.Select(assets.Model.Find).OfType<AssetTreeRow>().ToArray();
        if (rows.Length != ids.Length)
        {
            return false;
        }
        Window.ShowPanel(WorkbenchPanel.Assets);
        assets.SelectResources(rows);
        return true;
    }

    internal async Task<bool> OpenAssetAsync(Guid id, int? line = null)
    {
        if (Closing || HasDraft || assets.Model.Find(id) is not { Missing: false } row)
        {
            return false;
        }
        // Programmatic opens stay inside the workbench. Launching an OS handler is a separate command.
        if (row.Script || row.Type == "Include")
        {
            await OpenCodeAsync(id, line ?? 0, external: false);
            return editing == id;
        }
        if (line.HasValue)
        {
            return false;
        }
        if (row.Timeline)
        {
            if (!await SwitchTimelineAsync(id, interactive: false))
            {
                return false;
            }
            Window.ShowPanel(WorkbenchPanel.Timeline);
        }
        else if (row.Graph)
        {
            OpenGraphFile(id);
        }
        else if (row.Asset is { } media)
        {
            await OpenSourceAsync(media);
        }
        else if (row.IsFolder)
        {
            Window.ShowPanel(WorkbenchPanel.Assets);
            assets.Model.Navigate(id);
        }
        else if (row.IsRigMask || row.Type is "Material" or "TextStyle" or "Font" or "Rig" or "RigPose" or "RigAnimation" or "RigAnimator")
        {
            await ResourceCommandAsync("Open", id);
        }
        else
        {
            return SelectAssets([id]);
        }
        return true;
    }

    private async Task ApplyEditorActionsAsync(EditorAction[] actions)
    {
        var project = ProjectId;
        var generation = trust.Generation;
        foreach (var action in actions)
        {
            if (Closing || project != ProjectId || !trust.IsTrusted || generation != trust.Generation)
            {
                return;
            }
            var id = action.AssetId;
            var success = action.Kind switch
            {
                EditorActionKind.Ping => TryPingAsset(id),
                EditorActionKind.Select => SelectAssets(action.AssetIds ?? [id]),
                EditorActionKind.Open => await OpenAssetAsync(id, action.Line),
                EditorActionKind.RevealInFinder => Reveal(id),
                _ => false
            };
            if (!success)
            {
                if (!Closing && project == ProjectId && generation == trust.Generation)
                {
                    LogEditorMessage("Warning", "EditorTool", UiLanguage.Get("Console.Unavailable"));
                }
                return;
            }
        }

        bool Reveal(Guid id)
        {
            if (assets.Model.Find(id) is not { Missing: false, FilePath: { Length: > 0 } path })
            {
                return false;
            }
            AssetTreeView.ShowFile(path, true);
            return true;
        }
    }
}
