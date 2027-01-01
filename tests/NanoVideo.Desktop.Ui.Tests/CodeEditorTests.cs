using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class CodeEditorTests
{
    [AvaloniaFact]
    public async Task ChangingLanguagePreservesDraftPortNameAndUpdatesEditorControls()
    {
        var original = UiLanguage.Current;
        var editor = new CodeEditorView();
        var window = new Window { Width = 780, Height = 440, Content = editor };
        try
        {
            window.Show();
            editor.Edit(new(Guid.NewGuid(), "Code", "脚本", 0, 0) { Source = ScriptLanguage.DefaultSource("Code") });
            Assert.True(await editor.ApplyAsync());
            var toggle = Find<Button>(editor, "TogglePorts");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var name = Find<TextBox>(editor, "PortLabel");
            name.Text = "图层";
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                window.UpdateLayout();
                Assert.Equal(pack.Strings["PortWrite"], Find<Button>(editor, "WritePort").Content);
                Assert.Equal(pack.Strings["CodeEditPortsTip"], ToolTip.GetTip(toggle));
                Assert.Equal(pack.Strings["SequenceName"], name.PlaceholderText);
                Assert.Equal("图层", name.Text);
                Assert.True(editor.HasUnappliedChanges);
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void UnsavedFilesWithTheSameLabelKeepTheirOwnDiagnostics()
    {
        var first = new ScriptAsset(Guid.NewGuid(), "Code", "Script", "class First {}", []);
        var second = first with { Id = Guid.NewGuid(), Source = "using MissingLibrary;\nclass Second {}" };
        var version = ScriptVersion.Compile([first, second], TestContext.Current.CancellationToken);
        var view = new CodeEditorView { Project = version.Build };
        var window = new Window { Content = view };
        try
        {
            window.Show();
            view.Edit(first.AsNode());
            view.Report(version.ForEditor(first.Id));
            var textView = Find<TextEditor>(view, "ScriptSource").TextArea.TextView;
            var renderer = Assert.Single(textView.BackgroundRenderers.OfType<CodeErrorRenderer>());
            Assert.Empty(renderer.Diagnostics);
            ScriptDiagnostic? selected = null;
            view.DiagnosticRequested += item => selected = item;
            Find<Button>(view, "CodeDiagnostics").RaiseEvent(new(Button.ClickEvent));
            Assert.Equal(second.Id, selected?.ScriptId);
            view.Edit(second.AsNode());
            view.Report(version.ForEditor(second.Id));
            Assert.Equal("CS0246", Assert.Single(renderer.Diagnostics).Id);
        }
        finally
        {
            view.Clear();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void EmptyEditorOffersGraphNavigationAndReturnsAfterClosingSource()
    {
        var view = new CodeEditorView();
        var requested = false;
        view.GraphRequested += () => requested = true;
        var window = new Window { Width = 316, Height = 115, Content = view };
        try
        {
            window.Show();
            var open = Find<Button>(view, "OpenNodeGraph");
            var point = open.TranslatePoint(new Rect(open.Bounds.Size).Center, window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.True(requested);
            view.Edit(new(Guid.NewGuid(), "Code", "标签特别长的 C# 计算节点", 0, 0) { Source = "return energy;" });
            window.UpdateLayout();
            Assert.False(open.IsEffectivelyVisible);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), item => item.Name == "ApplyCode");
            var ports = Find<Button>(view, "TogglePorts");
            Assert.True(ports.IsEffectivelyVisible);
            Assert.InRange(ports.TranslatePoint(default, window)!.Value.X, 0, window.ClientSize.Width - ports.Bounds.Width);
            view.Clear();
            Assert.True(open.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EditorMapsErrorsToSourceAndPreservesTheLastAppliedNode()
    {
        var editor = new CodeEditorView();
        var window = new Window { Width = 780, Height = 440, Content = editor };
        try
        {
            window.Show();
            var node = new VisualNode(Guid.NewGuid(), "Code", "数值节点", 2, 3) { Source = ScriptLanguage.DefaultSource("Code") };
            VisualNode? applied = null;
            editor.Applied += value => applied = value;
            editor.Edit(node);
            var input = Find<TextEditor>(editor, "ScriptSource");
            Assert.True(input.ShowLineNumbers);
            Assert.True(await editor.ApplyAsync());
            Assert.NotNull(applied);
            Assert.Equal(["energy", "value"], applied.Ports.Select(port => port.Id));
            input.Text = "var x = 1;\nreturn missing;";
            Assert.True(editor.HasUnappliedChanges);
            Assert.False(await editor.ApplyAsync());
            Assert.Equal(2, input.TextArea.Caret.Line);
            Assert.Equal(8, input.TextArea.Caret.Column);
            Assert.Equal(node.Source, applied.Source);
            editor.Clear();
            Assert.False(editor.HasUnappliedChanges);
            Assert.Empty(input.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task RenamingAnInputInThePanelUpdatesTheDeclarationWithoutChangingItsId()
    {
        var editor = new CodeEditorView();
        var window = new Window { Width = 780, Height = 440, Content = editor };
        try
        {
            window.Show();
            var node = new VisualNode(Guid.NewGuid(), "Draw", "绘制", 2, 3) { Source = ScriptLanguage.DefaultSource("Draw") };
            VisualNode? applied = null;
            editor.Applied += value => applied = value;
            editor.Edit(node);
            Assert.True(await editor.ApplyAsync());
            Find<Button>(editor, "TogglePorts").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var input = Find<TextBox>(editor, "PortLabel");
            Assert.True(input.IsEffectivelyVisible);
            input.Text = "瞬时能量";
            Assert.True(editor.HasUnappliedChanges);
            Assert.True(await editor.ApplyAsync());
            Assert.NotNull(applied);
            Assert.Equal("瞬时能量", applied.Ports[0].Name);
            Assert.Equal("energy", applied.Ports[0].Id);
            Assert.Contains("瞬时能量", applied.Source);
            Assert.False(editor.HasUnappliedChanges);
            using var capture = window.CaptureRenderedFrame();
            Assert.NotNull(capture);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SeriesInputCanBeAddedAndRenamedWithoutNumericLimits()
    {
        var editor = new CodeEditorView();
        var window = new Window { Width = 780, Height = 440, Content = editor };
        try
        {
            window.Show();
            VisualNode? applied = null;
            editor.Applied += value => applied = value;
            editor.Edit(new(Guid.NewGuid(), "Draw", "绘制", 0, 0) { Source = ScriptLanguage.DefaultSource("Draw") });
            Assert.True(await editor.ApplyAsync());
            Find<Button>(editor, "TogglePorts").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var add = Find<Button>(editor, "AddSeriesInput");
            Assert.True(add.IsEffectivelyVisible);
            var point = add.TranslatePoint(new Rect(add.Bounds.Size).Center, window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.True(await editor.ApplyAsync());
            window.UpdateLayout();
            Assert.NotNull(applied);
            var port = Assert.Single(applied.Ports, item => item.Type == "Series");
            Assert.False(port.IsOutput);
            Assert.False(Find<TextBox>(editor, "PortDefault").IsEffectivelyVisible);
            Assert.False(Find<TextBox>(editor, "PortMinimum").IsEffectivelyVisible);
            Assert.False(Find<TextBox>(editor, "PortMaximum").IsEffectivelyVisible);
            Find<TextBox>(editor, "PortLabel").Text = "双窗频谱";
            Assert.True(await editor.ApplyAsync());
            Assert.Equal(port with { Name = "双窗频谱" }, Assert.Single(applied.Ports, item => item.Type == "Series"));
            Assert.Contains($"[Input(\"{port.Id}\", \"双窗频谱\")]", applied.Source);
            Find<ComboBox>(editor, "ScriptPorts").SelectedIndex = 1;
            window.UpdateLayout();
            Assert.True(Find<TextBox>(editor, "PortDefault").IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ShaderCompilationUsesHlslAndKeepsFixedPorts()
    {
        var editor = new CodeEditorView();
        var window = new Window { Width = 520, Height = 230, Content = editor };
        try
        {
            window.Show();
            var node = new VisualNode(Guid.NewGuid(), "Shader", "光效", 2, 3)
            {
                Source = "float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return missing; }",
                Ports = [new("layer", "图层", "Layer", true)]
            };
            VisualNode? applied = null;
            editor.Applied += value => applied = value;
            editor.Edit(node);
            Assert.False(await editor.ApplyAsync());
            Find<TextEditor>(editor, "ScriptSource").Text = "float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return (float4)1; }";
            Assert.True(await editor.ApplyAsync());
            Assert.NotNull(applied);
            Assert.Equal(node.Ports, applied.Ports);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AcceptsAFrameMemberFromTheCompletionPopup()
    {
        var editor = new CodeEditorView();
        var window = new Window { Width = 720, Height = 330, Content = editor };
        try
        {
            window.Show();
            editor.Edit(new VisualNode(Guid.NewGuid(), "Code", "计算", 0, 0) { Source = "return frame.TimeS" });
            var input = Find<TextEditor>(editor, "ScriptSource");
            input.CaretOffset = input.Text.Length;
            window.UpdateLayout();
            input.TextArea.Focus();
            await editor.SuggestAsync();
            window.UpdateLayout();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "Enter");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "Enter");
            Assert.Equal("return frame.TimeSeconds", input.Text);
        }
        finally
        {
            window.Close();
        }
    }

    private static T Find<T>(CodeEditorView view, string name) where T : Control =>
        view.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
}
