using System.Text.Json;
using VisualMusic.Core.Graph;

namespace VisualMusic.Graph;

public static class TransitionPresets
{
    public static IReadOnlyList<GraphAsset> All { get; } = Load();

    private static IReadOnlyList<GraphAsset> Load()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Presets", "Transitions");
        var graphs = Directory.EnumerateFiles(directory, "*.vmgraph").Order(StringComparer.Ordinal)
            .Select(path => JsonSerializer.Deserialize<GraphAsset>(File.ReadAllBytes(path))
                ?? throw new InvalidDataException($"转场文件无效 {Path.GetFileName(path)}")).ToArray();
        if (graphs.Length != 30 || graphs.Select(g => g.Id).Distinct().Count() != graphs.Length ||
            graphs.Any(g => g.Kind != GraphKind.Transition || g.Id == Guid.Empty))
        {
            throw new InvalidDataException("内置转场预设不完整或标识重复。");
        }
        return Array.AsReadOnly(graphs);
    }
}
