using System.Text.Json;

namespace NanoVideo.Desktop.Workbench;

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
        return layout.MigrateStudioSession();
    }

    public void SaveSession(WorkbenchLayout layout)
    {
        EnsureValid(layout);
        if (sessionPath is not null)
        {
            Write(sessionPath, layout with { SessionVersion = 1 });
        }
    }

    public IReadOnlyDictionary<string, WorkbenchLayout> Presets => LoadPresets();

    public void SaveAs(string name, WorkbenchLayout layout)
    {
        EnsureValid(layout);
        var presets = LoadPresets();
        if (!presets.TryAdd(CheckName(name), layout))
        {
            throw new InvalidDataException(UiLanguage.Get("LayoutExists"));
        }

        SavePresets(presets);
    }

    public void Update(string name, WorkbenchLayout layout)
    {
        EnsureValid(layout);
        var presets = LoadPresets();
        if (!presets.ContainsKey(name))
        {
            throw new InvalidDataException(UiLanguage.Get("LayoutGone"));
        }

        presets[name] = layout;
        SavePresets(presets);
    }

    public void Rename(string name, string newName)
    {
        var presets = LoadPresets();
        if (!presets.Remove(name, out var original) || !presets.TryAdd(CheckName(newName), original))
        {
            throw new InvalidDataException(UiLanguage.Get("LayoutUnavailable"));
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
            throw new InvalidDataException(UiLanguage.Get("InvalidName"));
        }
        return name.Trim();
    }

    private static void EnsureValid(WorkbenchLayout layout)
    {
        if (layout is null || !layout.IsValid())
        {
            throw new InvalidDataException(UiLanguage.Get("InvalidPanel"));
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

    internal static T? Read<T>(string? path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException(UiLanguage.Get("EmptyLayout"));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(UiLanguage.Get("DamagedLayout"), ex);
        }
    }

    internal static void Write<T>(string path, T value)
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
