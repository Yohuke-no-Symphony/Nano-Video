using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Path = Avalonia.Controls.Shapes.Path;

namespace NanoVideo.Desktop.Workbench;

public sealed class WorkbenchIcon : TemplatedControl
{
    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<WorkbenchIcon, string>(
        nameof(Kind), "File");

    private Geometry? shape;

    static WorkbenchIcon()
    {
        AffectsRender<WorkbenchIcon>(KindProperty, ForegroundProperty);
    }

    public string Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty)
        {
            shape = null;
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(16, 16);

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation((Bounds.Width - 24 * scale) / 2, (Bounds.Height - 24 * scale) / 2));
        context.DrawGeometry(Foreground, null, shape ??= GeometryFor(Kind));
    }

    public static Path Create(string name, double size = 16, string? color = null)
    {
        var geometry = GeometryFor(name);
        var bounds = geometry.Bounds;
        var scale = size / Math.Max(bounds.Width, bounds.Height);
        geometry.Transform = new MatrixTransform(
            Matrix.CreateTranslation(-bounds.Center.X, -bounds.Center.Y) *
            Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation(size / 2, size / 2));
        return new()
        {
            Data = geometry, Width = size, Height = size,
            Fill = Brush.Parse(color ?? "#C2C9CE"), Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    public static Button Button(string name, string tip, Action click)
    {
        var button = new Button
        {
            Content = new WorkbenchIcon { Kind = name, Width = 17, Height = 17 },
            Command = new RelayCommand(click),
            Classes = { "tool" }
        };
        if (UiLanguage.HasLabel(tip))
        {
            var label = button.GetResourceObservable("NV." + UiLanguage.Id(tip));
            button.Bind(ToolTip.TipProperty, label);
            button.Bind(AutomationProperties.NameProperty, label);
        }
        else
        {
            ToolTip.SetTip(button, tip);
            AutomationProperties.SetName(button, tip);
        }
        return button;
    }

    public static StackPanel Caption(string name, string label, bool localize = true)
    {
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        if (localize && UiLanguage.HasLabel(label))
        {
            text.Bind(TextBlock.TextProperty, text.GetResourceObservable("NV." + UiLanguage.Id(label)));
        }
        return new()
        {
            Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new WorkbenchIcon { Kind = name, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center },
                text
            }
        };
    }

    internal static Geometry GeometryFor(string name)
    {
        var kind = name switch
        {
            "Folder" => MaterialIconKind.FolderOutline,
            "FolderOpen" or "Open" => MaterialIconKind.FolderOpenOutline,
            "FolderAdd" => MaterialIconKind.FolderPlusOutline,
            "Import" => MaterialIconKind.Import,
            "Collect" => MaterialIconKind.PackageVariantClosed,
            "Relink" => MaterialIconKind.LinkVariant,
            "Remove" => MaterialIconKind.MinusCircleOutline,
            "Plus" or "Add" => MaterialIconKind.Plus,
            "More" => MaterialIconKind.DotsHorizontal,
            "Edit" => MaterialIconKind.PencilOutline,
            "Search" => MaterialIconKind.Magnify,
            "Close" => MaterialIconKind.Close,
            "Audio" or "Waveform" => MaterialIconKind.Waveform,
            "Midi" => MaterialIconKind.Piano,
            "TextLayer" => MaterialIconKind.FormatText,
            "ShapeLayer" => MaterialIconKind.ShapeOutline,
            "Image" => MaterialIconKind.ImageOutline,
            "Code" => MaterialIconKind.CodeTags,
            "OpenIde" => MaterialIconKind.ApplicationBracesOutline,
            "OpenWindow" => MaterialIconKind.OpenInNew,
            "Trust" => MaterialIconKind.ShieldCheckOutline,
            "Revoke" => MaterialIconKind.ShieldOffOutline,
            "Keyboard" => MaterialIconKind.KeyboardOutline,
            "Shader" => MaterialIconKind.CreationOutline,
            "Star" => MaterialIconKind.Star,
            "Check" => MaterialIconKind.Check,
            "ChevronDown" => MaterialIconKind.ChevronDown,
            "ChevronRight" => MaterialIconKind.ChevronRight,
            "Play" => MaterialIconKind.Play,
            "Reveal" => MaterialIconKind.FolderSearchOutline,
            "Trash" => MaterialIconKind.DeleteOutline,
            "Move" => MaterialIconKind.FolderMoveOutline,
            "Warning" => MaterialIconKind.AlertOutline,
            "Link" => MaterialIconKind.Link,
            "Refresh" => MaterialIconKind.Refresh,
            "Pause" => MaterialIconKind.Pause,
            "Stop" => MaterialIconKind.Stop,
            "ToStart" => MaterialIconKind.SkipPrevious,
            "ToEnd" => MaterialIconKind.SkipNext,
            "Previous" => MaterialIconKind.StepBackward,
            "Next" => MaterialIconKind.StepForward,
            "Minus" => MaterialIconKind.Minus,
            "ZoomIn" => MaterialIconKind.MagnifyPlusOutline,
            "ZoomOut" => MaterialIconKind.MagnifyMinusOutline,
            "Fit" => MaterialIconKind.FitToScreenOutline,
            "Fullscreen" or "Maximize" => MaterialIconKind.Fullscreen,
            "Scenes" => MaterialIconKind.MovieOpenOutline,
            "Clock" => MaterialIconKind.ClockOutline,
            "Headphones" => MaterialIconKind.Headphones,
            "Video" => MaterialIconKind.Filmstrip,
            "Effect" => MaterialIconKind.CreationOutline,
            "Presets" => MaterialIconKind.Bookshelf,
            "Eye" => MaterialIconKind.EyeOutline,
            "EyeOff" => MaterialIconKind.EyeOffOutline,
            "Lock" => MaterialIconKind.LockOutline,
            "Unlock" => MaterialIconKind.LockOpenOutline,
            "Magnet" => MaterialIconKind.Magnet,
            "Marker" => MaterialIconKind.BookmarkOutline,
            "Ripple" => MaterialIconKind.ArrowExpandHorizontal,
            "Split" => MaterialIconKind.ContentCut,
            "Keyframe" => MaterialIconKind.CardsDiamondOutline,
            "FilterTrack" => MaterialIconKind.FilterVariant,
            "ClipTransform" => MaterialIconKind.CropRotate,
            "Transition" => MaterialIconKind.Transition,
            "EffectStack" => MaterialIconKind.FunctionVariant,
            "Curve" => MaterialIconKind.VectorCurve,
            "Volume" => MaterialIconKind.VolumeHigh,
            "Mute" => MaterialIconKind.VolumeOff,
            "Loop" => MaterialIconKind.Repeat,
            "Export" => MaterialIconKind.Export,
            "New" => MaterialIconKind.FilePlusOutline,
            "Save" => MaterialIconKind.ContentSaveOutline,
            "SaveAs" => MaterialIconKind.ContentSaveEditOutline,
            "Settings" => MaterialIconKind.CogOutline,
            "Pin" => MaterialIconKind.PinOutline,
            "Restore" => MaterialIconKind.BackupRestore,
            "Undo" => MaterialIconKind.Undo,
            "Redo" => MaterialIconKind.Redo,
            "Copy" => MaterialIconKind.ContentCopy,
            "Group" => MaterialIconKind.Group,
            "Ungroup" => MaterialIconKind.Ungroup,
            "Graph" => MaterialIconKind.GraphOutline,
            "Properties" => MaterialIconKind.Tune,
            "Library" => MaterialIconKind.ViewGridOutline,
            "Layout" => MaterialIconKind.ViewDashboardOutline,
            "Dock" => MaterialIconKind.DockWindow,
            "Float" => MaterialIconKind.WindowRestore,
            "Screen" => MaterialIconKind.Monitor,
            "Layers" => MaterialIconKind.LayersOutline,
            "Timeline" => MaterialIconKind.TimelineClockOutline,
            "NewTimeline" => MaterialIconKind.TimelinePlusOutline,
            "Note" => MaterialIconKind.MusicNoteOutline,
            "File" => MaterialIconKind.FileDocumentOutline,
            _ => throw new ArgumentException($"未知工作台图标 {name}", nameof(name))
        };
        return StreamGeometry.Parse(MaterialIconDataProvider.GetData(kind));
    }
}
