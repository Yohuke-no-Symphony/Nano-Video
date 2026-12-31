using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Path = Avalonia.Controls.Shapes.Path;

namespace NanoVideo.Desktop.Workbench;

public sealed class WorkbenchIcon : TemplatedControl
{
    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<WorkbenchIcon, string>(
        nameof(Kind), "File");

    private Geometry? shape;
    private Bitmap? image;
    private bool attempted;
    private static readonly ConditionalWeakTable<string, string> pictures = new();

    internal static string ImageKey(string path, string? revision)
    {
        var key = $"image:{path}#{revision}";
        pictures.Add(key, path);
        return key;
    }

    private void ReleaseImage()
    {
        image?.Dispose();
        image = null;
        attempted = false;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ReleaseImage();
        base.OnDetachedFromVisualTree(e);
    }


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
            ReleaseImage();
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(16, 16);

    public override void Render(DrawingContext context)
    {
        var kind = Kind;
        if (pictures.TryGetValue(kind, out var path))
        {
            if (!attempted)
            {
                attempted = true;
                try
                {
                    using var stream = File.OpenRead(path);
                    image = Bitmap.DecodeToWidth(stream, 128);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
                {
                    // The picture may have changed since the last asset refresh.
                }
            }
            if (image is not null)
            {
                var size = image.Size * Math.Min(Bounds.Width / image.Size.Width, Bounds.Height / image.Size.Height);
                context.DrawImage(image, new Rect(Bounds.Size).CenterRect(new Rect(size)));
                return;
            }
            kind = "DataAsset";
        }
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation((Bounds.Width - 24 * scale) / 2, (Bounds.Height - 24 * scale) / 2));
        context.DrawGeometry(Foreground, null, shape ??= GeometryFor(kind));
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

    public static Button Button(string name, string tipId, Action click)
    {
        var button = new Button
        {
            Content = new WorkbenchIcon { Kind = name, Width = 17, Height = 17 },
            Command = new RelayCommand(click),
            Classes = { "tool" }
        };
        UiLanguage.Bind(button, ToolTip.TipProperty, tipId);
        UiLanguage.Bind(button, AutomationProperties.NameProperty, tipId);
        return button;
    }

    public static StackPanel Caption(string name, string label, bool localize = true)
        => Caption(name, localize ? UiLanguage.Resource(label) : label);

    internal static StackPanel Caption(string name, UiLabel label, double fontSize = 12)
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = fontSize };
        label.Bind(text, TextBlock.TextProperty);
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
        => StreamGeometry.Parse(PathData(name));

    internal static string PathData(string name)
    {
        var kind = name switch
        {
            "ProjectTree" => MaterialIconKind.FileTreeOutline,
            "ProjectSplit" => MaterialIconKind.ViewSplitVertical,
            "ProjectParent" => MaterialIconKind.ArrowUp,
            "Folder" => MaterialIconKind.FolderOutline,
            "FolderOpen" or "Open" => MaterialIconKind.FolderOpenOutline,
            "FolderAdd" => MaterialIconKind.FolderPlusOutline,
            "Import" => MaterialIconKind.Import,
            "Relink" => MaterialIconKind.LinkVariant,
            "Remove" => MaterialIconKind.MinusCircleOutline,
            "Plus" or "Add" => MaterialIconKind.Plus,
            "More" => MaterialIconKind.DotsHorizontal,
            "Edit" => MaterialIconKind.PencilOutline,
            "Search" => MaterialIconKind.Magnify,
            "Close" => MaterialIconKind.Close,
            "Audio" or "Volume" => MaterialIconKind.VolumeHigh,
            "Waveform" => MaterialIconKind.Waveform,
            "Rig" => MaterialIconKind.Bone,
            "RigPose" => MaterialIconKind.HumanWelcome,
            "RigAnimation" => MaterialIconKind.PlayBoxMultiple,
            "RigAnimator" => MaterialIconKind.Sitemap,
            "RigMask" => MaterialIconKind.CircleHalfFull,
            "Midi" => MaterialIconKind.Piano,
            "TextLayer" => MaterialIconKind.FormatText,
            "TextStyle" => MaterialIconKind.FormatColorText,
            "Font" => MaterialIconKind.FormatLetterCase,
            "StyleBold" => MaterialIconKind.FormatBold,
            "StyleItalic" => MaterialIconKind.FormatItalic,
            "StyleUnderline" => MaterialIconKind.FormatUnderline,
            "StyleStrike" => MaterialIconKind.FormatStrikethroughVariant,
            "Empty" or "EmptyLayer" => MaterialIconKind.Selection,
            "ShapeLayer" => MaterialIconKind.ShapeOutline,
            "Image" => MaterialIconKind.ImageOutline,
            "Code" => MaterialIconKind.CodeTags,
            "Draw" => MaterialIconKind.DrawPen,
            "OpenIde" => MaterialIconKind.ApplicationBracesOutline,
            "OpenWindow" => MaterialIconKind.OpenInNew,
            "Trust" => MaterialIconKind.ShieldCheckOutline,
            "Revoke" => MaterialIconKind.ShieldOffOutline,
            "Keyboard" => MaterialIconKind.KeyboardOutline,
            "Shader" => MaterialIconKind.CreationOutline,
            "Generator" => MaterialIconKind.AnimationPlayOutline,
            "ShaderGraph" => MaterialIconKind.VectorPolygon,
            "ShaderSubgraph" => MaterialIconKind.VectorPolyline,
            "Vfx" => MaterialIconKind.Atom,
            "VisualScript" => MaterialIconKind.StateMachine,
            "Material" => MaterialIconKind.CubeOutline,
            "ShaderFilter" => MaterialIconKind.ImageFilterBlackWhite,
            "ShaderTransition" => MaterialIconKind.TransitionMasked,
            "ShaderVertex" => MaterialIconKind.VectorTriangle,
            "ShaderCompute" => MaterialIconKind.Memory,
            "Include" => MaterialIconKind.FileLinkOutline,
            "Component" => MaterialIconKind.PuzzleOutline,
            "EditorTool" => MaterialIconKind.ToolboxOutline,
            "ScriptNode" => MaterialIconKind.Function,
            "PlainClass" => MaterialIconKind.LanguageCsharp,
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
            "Variable" => MaterialIconKind.Variable,
            "Refresh" => MaterialIconKind.Refresh,
            "Pause" => MaterialIconKind.Pause,
            "Stop" => MaterialIconKind.Stop,
            "ToStart" => MaterialIconKind.SkipPrevious,
            "ToEnd" => MaterialIconKind.SkipNext,
            "Previous" => MaterialIconKind.StepBackward,
            "Next" => MaterialIconKind.StepForward,
            "Minus" or "Subtract" => MaterialIconKind.Minus,
            "Multiply" => MaterialIconKind.Multiplication,
            "Divide" => MaterialIconKind.Division,
            "Modulo" => MaterialIconKind.Percent,
            "Power" => MaterialIconKind.FormatSuperscript,
            "Min" or "Floor" => MaterialIconKind.ArrowDownThin,
            "Max" or "Ceiling" => MaterialIconKind.ArrowUpThin,
            "Sin" => MaterialIconKind.MathSin,
            "Cos" => MaterialIconKind.MathCos,
            "Tan" => MaterialIconKind.MathTan,
            "Abs" => MaterialIconKind.MathNorm,
            "Round" => MaterialIconKind.ApproximatelyEqual,
            "Sqrt" => MaterialIconKind.SquareRoot,
            "Greater" => MaterialIconKind.GreaterThan,
            "GreaterOrEqual" => MaterialIconKind.GreaterThanOrEqual,
            "Less" => MaterialIconKind.LessThan,
            "LessOrEqual" => MaterialIconKind.LessThanOrEqual,
            "Equal" => MaterialIconKind.Equal,
            "NotEqual" => MaterialIconKind.NotEqual,
            "Linear" => MaterialIconKind.VectorLine,
            "SmoothStep" or "SmootherStep" => MaterialIconKind.ChartBellCurveCumulative,
            "EaseIn" or "EaseOut" or "EaseInOut" => MaterialIconKind.VectorCurve,
            "ZoomIn" => MaterialIconKind.MagnifyPlusOutline,
            "ZoomOut" => MaterialIconKind.MagnifyMinusOutline,
            "Fit" => MaterialIconKind.FitToScreenOutline,
            "Fullscreen" or "Maximize" => MaterialIconKind.Fullscreen,
            "Scenes" => MaterialIconKind.MovieOpenOutline,
            "Clock" => MaterialIconKind.ClockOutline,
            "Headphones" => MaterialIconKind.Headphones,
            "Video" => MaterialIconKind.Filmstrip,
            "SourceGrid" => MaterialIconKind.Checkerboard,
            "SourceSpectrum" => MaterialIconKind.ChartBar,
            "SourcePlayRange" => MaterialIconKind.PlayBoxOutline,
            "MoveRange" => MaterialIconKind.DragHorizontal,
            "ReferenceGrip" => MaterialIconKind.DragVertical,
            "Effect" => MaterialIconKind.CreationOutline,
            "Presets" => MaterialIconKind.Bookshelf,
            "Eye" => MaterialIconKind.EyeOutline,
            "EyeOff" => MaterialIconKind.EyeOffOutline,
            "Lock" => MaterialIconKind.LockOutline,
            "Unlock" => MaterialIconKind.LockOpenOutline,
            "Magnet" => MaterialIconKind.Magnet,
            "Marker" => MaterialIconKind.BookmarkOutline,
            "Region" => MaterialIconKind.Selection,
            "Chapter" => MaterialIconKind.BookOpenPageVariantOutline,
            "AddTrack" => MaterialIconKind.LayersPlus,
            "Expand" => MaterialIconKind.ArrowExpandVertical,
            "Filter" => MaterialIconKind.FilterOutline,
            "Ripple" => MaterialIconKind.ArrowExpandHorizontal,
            "Split" or "Cut" => MaterialIconKind.ContentCut,
            "Keyframe" => MaterialIconKind.CardsDiamondOutline,
            "FilterTrack" => MaterialIconKind.FilterVariant,
            "ClipTransform" => MaterialIconKind.CropRotate,
            "Transition" => MaterialIconKind.Transition,
            "EffectStack" => MaterialIconKind.FunctionVariant,
            "Curve" => MaterialIconKind.VectorCurve,
            "Mute" => MaterialIconKind.VolumeOff,
            "Loop" => MaterialIconKind.Repeat,
            "Export" => MaterialIconKind.Export,
            "Tasks" => MaterialIconKind.FormatListBulleted,
            "New" => MaterialIconKind.FilePlusOutline,
            "Save" => MaterialIconKind.ContentSaveOutline,
            "SaveAs" => MaterialIconKind.ContentSaveEditOutline,
            "Settings" => MaterialIconKind.CogOutline,
            "About" => MaterialIconKind.InformationOutline,
            "Pin" => MaterialIconKind.PinOutline,
            "Unpin" => MaterialIconKind.PinOffOutline,
            "Restore" => MaterialIconKind.BackupRestore,
            "Undo" => MaterialIconKind.Undo,
            "Redo" => MaterialIconKind.Redo,
            "Copy" => MaterialIconKind.ContentCopy,
            "Paste" => MaterialIconKind.ContentPaste,
            "Group" => MaterialIconKind.Group,
            "Ungroup" => MaterialIconKind.Ungroup,
            "Graph" => MaterialIconKind.GraphOutline,
            "Properties" => MaterialIconKind.Tune,
            "Library" => MaterialIconKind.ViewGridOutline,
            "Layout" => MaterialIconKind.ViewDashboardOutline,
            "Dock" => MaterialIconKind.DockWindow,
            "Float" => MaterialIconKind.WindowRestore,
            "FloatAll" => MaterialIconKind.ViewGridPlusOutline,
            "Screen" => MaterialIconKind.Monitor,
            "SimplifiedPreview" => MaterialIconKind.FlashOutline,
            "Layers" or "AdjustmentLayer" => MaterialIconKind.LayersOutline,
            "Timeline" => MaterialIconKind.TimelineClockOutline,
            "NewTimeline" => MaterialIconKind.TimelinePlusOutline,
            "Note" => MaterialIconKind.MusicNoteOutline,
            "DataAsset" => MaterialIconKind.DatabaseOutline,
            "TextAsset" or "File" => MaterialIconKind.FileDocumentOutline,
            _ when Enum.TryParse<MaterialIconKind>(name, true, out var value) && Enum.IsDefined(value) => value,
            _ => throw new ArgumentException(UiLanguage.Format("UnknownWorkbenchIcon", name), nameof(name))
        };
        return MaterialIconDataProvider.GetData(kind);
    }
}
