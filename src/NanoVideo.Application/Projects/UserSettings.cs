using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed record UserSettings
{
    public ExternalToolsSettings ExternalTools { get; init; } = new();
    public bool TimelineSnap { get; init; }
    public string TimelineEditMode { get; init; } = "Normal";
    public SettingsValues PluginPreferences { get; init; } = new();
    public HardwareMode PreviewDecodeMode { get; init; } = HardwareMode.Auto;
    public string PreviewQuality { get; init; } = "Full";
    public int PreviewFrameRate { get; init; }
    public int PreviewGpuCacheMiB { get; init; }
    public string Language { get; init; } = "system";
    public ThemeSettings Theme { get; init; } = new();
    public Dictionary<string, string> Shortcuts { get; init; } = [];
    public bool AutoRefreshAssets { get; init; } = true;
    public bool ShowFileExtensions { get; init; } = true;
    public int EditorPreferenceVersion { get; init; }
    public bool OpenScriptsExternally { get; init; } = true;
    public string ExternalEditor { get; init; } = "auto";
    public string Workspace { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NanoVideo");
    public int AutoSaveMinutes { get; init; } = 2;
    public int BackupMinutes { get; init; } = 5;
    public int BackupCount { get; init; } = 20;
    public int MaximumConcurrentTasks { get; init; } = StudioTaskService.DEFAULT_CONCURRENCY;
    public RecentProject[] Recent { get; init; } = [];

    public UserSettings Opened(ProjectFile file)
    {
        var pinned = Recent.Any(entry => entry.Path == file.Path && entry.Pinned);
        return this with { Recent = [new(file.Path, file.Document.Name, pinned), .. Recent.Where(entry => entry.Path != file.Path)] };
    }

    public IEnumerable<RecentProject> Search(string term) => Recent.Where(entry =>
            entry.Path.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            entry.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(entry => entry.Pinned);
}
