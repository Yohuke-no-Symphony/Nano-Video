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

    internal bool KeepRunningVersion => currentVersion is { Success: false } && workingVersion is not null && trust.IsTrusted;
    internal string? CompilationStatus => currentVersion is { Success: false }
        ? UiLanguage.Get(KeepRunningVersion ? "CompileFailedFallback" : "CompileFailedPaused")
        : null;

    private void InitializeCode()
    {
        Window.SetPanel(WorkbenchPanel.Code, code);
        code.GraphRequested += () => Window.ShowPanel(WorkbenchPanel.Graph);
        code.ProjectCheck = SaveAndCheckAsync;
        code.DiagnosticRequested += item => _ = RunAsync(() => LocateDiagnosticAsync(item));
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
        // Keep typing responsive. A newer draft cancels this build before the disk commit.
        return await Operations.RunAsync("Tasks.CompileScripts", async context =>
        {
            var cancellation = context.CancellationToken;
            var build = await Task.Run(() => ScriptVersion.Compile(next.Scripts, cancellation), cancellation);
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
        var script = Document.Scripts.FirstOrDefault(item => item.Id == issue.ScriptId);
        return script is null ? Task.CompletedTask : OpenCodeAsync(script.Id, issue.Line, issue.Column);
    }

    private async Task OpenCodeAsync(Guid? id, int line = 0, int column = 0)
    {
        var scriptId = GraphData.Nodes.FirstOrDefault(n => n.Id == id)?.ScriptId ?? id;
        if (Document.Scripts.FirstOrDefault(s => s.Id == scriptId) is not { } script)
        {
            throw new InvalidOperationException(UiLanguage.Get("ScriptSelectNode"));
        }
        if (editing != scriptId && !await CanDiscardCode())
        {
            return;
        }
        if (host.Settings.OpenScriptsExternally && File is not null)
        {
            try
            {
                await LaunchEditorAsync(script.Id, line, column);
                return;
            }
            catch (Exception error)
            {
                transport.Status = UiLanguage.Format("ScriptExternalFallback", error.Message);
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
