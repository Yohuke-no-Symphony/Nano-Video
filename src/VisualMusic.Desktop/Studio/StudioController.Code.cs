using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.CodeEditing;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.ScriptProjects;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Scripting;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly CodeEditorView code = new();
    private readonly ScriptTrust trust = new();
    private Guid? editing;
    private ScriptVersion? currentVersion;
    private ScriptVersion? workingVersion;

    internal bool KeepRunningVersion => currentVersion is { Success: false } && workingVersion is not null && trust.IsTrusted;
    internal string? CompilationStatus => currentVersion is { Success: false }
        ? KeepRunningVersion ? "编译失败 · 正在使用上次成功版本" : "编译失败 · 没有可用版本，已暂停"
        : null;

    private void InitializeCode()
    {
        Window.SetPanel(WorkbenchPanel.Code, code);
        code.GraphRequested += () => Window.ShowPanel(WorkbenchPanel.Graph);
        code.ProjectCheck = SaveAndCheckAsync;
        code.DiagnosticRequested += item => _ = RunAsync(() => LocateDiagnosticAsync(item));
        Menu("Code", "EditNode", () => OpenCodeAsync(selectedNode));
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
            currentVersion = workingVersion = null;
            trust.Open(host.DirectoryPath, File!.Path);
            editing = null;
            code.Clear();
        };
        editor.EditSourceRequested += id => _ = RunAsync(() => OpenCodeAsync(id));
        Changed += RefreshCode;
    }

    private void RefreshCode()
    {
        if (Document.Scripts.Length == 0)
        {
            currentVersion = null;
        }
        else if (currentVersion?.Matches(Document.Scripts) != true)
        {
            currentVersion = ScriptVersion.Compile(Document.Scripts);
        }
        if (currentVersion is { Success: true } version)
        {
            if (trust.IsTrusted)
            {
                workingVersion = version;
            }
            var scripts = Document.Scripts.Select(script =>
            {
                var definition = version.Scripts.First(s => s.Id == script.Id);
                return script with
                {
                    MenuPath = definition.MenuPath, TypeName = definition.TypeName,
                    Ports = script.Ports.SequenceEqual(definition.Ports) ? script.Ports : definition.Ports
                };
            }).ToArray();
            if (!scripts.SequenceEqual(Document.Scripts))
            {
                model.Project = ScriptAssets.Normalize(Document with { Scripts = scripts });
                if (File is { } file)
                {
                    File = file with { Document = Document };
                }
                RefreshAssets();
                RefreshGraph();
            }
        }
        code.Project = currentVersion?.Build;
        if (editing is { } id && !code.HasUnappliedChanges)
        {
            if (Document.Scripts.FirstOrDefault(script => script.Id == id) is { } updated)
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

    internal bool TryPlaybackFile(ProjectFile file, out ProjectFile playback, out string status)
    {
        playback = file;
        status = CompilationStatus ?? "";
        if (currentVersion is not { Success: false })
        {
            return true;
        }
        if (!KeepRunningVersion)
        {
            return false;
        }
        playback = file with { Document = ScriptAssets.Normalize(file.Document with { Scripts = workingVersion!.Scripts }) };
        return true;
    }

    internal async Task RequestProjectTrustAsync()
    {
        if (!trust.Allows(Document))
        {
            await AllowCodeAsync();
        }
    }

    internal async Task<bool> ConfirmExternalCodeAsync()
    {
        return !trust.IsTrusted || await Choose(Window, "导入外部脚本",
            "当前工程已获得运行权限。确认来源可信后，新导入的脚本可随工程运行。", "取消", "信任并导入") == 2;
    }

    private async Task AllowCodeAsync()
    {
        var opened = File?.Path;
        var result = await Choose(Window, "工程脚本信任",
            "安全模式允许查看和编辑源码。信任后，工程内脚本以及通过 IDE、Git 或其他工具写入的修改均可运行，并可读写文件和访问网络。",
            "安全模式打开", "信任并打开", "信任并在本机记住");
        if (File?.Path != opened || result is not (2 or 3))
        {
            return;
        }
        trust.Grant(result == 3);
        RefreshCode();
        await ReloadAsync();
    }

    private async Task<ScriptAnalysis> SaveAndCheckAsync(VisualNode node, string source, CancellationToken token)
    {
        var snapshot = Document;
        var item = snapshot.Scripts.Single(script => script.Id == node.Id);
        if (item.Source == source && currentVersion is { } existing && existing.Matches(snapshot.Scripts))
        {
            return existing.ForEditor(node.Id);
        }
        var updated = item with { Source = source };
        var next = ScriptAssets.Update(snapshot, updated);
        var build = await Task.Run(() => ScriptVersion.Compile(next.Scripts, token), token);
        token.ThrowIfCancellationRequested();
        if (editing != node.Id || Document != snapshot)
        {
            throw new IOException("工程内容已变化，请重新保存脚本。");
        }
        if (build.Success)
        {
            next = ScriptAssets.Normalize(next with { Scripts = build.Scripts });
        }
        if (source != item.Source)
        {
            if (File is { } file)
            {
                next = ScriptFiles.Save(file with { Document = next }).Document;
            }
            currentVersion = build;
            Edit(next);
        }
        return build.ForEditor(node.Id);
    }

    internal async Task FlushScriptAsync()
    {
        if (code.HasUnappliedChanges)
        {
            await code.FlushAsync();
            if (code.HasUnappliedChanges)
            {
                throw new IOException("源代码未能写入，请检查编辑器诊断并处理外部修改。");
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
            await Choose(Window, "未保存的源代码", "离开将丢失未保存的修改。", "放弃修改", "返回编辑") == 1;
    }

    private Task LocateDiagnosticAsync(ScriptDiagnostic issue)
    {
        var script = Document.Scripts.FirstOrDefault(item => item.Id == issue.ScriptId);
        return script is null ? Task.CompletedTask : OpenCodeAsync(script.Id, issue.Line, issue.Column);
    }

    private async Task OpenCodeAsync(Guid? id, int line = 0, int column = 0)
    {
        var scriptId = GraphData.Nodes.FirstOrDefault(n => n.Id == id)?.ScriptId ?? id;
        if (Document.Scripts.FirstOrDefault(s => s.Id == scriptId) is not { } script)
        {
            throw new InvalidOperationException("请选择一个 C# 或 SkSL 节点。");
        }
        if (editing != scriptId && !await CanDiscardCode())
        {
            return;
        }
        if (host.Settings.OpenScriptsExternally && File is { } file)
        {
            try
            {
                var path = await PublishScriptsAsync(file);
                if (path is not null)
                {
                    ExternalEditorLauncher.Open(host.Settings.ExternalEditor, path,
                        ScriptWorkspace.SourceFile(file, script.Id), line, column);
                    return;
                }
            }
            catch (Exception error)
            {
                transport.Status = $"外部编辑器打开失败，已切换到内置编辑器。{error.Message}";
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
