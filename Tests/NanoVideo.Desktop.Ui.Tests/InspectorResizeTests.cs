using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorResizeTests
{
    [AvaloniaFact]
    public void DragResizesOnlyThisInspectorAndSurvivesCollapseSelectionAndWindowLimits()
    {
        var tool = new WorkbenchTool(WorkbenchPanel.Properties);
        var pin = new WorkbenchTool(WorkbenchPanel.Properties) { IsPinnedInspector = true };
        var grid = new Grid { ColumnDefinitions = new("*,*") };
        grid.Children.Add(tool.DockHost);
        Grid.SetColumn(pin.DockHost, 1);
        grid.Children.Add(pin.DockHost);
        var window = new Window { Width = 680, Height = 680, Content = grid };
        void Layout()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        try
        {
            window.Show();
            var content = new Border { Height = 200 };
            tool.ShowPreview(content);
            pin.ShowPreview(new Border { Height = 200 });
            Layout();
            var splitter = Assert.Single(tool.DockHost.GetVisualDescendants().OfType<WorkbenchSplitter>());
            Assert.True(splitter.IsEffectivelyVisible);
            var start = splitter.TranslatePoint(new Rect(splitter.Bounds.Size).Center, window)!.Value;
            var end = start - new Vector(0, 120);
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Left);
            Layout();
            var height = tool.Preview.Bounds.Height;
            Assert.InRange(content.Bounds.Height, 318, 322);
            Assert.InRange(height - pin.Preview.Bounds.Height, 118, 122);
            var section = Assert.IsType<InspectorSection>(tool.Preview.Content);
            section.IsExpanded = false;
            Layout();
            Assert.False(splitter.IsVisible);
            Assert.InRange(tool.Preview.Bounds.Height, 25, 48);
            section.IsExpanded = true;
            Layout();
            Assert.Equal(height, tool.Preview.Bounds.Height);
            var next = new Border { Height = 150 };
            tool.ShowPreview(next);
            Layout();
            Assert.InRange(next.Bounds.Height, 318, 322);
            window.Height = 240;
            Layout();
            Assert.True(tool.Body.Bounds.Height >= 60);
            Assert.True(tool.Preview.Bounds.Height < 180);
            window.Height = 680;
            Layout();
            Assert.Equal(height, tool.Preview.Bounds.Height);
            var reset = splitter.TranslatePoint(new Rect(splitter.Bounds.Size).Center, window)!.Value;
            window.MouseMove(reset);
            for (var i = 0; i < 2; i++)
            {
                window.MouseDown(reset, MouseButton.Left);
                window.MouseUp(reset, MouseButton.Left);
            }
            Layout();
            Assert.Equal(150, next.Bounds.Height);
            tool.Preview.Content = null;
            Layout();
            Assert.False(splitter.IsVisible);
            Assert.Equal(0, tool.Preview.Bounds.Height);
            Assert.Equal(tool.DockHost.Bounds.Height, tool.Body.Bounds.Height);
        }
        finally
        {
            window.Close();
        }
    }
}
