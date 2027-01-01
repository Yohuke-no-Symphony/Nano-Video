using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed class PluginInspectorViewModel : ObservableObject
{
    private readonly ProjectResource resource;
    private readonly PluginImportSettings original;
    private readonly Action<bool> showTypes;
    private bool showAllTypes;
    private static readonly string[] systems = ["Any", "macOS", "Windows", "Linux"];
    private static readonly string[] architectures = ["Any", "Arm64", "X64", "X86", "Arm"];

    public PluginInspectorViewModel(ProjectResource resource, bool allTypes, Action<bool> showTypes,
        Action<PluginImportSettings> save)
    {
        this.resource = resource;
        this.showTypes = showTypes;
        original = resource.Plugin ?? new() { Managed = PluginLibraries.IsManaged(resource) };
        showAllTypes = allTypes;
        Revert = new(Restore, () => Draft != original);
        Apply = new(() => save(Draft), () => Draft != original);
        Restore();
    }

    public bool Managed => original.Managed;
    public bool RestartRequired { get; init; }
    public string Path => resource.Path;
    public string Assembly => $"{original.AssemblyName} {original.Version}".Trim();
    public string[] Systems => [UiLanguage.Get("Plugin.Any"), .. systems.Skip(1)];
    public string[] Architectures => [UiLanguage.Get("Plugin.Any"), .. architectures.Skip(1)];
    public RelayCommand Apply { get; }
    public RelayCommand Revert { get; }
    public bool AutoReference
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                DraftChanged();
            }
        }
    }
    public bool ShowAllTypes
    {
        get => showAllTypes;
        set
        {
            if (SetProperty(ref showAllTypes, value))
            {
                showTypes(value);
            }
        }
    }
    public int SystemIndex
    {
        get;
        set
        {
            if ((uint)value < systems.Length && SetProperty(ref field, value))
            {
                DraftChanged();
            }
        }
    }
    public int CpuIndex
    {
        get;
        set
        {
            if ((uint)value < architectures.Length && SetProperty(ref field, value))
            {
                DraftChanged();
            }
        }
    }

    public string Binary => original.BinaryCpu == "Unknown" ? "—" :
        original.BinarySystem == "Any" && original.BinaryCpu == "Any" ? UiLanguage.Get("Plugin.Any") :
        string.Join(" · ", new[] { original.BinarySystem, original.BinaryCpu }.Where(value => value != "Any"));
    public string Status => original.BinaryCpu == "Unknown" ? UiLanguage.Get("Plugin.Invalid") :
        UiLanguage.Format(PluginLibraries.Matches(resource with { Plugin = Draft }) ? "Plugin.Compatible" : "Plugin.Incompatible",
            PluginLibraries.HostSystem, PluginLibraries.HostCpu);

    private PluginImportSettings Draft => original with
    {
        AutoReference = AutoReference, OperatingSystem = systems[SystemIndex], Cpu = architectures[CpuIndex]
    };

    private void DraftChanged()
    {
        Apply.NotifyCanExecuteChanged();
        Revert.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(Status));
    }

    private void Restore()
    {
        SystemIndex = Math.Max(0, Array.IndexOf(systems, original.OperatingSystem));
        CpuIndex = Math.Max(0, Array.IndexOf(architectures, original.Cpu));
        AutoReference = original.AutoReference;
    }
}
