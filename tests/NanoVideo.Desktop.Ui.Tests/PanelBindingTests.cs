using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PanelBindingTests
{
    [AvaloniaFact]
    public void SharedDialogsKeepDraftsAndValidationAcrossLanguageChanges()
    {
        var language = UiLanguage.Current;
        var name = new NameDialog("Rename", "Cue 1", 320, option: UiLanguage.Resource("AssetPackageDependencies"), requireText: true);
        var picker = new PickerDialog("Select", ["A", "B"], "Ok", 320, cancelFirst: true);
        try
        {
            name.Show();
            using var frame = name.CaptureRenderedFrame();
            Assert.True(name.Input.IsFocused);
            Assert.Equal("Cue 1", name.Input.SelectedText);
            name.Input.Text = " ";
            Assert.False(name.Accept.IsEnabled);
            name.Input.Text = "Cue 2";
            name.Option.IsChecked = true;
            picker.Show();
            using var choices = picker.CaptureRenderedFrame();
            picker.Picker.SelectedIndex = 1;
            Assert.Same(picker.Cancel, picker.Actions.Children[0]);
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(UiLanguage.Get("Ok"), name.Accept.Content);
                Assert.Equal(UiLanguage.Get("Cancel"), picker.Cancel.Content);
                Assert.Equal(UiLanguage.Get("AssetPackageDependencies"), name.Option.Content);
                Assert.Equal("Cue 2", name.Model.Text);
                Assert.True(name.Model.OptionEnabled);
                Assert.True(name.Accept.IsEnabled);
                Assert.Equal("B", picker.Picker.SelectedItem);
            }
        }
        finally
        {
            picker.Close();
            name.Close();
            UiLanguage.Use(language);
        }
    }

    [AvaloniaFact]
    public void SectionKeepsExpansionBindingWhenNavigatingAndReplacesItsContent()
    {
        var source = new InspectorSection();
        var body = new TextBox();
        var section = new InspectorSection { Title = "Transform", Body = body };
        section[!InspectorSection.IsExpandedProperty] = source[!!InspectorSection.IsExpandedProperty];
        var changes = new List<bool>();
        section.ExpansionChanged += changes.Add;
        var window = new Window { Content = section, Width = 260, Height = 160 };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var toggle = Assert.Single(section.GetVisualDescendants().OfType<ToggleButton>());
            Assert.Equal("Transform", AutomationProperties.GetName(toggle));
            Assert.False(section.BodyHost.IsVisible);
            toggle.Focus();
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Assert.True(source.IsExpanded);
            using var expanded = window.CaptureRenderedFrame();
            Assert.True(body.IsAttachedToVisualTree() && body.IsEffectivelyVisible);
            source.IsExpanded = false;
            Assert.False(toggle.IsChecked);
            section.Body = new VectorEditor();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(body.Parent);
            toggle.IsChecked = true;
            Assert.True(source.IsExpanded);
            Assert.Equal([true, false, true], changes);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void VectorBindingPreviewsWithoutWritingBackAndCommitsOnce()
    {
        var source = new VectorEditor { X = 1.25, Y = 17 };
        var previews = new List<Point>();
        var commits = new List<Point>();
        var canceled = new List<Point>();
        var editor = new VectorEditor
        {
            Step = .25,
            PreviewCommand = new RelayCommand<Point>(previews.Add),
            CommitCommand = new RelayCommand<Point>(commits.Add),
            CancelCommand = new RelayCommand<Point>(canceled.Add)
        };
        editor[!VectorEditor.XProperty] = source[!!VectorEditor.XProperty];
        editor[!VectorEditor.YProperty] = source[!!VectorEditor.YProperty];
        var title = new TextBlock { Text = "Position" };
        var row = new InspectorRow { Editor = editor };
        row[!InspectorRow.TitleProperty] = title[!TextBlock.TextProperty];
        var window = new Window { Width = 320, Height = 100, Content = row };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.Equal("Position", AutomationProperties.GetName(editor));
            Assert.Equal(Color.Parse("#F19B91"), Assert.IsAssignableFrom<ISolidColorBrush>(editor.XLabel.Foreground).Color);
            Assert.Equal(Color.Parse("#8AD5BF"), Assert.IsAssignableFrom<ISolidColorBrush>(editor.YLabel.Foreground).Color);
            title.Text = "位置";
            Assert.Equal("位置", AutomationProperties.GetName(editor));
            var start = editor.XLabel.TranslatePoint(new Point(4, 5), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 8));
            Assert.Equal(new Point(3.25, 17), previews.Last());
            Assert.Equal(1.25, source.X);
            Assert.Empty(commits);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(start, MouseButton.Left);
            Assert.Equal(new Point(1.25, 17), Assert.Single(canceled));
            Assert.Equal("1.25", editor.XLabel.Input.Text);
            Assert.Empty(commits);

            editor.Step = .5;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 6));
            window.MouseMove(start.WithX(start.X + 10));
            window.MouseUp(start.WithX(start.X + 10), MouseButton.Left);
            Assert.Equal(new Point(6.25, 17), Assert.Single(commits));
            Assert.Equal(6.25, source.X);
            source.Y = 28;
            Assert.Equal("28", editor.YLabel.Input.Text);
            editor.YLabel.Input.Focus();
            editor.YLabel.Input.Text = "NaN";
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.Equal("28", editor.YLabel.Input.Text);
            editor.YLabel.Input.Text = "-9";
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            editor.XLabel.Input.Focus();
            Assert.Equal(-9, source.Y);
            Assert.Equal([new Point(6.25, 17), new Point(6.25, -9)], commits);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReplacingTheEditorCancelsCapturedDragAndLocalBrushStaysInItsPanel()
    {
        var canceled = new List<Point>();
        var editor = new VectorEditor { X = 8, Y = 4, CancelCommand = new RelayCommand<Point>(canceled.Add) };
        var row = new InspectorRow { Title = "Offset", Editor = editor };
        var other = new InspectorRow { Title = "Size", Editor = new VectorEditor() };
        row.Resources["WorkbenchMuted"] = Brushes.Magenta;
        var window = new Window { Width = 180, Height = 160, Content = new StackPanel { Children = { row, other } } };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            static TextBlock Caption(InspectorRow item) => Assert.Single(item.GetVisualDescendants().OfType<TextBlock>(),
                block => block.Classes.Contains("fieldCaption"));
            Assert.Equal(Brushes.Magenta.Color, Assert.IsAssignableFrom<ISolidColorBrush>(Caption(row).Foreground).Color);
            Assert.NotEqual(Brushes.Magenta.Color, Assert.IsAssignableFrom<ISolidColorBrush>(Caption(other).Foreground).Color);
            Assert.Equal(1, Grid.GetRow(editor));
            var start = editor.XLabel.TranslatePoint(new Point(4, 5), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 10));
            var replacement = new TextBox();
            row.Editor = replacement;
            Dispatcher.UIThread.RunJobs();
            window.MouseUp(start, MouseButton.Left);
            Assert.Equal(new Point(8, 4), Assert.Single(canceled));
            Assert.Equal("8", editor.XLabel.Input.Text);
            Assert.Null(editor.Parent);
            Assert.Equal("Offset", AutomationProperties.GetName(replacement));
        }
        finally
        {
            window.Close();
        }
    }
}
