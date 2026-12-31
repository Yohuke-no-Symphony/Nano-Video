using NanoVideo.Core.Assets;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

internal sealed partial class CompiledProject
{
    private IInspectorPreview? previewEditor;
    private Guid previewInstance;
    private Guid previewAsset;

    private ScriptResult DrawPreview(Guid id, InspectorPreviewRequest request, AssetReader assets)
    {
        if (!request.Valid || assets.GetAssetInfo(request.AssetId) is not { } asset ||
            Build.PreviewFor(asset) is not { } registration || registration.SourceId != id)
        {
            return Invalid();
        }
        if (previewEditor is null)
        {
            var type = AssemblyFor(id).GetType(registration.Editor, throwOnError: true)!;
            previewEditor = (IInspectorPreview)Activator.CreateInstance(type)!;
            previewInstance = request.InstanceId;
            previewAsset = request.AssetId;
        }
        if (previewInstance != request.InstanceId || previewAsset != request.AssetId ||
            previewEditor.GetType().FullName != registration.Editor)
        {
            return Invalid();
        }
        var context = new InspectorPreviewContext(request, assets);
        previewEditor.Draw(context);
        var frame = context.Result();
        return frame.ValidFor(request, assets) ? new(null, [], []) { Preview = frame } : Invalid();

        static ScriptResult Invalid() => ScriptResult.Failure("VM2034", LanguageCatalog.Get("InspectorResultInvalid"));
    }
}
