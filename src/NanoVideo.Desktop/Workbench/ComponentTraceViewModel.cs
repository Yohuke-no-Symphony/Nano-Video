using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ComponentTraceViewModel(Guid componentId, ComponentSchema schema, Action<ScriptDiagnostic> open)
    : ObservableObject
{
    private ScriptDiagnostic? issue;
    private string? compilation;

    public string Values
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    public string? Symbols
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string? Error
    {
        get;
        private set => SetProperty(ref field, value);
    }

    internal void Show(ComponentFrame? frame, ProjectScripts? build, bool fallback, ScriptDiagnostic? compileError)
    {
        issue = frame?.Error is { } error && error.ComponentId == componentId ? error : compileError;
        Error = issue is null ? null : $"{Path.GetFileName(issue.FilePath ?? schema.Path)} ({issue.Line},{issue.Column}) · {issue.Message}";
        if (frame?.Inputs(componentId) is not { } inputs)
        {
            Values = UiLanguage.Get("ComponentNoFrame");
            Symbols = compilation = null;
            return;
        }
        var text = new StringBuilder(UiLanguage.Format("Console.Frame", frame.FrameIndex));
        if (frame.WorkerProcessId is { } pid)
        {
            text.Append($" · PID {pid}");
        }
        if (frame.Compilation is { } key)
        {
            text.AppendLine().Append(UiLanguage.Format("Console.Compilation", key[..Math.Min(10, key.Length)]));
            if (fallback)
            {
                text.Append(" · ").Append(UiLanguage.Get("Console.Fallback"));
            }
        }
        if (frame.Compilation != compilation)
        {
            compilation = frame.Compilation;
            Symbols = build?.CacheKey == compilation ? build?.DebugSymbolsFor(schema.ScriptId) : null;
        }
        foreach (var port in schema.InspectorInputs)
        {
            var value = port.Type switch
            {
                "Object" => inputs.Objects.TryGetValue(port.Id, out var id) ? id.ToString() : "—",
                "Series" => $"[{inputs.Series.GetValueOrDefault(port.Id)?.Length ?? 0}]",
                _ => frame.Input(componentId, port.Id)?.ToString() ?? "—"
            };
            text.AppendLine().Append($"→ {port.DisplayName}  {value}");
        }
        foreach (var port in schema.InspectorOutputs)
        {
            text.AppendLine().Append($"← {port.DisplayName}  {frame.Read(componentId, port.Id)?.ToString() ?? "—"}");
        }
        Values = text.ToString();
    }

    [RelayCommand]
    private void OpenSource()
    {
        if (issue is not null)
        {
            open(issue);
        }
    }
}
