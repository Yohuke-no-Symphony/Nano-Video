using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Stack<AssetHistoryEntry> projectUndo = new();
    private readonly Stack<AssetHistoryEntry> projectRedo = new();
    private bool projectScope;
    private bool historyNeedsRebase;
    private WorkbenchTool? historyEditor;

    private void InitializeHistory()
    {
        Menu("Edit", "Undo", () => RestoreFocusedHistory(true), Key.Z);
        Menu("Edit", "Redo", () => RestoreFocusedHistory(false), Key.Z, true);
        Menu("Edit", "UndoProject", () => RestoreHistory(true, true));
        Menu("Edit", "RedoProject", () => RestoreHistory(false, true));
        Opened += () =>
        {
            projectUndo.Clear();
            projectRedo.Clear();
            historyEditor = null;
            projectScope = historyNeedsRebase = false;
        };
        Window.Workbench.EditorOpened += Observe;
        foreach (var tool in Window.Workbench.Tools)
        {
            Observe(tool);
        }
        void Observe(WorkbenchTool tool)
        {
            void Focus()
            {
                historyEditor = tool.EditorId is not null && tool.Body.Content is Control { DataContext: IEditorHistory }
                    ? tool : null;
                if (tool.EditorId is not null)
                {
                    UpdateHistoryLabels();
                    return;
                }
                switch (tool.Panel)
                {
                    case WorkbenchPanel.Assets or WorkbenchPanel.Graph or WorkbenchPanel.Code or WorkbenchPanel.Source:
                        projectScope = true;
                        break;
                    case WorkbenchPanel.Preview or WorkbenchPanel.Timeline or WorkbenchPanel.Toolbar:
                        projectScope = false;
                        break;
                    case WorkbenchPanel.Properties:
                        projectScope = selectedNode.HasValue ||
                            inspectedAssets.Length > 0 && !(inspectedAssets is [var id] && id == Document.TimelineId);
                        break;
                    case WorkbenchPanel.Styles:
                        projectScope = editingStyle.HasValue;
                        break;
                }
                UpdateHistoryLabels();
            }
            tool.DockHost.AddHandler(InputElement.PointerPressedEvent, (_, _) => Focus(), RoutingStrategies.Tunnel, true);
            tool.DockHost.GotFocus += (_, _) => Focus();
            tool.DockHost.DetachedFromVisualTree += (_, _) =>
            {
                if (historyEditor == tool)
                {
                    historyEditor = null;
                    UpdateHistoryLabels();
                }
            };
        }
        Changed += UpdateHistoryLabels;
        UiLanguage.Changed += UpdateHistoryLabels;
        Window.Closed += (_, _) => UiLanguage.Changed -= UpdateHistoryLabels;
    }

    private Task RestoreFocusedHistory(bool undo)
    {
        if (historyEditor?.Body.Content is not Control { IsEffectivelyVisible: true, DataContext: IEditorHistory editor })
        {
            return RestoreHistory(undo);
        }
        // An empty local stack must never fall through to a different document.
        if (undo)
        {
            editor.Undo();
        }
        else
        {
            editor.Redo();
        }
        return Task.CompletedTask;
    }

    private void UpdateHistoryLabels()
    {
        Label(true, projectUndo);
        Label(false, projectRedo);
        void Label(bool undo, Stack<AssetHistoryEntry> stack)
        {
            var command = undo ? "Undo" : "Redo";
            var project = command + "Project";
            var entry = stack.TryPeek(out var item) ? UiLanguage.Get(item.Action).TrimEnd('…') : null;
            var label = UiLanguage.Get(project);
            Window.SetCommandLabel(project, entry is null ? label : $"{label} · {entry}");
            if (historyEditor is { } editor)
            {
                Window.SetCommandLabel(command, $"{UiLanguage.Get(command)} · {editor.Title}");
                return;
            }
            var name = projectScope ? entry : history.ActionName(undo) is { } action ? UiLanguage.Get(action) : null;
            var scope = UiLanguage.Get(projectScope ? "Panel.Assets" : "Panel.Timeline");
            Window.SetCommandLabel(command, $"{UiLanguage.Get(command)} · {scope}" + (name is null ? "" : $" / {name}"));
        }
    }

    private void RebaseHistory(ProjectDocument current)
    {
        if (historyNeedsRebase && current.Timelines.Length > 0)
        {
            history.Rebase(current);
            historyNeedsRebase = false;
        }
    }

    private void RecordProject(ProjectDocument before, ProjectDocument after, string action, ImportedFiles? files = null)
    {
        // Undo a shared style edit without removing the new project font from disk or from other users.
        if (files is null && before.Resources != after.Resources)
        {
            var added = after.Resources.Where(item => item.IsFont && DefaultFonts.Describe(item.Id) is not null &&
                before.Resources.All(existing => existing.Id != item.Id)).ToArray();
            if (added.Length > 0)
            {
                before = before with { Resources = [.. before.Resources, .. added] };
            }
        }
        projectUndo.Push(new(new(before, after), action, files));
        projectRedo.Clear();
        historyNeedsRebase = true;
        projectScope = true;
    }

    private void RecordTimeline(ProjectDocument document, string action)
    {
        RebaseHistory(document);
        history.Record(document, action);
        projectScope = false;
    }

    private static bool IsResourceEdit(ProjectDocument before, ProjectDocument next) =>
        before.Sequence == next.Sequence && before.TimelineId == next.TimelineId &&
        before.Width == next.Width && before.Height == next.Height &&
        before.FrameRate == next.FrameRate && before.Range == next.Range && before.Export == next.Export &&
        (before.Assets != next.Assets || before.Subclips != next.Subclips || before.Scripts != next.Scripts || before.Resources != next.Resources ||
         before.Graphs != next.Graphs || before.Folders != next.Folders || before.Graph != next.Graph ||
         before.Defaults != next.Defaults || before.Settings != next.Settings ||
         before.ScriptNamespace != next.ScriptNamespace || before.Name != next.Name);

    private async Task RestoreHistory(bool undo, bool forceProject = false, Guid? expectedId = null)
    {
        var project = forceProject || projectScope;
        if (expectedId is null)
        {
            await FlushScriptAsync();
        }
        else if (HistoryCheckpoint(null, undo)?.Id != expectedId)
        {
            throw new InvalidOperationException(UiLanguage.Get("EditHistoryChanged"));
        }
        var current = Document;
        if (project)
        {
            var source = undo ? projectUndo : projectRedo;
            if (!source.TryPeek(out var entry))
            {
                return;
            }
            var target = entry.Change.Restore(current, undo);
            AssetRelations.CheckRemoval(current, target);
            if (entry.Change.Structural)
            {
                target = await RestoreStructureAsync(entry, target, undo);
            }
            else if (entry.Files is { } imported && File is { } file)
            {
                imported.Restore(file with { Document = target }, undo);
            }
            else
            {
                target = RestoreFiles(current, target, undo);
            }
            (undo ? projectRedo : projectUndo).Push(source.Pop());
            historyNeedsRebase = true;
            restoringStructure = entry.Change.Structural;
            try
            {
                Apply(target, reusePreview: !entry.Change.Structural);
            }
            finally
            {
                restoringStructure = false;
            }
            RememberAssetState();
            await compilation;
            if (entry.Change.Structural && entry.Files is not null && File is { } updated)
            {
                Persisted?.Invoke();
                await SyncScriptProjectAsync(updated);
            }
            return;
        }
        RebaseHistory(current);
        var restored = undo ? history.Undo(current) : history.Redo(current);
        if (current == restored)
        {
            return;
        }
        ProjectDocument applied;
        try
        {
            applied = RestoreFiles(current, restored, undo);
        }
        catch
        {
            _ = undo ? history.Redo(restored) : history.Undo(restored);
            throw;
        }
        Apply(applied, reusePreview: true);
        await compilation;
    }

    private ProjectDocument RestoreFiles(ProjectDocument current, ProjectDocument target, bool undo)
    {
        if (File is not { } file)
        {
            return target;
        }
        if (AssetOperations.Restore(file, target, generatedAssets, undo))
        {
            RememberAssetState();
            return target;
        }
        if (current.TimelineId == target.TimelineId &&
            target.Scripts.Any(s => current.Scripts.Any(now =>
                now.Id == s.Id && now.Path == s.Path && now.Source != s.Source)))
        {
            target = ScriptFiles.ForRestore(current, target);
            target = ScriptFiles.Save(file with { Document = target }).Document;
        }
        if (target.Resources.Any(resource => resource.IsText &&
            current.Resources.Any(now => now.Id == resource.Id && now.Path == resource.Path && now.Source != resource.Source)))
        {
            var restored = target.Resources.Select(resource =>
                current.Resources.FirstOrDefault(now => now.Id == resource.Id && now.Path == resource.Path) is { } existing
                    ? resource with { Revision = existing.Revision } : resource).ToArray();
            target = AssetDatabase.SaveResources(file with { Document = target with { Resources = restored } }).Document;
            RememberAssetState();
        }
        return target;
    }
}
