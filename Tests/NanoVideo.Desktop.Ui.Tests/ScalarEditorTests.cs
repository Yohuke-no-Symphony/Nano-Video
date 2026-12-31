using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ScalarEditorTests
{
    [AvaloniaFact]
    public void InspectorTitleFollowsVisibleScalarAndCancelsWhenTheVectorTakesOver()
    {
        var scalar = new ScalarEditor { Value = 1, Step = .1 };
        var vector = new VectorEditor { IsVisible = false };
        var fields = new Grid();
        var row = new InspectorRow { Title = "Weight", Editor = fields };
        fields.Children.Add(vector);
        fields.Children.Add(scalar);
        var window = new Window { Width = 360, Height = 100, Content = new StackPanel { Children = { row } } };
        var finished = new List<bool>();
        scalar.DragFinished += finished.Add;
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Same(scalar.Drag.Input, Assert.Single(scalar.Children));
            var label = scalar.Drag;
            Assert.Equal("Weight", label.Text);
            Assert.NotNull(label.Cursor);
            Assert.True(label.TranslatePoint(default, row)!.Value.X < scalar.TranslatePoint(default, row)!.Value.X);
            row.Title = "Blend";
            Assert.Equal("Blend", label.Text);
            var start = label.TranslatePoint(new(8, 8), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 5));
            Assert.Equal(1.5, scalar.Value, 8);
            scalar.IsVisible = false;
            vector.IsVisible = true;
            window.MouseUp(start, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(1, scalar.Value);
            Assert.False(Assert.Single(finished));
            Assert.DoesNotContain(label, row.GetVisualDescendants().OfType<NumericDragLabel>());
            Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Blend");
            vector.IsVisible = false;
            scalar.IsVisible = true;
            window.UpdateLayout();
            Assert.Equal("Blend", label.Text);
            Assert.Contains(label, row.GetVisualDescendants().OfType<NumericDragLabel>());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void UnlabeledNumberDragsWhenUnfocusedAndSupportsClickSelectionAndTyping()
    {
        var scalar = new ScalarEditor { Value = 123, Step = .25 };
        var input = scalar.Drag.Input;
        var other = new Button { Content = "Other" };
        var window = new Window { Width = 300, Height = 120, Content = new StackPanel { Children = { other, scalar } } };
        var started = 0;
        var preview = new List<double>();
        var finished = new List<bool>();
        scalar.DragStarted += () => started++;
        scalar.DragPreview += preview.Add;
        scalar.DragFinished += finished.Add;
        try
        {
            window.Show();
            window.UpdateLayout();
            other.Focus();
            Assert.Equal(scalar.Bounds.Width, input.Bounds.Width);
            Assert.Same(scalar.Drag.Cursor, input.Cursor);
            var start = input.TranslatePoint(new(8, 10), window)!.Value;
            var end = start.WithX(start.X + 8);
            foreach (var cancel in new[] { true, false })
            {
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(start.WithX(start.X + 2));
                Assert.Equal(123, scalar.Value);
                window.MouseMove(end);
                Assert.Equal(125, scalar.Value);
                if (cancel)
                {
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                }
                window.MouseUp(end, MouseButton.Left);
                Assert.Equal(cancel ? 123 : 125, scalar.Value);
            }
            Assert.Equal(2, started);
            Assert.Equal([125d, 125d], preview);
            Assert.Equal([false, true], finished);
            window.MouseDown(start, MouseButton.Left);
            window.MouseUp(start, MouseButton.Left);
            Assert.True(input.IsFocused);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 65), RawInputModifiers.LeftMouseButton);
            window.MouseUp(start.WithX(start.X + 65), MouseButton.Left);
            Assert.NotEmpty(input.SelectedText);
            input.SelectAll();
            input.SelectedText = "42";
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.Equal(42, scalar.Value);
            Assert.Equal(2, started);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ExternalTimeCaptionUsesTheEditorsStepAndCommitsOnce()
    {
        var editor = new TimeEditor { Value = 1.123456789, Step = .125 };
        var label = new NumericDragLabel { Editor = editor, Text = "Time" };
        var window = new Window { Width = 300, Height = 100, Content = new StackPanel { Children = { label, editor } } };
        var finished = new List<bool>();
        editor.DragFinished += finished.Add;
        try
        {
            window.Show();
            window.UpdateLayout();
            var start = label.TranslatePoint(new(8, 8), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 2));
            window.MouseMove(start.WithX(start.X + 4));
            window.MouseUp(start.WithX(start.X + 4), MouseButton.Left);
            Assert.Equal(1.623456789, editor.Value, 9);
            Assert.True(Assert.Single(finished));
        }
        finally
        {
            window.Close();
        }
    }
}
