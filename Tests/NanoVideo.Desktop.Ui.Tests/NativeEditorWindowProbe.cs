using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Extensions;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using Dock.Model.Core;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class NativeEditorWindowProbe
{
    private const string SOURCE = """
        using NanoVideo.Scripting;
        [EditorWindowMenu("布局/定位参考线", View = "Guides.axaml")]
        public sealed class Guides : EditorWindow
        {
            private double x = 500;
            private double y = 100;
            public override void CreateGUI(EditorWindowContext ui)
            {
                if (ui.Button("align", "三分构图"))
                {
                    x = 1000d / 3;
                    y = 80;
                }
                (x, y) = ui.Vector("offset", x, y);
                var canvas = ui.Canvas("view", 240);
                canvas.Rect(0, 0, 1000, 240, 0xff15181c);
                for (int i = 1; i < 10; i++)
                {
                    canvas.Line(i * 100, 0, i * 100, 240, 0xff283038);
                }
                canvas.Line(x, 0, x, 240, 0xff73d8c1);
                canvas.Line(0, y, 1000, y, 0xff73d8c1);
                canvas.Text("X " + x.ToString("0.0") + "    Y " + y.ToString("0.0"), x + 18, y + 8, 13, 0xffe1e5e7);
            }
        }
        """;
    private const string VIEW = """
        <StackPanel xmlns="https://github.com/avaloniaui" xmlns:nv="using:NanoVideo"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Margin="12" Spacing="10">
          <StackPanel.Styles><Style Selector="Button.local"><Setter Property="Padding" Value="10,4"/></Style></StackPanel.Styles>
          <Grid ColumnDefinitions="Auto,*,Auto" ColumnSpacing="8">
            <TextBlock Text="交点" VerticalAlignment="Center"/>
            <nv:VectorEditor Grid.Column="1" x:Name="offset" Step="0.1"/>
            <Button Grid.Column="2" x:Name="align" Classes="local"/>
          </Grid>
          <nv:Canvas x:Name="view"/>
        </StackPanel>
        """;

    internal static async Task Capture(string root, string output, CancellationToken token, string? sample)
    {
        var project = ProjectDocument.CreateDefault("Layout") with
        {
            Scripts = [new ScriptAsset(Guid.NewGuid(), "Code", "Guides", SOURCE, []) { Path = "Assets/Editor/Guides.cs" }],
            Resources = [new(Guid.NewGuid(), "Assets/Editor/Guides.axaml", VIEW)],
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard)
                {
                    Clips = [new(Guid.NewGuid(), "Text", ClipKind.Text, 0, 2) { Text = new("A") }]
                }]
            }
        };
        var file = ProjectCreationService.Create(root, project);
        var host = new StudioHost(root);
        var trust = new ScriptTrust();
        trust.Open(root, file.Path);
        trust.Grant(true);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        try
        {
            window.Show();
            studio.Attach(file);
            await host.Tasks.DrainAsync(token);
            var preview = window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview);
            window.Workbench.Show(WorkbenchPanel.Preview);
            await studio.OpenScriptWindowAsync("Guides");
            var (key, session) = studio.ScriptWindows.Single();
            while (session.Content is null && !session.HasError)
            {
                await Task.Delay(25, token);
            }
            if (session.HasError)
            {
                throw new InvalidDataException(session.Error);
            }
            await Task.Delay(180, token);
            var button = session.Content!.GetVisualDescendants().OfType<Button>().Single(control => control.Name == "align");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(150, token);
            window.Workbench.FloatEditor(key);
            await Task.Delay(260, token);
            if ((preview.Owner as IDock)?.ActiveDockable != preview)
            {
                throw new InvalidOperationException("Floating the tool must leave preview active.");
            }
            var floating = (Window)TopLevel.GetTopLevel(button)!;
            if (floating == window || !floating.IsVisible || session.HasError)
            {
                throw new InvalidOperationException(session.Error ?? "Expected floating editor.");
            }
            using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(floating.Bounds.Size, 1));
            bitmap.Render(floating);
            using var destination = File.Create(Path.Combine(output, "editor-window.png"));
            bitmap.Save(destination, PngBitmapEncoderOptions.Default);
            window.Workbench.DockEditor(key);
            if (!window.Workbench.CloseEditor(key) || !session.IsDisposed)
            {
                throw new InvalidOperationException("Editor session still active after close.");
            }
            if (sample is not null)
            {
                await CheckExample(studio, host, sample, output, token);
            }
        }
        finally
        {
            await studio.RequestCloseAsync(UnsavedPolicy.Discard);
            await host.Tasks.DrainAsync(token);
            host.Extensions.Dispose();
        }
    }

    private static async Task CheckExample(StudioController studio, StudioHost host, string path, string output, CancellationToken token)
    {
        var package = DesktopExtensionPackage.Read(Path.GetFullPath(path));
        if (package.Manifest.Id != "sample.guides")
        {
            throw new InvalidDataException(path);
        }
        host.Extensions.Install(package);
        host.Extensions.Authorize(package.Manifest.Id, package.Digest);
        var window = studio.Window;
        var menu = window.FindControl<MenuItem>("PanelMenu")!;
        static IEnumerable<MenuItem> Menus(MenuItem parent) =>
            parent.Items.OfType<MenuItem>().SelectMany(child => Menus(child).Prepend(child));
        Menus(menu).Single(item => Equals(item.Header, "Compare")).Command!.Execute(null);
        var tool = window.Workbench.Editors.Single();
        window.Workbench.FloatEditor(tool.Key);
        var track = studio.Document.Sequence.Tracks.Single();
        var timeline = (TimelinePanel)window.Workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Timeline).Body.Content!;
        ((PlaybackViewModel)timeline.DataContext!).Editor.Select(new(track.Id, track.Clips.Single().Id));
        window.ShowPanel(WorkbenchPanel.Properties);
        await Task.Delay(320, token);
        var check = tool.Value.Body.GetVisualDescendants().OfType<CheckBox>().Single();
        check.IsChecked = true;
        var properties = window.Workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Properties);
        var button = properties.Body.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, "50 %"));
        button.Command!.Execute(null);
        if (studio.Document.Sequence.Tracks.Single().Clips.Single().Transform.Opacity != .5)
        {
            throw new InvalidOperationException("Expected native property edit.");
        }
        await Task.Delay(260, token);
        properties.Body.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, "50 %")).BringIntoView();
        await Task.Delay(120, token);
        Save(window, "native-inspector.png");
        Save((Window)TopLevel.GetTopLevel(check)!, "native-extension.png");
        host.Extensions.Disable(package.Manifest.Id);
        if (window.Workbench.Editors.Count != 0)
        {
            throw new InvalidOperationException("Native window survived revocation.");
        }

        void Save(Window source, string name)
        {
            using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(source.Bounds.Size, 1));
            bitmap.Render(source);
            using var destination = File.Create(Path.Combine(output, name));
            bitmap.Save(destination, PngBitmapEncoderOptions.Default);
        }
    }
}
