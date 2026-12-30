using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

// 一次求值结束后，即使脚本另起的异步任务仍在执行，也不能把旧日志写到下一帧。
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

    internal ScriptLog Write(string level, string message, StackTrace stack)
    {
        var frames = stack.GetFrames().Where(frame =>
            frame.GetMethod()?.Module.Assembly.GetName().Name is "NanoVideo.Project" or "NanoVideo.Node").ToArray();
        var first = frames.FirstOrDefault(frame => frame.GetFileLineNumber() > 0);
        var path = first?.GetFileName();
        var script = build?.Files.FirstOrDefault(pair => pair.Value.Path == path);
        var line = Line(first);
        var trace = string.Join("\n", frames.Select(frame =>
        {
            var method = frame.GetMethod()!;
            return $"{method.DeclaringType?.FullName}.{method.Name} ({frame.GetFileName()}:{Line(frame)})";
        }));
        var log = new ScriptLog(level, message, path, line, first?.GetFileColumnNumber() ?? 0, trace,
            script is { Value: not null } match ? match.Key : request.ScriptId, FrameIndex: request.Frame.FrameIndex,
            TimelineId: request.Editor?.TimelineId, ComponentId: request.Component?.InstanceId, ObjectId: request.Component?.ObjectId)
        {
            Compilation = build?.Key, WorkerProcessId = Environment.ProcessId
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

        int Line(StackFrame? frame)
        {
            var offset = build?.Files.Values.FirstOrDefault(entry => entry.Path == frame?.GetFileName())?.PrefixLines ?? prefix;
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
