using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using NanoVideo.Application.Library;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Startup;

public sealed partial class NewProjectDialog : Window
{
    private NewProjectViewModel Model => (NewProjectViewModel)DataContext!;
    private CancellationTokenSource? preview;

    public NewProjectDialog()
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        Opened += (_, _) =>
        {
            UiLanguage.Changed += Model.RefreshLabels;
            ProjectName.Focus();
            ProjectName.SelectAll();
            if (!Model.Copy && Model.Selected is { } choice)
            {
                Templates.ScrollIntoView(choice);
                Model.PropertyChanged += OnModelChanged;
                _ = UpdateThumbnailAsync();
            }
        };
        Closed += (_, _) =>
        {
            UiLanguage.Changed -= Model.RefreshLabels;
            Model.PropertyChanged -= OnModelChanged;
            Model.CancelTemplateRead();
            ClearThumbnail();
        };
        Closing += (_, args) =>
        {
            if (Model.Busy)
            {
                args.Cancel = true;
            }
        };
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NewProjectViewModel.PreviewSource))
        {
            _ = UpdateThumbnailAsync();
        }
    }

    private void ClearThumbnail()
    {
        preview?.Cancel();
        preview?.Dispose();
        preview = null;
        var image = Thumbnail.Source as Bitmap;
        Thumbnail.Source = null;
        image?.Dispose();
        PreviewBox.IsVisible = false;
    }

    private async Task UpdateThumbnailAsync()
    {
        ClearThumbnail();
        if (Model.IsExample)
        {
            using var cover = NightVoyage.OpenCover();
            Thumbnail.Source = Bitmap.DecodeToWidth(cover, 384);
            RenderingPreview.IsVisible = false;
            PreviewBox.IsVisible = true;
            return;
        }
        if (Model.PreviewSource is not { } source)
        {
            return;
        }
        preview = new();
        var token = preview.Token;
        PreviewBox.IsVisible = true;
        RenderingPreview.IsVisible = true;
        try
        {
            var pixels = await Model.RenderThumbnailAsync(source, token);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(pixels);
            Thumbnail.Source = new Bitmap(stream);
            RenderingPreview.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
            if (!token.IsCancellationRequested)
            {
                PreviewBox.IsVisible = false;
            }
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                PreviewBox.IsVisible = false;
                System.Diagnostics.Trace.TraceWarning(UiLanguage.Get("TemplatePreviewError"), ex.Message);
            }
        }
    }

    internal NewProjectDialog(NewProjectViewModel model) : this()
    {
        DataContext = model;
        if (model.Copy)
        {
            MinWidth = 500;
            MinHeight = 280;
            Width = 585;
            Height = 340;
        }
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (await PickFolder(this) is { } directory)
        {
            Model.Parent = directory;
        }
    }

    private async void OnPickAudio(object? sender, RoutedEventArgs e)
    {
        var files = await Pick(this, UiLanguage.Get("SelectMasterAudio"), false,
            "*.wav", "*.flac", "*.mp3", "*.m4a", "*.aac", "*.ogg", "*.aiff", "*.opus");
        if (files.FirstOrDefault() is { } path)
        {
            Model.Audio = path;
        }
    }

    private void OnClearAudio(object? sender, RoutedEventArgs e) => Model.Audio = null;
    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private async void OnSubmit(object? sender, RoutedEventArgs e)
    {
        if (await Model.CreateAsync() is { } file)
        {
            Close(file);
        }
    }
}
