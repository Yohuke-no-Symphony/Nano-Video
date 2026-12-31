using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class LayerEffectEditorViewModel
{
    private CancellationTokenSource? pending;

    [ObservableProperty]
    private VideoTime previewTime;

    [ObservableProperty]
    private string previewStatus = "";

    [ObservableProperty]
    private Bitmap? preview;

    partial void OnPreviewTimeChanged(VideoTime value) => InvalidatePreview();

    public async Task PreviewAsync()
    {
        InvalidatePreview();
        if (!ready || Plan == null)
        {
            return;
        }
        using var request = new CancellationTokenSource();
        pending = request;
        PreviewStatus = UiLanguage.Get("LoadingPreview");
        try
        {
            var sample = file with { Document = PreviewDocument() };
            var token = request.Token;
            var seconds = PreviewTime;
            var result = await Task.Run(async () =>
            {
                using var renderer = await DesignPreview.OpenAsync(sample, sample.Document.TimelineId, trusted, token);
                return await renderer.DrawAsync(Math.Clamp(seconds, 0, Math.Max(0, renderer.Duration - .001)), token);
            }, token);
            if (request == pending)
            {
                Preview = result;
                PreviewStatus = "";
            }
            else
            {
                result.Dispose();
            }
        }
        catch (Exception error)
        {
            if (request == pending)
            {
                PreviewStatus = error.Message;
            }
        }
        finally
        {
            if (request == pending)
            {
                pending = null;
            }
        }
    }

    private void InvalidatePreview()
    {
        pending?.Cancel();
        pending = null;
        var previous = Preview;
        Preview = null;
        previous?.Dispose();
        PreviewStatus = "";
    }

    public void Dispose()
    {
        ready = false;
        InvalidatePreview();
    }
}
