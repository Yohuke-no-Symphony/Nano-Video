using System.Security.Cryptography;
using System.Text;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<string, EditorWindowSession> scriptWindows = [];
    private string? windowScope;
    private string? windowMenuVersion;
    private EditorWorkspace workspace = new(null, []);
    private string? workspacePath;
    private HashSet<string> waitingEditors = [];
    private EditorSnapshot? windowSnapshot;
    private Guid? windowPreview;
    private long windowSelection;

    internal IReadOnlyDictionary<string, EditorWindowSession> ScriptWindows => scriptWindows;

    private void InitializeEditorWindows()
    {
        InitializeScriptMenus();
        Opened += () =>
        {
            StopEditorWindows();
            LoadEditorWorkspace();
            windowMenuVersion = null;
            windowSnapshot = null;
        };
        InitializeAssetDependencies();
        Window.Closed += (_, _) =>
        {
            UiLanguage.Changed -= RefreshEditorMenu;
            StopEditorWindows();
        };
        Changed += RefreshEditorWindows;
        UiLanguage.Changed += RefreshEditorMenu;
        SequenceEditor.SelectionChanged += EditorSelectionChanged;
        assets.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is "Selected" or "CurrentFolder")
            {
                EditorSelectionChanged();
            }
        };
    }

    private void LoadEditorWorkspace()
    {
        var path = Path.GetFullPath(File!.Path);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        windowScope = hash + ":";
        workspacePath = Path.Combine(host.DirectoryPath, "Layouts", "Editors", hash + ".json");
        try
        {
            workspace = EditorWorkspace.Read(workspacePath);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(error.Message);
            workspace = new(null, []);
            workspacePath = null;
        }
        Window.Workbench.SetEditorLayout(workspace.Layout);
        waitingEditors = Window.Workbench.SavedEditors.Where(id => id.StartsWith(windowScope, StringComparison.Ordinal) ||
            id.StartsWith("native:", StringComparison.Ordinal)).ToHashSet();
    }

    private void SaveEditorWorkspace()
    {
        if (workspacePath is null || File is null)
        {
            return;
        }
        try
        {
            var layout = workspace.PreserveMissing(Window.Workbench.Capture(), waitingEditors);
            if (!layout.IsValid())
            {
                throw new InvalidDataException(UiLanguage.Get("InvalidLayoutPanels"));
            }
            foreach (var (key, session) in scriptWindows)
            {
                workspace.Remember(key, session.LocalState);
            }
            foreach (var (key, window) in nativeWindows)
            {
                workspace.Remember(key, window.Context.LocalState);
            }
            RememberRigViews(workspace);
            workspace.Remember(ASSET_DEPENDENCIES, assetDependencies?.ViewState);
            var active = layout.EditorIds.ToHashSet();
            foreach (var key in workspace.States.Keys.Where(key => !key.StartsWith("closed:", StringComparison.Ordinal) &&
                         !active.Contains(key)).ToArray())
            {
                workspace.States.Remove(key);
            }
            if (active.Count > 0 || workspace.States.Count > 0 || System.IO.File.Exists(workspacePath))
            {
                WorkbenchLayoutStore.Write(workspacePath, workspace with { Layout = active.Count == 0 ? null : layout });
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(UiLanguage.Format("SaveLayoutFailed", error.Message));
        }
    }

    private void EditorSelectionChanged()
    {
        windowSelection++;
        InvalidateWindowViews();
    }

    private void InvalidateWindowViews()
    {
        if (windowPreview is { } previewId)
        {
            EndWindowPreview(previewId);
        }
        foreach (var session in scriptWindows.Values)
        {
            session.Invalidate();
        }
    }

    private void RefreshWindowViews()
    {
        foreach (var session in scriptWindows.Values)
        {
            session.RefreshPosition(Math.Max(0, SequenceEditor.Now), previewGeneration);
        }
    }

    private void RefreshEditorMenu()
    {
        windowMenuVersion = currentVersion?.EditorBuild.CacheKey ?? "";
        var commands = new List<(string Path, Action Focus, Action? Create)>();
        foreach (var schema in WindowSchemas())
        {
            commands.Add((schema.MenuPath, () => _ = RunAsync(() => OpenScriptWindowAsync(schema.Id)),
                () => _ = RunAsync(() => OpenScriptWindowAsync(schema.Id, create: true))));
        }
        AddRigMenu(commands);
        AddAssetDependencyMenu(commands);
        AddNativeMenus(commands);
        Window.SetEditorMenu(commands);
    }

    private IEnumerable<EditorWindowSchema> WindowSchemas() =>
        (currentVersion?.AvailableEditors.Windows.Values ?? []).Concat(currentVersion?.EditorBuild.Windows.Values ?? [])
            .DistinctBy(schema => schema.Id);

    private void RefreshEditorWindows()
    {
        RefreshScriptMenus();
        if (windowMenuVersion != (currentVersion?.EditorBuild.CacheKey ?? ""))
        {
            RefreshEditorMenu();
        }
        if (!trust.IsTrusted || currentVersion is null)
        {
            StopEditorWindows();
            return;
        }
        if (currentVersion.EditorBuild is { Success: true } current)
        {
            foreach (var (key, session) in scriptWindows.ToArray())
            {
                if (!current.Windows.ContainsKey(session.Id))
                {
                    Window.Workbench.CloseEditor(key, force: true);
                }
            }
        }
        InvalidateWindowViews();
        if (waitingEditors.Count > 0 && windowScope is not null)
        {
            var saved = waitingEditors.Where(id => id.StartsWith(windowScope, StringComparison.Ordinal)).ToArray();
            var restored = false;
            foreach (var key in saved)
            {
                var parts = key[windowScope.Length..].Split(':', 3);
                if (parts.Length == 3 && Guid.TryParseExact(parts[0], "N", out var instance) &&
                    Guid.TryParseExact(parts[1], "N", out var asset) && WindowSchemas().Any(item => item.Id == parts[2]))
                {
                    OpenScriptWindow(parts[2], asset == Guid.Empty ? null : asset, instance);
                    waitingEditors.Remove(key);
                    restored = true;
                }
            }
            if (restored)
            {
                Window.Workbench.RestoreEditors();
            }
        }
    }

    private void StopEditorWindows()
    {
        ReleaseMenuWorker();
        foreach (var key in scriptWindows.Keys.ToArray())
        {
            Window.Workbench.CloseEditor(key, force: true);
        }
    }

    internal async Task OpenScriptWindowAsync(string id, Guid? assetId = null, bool create = false)
    {
        var project = ProjectId;
        if (!trust.IsTrusted)
        {
            await AllowCodeAsync();
        }
        if (trust.IsTrusted && project == ProjectId && !Closing)
        {
            OpenScriptWindow(id, assetId, create ? Guid.NewGuid() : null);
        }
    }

    private void OpenScriptWindow(string id, Guid? assetId, Guid? newInstance)
    {
        if (File is null || !trust.IsTrusted || WindowSchemas()
            .FirstOrDefault(entry => entry.Id == id || entry.TypeName == id) is not { } schema)
        {
            throw new InvalidDataException($"{id} · {UiLanguage.Get("EditorWindowInvalid")}");
        }
        var project = ProjectId;
        var generation = trust.Generation;
        var instance = newInstance ?? scriptWindows.Values.FirstOrDefault(item =>
            item.Id == schema.Id && item.AssetId == assetId)?.InstanceId ?? Guid.NewGuid();
        var key = $"{windowScope}{instance:N}:{assetId.GetValueOrDefault():N}:{schema.Id}";
        var localKey = $"closed:script:{assetId.GetValueOrDefault():N}:{schema.Id}";
        var owner = workspace;
        Window.Workbench.OpenEditor(key, schema.MenuPath.Split('/')[^1], Create, closed: () =>
        {
            if (scriptWindows.Remove(key, out var removed))
            {
                owner.Remember(localKey, removed.LocalState);
                removed.Dispose();
                EndWindowPreview(instance);
            }
        });

        bool Active() => !Closing && project == ProjectId && trust.IsTrusted && generation == trust.Generation &&
            scriptWindows.TryGetValue(key, out var session) && session.InstanceId == instance && !session.IsDisposed;

        EditorWindowPane Create()
        {
            var session = new EditorWindowSession(schema.Id, instance, assetId, Read, Respond)
            {
                LocalState = owner.Recall(key, newInstance is null ? localKey : null)
            };
            scriptWindows.Add(key, session);
            session.Failed += () => EndWindowPreview(instance);
            session.Refresh();
            return new() { DataContext = session };
        }

        EditorWindowUpdate? Read()
        {
            if (!Active() || currentVersion?.BuildForWindow(schema.Id) is not { } build)
            {
                EndWindowPreview(instance);
                return null;
            }
            var revision = projectRevision;
            var epoch = windowSelection;
            if (windowSnapshot?.Revision != revision || windowSnapshot.TimelineId != Document.TimelineId)
            {
                windowSnapshot = EditorSnapshot.From(Document, revision);
            }
            return new(build, Document.Resources, windowSnapshot, WindowSelection(), InspectorAssets(),
                LogSink("EditorTool", instance, build.CacheKey), () => Active() && projectRevision == revision &&
                    epoch == windowSelection && currentVersion?.BuildForWindow(schema.Id).CacheKey == build.CacheKey);
        }

        async Task Respond(EditorWindowUpdate update, EditorWindowEvent input, ScriptResult result)
        {
            var frame = result.Window!;
            var interactive = input.Key != "Escape" &&
                input.Kind is "click" or "change" or "preview" or "down" or "drag" or "up" or "drop" or "key" or "wheel";
            if (interactive && result.Changes is { IsEmpty: false } changes)
            {
                var previewOnly = frame.Preview || input.Kind is "drag" or "preview";
                await ApplyWindowChanges(changes, update.IsCurrent, instance, schema.MenuPath, previewOnly);
            }
            else if (input.Kind is "change" or "up" or "cancel" or "blur" or "open" || input.Key == "Escape")
            {
                EndWindowPreview(instance);
            }
            if (!Active())
            {
                return;
            }
            if (interactive && result.EditorActions.Length > 0)
            {
                await ApplyEditorActionsAsync(result.EditorActions);
            }
            if (interactive && frame.Open is { } requested && Active())
            {
                OpenScriptWindow(requested, frame.AssetId, frame.Create ? Guid.NewGuid() : null);
            }
            if (frame.Close && Active())
            {
                Window.Workbench.CloseEditor(key);
            }
        }
    }

    private EditorSelection WindowSelection() => new(SequenceEditor.Selection.TrackId,
        [.. SequenceEditor.SelectedClips], Math.Max(0, SequenceEditor.Now))
    {
        AssetIds = [.. SelectedAssetIds], ActiveAssetId = ActiveAssetId, ActiveFolderId = ActiveFolderId
    };

    private void EndWindowPreview(Guid instance)
    {
        if (windowPreview == instance)
        {
            windowPreview = null;
            if (!Closing && dragDocument is null)
            {
                TryRefreshFrame(Document);
            }
        }
    }

    private async Task ApplyWindowChanges(EditorChangeSet changes, Func<bool> current, Guid instance, string title, bool previewOnly)
    {
        var file = File!;
        void Check()
        {
            if (!current() || File != file || changes.Revision != projectRevision || changes.TimelineId != Document.TimelineId)
            {
                throw new InvalidOperationException(UiLanguage.Get("ScriptEditorToolStale"));
            }
            if (ToolBusy || Operations.IsEditingRestricted || dragDocument is not null || code.HasUnappliedChanges ||
                pendingRefresh || pendingScripts)
            {
                throw new InvalidOperationException(UiLanguage.Get("EditorToolBusy"));
            }
        }

        Check();
        if (changes.AssetEdits.Length > 0)
        {
            if (!previewOnly)
            {
                await ReviewAssetChangesAsync(file, changes, title, Check);
            }
            return;
        }
        if (previewOnly)
        {
            if (TryRefreshFrame(EditorToolPlan.PreviewVisuals(Document, projectRevision, changes)))
            {
                windowPreview = instance;
            }
            else
            {
                EndWindowPreview(instance);
            }
            return;
        }
        var plan = EditorToolPlan.Preview(Document, projectRevision, changes);
        if (changes.AddTracks.Length + changes.AddClips.Length + changes.BlackboardEdits.Length + changes.Bindings.Length > 0 ||
            changes.TextChanges.Length + changes.TimingChanges.Length != 1)
        {
            await using var review = new EditorReviewViewModel(file, plan, title, SequenceEditor.Now, true,
                LogSink("EditorTool", instance, currentVersion?.EditorBuild.CacheKey));
            if (!await new EditorReviewWindow(review).ShowDialog<bool>(Window))
            {
                EndWindowPreview(instance);
                return;
            }
        }
        Check();
        var result = plan.Apply(Document, projectRevision);
        windowPreview = null;
        CommitPlannedEdit(result.TimelineId, result, "HistoryBatch");
    }
}
