using System.Diagnostics;
using System.Text.Json;

namespace NanoVideo.Desktop.Ui.Tests;

// Optional local macOS compatibility check. The CLI runs in an empty home and can reach only the test listener.
internal sealed partial class PublishedMcpProbe
{
    private async Task SetupCodexAsync()
    {
        var home = Directory.CreateDirectory(Path.Combine(root, "Codex")).FullName;
        await File.WriteAllTextAsync(Path.Combine(home, "config.toml"), """
            check_for_update_on_startup = false
            cli_auth_credentials_store = "file"
            mcp_oauth_credentials_store = "file"
            [analytics]
            enabled = false

            """, token);
    }

    private async Task VerifyCodexAsync(string executable, Uri endpoint)
    {
        var home = Directory.CreateDirectory(Path.Combine(root, "ClientHome")).FullName;
        var tmp = Directory.CreateDirectory(Path.Combine(home, "tmp")).FullName;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        var cancel = timeout.Token;
        Process Start(string program, params string[] command)
        {
            var start = new ProcessStartInfo("/usr/bin/sandbox-exec")
            {
                UseShellExecute = false, WorkingDirectory = home,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.Environment.Clear();
            start.Environment["HOME"] = home;
            start.Environment["CODEX_HOME"] = Path.Combine(root, "Codex");
            start.Environment["TMPDIR"] = tmp;
            start.Environment["PATH"] = Path.GetDirectoryName(executable) + ":/usr/bin:/bin";
            start.Environment["NO_PROXY"] = start.Environment["no_proxy"] = "127.0.0.1,localhost";
            start.ArgumentList.Add("-p");
            start.ArgumentList.Add($"(version 1)(allow default)(deny network-outbound)(allow network-outbound (remote tcp \"localhost:{endpoint.Port}\"))");
            start.ArgumentList.Add(program);
            foreach (var value in command)
            {
                start.ArgumentList.Add(value);
            }
            var process = Process.Start(start) ?? throw new IOException("Codex did not start.");
            // Never forward CLI traces or raw server configuration to the terminal.
            process.BeginErrorReadLine();
            return process;
        }
        static void Stop(Process process)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
        }
        using (var check = Start("/usr/bin/curl", "--noproxy", "*", "--silent", "--output", "/dev/null", "--write-out", "%{http_code}", endpoint.AbsoluteUri))
        {
            try
            {
                var code = await check.StandardOutput.ReadToEndAsync(cancel);
                await check.WaitForExitAsync(cancel);
                Assert.Equal(0, check.ExitCode);
                Assert.Equal("401", code);
            }
            finally
            {
                Stop(check);
            }
        }
        using (var list = Start(executable, "mcp", "list", "--json"))
        {
            try
            {
                var data = await list.StandardOutput.ReadToEndAsync(cancel);
                await list.WaitForExitAsync(cancel);
                Assert.Equal(0, list.ExitCode);
                using var parsed = JsonDocument.Parse(data);
                var entry = parsed.RootElement.EnumerateArray().Single(item => item.GetProperty("name").GetString() == "nanovideo");
                Assert.True(entry.GetProperty("enabled").GetBoolean());
                Assert.True(entry.GetProperty("transport").GetProperty("url").GetString() == endpoint.AbsoluteUri);
                Record("Isolated codex mcp list recognized the registered NanoVideo HTTP endpoint.");
            }
            finally
            {
                Stop(list);
            }
        }
        using var server = Start(executable, "app-server", "--stdio", "--log-dir", tmp);
        try
        {
            async Task Send(object message)
            {
                await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), cancel);
                await server.StandardInput.FlushAsync(cancel);
            }
            async Task<JsonElement> Request(int id, string method, object args)
            {
                await Send(new { id, method, @params = args });
                while (await server.StandardOutput.ReadLineAsync(cancel) is { } line)
                {
                    using var document = JsonDocument.Parse(line);
                    var message = document.RootElement;
                    if (!message.TryGetProperty("id", out var responseId) ||
                        responseId.ValueKind != JsonValueKind.Number || responseId.GetInt32() != id)
                    {
                        continue;
                    }
                    if (!message.TryGetProperty("result", out var result))
                    {
                        throw new InvalidOperationException($"Codex refused {method} with code {message.GetProperty("error").GetProperty("code").GetInt32()}.");
                    }
                    return result.Clone();
                }
                throw new IOException($"Codex closed before {method} returned.");
            }
            await Request(1, "initialize", new { clientInfo = new { name = "nanovideo_acceptance", version = "1.0" } });
            await Send(new { method = "initialized", @params = new { } });
            var status = await Request(2, "mcpServerStatus/list", new { serverName = "nanovideo", detail = "full" });
            var registered = status.GetProperty("data").EnumerateArray().Single(item => item.GetProperty("name").GetString() == "nanovideo");
            var tools = registered.GetProperty("tools");
            var names = tools.EnumerateObject().Select(tool => tool.Value.GetProperty("name").GetString()).ToArray();
            var error = registered.TryGetProperty("toolsError", out var details) ? details.GetString() : null;
            var labels = new[] { "401", "403", "404", "400", "permission", "invalid", "protocol", "failed",
                "client", "transport", "connect", "refused", "initialize", "parse", "timed out", "request", "closed",
                "sending", "send", "response", "stream", "reqwest", "url", "operation not permitted", "unexpected", "content-type",
                "auth", "bad", "not supported", "localhost", "127.0.0.1", "gateway", "internal server", "error decoding", "http", "502" };
            var summary = string.Join(", ", labels.Where(label => error?.Contains(label, StringComparison.OrdinalIgnoreCase) == true));
            Assert.True(names.Contains("get_creation_requirements") && names.Contains("list_projects"),
                $"Codex discovery yielded {names.Length} tools. Error flags: {summary}.");
            Assert.Contains("list_component_types", names);
            Assert.Equal(48, names.Length);
            Assert.Contains("get_timeline_blackboard", names);
            Record($"Codex app-server (stdio) discovered all {names.Length} NanoVideo tools via mcpServerStatus/list. No model turn started.");
            server.StandardInput.Close();
            await server.WaitForExitAsync(cancel);
            Assert.Equal(0, server.ExitCode);
        }
        finally
        {
            Stop(server);
        }
    }
}
