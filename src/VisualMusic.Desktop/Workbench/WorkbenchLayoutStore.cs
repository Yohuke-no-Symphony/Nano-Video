using System.Text.Json;

namespace VisualMusic.Desktop.Workbench;

internal sealed class WorkbenchLayoutStore
{
    private readonly string? sessionPath;
    private readonly string? presetsPath;
    private Dictionary<string, WorkbenchLayout> memory = new(StringComparer.OrdinalIgnoreCase);

    public WorkbenchLayoutStore(string? directory, int slot)
    {
        Slot = slot;
        if (directory is not null)
        {
            sessionPath = Path.Combine(directory, $"session-{slot}.json");
            presetsPath = Path.Combine(directory, "layouts.json");
        }
    }

    public int Slot { get; }

    public WorkbenchLayout ReadSession()
    {
        var layout = Read<WorkbenchLayout>(sessionPath) ?? WorkbenchLayout.Studio;
        EnsureValid(layout);
        return layout;
    }

    public void SaveSession(WorkbenchLayout layout)
    {
        EnsureValid(layout);
        if (sessionPath is not null)
        {
            Write(sessionPath, layout);
        }
    }

    public IReadOnlyDictionary<string, WorkbenchLayout> Presets => LoadPresets();

    public void SaveAs(string name, WorkbenchLayout layout)
    {
        EnsureValid(layout);
        var presets = LoadPresets();
        if (!presets.TryAdd(CheckName(name), layout))
        {
            throw new InvalidDataException("已有同名布局。");
        }

        SavePresets(presets);
    }

    public void Update(string name, WorkbenchLayout layout)
    {
        EnsureValid(layout);
        var presets = LoadPresets();
        if (!presets.ContainsKey(name))
        {
            throw new InvalidDataException("此布局已被其他窗口移除。");
        }

        presets[name] = layout;
        SavePresets(presets);
    }

    public void Rename(string name, string newName)
    {
        var presets = LoadPresets();
        if (!presets.Remove(name, out var original) || !presets.TryAdd(CheckName(newName), original))
        {
            throw new InvalidDataException("布局已移除或名称已被占用。");
        }

        SavePresets(presets);
    }

    public void Delete(string name)
    {
        var presets = LoadPresets();
        if (presets.Remove(name))
        {
            SavePresets(presets);
        }
    }

    private static string CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
        {
            throw new InvalidDataException("请输入有效的布局名称。");
        }
        return name.Trim();
    }

    private static void EnsureValid(WorkbenchLayout layout)
    {
        if (layout is null || !layout.IsValid())
        {
            throw new InvalidDataException("无法读取布局，面板配置无效。");
        }
    }

    private Dictionary<string, WorkbenchLayout> LoadPresets()
    {
        var result = new Dictionary<string, WorkbenchLayout>(
            Read<Dictionary<string, WorkbenchLayout>>(presetsPath) ?? memory, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, layout) in result)
        {
            CheckName(name);
            EnsureValid(layout);
        }
        return result;
    }

    private void SavePresets(Dictionary<string, WorkbenchLayout> presets)
    {
        if (presetsPath is not null)
        {
            Write(presetsPath, presets);
        }
        memory = presets;
    }

    private static T? Read<T>(string? path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException("布局数据为空。");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("布局文件损坏。", ex);
        }
    }

    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream, value);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
