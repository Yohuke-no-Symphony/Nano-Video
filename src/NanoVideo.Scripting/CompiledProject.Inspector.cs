using NanoVideo.Core.Assets;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

internal sealed partial class CompiledProject
{
    private ScriptResult Inspect(Guid id, InspectorRequest request, AssetReader assets)
    {
        if (request.Registration is { Executable: true } registration && registration.SourceId == id &&
            Build.Inspectors.Contains(registration))
        {
            assembly ??= Load();
            var type = assembly.GetType(registration.Editor, throwOnError: true)!;
            if (typeof(IInspectorEditor).IsAssignableFrom(type) && Activator.CreateInstance(type) is IInspectorEditor editor)
            {
                var context = new InspectorContext(request, assets);
                editor.Build(context);
                return new(null, [], []) { Inspector = context.Result() };
            }
        }
        else if (request.ButtonSource == id && Build.Files[id].Analysis?.Component?.Buttons
            .Any(button => button.Member == request.Action) == true)
        {
            if (!nodes.TryGetValue(id, out var node))
            {
                assembly ??= Load();
                node = new(Build, id, assembly);
                nodes.Add(id, node);
            }
            return node.Click(request);
        }
        return ScriptResult.Failure("VM2034", LanguageCatalog.Get("InspectorResultInvalid"));
    }
}
