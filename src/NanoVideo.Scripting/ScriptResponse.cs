using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed record ScriptResponse(ScriptResult? Result = null, ScriptLog? Log = null, string? PrimaryLayer = null)
{
    private static readonly JsonSerializerOptions options = new() { Converters = { new DrawCommandConverter() } };

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NextComponent { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ScriptAssetRead? AssetRead { get; init; }

    internal static string Serialize(ScriptResult result, int? nextComponent = null)
    {
        // Commands 为兼容单输出脚本保留。多端口节点的主图层只跨进程传一次。
        if (result.Commands.Length > 0)
        {
            foreach (var (key, layer) in result.Layers)
            {
                if (ReferenceEquals(layer, result.Commands))
                {
                    return JsonSerializer.Serialize(new ScriptResponse(result with { Commands = [] }, PrimaryLayer: key), options);
                }
            }
        }
        return JsonSerializer.Serialize(new ScriptResponse(result) { NextComponent = nextComponent }, options);
    }

    internal static ScriptResponse? Deserialize(string line)
    {
        var response = JsonSerializer.Deserialize<ScriptResponse>(line, options);
        if (response?.PrimaryLayer is not { } key)
        {
            return response;
        }
        if (response.Result is not { Commands.Length: 0 } result || !result.Layers.TryGetValue(key, out var commands))
        {
            throw new JsonException();
        }
        return response with { Result = result with { Commands = commands } };
    }
}
