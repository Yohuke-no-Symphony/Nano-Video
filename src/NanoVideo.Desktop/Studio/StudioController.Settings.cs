using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Scripting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal Control SettingsReference(Type type, InputAttribute input, Guid id, Action<Guid?> assign)
    {
        var schema = InspectorVersion?.AvailableEditors.DataAssets.Values.FirstOrDefault(s => s.TypeName == type.FullName);
        var options = AssetDatabase.DescribeAssets(Document)
            .Where(item => !item.Missing && (schema is not null ? item.DataType == schema.Id : AssetReader.Supports(item, type)))
            .ToArray();
        var types = options.Select(item => assets.Model.Find(item.Id)?.Type ?? item.Type.ToString()).Distinct().ToArray();
        Guid? selected = id == Guid.Empty ? null : id;
        return ReferencePicker(new(Guid.Empty, input.Id, types, selected, true),
            [(null, UiLanguage.Get("InspectorNoAsset")), .. options.Select(item => ((Guid?)item.Id, item.Name))],
            selected, "SettingsReference", assign, thumbnail: input.Thumbnail, draft: true);
    }
}
