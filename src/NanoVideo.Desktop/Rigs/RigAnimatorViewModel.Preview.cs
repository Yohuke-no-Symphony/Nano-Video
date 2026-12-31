using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigAnimatorViewModel
{
    private RigPreviewProjection? projection;
    private RigFrame? projectedFrame;
    private Guid? targetId;
    private string previewWarning = "";
    private bool blockedHandle;

    // Editing, validation and saving always use the source. Only the viewport sees the projected frame.
    private bool UseSource => targetId is null || targetId == Draft.RigId;
    RigBinding? IRigPreview.Binding => UseSource ? Binding : projection?.Playback.Binding;
    RigFrame? IRigPreview.Frame => UseSource ? Frame : projectedFrame;
    public string PreviewWarning => blockedHandle
        ? RigPreviewImages.Warnings(UiLanguage.Get("RigPreview.NoHandle"), previewWarning) : previewWarning;
    public bool HasPreviewWarning => PreviewWarning.Length > 0;
    internal string? PreviewChannel => projection is not null && Channel is { } sourceChannel
        ? projection.Target(sourceChannel) : Channel;

    internal void PreviewOn(Guid rig)
    {
        Guid? target = rig == Draft.RigId ? null : rig;
        if (!IsDisposed && !IsController && target != targetId)
        {
            targetId = target;
            PreviewZoom = 1;
            PreviewOffset = default;
            ClearTextures();
            Update();
        }
    }

    internal string? SourceChannel(string channel)
    {
        var property = UseSource ? channel : projection?.Source(channel);
        var blocked = property is null || !channels.Contains(property);
        if (blocked != blockedHandle)
        {
            blockedHandle = blocked;
            OnPropertyChanged(nameof(PreviewWarning));
            OnPropertyChanged(nameof(HasPreviewWarning));
        }
        if (blocked)
        {
            feedback.Report("Warning", UiLanguage.Get("RigPreview.NoHandle"));
            OnPropertyChanged(nameof(Status));
            return null;
        }
        return property;
    }

    private void PreparePreview(RigBinding sourceBinding)
    {
        var message = "";
        if (targetId is { } target && target != Draft.RigId)
        {
            try
            {
                projection = new(document, sourceBinding, target, Draft.Channels(document));
                message = projection.Warning;
            }
            catch (InvalidDataException error)
            {
                previewWarning = error.Message;
                return;
            }
        }
        var asset = projection?.Playback.Binding.Asset ?? sourceBinding.Asset;
        previewWarning = RigPreviewImages.Warnings(message, RigPreviewImages.Load(asset, textures, loadImage));
    }

    private void SetFrame(RigFrame frame, IEnumerable<string>? staged = null)
    {
        Frame = frame;
        projectedFrame = projection?.Evaluate(frame, staged);
        Redraw?.Invoke();
    }
}
