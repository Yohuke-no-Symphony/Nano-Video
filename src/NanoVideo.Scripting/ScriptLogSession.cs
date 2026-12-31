using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

// After evaluation ends, ignore late logs from asynchronous script tasks so they cannot leak into the next frame.
internal sealed class ScriptLogSession : IDisposable
{
    private readonly ScriptRequest request;
    private readonly ScriptBuild? build;
    private readonly int prefix;
    private readonly Lock gate = new();
    private TextWriter? writer;
    internal bool HasOutput { get; private set; }

    internal ScriptLogSession(ScriptRequest request, ScriptBuild? build, int prefix, TextWriter writer)
    {
        this.request = request;
        this.build = build;
        this.prefix = prefix;
        this.writer = writer;
        Debug.Current.Value = this;
    }

    internal ScriptLog Write(string level, string message, StackTrace stack, double? importProgress = null)
    {
        var frames = stack.GetFrames().Where(frame =>
            frame.GetMethod()?.Module.Assembly.GetName().Name is { } name &&
            (name is "NanoVideo.Project" or "NanoVideo.Node" || build?.Assemblies.ContainsValue(name) == true)).ToArray();
        var first = frames.FirstOrDefault(frame => frame.GetFileLineNumber() > 0);
        var path = SourcePath(first);
        var script = build?.Files.FirstOrDefault(pair => pair.Value.Path == path);
        var line = Line(first);
        var trace = string.Join("\n", frames.Select(frame =>
        {
            var method = frame.GetMethod()!;
            return $"{method.DeclaringType?.FullName}.{method.Name} ({SourcePath(frame)}:{Line(frame)})";
        }));
        var log = new ScriptLog(level, message, path, line, first?.GetFileColumnNumber() ?? 0, trace,
            script is { Value: not null } match ? match.Key : request.ScriptId, FrameIndex: request.Frame.FrameIndex,
            TimelineId: request.Editor?.TimelineId, ComponentId: request.Component?.InstanceId, ObjectId: request.Component?.ObjectId)
        {
            Compilation = build?.Key, WorkerProcessId = Environment.ProcessId, ImportProgress = importProgress
        };
        lock (gate)
        {
            if (writer is not null)
            {
                writer.WriteLine(JsonSerializer.Serialize(new ScriptResponse(Log: log)));
                HasOutput = true;
            }
        }
        return log;

        static string? SourcePath(StackFrame? frame)
        {
            var file = frame?.GetFileName()?.Replace('\\', '/');
            return file?.StartsWith("./", StringComparison.Ordinal) == true ? file[2..] : file;
        }

        int Line(StackFrame? frame)
        {
            var offset = build?.Files.Values.FirstOrDefault(entry => entry.Path == SourcePath(frame))?.PrefixLines ?? prefix;
            return Math.Max(0, (frame?.GetFileLineNumber() ?? 0) - offset);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            writer = null;
        }
        Debug.Current.Value = null;
    }
}
