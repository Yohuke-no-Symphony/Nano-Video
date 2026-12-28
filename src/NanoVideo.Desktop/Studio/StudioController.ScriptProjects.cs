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

    private void InitializeScriptProjects()
    {
        assets.ImportScriptRequested += () => _ = RunAsync(ImportScriptAsync);
        assets.ExportScriptRequested += id => _ = RunAsync(() => ExportScriptAsync(id));
        assets.OpenProjectRequested += () => _ = RunAsync(() => LaunchEditorAsync());
        Menu("Code", "EditNode", () => OpenCodeAsync(selectedNode));
        Menu("Code", "OpenIde", () => LaunchEditorAsync());
        Menu("Code", "ImportScript", ImportScriptAsync);
        Menu("Code", "ExportScript", () => ExportScriptAsync(editing));
        Menu("Code", "Trust", AllowCodeAsync);
        Menu("Code", "Revoke", () =>
        {
            workingVersion = null;
            pipeline?.Dispose();
            pipeline = null;
            trust.Revoke();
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
        var path = (await Pick(Window, UiLanguage.Get("AddScript"), false, "*.cs", "*.sksl")).FirstOrDefault();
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
        if (original == Document && await ConfirmExternalCodeAsync())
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
            FileTypeChoices = [new FilePickerFileType(script.Kind == "Shader" ? "SkSL" : "C#") { Patterns = ["*" + extension] }]
        });
        if (target?.TryGetLocalPath() is { } path)
        {
            await Operations.RunAsync("Tasks.ExportScript",
                _ => Task.Run(() => ScriptWorkspace.ExportScript(script, path, overwrite: true)),
                restrictEditing: false, resource: path);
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
        var project = await Operations.RunAsync("Tasks.SyncScripts", _ => Task.Run(() => ScriptWorkspace.UpdateProject(current)));
        model.ScriptProjectError = null;
        var source = id.HasValue ? ScriptWorkspace.SourceFile(current, id.Value) : null;
        ExternalEditorLauncher.Open(host.Settings.ExternalEditor, project, source, line, column);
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
            return ScriptFiles.SaveEdits(file with { Document = document }).Document;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            model.ScriptProjectError = error.Message;
            return document;
        }
    }

    private async Task SyncScriptProjectAsync(ProjectFile file)
    {
        try
        {
            await Task.Run(() => ScriptWorkspace.UpdateProject(file));
            projectScripts = file.Document.Scripts;
            projectNamespace = file.Document.ScriptNamespace;
            model.ScriptProjectError = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            model.ScriptProjectError = error.Message;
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
        var force = projectNamespace != file.Document.ScriptNamespace;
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
            ScriptWorkspace.UpdateProject(file);
            model.ScriptProjectError = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            model.ScriptProjectError = error.Message;
        }
    }
}
