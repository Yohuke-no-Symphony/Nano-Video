using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

namespace VisualMusic.Desktop.Scenes;

public sealed class SceneAnchorView : Control
{
    private static readonly IBrush accent = Brush.Parse("#73D8C1");
    private static readonly IBrush background = Brush.Parse("#23272B");
    private static readonly IPen marker = new Pen(accent, 2);
    private static readonly IPen outline = new Pen(Brushes.Black, 4);
    private static readonly IPen guides = new Pen(Brush.Parse("#3AFFFFFF"), 1);
    private SceneDraft? draft;
    private Bitmap? bitmap;
    private string? notice;

    public SceneAnchorView()
    {
        Cursor = new(StandardCursorType.Cross);
        ClipToBounds = true;
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree())
            {
                Bind(DataContext as SceneDraft);
            }
        };
    }

    internal Rect ContentBounds
    {
        get
        {
            var ratio = bitmap is null ? draft?.Aspect ?? 1 : (double)bitmap.PixelSize.Width / bitmap.PixelSize.Height;
            var width = Math.Min(Bounds.Width, Bounds.Height * ratio);
            var height = width / ratio;
            return new((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Bind(DataContext as SceneDraft);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Bind(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Bind(SceneDraft? current)
    {
        if (draft is not null)
        {
            draft.PropertyChanged -= OnDraftChanged;
        }
        draft = current;
        if (draft is not null)
        {
            draft.PropertyChanged += OnDraftChanged;
        }
        LoadPreview();
    }

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SceneDraft.Image))
        {
            LoadPreview();
        }
        else if (args.PropertyName is nameof(SceneDraft.AnchorX) or nameof(SceneDraft.AnchorY))
        {
            InvalidateVisual();
        }
    }

    private void LoadPreview()
    {
        bitmap?.Dispose();
        bitmap = null;
        notice = draft?.Image?.Id is null ? "未绑定曲绘" : "曲绘不可用";
        if (draft?.Image?.Path is { } path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
                bitmap = Bitmap.DecodeToHeight(stream, (int)Math.Ceiling(Height * scale));
                notice = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                or InvalidOperationException or NotSupportedException)
            {
                notice = "曲绘不可用";
            }
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var area = ContentBounds;
        context.DrawRectangle(background, null, area);
        if (bitmap is not null)
        {
            context.DrawImage(bitmap, area);
        }
        else if (notice is not null)
        {
            using TextLayout title = new(notice, new Typeface(FontFamily.Default), 12, Brushes.LightGray);
            title.Draw(context, new(area.Center.X - title.Width / 2, area.Top + 12));
        }

        if (draft is null)
        {
            return;
        }
        var x = Math.Clamp(SceneDraft.Parse(draft.AnchorX) ?? .5, 0, 1);
        var y = Math.Clamp(SceneDraft.Parse(draft.AnchorY) ?? .5, 0, 1);
        var center = new Point(area.X + area.Width * x, area.Y + area.Height * y);
        context.DrawLine(guides, new(area.Left, center.Y), new(area.Right, center.Y));
        context.DrawLine(guides, new(center.X, area.Top), new(center.X, area.Bottom));
        context.DrawEllipse(null, outline, center, 9, 9);
        context.DrawEllipse(null, marker, center, 9, 9);
        context.DrawEllipse(accent, outline, center, 2.5, 2.5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed && ContentBounds.Contains(point.Position))
        {
            e.Pointer.Capture(this);
            Position(point.Position);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this)
        {
            Position(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this)
        {
            Position(e.GetPosition(this));
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void Position(Point point)
    {
        var area = ContentBounds;
        if (area.Width > 0 && area.Height > 0)
        {
            draft?.SetAnchor((point.X - area.Left) / area.Width, (point.Y - area.Top) / area.Height);
        }
    }
}
