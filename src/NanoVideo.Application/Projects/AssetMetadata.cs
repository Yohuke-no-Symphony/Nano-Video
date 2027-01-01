using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using System.Text.Json.Serialization;

namespace NanoVideo.Application.Projects;

internal sealed record AssetMetadata(Guid Id, string Kind)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MediaImportSettings? ImportSettings { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImportProfile? ImportProfile { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PluginImportSettings? Plugin { get; init; }

    internal static AssetMetadata? Read(string directory, string path)
    {
        var sidecar = path + ".meta";
        AssetDisk.CheckPath(directory, sidecar);
        if (!Path.Exists(sidecar))
        {
            return null;
        }
        var value = JsonFile.Read<AssetMetadata>(sidecar);
        if (value.Id == Guid.Empty || value.Id == AssetFolders.Root || string.IsNullOrWhiteSpace(value.Kind))
        {
            throw Invalid(sidecar);
        }
        value.ImportSettings?.Validate();
        return value;
    }

    internal static void Check(string directory, string path, Guid id, string kind)
    {
        if (Read(directory, path) is { } current && (current.Id != id || current.Kind != kind))
        {
            throw Invalid(path);
        }
    }

    internal static bool Ensure(string directory, string path, Guid id, string kind, ProjectWritePlan? plan = null,
        AssetMetadata? settings = null, bool updateExisting = true)
    {
        if (!(plan?.Exists(path) ?? Path.Exists(path)))
        {
            return false;
        }
        var sidecar = path + ".meta";
        _ = plan?.Watch(sidecar);
        Check(directory, path, id, kind);
        if (plan?.Exists(sidecar) ?? File.Exists(sidecar))
        {
            if (updateExisting && plan is not null && settings is not null && !plan.IsStaged(sidecar) && Read(directory, path) != settings)
            {
                plan.WriteJson(sidecar, settings);
            }
            return false;
        }
        if (plan is null)
        {
            ProjectWritePlan.CheckRecovery(directory, sidecar);
            JsonFile.Write(sidecar, settings ?? new AssetMetadata(id, kind), overwrite: false);
        }
        else
        {
            plan.WriteJson(sidecar, settings ?? new AssetMetadata(id, kind), overwrite: false);
        }
        return true;
    }

    internal static InvalidDataException Invalid(string path) =>
        new($"{LanguageCatalog.Get("ProjectInvalidAssetIndex")} {Path.GetFileName(path)}");
}
