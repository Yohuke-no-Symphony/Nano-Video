using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly CodeEditorView code = new();
    private readonly ScriptTrust trust = new();
    private Guid? editing;
    private ScriptVersion? currentVersion;
    private ScriptVersion? workingVersion;
    private CancellationTokenSource? compiling;
    private ProjectDocument? compilingInputs;
    private Task compilation = Task.CompletedTask;

    private bool HasBlockingError => currentVersion?.Blocks(Document) == true || previewFailure is not null;
    internal bool KeepRunningVersion => HasBlockingError && workingVersion is not null && trust.IsTrusted;
    internal string? CompilationStatus => previewFailure is { } failure
        ? UiLanguage.Format(KeepRunningVersion ? "PreviewFailedFallback" : "PreviewFailedPaused", failure.Error)
        : HasBlockingError
        ? UiLanguage.Get(KeepRunningVersion ? "CompileFailedFallback" : "CompileFailedPaused")
        : null;

    private void InitializeCode()
    {
        Window.Closed += (_, _) =>
        {
            compiling?.Cancel();
            previewCheckpoints.Clear();
            ReleaseInspectorWorker();
        };
        Window.SetPanel(WorkbenchPanel.Code, code);
        code.GraphRequested += () => Window.ShowPanel(WorkbenchPanel.Graph);
        code.ProjectCheck = SaveAndCheckAsync;
        code.DiagnosticRequested += item => _ = RunAsync(() => LocateDiagnosticAsync(item));
        Opened += () =>
        {
            ReleaseInspectorWorker();
            defaultForms.Clear();
            inspectorViews.Clear();
            pinnedForms.Clear();
            pinnedSections.Clear();
            compiling?.Cancel();
            compilingInputs = null;
            currentVersion = workingVersion = null;
            previewCheckpoints.Clear();
            previewFailure = null;
            componentSections.Clear();
            trust.Open(host.DirectoryPath, File!.Path);
            editing = null;
            code.Clear();
        };
        editor.EditSourceRequested += id => _ = RunAsync(() => OpenCodeAsync(id));
        Changed += RefreshCode;
    }

    private ScriptAsset? EditableScript(Guid? id)
    {
        if (Document.Resources.FirstOrDefault(r => r.Id == id && r.Extension == ".hlsli") is { } include)
        {
            return new(include.Id, "Shader", include.Name, include.Source, []) { Path = include.Path, Missing = include.Missing };
        }
        return Document.Scripts.FirstOrDefault(s => s.Id == id);
    }

    private void RefreshCode()
    {
        if (!ScriptVersion.RequiresCompilation(Document))
        {
            currentVersion = null;
        }
        else if (currentVersion?.Matches(Document.Scripts, Document.Resources, Document.Graphs) != true)
        {
            if (compilingInputs is not { } pending || pending.Scripts != Document.Scripts ||
                pending.Resources != Document.Resources || pending.Graphs != Document.Graphs)
            {
                compiling?.Cancel();
                compilingInputs = Document;
                var next = compiling = new();
                compilation = RunAsync(() => CompileChangesAsync(Document, next));
            }
            return;
        }
        if (compiling is not null)
        {
            compiling.Cancel();
            compiling = null;
            compilingInputs = null;
        }
        if (previewFailure is { } failure && (!ReferenceEquals(failure.Version, currentVersion) ||
            failure.Timeline != Document.TimelineId))
        {
            previewFailure = null;
        }
        if (HasBlockingError && workingVersion is null && trust.IsTrusted && File is { } opened)
        {
            workingVersion = LastScriptBuild.Load(host.DirectoryPath, opened);
        }
        if (currentVersion is { } version && !HasBlockingError)
        {
            if (trust.IsTrusted && version.Success && workingVersion != version && File is { } project &&
                !RequiresFirstFrame(version, Document))
            {
                RememberVersion(project, version);
            }
            var updated = version.ApplyDescriptors(Document);
            if (updated != Document)
            {
                model.Project = updated;
                if (File is { } file)
                {
                    File = file with { Document = Document };
                }
                RefreshAssets();
                RefreshGraph();
            }
        }
        code.Project = currentVersion?.EditorBuild;
        if (!trust.IsTrusted || currentVersion is null)
        {
            previewCheckpoints.Clear();
        }
        if (inspectorBuild != InspectorVersion?.AvailableEditors.CacheKey)
        {
            ReleaseInspectorWorker();
        }
        if (editing is { } id && !code.HasUnappliedChanges)
        {
            if (EditableScript(id) is { } updated)
            {
                code.Edit(updated.AsNode());
                if (currentVersion is { } build)
                {
                    code.Report(build.ForEditor(id));
                }
            }
            else
            {
                code.Clear();
                editing = null;
            }
        }
    }

    private async Task CompileChangesAsync(ProjectDocument snapshot, CancellationTokenSource pending)
    {
        var session = ProjectId;
        var directory = File?.DirectoryPath;
        try
        {
            await Operations.RunAsync("Tasks.CompileScripts", async context =>
            {
                var result = await Task.Run(() => ScriptVersion.Compile(snapshot.Scripts, context.CancellationToken,
                    snapshot.Resources, snapshot.Graphs, directory), context.CancellationToken);
                if (pending != compiling || pending.IsCancellationRequested || closing || ProjectId != session ||
                    !result.Matches(Document.Scripts, Document.Resources, Document.Graphs))
                {
                    return;
                }
                context.EnterCommit();
                compiling = null;
                compilingInputs = null;
                var previous = currentVersion;
                currentVersion = result;
                Changed?.Invoke();
                host.NotifySessionChanged();
                // Checking a new material variant can produce another build with identical running code.
                // Only carry forward a version that has already passed its first frame.
                if (result.Success && previous is { Success: true } && previous.Build.CacheKey == result.Build.CacheKey &&
                    !HasBlockingError && ReferenceEquals(currentVersion, result) &&
                    (ReferenceEquals(previous, workingVersion) || ReferenceEquals(result, workingVersion) || !trust.IsTrusted) &&
                    pipeline is not null && frameLifetime is not null && loading is not { Completion.IsCompleted: false } &&
                    pipeline.CanKeepPreview(Document))
                {
                    if (ReferenceEquals(previous, workingVersion) && File is { } file)
                    {
                        RememberVersion(file, result);
                    }
                    return;
                }
                _ = ReloadAsync();
            }, restrictEditing: false, canCancel: true, keepHistory: false, cancellationToken: pending.Token);
        }
        finally
        {
            if (compiling == pending)
            {
                compiling = null;
                compilingInputs = null;
            }
            pending.Dispose();
        }
    }

    internal bool TryPlaybackFile(ProjectFile file, out ProjectFile playback, out string status)
    {
        playback = file;
        status = CompilationStatus ?? "";
        if (!HasBlockingError)
        {
            return true;
        }
        if (!KeepRunningVersion)
        {
            return false;
        }
        playback = file with { Document = FallbackDocument(file.Document) };
        return true;
    }

    private ProjectDocument FallbackDocument(ProjectDocument document) => ScriptAssets.Normalize(document with
    {
        Scripts = workingVersion!.Scripts,
        Graphs = ScriptVersion.RestoreFunctions(document.Graphs, workingVersion.InlineFunctions()),
        Resources = document.Resources.Where(r => r.Extension == ".hlsli").SequenceEqual(workingVersion.Includes) &&
            document.Resources.Where(ScriptAssemblyPlan.IsInput).SequenceEqual(workingVersion.AssemblyInputs)
            ? document.Resources
            : [.. document.Resources.Where(r => r.Extension != ".hlsli" && !ScriptAssemblyPlan.IsInput(r)),
                .. workingVersion.Includes, .. workingVersion.AssemblyInputs]
    });

    internal async Task RequestProjectTrustAsync()
    {
        if (!trust.IsTrusted && (!trust.Allows(Document) || Document.Scripts.Any(script => script.IsEditorOnly) ||
            Document.Resources.Any(PluginLibraries.Matches)))
        {
            await AllowCodeAsync();
        }
    }

    internal async Task<bool> ConfirmExternalCodeAsync()
    {
        return !trust.IsTrusted || await Choose(Window, UiLanguage.Get("ImportExternal"),
            UiLanguage.Get("ConfirmScript"), UiLanguage.Get("Cancel"), UiLanguage.Get("GrantImport")) == 2;
    }

    private async Task AllowCodeAsync()
    {
        var opened = File?.Path;
        var result = await Choose(Window, UiLanguage.Get("CodeTrust"),
            UiLanguage.Get("TrustPrompt"),
            UiLanguage.Get("Safe"), UiLanguage.Get("Grant"), UiLanguage.Get("Remember"));
        if (File?.Path != opened || result is not (2 or 3))
        {
            return;
        }
        StopEditorWindows();
        trust.Grant(result == 3);
        previewCheckpoints.Clear();
        RefreshCode();
        RefreshProjectExtensions();
        InspectSelection();
        RefreshPinnedInspectors();
        RefreshEditorWindows();
        ScheduleImports();
        await ReloadAsync();
    }

    private async Task<ScriptAnalysis> SaveAndCheckAsync(VisualNode node, string source, CancellationToken token)
    {
        var snapshot = Document;
        if (snapshot.Resources.FirstOrDefault(r => r.Id == node.Id && r.Extension == ".hlsli") is { } include)
        {
            token.ThrowIfCancellationRequested();
            if (include.Source != source)
            {
                SaveResource(include with { Source = source });
            }
            return currentVersion?.ForEditor(node.Id) ?? new([], [], false);
        }
        var item = snapshot.Scripts.Single(script => script.Id == node.Id);
        if (item.Source == source && compiling is not null)
        {
            await compilation.WaitAsync(token);
        }
        if (item.Source == source && currentVersion is { } existing && existing.Matches(snapshot.Scripts, snapshot.Resources, snapshot.Graphs))
        {
            return existing.ForEditor(node.Id);
        }
        compiling?.Cancel();
        var updated = item with { Source = source };
        var next = ScriptAssets.Update(snapshot, updated);
        // Keep typing responsive. A newer draft cancels this build before the disk commit.
        return await Operations.RunAsync("Tasks.CompileScripts", async context =>
        {
            var cancellation = context.CancellationToken;
            var directory = File?.DirectoryPath;
            var build = await Task.Run(() => ScriptVersion.Compile(next.Scripts, cancellation, next.Resources, next.Graphs, directory), cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (editing != node.Id || Document != snapshot)
            {
                throw new IOException(UiLanguage.Get("ScriptSaveAgain"));
            }
            if (build.Success)
            {
                next = ScriptAssets.Normalize(next with { Scripts = build.Scripts });
            }
            if (source != item.Source)
            {
                context.EnterCommit();
                if (File is { } file)
                {
                    if (item.Missing)
                    {
                        throw new IOException(UiLanguage.Format("ScriptRestoreMissing", item.Label));
                    }
                    next = ScriptFiles.SaveEdits(file with { Document = next }, item.Id).Document;
                }
                currentVersion = build;
                Edit(next);
            }
            return build.ForEditor(node.Id);
        }, restrictEditing: false, canCancel: true, keepHistory: false, resource: File?.Path, cancellationToken: token);
    }

    internal async Task FlushScriptAsync()
    {
        if (code.HasUnappliedChanges)
        {
            await code.FlushAsync();
            if (code.HasUnappliedChanges)
            {
                throw new IOException(UiLanguage.Get("ScriptWriteFailed"));
            }
        }
    }

    private async Task<bool> CanDiscardCode()
    {
        if (code.HasUnappliedChanges)
        {
            await code.FlushAsync();
        }
        return !code.HasUnappliedChanges ||
            await Choose(Window, UiLanguage.Get("Changes"), UiLanguage.Get("Leave"), UiLanguage.Get("DropChanges"), UiLanguage.Get("ReturnEditor")) == 1;
    }

    private Task LocateDiagnosticAsync(ScriptDiagnostic issue)
    {
        var script = EditableScript(issue.ScriptId);
        return script is null ? Task.CompletedTask : OpenCodeAsync(script.Id, issue.Line, issue.Column);
    }

    private async Task OpenCodeAsync(Guid? id, int line = 0, int column = 0, bool? external = null)
    {
        var project = ProjectId;
        var scriptId = GraphData.Nodes.FirstOrDefault(n => n.Id == id)?.ScriptId ?? id;
        if (EditableScript(scriptId) is not { } script)
        {
            throw new InvalidOperationException(UiLanguage.Get("ScriptSelectNode"));
        }
        if (editing != scriptId && !await CanDiscardCode() || project != ProjectId || closing)
        {
            return;
        }
        if ((external ?? host.Settings.OpenScriptsExternally) && File is not null && !code.HasUnappliedChanges)
        {
            try
            {
                await LaunchEditorAsync(script.Id, line, column);
                return;
            }
            catch (Exception error)
            {
                if (project != ProjectId || closing)
                {
                    return;
                }
                LogEditorMessage("Warning", "Script", UiLanguage.Format("ScriptExternalFallback", error.Message),
                    assetId: script.Id, path: script.Path, stack: error.StackTrace);
            }
        }
        editing = scriptId;
        code.Edit(script.AsNode());
        if (currentVersion is { } build)
        {
            code.Report(build.ForEditor(script.Id));
        }
        Window.ShowPanel(WorkbenchPanel.Code);
        if (line > 0)
        {
            code.LocateAt(line, column);
        }
    }
}
