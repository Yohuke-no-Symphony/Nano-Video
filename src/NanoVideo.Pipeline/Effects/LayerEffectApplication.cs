using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

/// <summary>添加实例只写入目标图层。不能唯一确定的外部输入必须先由调用方指定。</summary>
public static class LayerEffectApplication
{
    public static EffectInstance Create(ProjectDocument document, GraphAsset asset)
    {
        var result = new EffectInstance(Guid.NewGuid(), asset.Id)
        {
            Local = asset.Definition != null && LayerEffectDefinition.SharedSpace(asset.Definition.Effects) == true
        };
        var music = asset.Definition?.Ports.Where(port => port.Kind == LayerEffectPortKind.Music).ToArray();
        if (music is [var port] && document.Sequence.Controllers is [var source])
        {
            result = result.Bind(port.Id.ToString("N"), source.Id);
        }
        return result;
    }

    public static TimelineSequence Attach(ProjectDocument document, Guid clipId, EffectInstance instance)
    {
        var asset = document.Graphs.Single(item => item.Id == instance.GraphId);
        if (asset is not { Kind: GraphKind.Filter, Definition: not null })
        {
            throw new InvalidOperationException(LanguageCatalog.Format("LayerEffectInvalid", asset.Name));
        }
        var next = TimelineProperties.ChangeClip(document.Sequence, clipId, clip =>
        {
            if (!clip.HasPicture || clip.EffectsLink.HasValue)
            {
                throw new InvalidOperationException(LanguageCatalog.Format("EffectCannotReplace", clip.Name));
            }
            return clip with { Effects = [.. clip.Effects, instance] };
        });
        PropertyFrame.Validate(LayerEffectRuntime.Expand(document with { Sequence = next }).Sequence);
        return next;
    }
}
