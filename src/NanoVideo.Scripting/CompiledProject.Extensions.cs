using System.Reflection;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

internal sealed partial class CompiledProject
{
    private bool TryExecuteExtension(ScriptRequest request, out ScriptResult result)
    {
        if (request.Import is { } source)
        {
            var importer = Build.Importers.Single(item => item.Id == source.Id && item.ScriptId == request.ScriptId);
            var type = AssemblyFor(importer.ScriptId).GetType(importer.TypeName, throwOnError: true)!;
            var instance = (ScriptedImporter)(source.Settings is { } settings
                ? DataAssetJson.Deserialize(settings, type) : Activator.CreateInstance(type)!);
            var context = new AssetImportContext(source, Build, request.Frame.AssetDatabase);
            instance.OnImportAsset(context);
            result = new(null, [], []) { Import = context.Finish(importer.Preprocess) };
            return true;
        }
        if (request.Menu is { } menu && request.Editor is { } snapshot && request.Selection is { } selection)
        {
            var entry = Build.MenuItems.Single(item => item.Path == menu.Path && item.ScriptId == request.ScriptId && !item.Validate);
            var validator = Build.MenuItems.SingleOrDefault(item => item.Path == menu.Path && item.Validate);
            var enabled = validator is null || Invoke(validator, new(Build, snapshot, selection, menu.Context)) is true;
            if (!enabled || menu.Validate)
            {
                result = new(null, [], []) { MenuEnabled = enabled };
                return true;
            }
            var command = new MenuCommand(Build, snapshot, selection, menu.Context);
            var changes = Invoke(entry, command) as EditorChangeSet ?? command.Changes.Build();
            result = new(null, [], []) { MenuEnabled = true, Changes = changes };
            return true;
        }
        result = null!;
        return false;
    }

    private object? Invoke(MenuItemSchema schema, MenuCommand command)
    {
        var type = AssemblyFor(schema.ScriptId).GetType(schema.TypeName, throwOnError: true)!;
        var method = type.GetMethod(schema.Method, BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly, schema.UsesCommand ? [typeof(MenuCommand)] : Type.EmptyTypes);
        return method!.Invoke(null, schema.UsesCommand ? [command] : null);
    }
}
