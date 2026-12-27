using VisualMusic.Application.Projects;
using VisualMusic.Desktop.CodeEditing;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.Workbench;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly CodeEditorView code = new();
    private readonly ScriptTrust trust = new();
    private Guid? editing;

    private void InitializeCode()
    {
        Window.SetPanel(WorkbenchPanel.Code, code);
        code.GraphRequested += () => Window.ShowPanel(WorkbenchPanel.Graph);
        Menu("代码", "编辑所选节点", () => OpenCodeAsync(selectedNode));
        Menu("代码", "允许本次运行…", AllowCodeAsync);
        Menu("代码", "停止并撤销授权", () =>
        {
            trust.Allow(null);
            pipeline?.Dispose();
            pipeline = null;
            return ReloadAsync();
        });
        Opened += () =>
        {
            trust.Allow(null);
            editing = null;
            code.Clear();
        };
        editor.EditSourceRequested += id => _ = RunAsync(() => OpenCodeAsync(id));
        code.Applied += updated =>
        {
            var current = Document.Scripts.FirstOrDefault(script => script.Id == updated.Id);
            if (current is not null)
            {
                Edit(ScriptAssets.Update(Document, current with { Source = updated.Source, Ports = updated.Ports }));
            }
        };
        Changed += () =>
        {
            if (editing is { } id && !code.HasUnappliedChanges)
            {
                if (Document.Scripts.FirstOrDefault(script => script.Id == id) is { } updated)
                {
                    code.Edit(updated.AsNode());
                }
                else
                {
                    code.Clear();
                    editing = null;
                }
            }
        };
    }

    private async Task<bool> CanDiscardCode()
    {
        return !code.HasUnappliedChanges ||
            await Choose(Window, "未应用的源代码", "离开将丢失尚未应用的修改。", "放弃修改", "返回编辑") == 1;
    }

    private async Task OpenCodeAsync(Guid? id)
    {
        var scriptId = GraphData.Nodes.FirstOrDefault(n => n.Id == id)?.ScriptId ?? id;
        var script = Document.Scripts.FirstOrDefault(s => s.Id == scriptId);
        if (script is null)
        {
            throw new InvalidOperationException("请选择一个 C# 或 SkSL 节点。");
        }
        if (editing != scriptId)
        {
            if (!await CanDiscardCode())
            {
                return;
            }
            code.Edit(script.AsNode());
            editing = scriptId;
        }
        Window.ShowPanel(WorkbenchPanel.Code);
    }

    private async Task AllowCodeAsync()
    {
        var graph = GraphData;
        var nodes = graph.Nodes.Where(n => n.Kind is "Code" or "Draw" or "Shader").Select(n => n.Label);
        if (await Choose(Window, "检查工程源码", $"运行以下节点的当前源码？\n{string.Join("、", nodes)}\n\nC# 代码可读写文件和访问网络。请仅运行已检查且可信的代码。关闭工程后授权失效。", "允许运行", "取消") == 1)
        {
            trust.Allow(graph);
            await ReloadAsync();
        }
    }
}
