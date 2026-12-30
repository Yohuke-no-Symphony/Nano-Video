using System.Diagnostics;
using System.Text.RegularExpressions;

namespace NanoVideo.Rendering;

internal static class HlslCompiler
{
    private const string FULLSCREEN = """
        float4 VSMain(uint id : SV_VertexID, out float2 uv : TEXCOORD0) : SV_Position
        {
            uv = float2((id << 1) & 2, id & 2);
            return float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
        }
        """;

    private const string GRID = """
        float4 VSMain(float2 p : POSITION, float2 tex : TEXCOORD0, out float2 uv : TEXCOORD0) : SV_Position
        {
            uv = tex;
            return float4(p, 0, 1);
        }
        """;

    private static readonly Regex comments = new(@"//[^\r\n]*|/\*.*?\*/",
        RegexOptions.Singleline | RegexOptions.NonBacktracking);

    internal static bool Compile(ShaderHandle handle, string source, string pixel, string? vertex, string? compute, bool grid)
    {
        var text = comments.Replace(source, " ");
        if (string.IsNullOrEmpty(compute) && pixel == "PSMain" && !Regex.IsMatch(text, @"\bPSMain\s*\(")
            && Regex.IsMatch(text, @"\bCSMain\s*\("))
        {
            compute = "CSMain";
        }
        if (!string.IsNullOrEmpty(compute))
        {
            CompileStage(handle, source, compute, "cs_6_0", "comp");
            return true;
        }
        if (string.IsNullOrEmpty(vertex) && Regex.IsMatch(text, @"\bVSMain\s*\("))
        {
            vertex = "VSMain";
        }
        CompileStage(handle, string.IsNullOrEmpty(vertex) ? (grid ? GRID : FULLSCREEN) : source,
            string.IsNullOrEmpty(vertex) ? "VSMain" : vertex, "vs_6_0", "vert");
        CompileStage(handle, source, pixel, "ps_6_0", "frag");
        return false;
    }

    private static void CompileStage(ShaderHandle handle, string source, string entry, string profile, string stage)
    {
        if (!Regex.IsMatch(entry, @"\A[A-Za-z_]\w*\z") || source.Contains('\0'))
        {
            throw new ArgumentException($"Invalid HLSL entry point or source ({entry}).", nameof(source));
        }
        // Explicit shaderc opt-in for developer builds. DXC diagnostics are never retried with another compiler.
        var tool = Environment.GetEnvironmentVariable("NANOVIDEO_GLSLC");
        int result;
        if (!string.IsNullOrEmpty(tool))
        {
            var bytes = CompileWithShaderc(tool, source, entry, stage);
            result = ShaderNative.AddSpirv(handle, bytes, (nuint)bytes.Length, entry);
        }
        else
        {
            result = ShaderNative.Compile(handle, ShaderNative.Compiler, source, entry, profile);
        }
        if (result == 0)
        {
            throw new ArgumentException(ShaderNative.Error(handle), nameof(source));
        }
    }

    private static byte[] CompileWithShaderc(string tool, string source, string entry, string stage)
    {
        var start = new ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            ArgumentList =
            {
                "-x", "hlsl", $"-fshader-stage={stage}", $"-fentry-point={entry}", "--target-env=vulkan1.1",
                "-fauto-bind-uniforms", "-fauto-map-locations", "-o", "-", "-"
            }
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException(tool);
        using var bytes = new MemoryStream();
        var read = process.StandardOutput.BaseStream.CopyToAsync(bytes);
        var error = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(source);
        process.StandardInput.Close();
        process.WaitForExit();
        read.GetAwaiter().GetResult();
        var diagnostics = error.GetAwaiter().GetResult();
        if (process.ExitCode != 0 || diagnostics.Contains("Entry point not found", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(diagnostics, nameof(source));
        }
        return bytes.ToArray();
    }
}
