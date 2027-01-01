using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NanoVideo.Core.Assets;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Editors;

internal sealed class EditorDrawingSurface : Control, IDisposable
{
    private readonly Dictionary<Guid, Bitmap> images = [];
    private IReadOnlyList<EditorDrawing> drawing = [];
    private AssetReader? assets;
    private IPointer? pointer;
    private string? button;
    private Point last;

    public EditorDrawingSurface()
    {
        WorkbenchTheme.Watch(this);
        ClipToBounds = Focusable = true;
        ResourcesChanged += (_, _) => InvalidateVisual();
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(AssetTreeView.RowFormat) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(AssetTreeView.RowFormat) is { } row)
            {
                last = e.GetPosition(this);
                Send("drop", asset: row.Id);
                e.Handled = true;
            }
        });
        GotFocus += (_, _) => Send("focus");
        LostFocus += (_, _) =>
        {
            Cancel();
            Send("blur");
        };
        PointerCaptureLost += (_, _) => Cancel();
        DetachedFromVisualTree += (_, _) => Cancel();
        PointerPressed += (_, e) =>
        {
            Focus();
            pointer = e.Pointer;
            pointer.Capture(this);
            if (PreviewTransform.HasValue)
            {
                var properties = e.GetCurrentPoint(this).Properties;
                button = properties.IsLeftButtonPressed ? "Left" : properties.IsRightButtonPressed ? "Right" :
                    properties.IsXButton1Pressed ? "XButton1" : properties.IsXButton2Pressed ? "XButton2" : null;
            }
            last = e.GetPosition(this);
            Send("down", e.KeyModifiers);
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            last = e.GetPosition(this);
            Send(pointer is null ? "move" : "drag", e.KeyModifiers);
            if (pointer is not null)
            {
                InvalidateVisual();
            }
        };
        PointerReleased += (_, e) =>
        {
            if (pointer == e.Pointer)
            {
                last = e.GetPosition(this);
                pointer = null;
                e.Pointer.Capture(null);
                Send("up", e.KeyModifiers);
                button = null;
                InvalidateVisual();
                e.Handled = true;
            }
        };
        PointerWheelChanged += (_, e) =>
        {
            last = e.GetPosition(this);
            Send("wheel", e.KeyModifiers, delta: e.Delta.Y);
            e.Handled = true;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && pointer is not null)
            {
                Cancel();
                e.Handled = true;
            }
            else
            {
                Send("key", e.KeyModifiers, key: e.Key.ToString());
            }
        };
    }

    internal Action<EditorWindowEvent>? Input { get; set; }
    internal Matrix? PreviewTransform { get; set; }

    private void Send(string kind, KeyModifiers modifiers = default, string key = "", double delta = 0, Guid? asset = null)
    {
        var point = PreviewTransform?.Invert().Transform(last) ?? last;
        Input?.Invoke(new(kind, X: point.X / Math.Max(1, Bounds.Width) * 1000, Y: point.Y, Key: key,
            Delta: delta, Modifiers: modifiers.ToString(), AssetId: asset) { Button = button });
    }

    internal void Cancel()
    {
        if (pointer is { } previous)
        {
            pointer = null;
            previous.Capture(null);
            Send("cancel");
            button = null;
            InvalidateVisual();
        }
    }

    public void Present(EditorWidget widget, AssetReader? reader, bool stretch = false)
    {
        if (!ReferenceEquals(reader, assets))
        {
            ReleaseImages();
            assets = reader;
        }
        Height = stretch ? double.NaN : widget.Number;
        var commands = widget.Drawing!;
        var needed = commands.Select(item => item.AssetId).OfType<Guid>().ToHashSet();
        foreach (var id in needed.Where(id => !images.ContainsKey(id)))
        {
            if (reader?.GetAssetInfo(id) is not { Type: AssetType.Image, Missing: false })
            {
                throw new InvalidDataException(id.ToString());
            }
            using var stream = new MemoryStream(reader.ReadAllBytes(id));
            images.Add(id, new Bitmap(stream));
        }
        foreach (var id in images.Keys.Except(needed).ToArray())
        {
            images[id].Dispose();
            images.Remove(id);
        }
        drawing = commands;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var palette = new WorkbenchPalette(this);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PreviewTransform is { } transform)
        {
            using var viewport = context.PushTransform(transform);
            DrawCommands(context, palette);
        }
        else
        {
            DrawCommands(context, palette);
        }
        if (pointer is not null)
        {
            context.DrawLine(new Pen(palette.Text, .5), new(last.X, 0), new(last.X, Bounds.Height));
        }
    }

    private void DrawCommands(DrawingContext context, WorkbenchPalette palette)
    {
        var scale = Bounds.Width / 1000;
        foreach (var command in drawing)
        {
            var start = new Point(command.X * scale, command.Y);
            var brush = command.ColorResource is { } key && key.StartsWith("Workbench", StringComparison.Ordinal)
                ? palette.Brush(key["Workbench".Length..], Brushes.Gray)
                : new SolidColorBrush(Color.FromUInt32(command.Color));
            switch (command.Kind)
            {
                case "line":
                    context.DrawLine(new Pen(brush, command.Size), start, new(command.A * scale, command.B));
                    break;
                case "rect":
                    context.FillRectangle(brush, new Rect(start, new Size(command.A * scale, command.B)));
                    break;
                case "ellipse":
                    context.DrawEllipse(brush, null, new Rect(start, new Size(command.A * scale, command.B)));
                    break;
                case "outline":
                    context.DrawRectangle(null, new Pen(brush, command.Size), new Rect(start, new Size(command.A * scale, command.B)));
                    break;
                case "text":
                    var text = new FormattedText(command.Text!, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        Typeface.Default, command.Size, brush);
                    context.DrawText(text, start);
                    break;
                case "image" when command.AssetId is { } id && images.TryGetValue(id, out var image):
                    context.DrawImage(image, new Rect(start, new Size(command.A * scale, command.B)));
                    break;
            }
        }
    }

    private void ReleaseImages()
    {
        foreach (var bitmap in images.Values)
        {
            bitmap.Dispose();
        }
        images.Clear();
    }

    public void Dispose()
    {
        Input = null;
        Cancel();
        ReleaseImages();
        assets = null;
        drawing = [];
        InvalidateVisual();
    }
}
