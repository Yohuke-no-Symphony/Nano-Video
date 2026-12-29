using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.CodeEditing.CodeUi;

namespace NanoVideo.Desktop.CodeEditing;

public sealed class CodeEditorView : UserControl
{
    private readonly CodeDocument document = new();
    private readonly CodePortPanel ports = new() { IsVisible = false };
    private readonly CodeColorizer colorizer = new();
    private readonly CodeErrorRenderer errors = new();
    internal Func<VisualNode, string, CancellationToken, Task<ScriptAnalysis>>? ProjectCheck { get; set; }
    internal event Action<ScriptDiagnostic>? DiagnosticRequested;
    private readonly TextEditor editor = new()
    {
        Name = "ScriptSource", ShowLineNumbers = true, WordWrap = false, FontSize = 13,
        FontFamily = new("Menlo,Consolas,monospace"), Foreground = CodeUi.Text, Background = CodeUi.Background,
        LineNumbersForeground = Brush.Parse("#758489"), LineNumbersMargin = new Thickness(8, 0, 10, 0)
    };
    private readonly TextBlock language = Label("C#", Accent);
    private readonly TextBlock title = Label("", CodeUi.Text);
    private readonly TextBlock cursor = Label("");
    private readonly TextBlock message = Label("");
    private readonly Button diagnostics = Button();
    private readonly Button next = new() { Classes = { "tool" }, Content = WorkbenchIcon.Create("ChevronRight") };
    private readonly Button toggle = new() { Classes = { "tool" }, Content = new WorkbenchIcon { Kind = "Properties" } };
    private readonly WorkbenchIcon state = new() { Width = 14, Height = 14, Kind = "Clock", Foreground = Muted };
    private readonly Grid workspace;
    private readonly Control empty;
    private int issue;
    private bool editing;
    private ScriptAnalysis? analysis;
    private CancellationTokenSource? checking;
    private CancellationTokenSource? highlighting;
    private CancellationTokenSource? completing;
    private CompletionWindow? suggestions;

    public CodeEditorView()
    {
        Background = CodeUi.Background;
        editor.Options.ConvertTabsToSpaces = true;
        editor.Options.HighlightCurrentLine = true;
        editor.Options.EnableHyperlinks = false;
        editor.Options.EnableEmailHyperlinks = false;
        editor.Options.LineHeightFactor = 1.3;
        editor.TextArea.SelectionBrush = Brush.Parse("#354E55");
        editor.TextArea.CaretBrush = Accent;
        editor.TextArea.TextView.CurrentLineBackground = Brush.Parse("#282C30");
        editor.TextArea.TextView.CurrentLineBorder = null;
        editor.TextArea.TextView.LineTransformers.Add(colorizer);
        editor.TextArea.TextView.BackgroundRenderers.Add(errors);
        editor.TextArea.TextEntered += (_, args) =>
        {
            if (args.Text == "." || args.Text == " " && editor.Text.AsSpan(0, editor.CaretOffset).EndsWith("using ") ||
                args.Text is { Length: 1 } text && char.IsLetter(text[0]) &&
                editor.CaretOffset - CodeDocument.WordStart(editor.Text, editor.CaretOffset) == 2)
            {
                _ = SuggestAsync();
            }
        };
        editor.TextChanged += (_, _) => OnSourceChanged();
        editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCursor();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        toggle.Name = "TogglePorts";
        UiLanguage.Bind(toggle, ToolTip.TipProperty, "CodeEditPortsTip");
        UiLanguage.Bind(toggle, AutomationProperties.NameProperty, "CodeEditPorts");
        toggle.Click += (_, _) =>
        {
            if (ports.IsVisible && !ports.Commit())
            {
                return;
            }
            SetPortVisibility(!ports.IsVisible);
        };
        ports.ReplaceRequested += value =>
        {
            editor.Document.Replace(0, editor.Document.TextLength, value);
            _ = CheckAsync(true);
        };
        ports.DirtyChanged += () =>
        {
            editor.IsReadOnly = ports.IsDirty;
            UpdateTitle();
        };
        diagnostics.Name = "CodeDiagnostics";
        diagnostics.Content = new Grid
        {
            ColumnDefinitions = new("Auto,*"), ColumnSpacing = 5, Children = { state, At(message, 1) }
        };
        diagnostics.HorizontalAlignment = HorizontalAlignment.Stretch;
        diagnostics.HorizontalContentAlignment = HorizontalAlignment.Left;
        diagnostics.Background = Brushes.Transparent;
        diagnostics.BorderThickness = new(0);
        diagnostics.Padding = new(2, 0);
        diagnostics.Click += (_, _) => Locate();
        next.IsVisible = false;
        UiLanguage.Bind(next, AutomationProperties.NameProperty, "CodeNextDiagnostic");
        UiLanguage.Bind(next, ToolTip.TipProperty, "CodeNextDiagnosticTip");
        next.Click += (_, _) =>
        {
            if (analysis?.Diagnostics.Length > 0)
            {
                issue = (issue + 1) % analysis.Diagnostics.Length;
                UpdateMessage();
                Locate();
            }
        };
        var badge = new Border
        {
            Padding = new(6, 2), Background = Brush.Parse("#233C38"), CornerRadius = new(4),
            VerticalAlignment = VerticalAlignment.Center, Child = language
        };
        var header = new Grid
        {
            ColumnDefinitions = new("Auto,*,Auto"),
            Margin = new(8, 3), ColumnSpacing = 6,
            Children = { badge, At(title, 1), At(toggle, 2) }
        };
        var body = new Grid
        {
            ColumnDefinitions = new("*,Auto"), ClipToBounds = true,
            Children = { editor, At(ports, 1) }
        };
        var footer = new Grid
        {
            ColumnDefinitions = new("*,Auto,Auto"), Margin = new(8, 0), ColumnSpacing = 5,
            Children = { diagnostics, At(next, 1), At(cursor, 2) }
        };
        workspace = new Grid
        {
            RowDefinitions = new("Auto,*,Auto"), Background = CodeUi.Surface, IsVisible = false,
            Children = { header, At(body, row: 1), At(footer, row: 2) }
        };
        var open = new Button
        {
            Name = "OpenNodeGraph", Content = WorkbenchIcon.Caption("Graph", "OpenNodeGraph"), Classes = { "flat" }
        };
        open.Click += (_, _) => GraphRequested?.Invoke();
        var hint = Label("");
        UiLanguage.Bind(hint, TextBlock.TextProperty, "CodeStartHint");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.TextAlignment = TextAlignment.Center;
        empty = new StackPanel
        {
            Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new(6, 0), Children = { hint, open }
        };
        open.HorizontalAlignment = HorizontalAlignment.Center;
        SizeChanged += (_, _) =>
        {
            cursor.IsVisible = Bounds.Width >= 320;
            hint.IsVisible = Bounds.Height >= 52;
        };
        Content = new Grid { Children = { workspace, empty } };
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += RefreshLabels;
            RefreshLabels();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= RefreshLabels;
    }

    public event Action<VisualNode>? Applied;
    public event Action? GraphRequested;

    public bool HasUnappliedChanges => document.IsDirty || ports.IsDirty;

    internal ProjectScripts? Project
    {
        get => document.Project;
        set
        {
            if (ReferenceEquals(document.Project, value))
            {
                return;
            }
            document.Project = value;
            if (document.Node is not null && !document.IsDirty)
            {
                CloseSuggestions();
                _ = HighlightAsync();
            }
        }
    }

    public void Clear()
    {
        checking?.Cancel();
        highlighting?.Cancel();
        CloseSuggestions();
        analysis = null;
        colorizer.Highlights = [];
        colorizer.Diagnostics = errors.Diagnostics = [];
        document.Clear();
        editor.Document = new TextDocument();
        ports.Refresh("", "", new([], [], false));
        SetPortVisibility(false);
        workspace.IsVisible = false;
        empty.IsVisible = true;
    }

    public void Edit(VisualNode node)
    {
        if (node.Kind is not ("Code" or "Draw" or "Shader"))
        {
            throw new ArgumentException(UiLanguage.Get("CodeUnsupportedNode"), nameof(node));
        }
        if (document.Node?.Id == node.Id && document.Node.Source == node.Source)
        {
            document.Edit(node, preserveDraft: true);
            UpdateTitle();
            return;
        }
        var sameScript = document.Node?.Id == node.Id;
        var caret = editor.Document.GetLocation(editor.CaretOffset);
        editing = true;
        CloseSuggestions();
        document.Edit(node);
        colorizer.IsShader = document.IsShader;
        colorizer.Highlights = [];
        editor.Document = new TextDocument(node.Source);
        editor.IsReadOnly = false;
        if (sameScript)
        {
            MoveCaret(caret.Line, caret.Column);
        }
        else
        {
            editor.CaretOffset = 0;
        }
        ports.Refresh("", node.Kind, new([], [], false));
        SetPortVisibility(false);
        language.Text = document.IsShader ? "HLSL" : "C#";
        empty.IsVisible = false;
        workspace.IsVisible = true;
        editing = false;
        UpdateTitle();
        UpdateCursor();
        _ = HighlightAsync();
        _ = CheckAsync(true);
    }

    internal async Task FlushAsync()
    {
        if (!ports.Commit())
        {
            throw new InvalidDataException(UiLanguage.Get("CodeFixPorts"));
        }
        if (document.IsDirty)
        {
            await CheckAsync(true);
        }
    }

    internal void Report(ScriptAnalysis result)
    {
        analysis = result;
        colorizer.Diagnostics = errors.Diagnostics = result.Diagnostics
            .Where(item => item.ScriptId is null || item.ScriptId == document.Node?.Id).ToArray();
        editor.TextArea.TextView.Redraw();
        issue = Math.Max(0, Array.FindIndex(result.Diagnostics, item => item.IsError));
        UpdateMessage();
    }

    internal async Task<bool> ApplyAsync()
    {
        if (document.Node is null || !ports.Commit() || !await CheckAsync(true) || analysis is null)
        {
            Locate();
            return false;
        }
        if (ProjectCheck is not null)
        {
            return true;
        }
        var updated = document.Apply(analysis);
        UpdateTitle();
        Applied?.Invoke(updated);
        return true;
    }

    private void SetPortVisibility(bool visible)
    {
        ports.IsVisible = visible;
        toggle.Foreground = visible ? Accent : CodeUi.Text;
        toggle.Background = visible ? Brush.Parse("#25433F") : Brushes.Transparent;
        editor.IsReadOnly = visible && ports.IsDirty;
    }

    private void OnSourceChanged()
    {
        if (editing || document.Node is null)
        {
            return;
        }
        document.Source = editor.Text;
        UpdateTitle();
        _ = HighlightAsync();
        _ = CheckAsync(false);
    }

    private async Task HighlightAsync()
    {
        highlighting?.Cancel();
        if (document.IsShader)
        {
            return;
        }
        using var pending = new CancellationTokenSource();
        highlighting = pending;
        try
        {
            var spans = await document.HighlightAsync(pending.Token);
            if (!pending.IsCancellationRequested)
            {
                colorizer.Highlights = spans;
                editor.TextArea.TextView.Redraw();
            }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!pending.IsCancellationRequested)
            {
                ShowFailure(error);
            }
        }
        finally
        {
            if (highlighting == pending)
            {
                highlighting = null;
            }
        }
    }

    private async Task<bool> CheckAsync(bool immediate)
    {
        checking?.Cancel();
        using var pending = new CancellationTokenSource();
        checking = pending;
        message.Text = UiLanguage.Get("CodeChecking");
        message.Foreground = Muted;
        state.Kind = "Clock";
        state.Foreground = Muted;
        ToolTip.SetTip(diagnostics, null);
        analysis = null;
        colorizer.Diagnostics = errors.Diagnostics = [];
        next.IsVisible = false;
        ports.IsEnabled = false;
        try
        {
            if (!immediate)
            {
                await Task.Delay(220, pending.Token);
            }
            var value = ProjectCheck is not null && document.Node is { } target
                ? await ProjectCheck(target, document.Source, pending.Token)
                : await document.AnalyzeAsync(pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (ProjectCheck is not null && document.Node is { } saved)
            {
                if (document.IsShader && value.Success)
                {
                    document.Apply(value);
                }
                else
                {
                    document.Edit(saved with { Source = document.Source });
                }
                UpdateTitle();
            }
            Report(value);
            if (!ports.IsDirty)
            {
                ports.Refresh(document.Source, document.Node!.Kind, value);
            }
            ports.IsEnabled = true;
            return value.Success;
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error)
        {
            if (!pending.IsCancellationRequested)
            {
                ShowFailure(error);
            }
            return false;
        }
        finally
        {
            if (checking == pending)
            {
                checking = null;
            }
        }
    }

    internal async Task SuggestAsync()
    {
        CloseSuggestions();
        using var pending = new CancellationTokenSource();
        completing = pending;
        var caret = editor.CaretOffset;
        var source = document.Source;
        try
        {
            var entries = await document.CompleteAsync(caret, pending.Token);
            if (pending.IsCancellationRequested || caret != editor.CaretOffset || document.Source != source ||
                entries.Length == 0 || !editor.IsKeyboardFocusWithin)
            {
                return;
            }
            var window = new CompletionWindow(editor.TextArea)
            {
                StartOffset = CodeDocument.WordStart(source, caret),
                Width = 270, MaxHeight = 205
            };
            foreach (var entry in entries)
            {
                window.CompletionList.CompletionData.Add(new CodeSuggestion(entry));
            }
            window.Closed += (_, _) =>
            {
                if (suggestions == window)
                {
                    suggestions = null;
                }
            };
            suggestions = window;
            window.Show();
            window.CompletionList.ApplyTemplate();
            window.CompletionList.SelectItem(source[window.StartOffset..caret]);
            window.CompletionList.SelectedItem = window.CompletionList.CompletionData[0];
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!pending.IsCancellationRequested)
            {
                ShowFailure(error);
            }
        }
        finally
        {
            if (completing == pending)
            {
                completing = null;
            }
        }
    }

    private void CloseSuggestions()
    {
        completing?.Cancel();
        suggestions?.Hide();
        suggestions = null;
    }

    private void OnKey(object? sender, KeyEventArgs args)
    {
        if (args.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta))
        {
            return;
        }
        if (args.Key == Key.Space && editor.IsKeyboardFocusWithin)
        {
            args.Handled = true;
            _ = SuggestAsync();
        }
        else if (args.Key == Key.Enter)
        {
            args.Handled = true;
            _ = ApplyAsync();
        }
    }

    private void UpdateTitle()
    {
        title.Text = document.Node?.Label + (HasUnappliedChanges ? "  •" : "");
        ToolTip.SetTip(title, document.Node?.Label);
    }

    private void ShowFailure(Exception error)
    {
        state.Kind = "Warning";
        state.Foreground = CodeUi.Error;
        message.Text = error.Message;
        message.Foreground = CodeUi.Error;
        ToolTip.SetTip(diagnostics, message.Text);
    }

    private void UpdateCursor()
    {
        var caret = editor.TextArea.Caret;
        cursor.Text = UiLanguage.Format("CodeCursor", caret.Line, caret.Column);
    }

    private void RefreshLabels()
    {
        UpdateCursor();
        ports.RefreshLabels();
        if (state.Kind == "Clock")
        {
            message.Text = UiLanguage.Get("CodeChecking");
        }
        else if (state.Kind == "Check")
        {
            UpdateMessage();
        }
    }

    private void UpdateMessage()
    {
        var issues = analysis?.Diagnostics ?? [];
        next.IsVisible = issues.Length > 1;
        if (issues.Length == 0)
        {
            state.Kind = "Check";
            message.Text = UiLanguage.Get("CodePassed");
            message.Foreground = Accent;
        }
        else
        {
            state.Kind = "Warning";
            var item = issues[issue];
            var count = issues.Length > 1 ? $"{issue + 1}/{issues.Length}  " : "";
            var file = item.FilePath is { } path ? Path.GetFileName(path) + "  " : "";
            message.Text = $"{count}{file}{item.Id}  ({item.Line}, {item.Column})  {item.Message}";
            message.Foreground = item.IsError ? CodeUi.Error : Brush.Parse("#F3BC85");
        }
        state.Foreground = message.Foreground;
        ToolTip.SetTip(diagnostics, message.Text);
    }

    private void Locate()
    {
        if (analysis?.Diagnostics.Length > 0)
        {
            var item = analysis.Diagnostics[issue];
            if (item.ScriptId is not null && item.ScriptId != document.Node?.Id && DiagnosticRequested is not null)
            {
                DiagnosticRequested(item);
                return;
            }
            LocateAt(item.Line, item.Column);
        }
    }

    internal void LocateAt(int number, int column)
    {
        MoveCaret(number, column);
        editor.TextArea.Focus();
    }

    private void MoveCaret(int number, int column)
    {
        var line = editor.Document.GetLineByNumber(Math.Clamp(number, 1, editor.LineCount));
        column = Math.Clamp(column, 1, line.Length + 1);
        editor.CaretOffset = line.Offset + column - 1;
        editor.ScrollTo(line.LineNumber, column);
    }
}
