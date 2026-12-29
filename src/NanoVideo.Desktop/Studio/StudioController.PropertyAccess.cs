using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal IEnumerable<DriverSource> ControllerSources(ProjectDocument document) =>
        MusicSources(document).Concat(ComponentOutputs(document));

    internal ComponentSchema ComponentDescriptor(Guid scriptId)
    {
        if (currentVersion is not { Build.Success: true } version || !version.Matches(Document.Scripts) ||
            !version.Build.Components.TryGetValue(scriptId, out var schema) ||
            !Document.Scripts.Any(script => script.Id == scriptId && !script.Missing))
        {
            throw new InvalidOperationException(UiLanguage.Get("ScriptComponentMissing"));
        }
        return schema;
    }

    internal static (MaterialAsset Material, ShaderProperty[] Fields) MaterialFields(ProjectDocument document, Guid id)
    {
        var item = document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing && r.Extension == ".nvmat")
            ?? throw ReferenceChanged();
        var asset = ReadMaterial(item);
        using var program = LoadMaterial(document, asset);
        var fields = program.Properties.Where(p => p.Widget is not ("hide" or "gradient" or "curve") &&
            (p.IsTextureSlot && program.UsesTexture(p.Name) || p.IsNumeric && p.Defaults.Length is >= 1 and <= 4)).ToArray();
        return (asset, fields);
    }

    internal static ProjectDocument SetMaterialValue(ProjectDocument document, Guid materialId, string name,
        PropertyValue? value, Guid? effectId)
    {
        var (asset, fields) = MaterialFields(document, materialId);
        var field = fields.FirstOrDefault(f => f.Name == name && f.IsNumeric) ?? throw ReferenceChanged();
        if (value is { } next && (!next.IsValid || !field.AcceptsValue(next.Count) ||
            next.ToFloats().Any(v => !float.IsFinite(v) || v < field.Minimum || v > field.Maximum)))
        {
            throw new InvalidOperationException(UiLanguage.Format("ComponentInvalid", name));
        }
        var updated = value is { } number ? asset with
        {
            Values = new(asset.Values) { [name] = number.ToFloats() }
        } : MaterialEdits.RestoreDefault(asset, field);
        if (effectId is { } id)
        {
            return document with
            {
                Sequence = NanoVideo.Timeline.TimelineProperties.ChangeEffect(document.Sequence, id, effect =>
                    value.HasValue ? MaterialEdits.Override(effect, field, updated) : MaterialEdits.FollowShared(effect, name))
            };
        }
        var source = JsonSerializer.Serialize(updated, resourceJson);
        return document with
        {
            Resources = document.Resources.Select(r => r.Id == materialId ? r with { Source = source } : r).ToArray()
        };
    }
}
