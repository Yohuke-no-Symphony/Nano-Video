using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class InspectorScenePreview : UserControl
{
    private readonly InspectorScene scene;
    private readonly Func<ProjectFile, CancellationToken, Task<FramePipeline>> load;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private WriteableBitmap? bitmap;
    private double position;
    private bool visible;

    internal InspectorScenePreview(InspectorScene scene, Func<ProjectFile, CancellationToken, Task<FramePipeline>> load)
    {
        InitializeComponent();
        this.scene = scene;
        this.load = load;
        DataContext = null;
        if (scene.Contexts.Length > 0 || scene.ImageCount > 0 || scene.Parameters.Count > 0 || scene.AssetInputs().Any())
        {
            var flyout = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight };
            flyout.Opening += (_, _) => flyout.Content ??= BuildInputs();
            Settings = new Button
            {
                Classes = { "tool" },
                Content = new WorkbenchIcon { Kind = "Settings", Width = 16, Height = 16 },
                Flyout = flyout
            };
            UiLanguage.Bind(Settings, ToolTip.TipProperty, "InspectorPreview.Settings");
            UiLanguage.Bind(Settings, AutomationProperties.NameProperty, "InspectorPreview.Settings");
        }
        refresh.Tick += (_, _) => Start();
        _ = new InspectorVisibility(this, shown =>
        {
            visible = shown;
            if (shown)
            {
                Start();
            }
            else
            {
                Settings?.Flyout?.Hide();
                Stop();
            }
        });
    }

    internal InspectorScenePlayback? Session => DataContext as InspectorScenePlayback;
    internal Button? Settings { get; }

    private void Start()
    {
        Stop();
        if (visible)
        {
            var session = new InspectorScenePlayback(scene, load);
            DataContext = session;
            session.Presented += Present;
            session.Status += text =>
            {
                Frame.Source = null;
                Status.Text = text;
                Message.IsVisible = true;
            };
            Status.Text = UiLanguage.Get("Analyzing");
            Message.IsVisible = true;
            session.Start(position);
        }
    }

    private void Stop()
    {
        refresh.Stop();
        if (Session is { } session)
        {
            position = session.Position;
            session.Dispose();
            DataContext = null;
        }
        Frame.Source = null;
        bitmap?.Dispose();
        bitmap = null;
    }

    private void Present(SKBitmap pixels)
    {
        bitmap ??= new(new(pixels.Width, pixels.Height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var buffer = bitmap.Lock())
        {
            using var map = pixels.PeekPixels();
            if (!map.ReadPixels(pixels.Info, buffer.Address, buffer.RowBytes, 0, 0))
            {
                throw new InvalidDataException(UiLanguage.Get("InspectorNoPreview"));
            }
        }
        Message.IsVisible = false;
        Frame.Source = bitmap;
        Frame.InvalidateVisual();
    }

    private Control BuildInputs()
    {
        var fields = new StackPanel { Spacing = 4 };
        if (scene.Contexts.Length > 0)
        {
            var selector = new ComboBox
            {
                ItemsSource = new[] { UiLanguage.Get("InspectorPreview.Standalone") }.Concat(scene.Contexts.Select(t => t.Name)).ToArray(),
                SelectedIndex = 0
            };
            selector.SelectionChanged += (_, _) =>
            {
                scene.Context = scene.Contexts.ElementAtOrDefault(selector.SelectedIndex - 1);
                foreach (var row in fields.Children.Skip(1))
                {
                    row.IsVisible = scene.Context is null;
                }
                Schedule();
                position = 0;
            };
            fields.Children.Add(new InspectorRow { TitleKey = "Output.Source", Editor = selector });
        }
        for (var i = 0; i < scene.ImageCount; i++)
        {
            var index = i;
            var label = i == 0 ? "A" : "B";
            fields.Children.Add(Choice(UiLanguage.Format("InspectorPreview.Input", label), AssetKind.Image,
                UiLanguage.Format("InspectorPreview.Sample", label), id => scene.SetImage(index, id)));
        }
        foreach (var input in scene.AssetInputs())
        {
            var original = scene.Assets.FirstOrDefault(asset => asset.Id == input.Default);
            fields.Children.Add(Choice(input.Label, input.Kind, original?.Name ?? UiLanguage.Get("InspectorPreview.Default"),
                id => scene.Bind(input.Id, id)));
        }
        var parameters = new StackPanel { Spacing = 4 };
        foreach (var input in scene.Inputs)
        {
            if (!Guid.TryParse(input.Id, out var id) || !scene.Parameters.TryGetValue(id, out var value))
            {
                continue;
            }
            var axes = new UniformGrid { Rows = 1 };
            for (var axis = 0; axis < value.Count; axis++)
            {
                var channel = axis;
                var field = new ScalarEditor { Value = value[channel], Step = .01 };
                field.PropertyChanged += (_, e) =>
                {
                    if (e.Property == ScalarEditor.ValueProperty)
                    {
                        scene.SetValue(id, channel, field.Value);
                        Schedule();
                    }
                };
                axes.Children.Add(field);
            }
            parameters.Children.Add(new InspectorRow { Title = input.Name, Editor = axes });
        }
        if (parameters.Children.Count > 0)
        {
            fields.Children.Add(fields.Children.Count == 0 ? parameters :
                new InspectorSection(UiLanguage.Resource("GraphParameters"), parameters));
        }
        return new ScrollViewer
        {
            Width = 308, MaxHeight = 280, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = fields
        };
    }

    private InspectorRow Choice(string title, AssetKind kind, string placeholder, Action<Guid?> select)
    {
        var choices = scene.Assets.Where(asset => asset.Kind == kind).ToArray();
        var field = new ComboBox { ItemsSource = new[] { placeholder }.Concat(choices.Select(a => a.Name)).ToArray(), SelectedIndex = 0 };
        field.SelectionChanged += (_, _) =>
        {
            select(choices.ElementAtOrDefault(field.SelectedIndex - 1)?.Id);
            Schedule();
        };
        return new InspectorRow { Title = title, Editor = field };
    }

    private void Schedule()
    {
        if (visible)
        {
            Stop();
            refresh.Start();
        }
    }
}
