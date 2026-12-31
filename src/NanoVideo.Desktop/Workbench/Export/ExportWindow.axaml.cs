using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Export;
using NanoVideo.Export.Worker;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ExportWindow : Window
{
    private readonly ExportOptionsViewModel model;
    private readonly ProjectFile source;
    private readonly bool trusted;
    private readonly double position;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim renderLock = new(1);
    private CancellationTokenSource? rendering;
    private Task refresh = Task.CompletedTask;
    private VideoExportSettings? shown;
    private ExportTarget? selected;

    internal ExportWindow(ProjectFile source, string directory, bool trusted, double position)
    {
        this.source = source;
        this.trusted = trusted;
        this.position = position;
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model = new(source.Document, directory);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.Settings) && IsVisible)
            {
                UpdatePreview();
            }
        };
        Opened += (_, _) => UpdatePreview();
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            Picture.ShowFrame(null);
        };
    }

    internal VideoExportSettings? Settings => model.Settings;
    internal ExportTarget? Target { get; private set; }

    internal async Task FinishPreviewAsync()
    {
        lifetime.Cancel();
        await refresh;
        await renderLock.WaitAsync();
        renderLock.Dispose();
        lifetime.Dispose();
    }

    private void UpdatePreview()
    {
        var settings = model.Settings;
        Picture.Configure(settings);
        if (settings is null || lifetime.IsCancellationRequested ||
            shown is { } old && old.FrameRate == settings.FrameRate && old.Range == settings.Range &&
            old.Alpha == settings.Alpha && old.DecodeMode == settings.DecodeMode)
        {
            return;
        }
        shown = settings;
        rendering?.Cancel();
        rendering = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        refresh = RefreshAsync(settings, rendering);
    }

    private async Task RefreshAsync(VideoExportSettings settings, CancellationTokenSource request)
    {
        var token = request.Token;
        try
        {
            PreviewMessage.Text = UiLanguage.Get("PreparingFrame");
            await Task.Delay(150, token);
            await renderLock.WaitAsync(token);
            try
            {
                var bytes = await Task.Run(() => RenderAsync(settings, token), token);
                token.ThrowIfCancellationRequested();
                using var stream = new MemoryStream(bytes);
                Picture.ShowFrame(new Bitmap(stream));
                PreviewMessage.Text = "";
            }
            finally
            {
                renderLock.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
            {
                Picture.ShowFrame(null);
                PreviewMessage.Text = error.Message;
            }
        }
        finally
        {
            if (rendering == request)
            {
                rendering = null;
            }
            request.Dispose();
        }
    }

    internal async Task<byte[]> RenderAsync(VideoExportSettings settings, CancellationToken token)
    {
        var document = TimelineFiles.Capture(source.Document with { FrameRate = settings.FrameRate, Range = settings.Range });
        using var session = await FramePipeline.LoadAsync(source with { Document = document }, token, trusted,
            decodeMode: settings.DecodeMode, fontIssue: issue => throw new InvalidDataException(issue.Message),
            animatorRate: source.Document.FrameRate).ConfigureAwait(false);
        var local = position - settings.Range.Start;
        var index = settings.FrameRate.FrameAt(local >= session.Duration ? 0 : local, settings.Range.Start, session.Duration);
        var render = await session.EvaluateExportAsync(new(index, settings.FrameRate), settings.Alpha, token).ConfigureAwait(false);
        using var surface = SKSurface.Create(new SKImageInfo(document.Width, document.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        render(surface.Canvas);
        token.ThrowIfCancellationRequested();
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private async void Browse(object? sender, RoutedEventArgs args)
    {
        var ext = model.Extension;
        var picked = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = UiLanguage.Get("VideoExport"), DefaultExtension = ext[1..],
            SuggestedFileName = Path.GetFileName(model.Path),
            FileTypeChoices = [new(ext[1..].ToUpperInvariant()) { Patterns = ["*" + ext] }]
        });
        if (picked?.TryGetLocalPath() is { } file)
        {
            try
            {
                selected = new ExportTarget(file);
                model.Path = file;
            }
            catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
            {
                PreviewMessage.Text = error.Message;
            }
        }
    }

    private void Accept(object? sender, RoutedEventArgs args)
    {
        if (model.Settings is null)
        {
            return;
        }
        try
        {
            Target = selected?.FullPath == model.Path ? selected : new ExportTarget(model.Path);
            Target.Verify();
            Close(true);
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            PreviewMessage.Text = error.Message;
        }
    }

    private void Cancel(object? sender, RoutedEventArgs args) => Close(false);
}
