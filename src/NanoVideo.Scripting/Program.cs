using System.Text;
using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

internal static class Program
{
    internal const string WORKER_ARGUMENT = "--script-worker";

    private static async Task<int> Main(string[] args)
    {
        if (args is not [WORKER_ARGUMENT])
        {
            return 2;
        }

        // 子进程管道只传递协议，节点的 Console 调用不应读取下一帧或覆盖响应。
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetIn(TextReader.Null);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        CompiledScript? current = null;
        CompiledProject? project = null;
        try
        {
            while (await input.ReadLineAsync() is { } line)
            {
                ScriptResult result;
                try
                {
                    var request = JsonSerializer.Deserialize<ScriptRequest>(line)
                        ?? throw new InvalidDataException(LanguageCatalog.Get("ScriptMissingRequest"));
                    if (request.LanguageId is { } language && language != LanguageCatalog.Current)
                    {
                        LanguageCatalog.Use(language);
                    }
                    if (request.Artifact is not null)
                    {
                        project?.Dispose();
                        project = new CompiledProject(request.Artifact);
                    }
                    if (request.ScriptId is null && current?.Source != request.Source)
                    {
                        var next = new CompiledScript(request.Source);
                        current?.Dispose();
                        current = next;
                    }
                    using var logs = new ScriptLogSession(request, request.ScriptId.HasValue ? project?.Build : null,
                        request.ScriptId.HasValue ? 0 : current!.PrefixLines, output);
                    try
                    {
                        result = request.ScriptId is { } id ? project!.Execute(id, request) : current!.Execute(request);
                    }
                    catch (Exception exception)
                    {
                        var failure = exception.GetBaseException();
                        var log = logs.Write("Error", failure.Message, new System.Diagnostics.StackTrace(failure, true));
                        result = new(null, [],
                        [
                            new("VM1000", failure.Message, log.Line, log.Column, true)
                            {
                                ScriptId = log.ScriptId, FilePath = log.Path, ComponentId = log.ComponentId, ObjectId = log.ObjectId
                            }
                        ]);
                    }
                }
                catch (Exception exception)
                {
                    result = ScriptResult.Failure("VM1000", exception.GetBaseException().Message);
                }
                string response;
                try
                {
                    response = JsonSerializer.Serialize(new ScriptResponse(Result: result));
                }
                catch (Exception error) when (result.Changes is not null && error is ArgumentException or JsonException)
                {
                    // 用户构造的嵌套样式中可能有不可序列化的值，不能让它结束后续请求。
                    var invalid = ScriptResult.Failure("VM2023", LanguageCatalog.Get("ScriptEditorToolResult"));
                    response = JsonSerializer.Serialize(new ScriptResponse(Result: invalid));
                }
                await output.WriteLineAsync(response);
            }
            return 0;
        }
        finally
        {
            current?.Dispose();
            project?.Dispose();
        }
    }
}
