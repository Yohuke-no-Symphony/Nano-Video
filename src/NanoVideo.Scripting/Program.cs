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
                    if (request.Scripts is not null)
                    {
                        project?.Dispose();
                        project = new CompiledProject(request.Scripts);
                    }
                    if (request.ScriptId is { } id && project is not null)
                    {
                        result = project.Execute(id, request);
                    }
                    else
                    {
                        if (current?.Source != request.Source)
                        {
                            var next = new CompiledScript(request.Source);
                            current?.Dispose();
                            current = next;
                        }
                        result = current.Execute(request);
                    }
                }
                catch (Exception exception)
                {
                    result = ScriptResult.Failure("VM1000", exception.GetBaseException().Message);
                }
                await output.WriteLineAsync(JsonSerializer.Serialize(result));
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
