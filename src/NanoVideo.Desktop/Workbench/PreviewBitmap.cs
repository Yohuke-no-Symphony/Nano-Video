using Avalonia.Media.Imaging;

namespace NanoVideo.Desktop.Workbench;

internal sealed class PreviewBitmap
{
    private CancellationTokenSource? pending;
    public Bitmap? Source { get; private set; }

    public void Clear()
    {
        pending?.Cancel();
        pending = null;
        Source?.Dispose();
        Source = null;
    }

    public async Task LoadAsync(Func<int, CancellationToken, Task<byte[]>> preview, int width,
        Action<Bitmap> loaded, Action<Exception>? failed = null)
    {
        using var request = pending = new CancellationTokenSource();
        try
        {
            var bitmap = await Task.Run(async () =>
            {
                var bytes = await preview(width, request.Token).ConfigureAwait(false);
                request.Token.ThrowIfCancellationRequested();
                using var stream = new MemoryStream(bytes, false);
                return new Bitmap(stream);
            }, request.Token);
            if (pending == request)
            {
                Source = bitmap;
                loaded(bitmap);
            }
            else
            {
                bitmap.Dispose();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            // A broken file must leave the type icon and replacement picker usable.
            if (pending == request)
            {
                failed?.Invoke(error);
            }
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
            }
        }
    }
}
