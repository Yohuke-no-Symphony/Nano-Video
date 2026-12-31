using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ProjectScripts? menuBuild;
    private ScriptWorkerClient? menuWorker;
    private long menuGeneration;

    private void InitializeScriptMenus()
    {
        assets.DataCreationItems = DataCreationItems;
        assets.AppendScriptMenus = (menu, row) =>
        {
            var commands = ScriptCommands().Where(item => item.Path.StartsWith("Assets/", StringComparison.Ordinal) &&
                !item.Path.StartsWith("Assets/Create/", StringComparison.Ordinal));
            var items = MenuTree(commands, 1, row?.Id);
            if (items.Length > 0)
            {
                if (menu.Items.Count > 0 && menu.Items[^1] is not Separator)
                {
                    menu.Items.Add(new Separator());
                }
                foreach (var item in items)
                {
                    menu.Items.Add(item);
                }
            }
        };
        assets.ScriptCreationItems = () => MenuTree(ScriptCommands().Where(item =>
            item.Path.StartsWith("Assets/Create/", StringComparison.Ordinal)), 2, null).OfType<MenuItem>();
        Opened += () =>
        {
            ReleaseMenuWorker();
            scoreSelections.Clear();
            menuBuild = null;
            menuGeneration = -1;
            Window.SetScriptMenus([]);
        };
        UiLanguage.Changed += RebuildScriptMenus;
        Window.Closed += (_, _) =>
        {
            UiLanguage.Changed -= RebuildScriptMenus;
            ReleaseMenuWorker();
        };
    }

    private void ReleaseMenuWorker()
    {
        if (menuWorker is { } worker)
        {
            menuWorker = null;
            _ = worker.DisposeAsync();
        }
    }

    private void RefreshScriptMenus()
    {
        // Retain the complete previous menu tree until a new editor assembly has compiled successfully.
        var next = currentVersion is null ? null :
            currentVersion.EditorBuild is { Success: true } editor ? editor :
            menuBuild ?? (InspectorVersion?.AvailableEditors is { Success: true } available ? available : null);
        if (menuBuild?.CacheKey != next?.CacheKey || menuGeneration != trust.Generation)
        {
            ReleaseMenuWorker();
            menuBuild = next;
            menuGeneration = trust.Generation;
            RebuildScriptMenus();
        }
    }

    private IEnumerable<MenuItemSchema> ScriptCommands() => (menuBuild?.MenuItems ?? [])
        .Where(item => !item.Validate).OrderBy(item => item.Priority).ThenBy(item => item.Path, StringComparer.Ordinal);

    private void RebuildScriptMenus()
    {
        var groups = ScriptCommands().Where(item => !item.Path.StartsWith("CONTEXT/", StringComparison.Ordinal))
            .GroupBy(item => item.Path.Split('/')[0]);
        Window.SetScriptMenus(groups.Select(group => (group.Key, MenuTree(group, 1, null))));
        assets.RefreshMenus();
    }

    private void AppendInspectorScriptMenus(Control owner, Guid id, string typeName)
    {
        if (menuBuild is null)
        {
            return;
        }
        var commands = ScriptCommands().Where(item => item.Path.StartsWith("CONTEXT/", StringComparison.Ordinal) &&
            item.Path.Split('/')[1] is { } target && (target == typeName || target == typeName.Split('.').Last()));
        foreach (var item in MenuTree(commands, 2, id))
        {
            if (owner is InspectorHeader header)
            {
                header.AppendMenu(item);
            }
            else if (owner is InspectorCard card)
            {
                card.AppendMenu(item);
            }
        }
    }

    private Control[] MenuTree(IEnumerable<MenuItemSchema> commands, int depth, Guid? context)
    {
        var result = new List<Control>();
        int? previous = null;
        foreach (var group in commands.GroupBy(item => item.Path.Split('/')[depth]))
        {
            var first = group.First();
            if (previous is { } priority && (long)first.Priority - priority > 10)
            {
                result.Add(new Separator());
            }
            previous = first.Priority;
            if (first.Path.Split('/').Length == depth + 1)
            {
                result.Add(ScriptMenuItem(first, context));
                continue;
            }
            var label = first.Path.StartsWith("Assets/Create/", StringComparison.Ordinal) && depth == 1
                ? UiLanguage.Get("ProjectCreate") : group.Key;
            var parent = WorkbenchMenu.Item("Folder", label);
            foreach (var child in MenuTree(group, depth + 1, context))
            {
                parent.Items.Add(child);
            }
            result.Add(parent);
        }
        return [.. result];
    }

    private MenuItem ScriptMenuItem(MenuItemSchema entry, Guid? context)
    {
        var build = menuBuild!;
        var project = ProjectId;
        var menu = WorkbenchMenu.Item("Code", entry.Path.Split('/')[^1]);
        menu.Tag = entry.Path;
        var validate = build.MenuItems.Any(other => other.Validate && other.Path == entry.Path);
        bool Available() => !Closing && ProjectId == project && menuBuild == build && !Operations.IsEditingRestricted &&
            !ToolBusy && !HasDraft && !pendingRefresh && !pendingScripts;
        menu.Command = new AsyncRelayCommand(() => RunAsync(() => RunScriptMenuAsync(entry.Path, context)), Available);
        if (entry.Shortcut is { } shortcut)
        {
            try
            {
                var gesture = KeyGesture.Parse(shortcut.Replace("Primary+", ShortcutMap.PrimaryModifier + "+",
                    StringComparison.OrdinalIgnoreCase));
                if (!ShortcutMap.IsModifier(gesture.Key))
                {
                    menu.InputGesture = gesture;
                }
            }
            catch (Exception error) when (error is FormatException or ArgumentException or NotSupportedException)
            {
                ToolTip.SetTip(menu, error.Message);
            }
        }
        var lifetime = 0;
        menu.DetachedFromVisualTree += (_, _) => lifetime++;
        menu.AttachedToVisualTree += async (_, _) =>
        {
            var current = ++lifetime;
            ((IAsyncRelayCommand)menu.Command).NotifyCanExecuteChanged();
            if (!validate || !trust.IsTrusted || !Available())
            {
                menu.IsEnabled = Available();
                return;
            }
            menu.IsEnabled = false;
            try
            {
                var result = await InvokeScriptMenuAsync(build, new(entry.Path, context, Validate: true));
                if (lifetime == current && menu.IsAttachedToVisualTree())
                {
                    menu.IsEnabled = result.MenuEnabled == true && Available();
                }
            }
            catch (Exception error)
            {
                if (lifetime == current && error is not OperationCanceledException)
                {
                    ToolTip.SetTip(menu, error.Message);
                    ToolTip.SetShowOnDisabled(menu, true);
                }
            }
        };
        return menu;
    }

    private async Task<ScriptResult> InvokeScriptMenuAsync(ProjectScripts build, MenuRequest request)
    {
        var revision = projectRevision;
        var epoch = windowSelection;
        var generation = trust.Generation;
        var project = ProjectId;
        var snapshot = EditorSnapshot.From(Document, revision);
        var selection = WindowSelection();
        var reader = InspectorAssets() is { } pending ? await pending : null;
        CheckCurrent();
        if (menuWorker is null)
        {
            menuWorker = new();
            menuWorker.SetProject(build);
        }
        var result = await menuWorker.ExecuteMenuAsync(request, snapshot, selection, TimeSpan.FromSeconds(10), true,
            log: LogSink("EditorTool", Guid.NewGuid(), build.CacheKey), assets: reader);
        CheckCurrent();
        if (!result.Success)
        {
            throw new InvalidDataException(result.Diagnostics.FirstOrDefault(error => error.IsError)?.Message ??
                UiLanguage.Get("ScriptEditorToolResult"));
        }
        return result;

        void CheckCurrent()
        {
            if (projectRevision != revision || epoch != windowSelection || generation != trust.Generation ||
                !trust.IsTrusted || project != ProjectId || menuBuild != build || Closing)
            {
                throw new OperationCanceledException();
            }
        }
    }

    internal async Task RunScriptMenuAsync(string path, Guid? context = null)
    {
        if (File is not { } file || menuBuild is not { } build || ToolBusy || Operations.IsEditingRestricted ||
            HasDraft || pendingRefresh || pendingScripts || Closing)
        {
            return;
        }
        if (!trust.IsTrusted)
        {
            await AllowCodeAsync();
            if (!trust.IsTrusted || File != file || menuBuild != build)
            {
                return;
            }
        }
        var revision = projectRevision;
        var epoch = windowSelection;
        var generation = trust.Generation;
        var result = await InvokeScriptMenuAsync(build, new(path, context));
        if (result.MenuEnabled != true || result.Changes is not { } changes)
        {
            return;
        }
        void Check()
        {
            if (Closing || File != file || revision != projectRevision || epoch != windowSelection ||
                generation != trust.Generation || !trust.IsTrusted || menuBuild != build || ToolBusy ||
                Operations.IsEditingRestricted || HasDraft || pendingScripts || pendingRefresh)
            {
                throw new InvalidOperationException(UiLanguage.Get("ScriptEditorToolStale"));
            }
        }
        Check();
        if (changes.AssetEdits.Length > 0)
        {
            if (!await ReviewAssetChangesAsync(file, changes, path, Check))
            {
                return;
            }
        }
        else if (!changes.IsEmpty)
        {
            var plan = EditorToolPlan.Preview(Document, revision, changes);
            await using var review = new EditorReviewViewModel(file, plan, path, SequenceEditor.Now, true,
                LogSink("EditorTool", Guid.NewGuid(), build.CacheKey));
            if (!await new EditorReviewWindow(review).ShowDialog<bool>(Window))
            {
                return;
            }
            Check();
            var updated = plan.Apply(Document, revision);
            CommitPlannedEdit(updated.TimelineId, updated, "HistoryBatch");
        }
        await ApplyEditorActionsAsync(result.EditorActions);
    }
}
