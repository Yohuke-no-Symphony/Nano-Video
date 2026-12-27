using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.ScriptProjects;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private string? synchronizedFile;
    private bool workspaceBusy;
    private ProjectDocument? publishedScriptDocument;

    private void InitializeScriptProjects()
    {
        assets.ImportScriptRequested += () => _ = RunAsync(ImportScriptAsync);
        assets.ExportScriptRequested += id => _ = RunAsync(() => ExportScriptAsync(id));
        assets.OpenProjectRequested += () => _ = RunAsync(() => OpenScriptProjectAsync(true));
        Menu("代码", "导入脚本…", ImportScriptAsync);
        Menu("代码", "导出当前脚本…", () => ExportScriptAsync(editing));
        Menu("代码", "生成脚本工程…", () => OpenScriptProjectAsync(false));
        Menu("代码", "在 IDE 中打开脚本工程", () => OpenScriptProjectAsync(true));
        Menu("代码", "从 IDE 同步脚本", () => SynchronizeScriptsAsync(false));
        Opened += () =>
        {
            synchronizedFile = null;
            publishedScriptDocument = null;
        };
        Window.Activated += (_, _) =>
        {
            if (File is { } current && current.Path == synchronizedFile && !workspaceBusy && !code.HasUnappliedChanges)
            {
                _ = RunAsync(() => SynchronizeScriptsAsync(true));
            }
        };
    }

    private async Task ImportScriptAsync()
    {
        var folder = assets.Model.ScriptFolder;
        var original = Document;
        var path = (await Pick(Window, "导入脚本", false, "*.cs", "*.sksl")).FirstOrDefault();
        if (path is null)
        {
            return;
        }
        var asset = await Task.Run(() => ScriptWorkspace.ImportScript(path));
        if (original == Document)
        {
            await AddScriptAsync(asset, folder);
        }
    }

    private async Task ExportScriptAsync(Guid? id)
    {
        var script = Document.Scripts.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("请先打开需要导出的脚本。");
        if (editing == id && code.HasUnappliedChanges)
        {
            throw new InvalidOperationException("请先应用编辑器中的修改，再导出脚本。");
        }
        var extension = ScriptSource.Extension(script.Kind);
        var target = await Window.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = "导出脚本", SuggestedFileName = script.Label + extension,
            DefaultExtension = extension.TrimStart('.'), ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(script.Kind == "Shader" ? "SkSL" : "C#") { Patterns = ["*" + extension] }]
        });
        if (target?.TryGetLocalPath() is { } path)
        {
            await Task.Run(() => ScriptWorkspace.ExportScript(script, path, overwrite: true));
        }
    }

    private async Task OpenScriptProjectAsync(bool launch)
    {
        if (code.HasUnappliedChanges)
        {
            throw new InvalidOperationException("请先应用源代码，再生成 IDE 工程。");
        }
        if (File is null || model.Modified)
        {
            await SaveAsync();
        }
        if (File is not { } current)
        {
            return;
        }
        var project = await PublishScriptsAsync(current);
        if (project is null)
        {
            return;
        }
        if (launch)
        {
            OpenExternal(project);
        }
        else if (await Choose(Window, "已生成脚本工程", project, "打开所在目录", "完成") == 1)
        {
            OpenExternal(Path.GetDirectoryName(project)!);
        }
    }

    private static void OpenExternal(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"无法通过系统默认程序打开，请在 IDE 中打开 {path}", ex);
        }
    }

    private void RememberWorkspace(ProjectFile file)
    {
        synchronizedFile = file.Path;
        publishedScriptDocument = file.Document;
    }

    internal async Task<string?> PublishScriptsAsync(ProjectFile current)
    {
        if (workspaceBusy)
        {
            throw new InvalidOperationException("脚本正在同步，请稍后重试。");
        }
        workspaceBusy = true;
        try
        {
            var path = await Task.Run(() => ScriptWorkspace.Export(current));
            if (File != current)
            {
                return null;
            }
            RememberWorkspace(current);
            return path;
        }
        finally
        {
            workspaceBusy = false;
        }
    }

    private async Task SaveWorkspaceAsync()
    {
        if (File is { } current && synchronizedFile == current.Path && !workspaceBusy &&
            (publishedScriptDocument?.Scripts != Document.Scripts || publishedScriptDocument.Folders != Document.Folders ||
             publishedScriptDocument.ScriptFolderIds != Document.ScriptFolderIds))
        {
            await PublishScriptsAsync(current);
        }
    }

    internal async Task SynchronizeScriptsAsync(bool automatic)
    {
        if (workspaceBusy)
        {
            return;
        }
        if (File is not { } original || !System.IO.File.Exists(ScriptWorkspace.ProjectPath(original)))
        {
            if (automatic)
            {
                return;
            }
            throw new InvalidOperationException("请先在「代码」菜单生成脚本工程。");
        }
        if (code.HasUnappliedChanges)
        {
            throw new InvalidOperationException("请先处理编辑器中未应用的修改，再同步外部脚本。");
        }

        workspaceBusy = true;
        try
        {
            var changes = await Task.Run(() => ScriptWorkspace.ReadChanges(original));
            if (File != original || code.HasUnappliedChanges)
            {
                return;
            }
            if (changes.Length > 0)
            {
                var updated = changes.Aggregate(original.Document, ScriptAssets.Update);
                Edit(updated);
                var next = File!;
                await Task.Run(() => ScriptWorkspace.Export(next));
                if (File == next)
                {
                    RememberWorkspace(next);
                }
            }
            if (!automatic)
            {
                if (changes.Length == 0 && File == original)
                {
                    await Task.Run(() => ScriptWorkspace.Export(original));
                    if (File == original)
                    {
                        RememberWorkspace(original);
                    }
                }
                var message = changes.Length == 0 ? "脚本工程已同步。" :
                    "已同步到工程并更新所有引用节点。\n" + string.Join("、", changes.Select(script => script.Label));
                await Choose(Window, "脚本同步", message, "完成");
            }
        }
        catch
        {
            // 自动读取遇到外部编辑冲突时只报告一次，保留两侧内容，由用户主动重试。
            synchronizedFile = null;
            throw;
        }
        finally
        {
            workspaceBusy = false;
        }
    }
}
