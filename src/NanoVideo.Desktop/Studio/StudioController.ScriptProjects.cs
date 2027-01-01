using Avalonia.Platform.Storage;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ScriptAsset[]? projectScripts;
    private string? projectNamespace;
    private string[] projectIncludes = [];

    private string[] Includes(ProjectDocument project) =>
        project.Resources.Where(r => (host.Settings.ExternalTools.Include(r) || ScriptAssemblyPlan.IsInput(r)) && !r.Missing)
            .Select(r => ScriptAssemblyPlan.IsInput(r) ? $"{r.Id}/{r.Path}/{r.Source}/{r.Revision}/{r.Plugin}" : r.Path).Order().ToArray();

    private void InitializeScriptProjects()
    {
        assets.EditMediaRequested += row => _ = RunAsync(() =>
        {
            var application = host.Settings.ExternalTools.ApplicationFor(row.Asset!.Kind);
            using var process = System.Diagnostics.Process.Start(ExternalEditorLauncher.Media(application, row.FilePath!));
            return Task.CompletedTask;
        });
        assets.OpenInScriptEditor = resource =>
        {
            if (!host.Settings.ExternalTools.Handles(resource.Extension))
            {
                return false;
            }
            _ = RunAsync(() => LaunchEditorAsync(resource.Id));
            return true;
        };
        assets.IsComponent = id => CurrentComponents.Any(schema => schema.ScriptId == id);
        assets.CanAttachComponent = CanAttachComponent;
        assets.IsEditorTool = id => currentVersion?.AvailableEditors.EditorTools.ContainsKey(id) == true;
        assets.CanRunTool = () => !ToolBusy;
        Changed += () => projectRevision++;
        assets.ImportScriptRequested += () => _ = RunAsync(ImportScriptAsync);
        assets.ExportScriptRequested += id => _ = RunAsync(() => ExportScriptAsync(id));
        assets.OpenProjectRequested += () => _ = RunAsync(() => LaunchEditorAsync());
        Menu("Code", "EditNode", () => OpenCodeAsync(selectedNode));
        Menu("Code", "OpenIde", () => LaunchEditorAsync());
        Menu("Code", "EditorToolChoose", ChooseEditorToolAsync);
        assets.ResourceCommandRequested += (command, id) => _ = RunAsync(() => ResourceCommandAsync(command, id));
        Menu("Code", "RegenerateIde", () => RegenerateIdeAsync(Window, host.Settings.ExternalTools));
        Menu("Code", "ImportScript", ImportScriptAsync);
        Menu("Code", "ExportScript", () => ExportScriptAsync(editing));
        Menu("Code", "Trust", AllowCodeAsync);
        Menu("Code", "Revoke", () =>
        {
            workingVersion = null;
            previewFailure = null;
            pipeline?.Dispose();
            pipeline = null;
            // Compilation failure exits before pipeline creation. Clear the old frame and the previous inspector first.
            tracks.Clear();
            trust.Revoke();
            ClearProjectExtensions();
            previewCheckpoints.Clear();
            ScheduleImports();
            StopEditorWindows();
            inspectorViews.Clear();
            ReleaseInspectorWorker();
            InspectSelection();
            RefreshPinnedInspectors();
            return ReloadAsync();
        });
        Opened += () =>
        {
            projectScripts = null;
            projectNamespace = null;
            model.ScriptProjectError = null;
        };
        Changed += MaintainScriptProject;
    }

    private async Task ImportScriptAsync()
    {
        var folder = assets.Model.ScriptFolder;
        var original = Document;
        var path = (await Pick(Window, UiLanguage.Get("AddScript"), false, "*.cs", "*.hlsl")).FirstOrDefault();
        if (path is null)
        {
            return;
        }
        var asset = await Operations.RunAsync("Tasks.ImportScript", context => Task.Run(() =>
        {
            var imported = ScriptWorkspace.ImportScript(path);
            context.CancellationToken.ThrowIfCancellationRequested();
            return imported;
        }, context.CancellationToken), canCancel: true, resource: path);
        if (original == Document)
        {
            await AddScriptAsync(asset, folder);
        }
    }

    private async Task ExportScriptAsync(Guid? id)
    {
        await FlushScriptAsync();
        var script = Document.Scripts.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException(UiLanguage.Get("ScriptOpenBeforeExport"));
        if (editing == id && code.HasUnappliedChanges)
        {
            throw new InvalidOperationException(UiLanguage.Get("ScriptSaveBeforeExport"));
        }
        var extension = ScriptSource.Extension(script.Kind);
        var target = await Window.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = UiLanguage.Get("ScriptExportTitle"), SuggestedFileName = script.Label + extension,
            DefaultExtension = extension.TrimStart('.'), ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(script.Kind == "Shader" ? "HLSL" : "C#") { Patterns = ["*" + extension] }]
        });
        if (target?.TryGetLocalPath() is { } path)
        {
            await Operations.RunAsync("Tasks.ExportScript",
                _ => Task.Run(() => ScriptWorkspace.ExportScript(script, path, overwrite: true)),
                restrictEditing: false, resource: path);
        }
    }

    internal async Task RegenerateIdeAsync(Avalonia.Controls.Window owner, ExternalToolsSettings tools)
    {
        if (File is { } current && await Choose(owner, UiLanguage.Get("RegenerateIde"), UiLanguage.Get("IdeBackup"),
            UiLanguage.Get("Cancel"), UiLanguage.Get("RegenerateIde")) == 2)
        {
            await Operations.RunAsync("Tasks.SyncScripts", _ => Task.Run(() => ScriptWorkspace.Regenerate(current, tools)));
            model.ScriptProjectError = null;
        }
    }

    private async Task LaunchEditorAsync(Guid? id = null, int line = 1, int column = 1)
    {
        await FlushScriptAsync();
        if (File is null || Document.TimelineFiles.Length == 0 || Document.Scripts.Any(script => script.Path is null))
        {
            await SaveAsync();
        }
        if (File is not { } current)
        {
            return;
        }
        await Operations.RunAsync("Tasks.SyncScripts", _ => Task.Run(() => ScriptWorkspace.UpdateProject(current, host.Settings.ExternalTools)));
        model.ScriptProjectError = null;
        var source = id.HasValue ? ScriptWorkspace.SourceFile(current, id.Value) : null;
        ExternalEditorLauncher.Open(host.Settings.ExternalEditor, ScriptWorkspace.SolutionPath(current), source, line, column, host.Settings.ExternalTools.Arguments);
    }

    private ProjectDocument SaveNewScripts(ProjectDocument document)
    {
        if (File is not { } file || file.Document.TimelineFiles.Length == 0 || document.Scripts == Document.Scripts ||
            !document.Scripts.Any(script => script.Path is null && Document.Scripts.All(old => old.Id != script.Id)))
        {
            return document;
        }
        try
        {
            var updated = ScriptFiles.SaveEdits(file with { Document = document }).Document;
            // The file watcher may tick while the compiler worker is running.
            RememberAssetState();
            return updated;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ReportScriptProjectError(error);
            return document;
        }
    }

    private async Task SyncScriptProjectAsync(ProjectFile file)
    {
        var project = ProjectId;
        try
        {
            await Task.Run(() => ScriptWorkspace.UpdateProject(file, host.Settings.ExternalTools));
            if (project != ProjectId)
            {
                return;
            }
            projectScripts = file.Document.Scripts;
            projectNamespace = file.Document.ScriptNamespace;
            model.ScriptProjectError = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (project == ProjectId)
            {
                ReportScriptProjectError(error);
            }
        }
    }

    private void ReportScriptProjectError(Exception error)
    {
        if (model.ScriptProjectError != error.Message)
        {
            model.ScriptProjectError = error.Message;
            LogEditorMessage("Error", "Script", error.Message, stack: error.StackTrace);
        }
    }

    // Synchronous edits must publish renamed and added files before the next IDE read.
    private void MaintainScriptProject()
    {
        if (File is not { } file || file.Document.TimelineFiles.Length == 0)
        {
            return;
        }
        var scripts = file.Document.Scripts;
        var previous = projectScripts;
        var includes = Includes(file.Document);
        var force = projectNamespace != file.Document.ScriptNamespace || !projectIncludes.SequenceEqual(includes);
        projectIncludes = includes;
        if (!force && scripts == previous)
        {
            return;
        }
        projectScripts = scripts;
        projectNamespace = file.Document.ScriptNamespace;
        if (scripts.Any(script => script.Path is null) && model.ScriptProjectError is not null)
        {
            return;
        }
        if (!force && previous is not null && scripts.Length == previous.Length && scripts.Zip(previous).All(pair =>
            pair.First.Path == pair.Second.Path && pair.First.Missing == pair.Second.Missing))
        {
            return;
        }
        try
        {
            ScriptWorkspace.UpdateProject(file, host.Settings.ExternalTools);
            model.ScriptProjectError = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ReportScriptProjectError(error);
        }
    }
}
