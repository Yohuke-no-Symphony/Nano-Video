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

public sealed partial class CodeEditorView : UserControl
{
    private readonly CodeDocument document = new();
    private readonly CodeColorizer colorizer = new();
    private readonly CodeErrorRenderer errors = new();
    internal Func<VisualNode, string, CancellationToken, Task<ScriptAnalysis>>? ProjectCheck { get; set; }
    internal event Action<ScriptDiagnostic>? DiagnosticRequested;
    private int issue;
    private bool editing;
    private ScriptAnalysis? analysis;
    private CancellationTokenSource? checking;
    private CancellationTokenSource? highlighting;
    private CancellationTokenSource? completing;
    private CompletionWindow? suggestions;

    public CodeEditorView()
    {
        InitializeComponent();
        DataContext = document;
        ScriptSource.Options.ConvertTabsToSpaces = true;
        ScriptSource.Options.HighlightCurrentLine = true;
        ScriptSource.Options.EnableHyperlinks = false;
        ScriptSource.Options.EnableEmailHyperlinks = false;
        ScriptSource.Options.LineHeightFactor = 1.3;
        WorkbenchTheme.Watch(this, () =>
        {
            CodeUi.Refresh(ScriptSource);
            SetPortVisibility(Ports.IsVisible);
            if (analysis is not null)
            {
                UpdateMessage();
            }
        });
        ScriptSource.TextArea.TextView.CurrentLineBorder = null;
        ScriptSource.TextArea.TextView.LineTransformers.Add(colorizer);
        ScriptSource.TextArea.TextView.BackgroundRenderers.Add(errors);
        ScriptSource.TextArea.TextEntered += (_, args) =>
        {
            if (args.Text == "." || args.Text == " " && ScriptSource.Text.AsSpan(0, ScriptSource.CaretOffset).EndsWith("using ") ||
                args.Text is { Length: 1 } text && char.IsLetter(text[0]) &&
                ScriptSource.CaretOffset - CodeDocument.WordStart(ScriptSource.Text, ScriptSource.CaretOffset) == 2)
            {
                _ = SuggestAsync();
            }
        };
        ScriptSource.TextChanged += (_, _) => OnSourceChanged();
        ScriptSource.TextArea.Caret.PositionChanged += (_, _) => UpdateCursor();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        TogglePorts.Click += (_, _) =>
        {
            if (Ports.IsVisible && !Ports.Commit())
            {
                return;
            }
            SetPortVisibility(!Ports.IsVisible);
        };
        Ports.ReplaceRequested += value =>
        {
            ScriptSource.Document.Replace(0, ScriptSource.Document.TextLength, value);
            _ = CheckAsync(true);
        };
        Ports.DirtyChanged += () =>
        {
            ScriptSource.IsReadOnly = Ports.IsDirty;
            UpdateTitle();
        };
        CodeDiagnostics.Click += (_, _) => Locate();
        NextDiagnostic.Click += (_, _) =>
        {
            if (analysis?.Diagnostics.Length > 0)
            {
                issue = (issue + 1) % analysis.Diagnostics.Length;
                UpdateMessage();
                Locate();
            }
        };
        OpenNodeGraph.Click += (_, _) => GraphRequested?.Invoke();
        SizeChanged += (_, _) =>
        {
            CursorPosition.IsVisible = Bounds.Width >= 320;
            StartHint.IsVisible = Bounds.Height >= 52;
        };
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += RefreshLabels;
            RefreshLabels();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= RefreshLabels;
    }

    public event Action<VisualNode>? Applied;
    public event Action? GraphRequested;

    public bool HasUnappliedChanges => document.IsDirty || Ports.IsDirty;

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
        ScriptSource.Document = new TextDocument();
        Ports.Refresh("", "", new([], [], false));
        SetPortVisibility(false);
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
        var caret = ScriptSource.Document.GetLocation(ScriptSource.CaretOffset);
        editing = true;
        CloseSuggestions();
        document.Edit(node);
        colorizer.IsShader = document.IsShader;
        colorizer.Highlights = [];
        ScriptSource.Document = new TextDocument(node.Source);
        ScriptSource.IsReadOnly = false;
        if (sameScript)
        {
            MoveCaret(caret.Line, caret.Column);
        }
        else
        {
            ScriptSource.CaretOffset = 0;
        }
        Ports.Refresh("", node.Kind, new([], [], false));
        SetPortVisibility(false);
        editing = false;
        UpdateTitle();
        UpdateCursor();
        _ = HighlightAsync();
        _ = CheckAsync(true);
    }

    internal async Task FlushAsync()
    {
        if (!Ports.Commit())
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
        ScriptSource.TextArea.TextView.Redraw();
        issue = Math.Max(0, Array.FindIndex(result.Diagnostics, item => item.IsError));
        UpdateMessage();
    }

    internal async Task<bool> ApplyAsync()
    {
        if (document.Node is null || !Ports.Commit() || !await CheckAsync(true) || analysis is null)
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
        Ports.IsVisible = visible;
        TogglePorts.Foreground = visible ? Accent : CodeUi.Text;
        TogglePorts.Background = visible ? WorkbenchTheme.Brush("WorkbenchSelection") : Brushes.Transparent;
        ScriptSource.IsReadOnly = visible && Ports.IsDirty;
    }

    private void OnSourceChanged()
    {
        if (editing || document.Node is null)
        {
            return;
        }
        document.Source = ScriptSource.Text;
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
                ScriptSource.TextArea.TextView.Redraw();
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
        DiagnosticText.Text = UiLanguage.Get("CodeChecking");
        DiagnosticText.Foreground = Muted;
        DiagnosticIcon.Kind = "Clock";
        DiagnosticIcon.Foreground = Muted;
        ToolTip.SetTip(CodeDiagnostics, null);
        analysis = null;
        colorizer.Diagnostics = errors.Diagnostics = [];
        NextDiagnostic.IsVisible = false;
        Ports.IsEnabled = false;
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
            if (!Ports.IsDirty)
            {
                Ports.Refresh(document.Source, document.Node!.Kind, value);
            }
            Ports.IsEnabled = true;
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
        var caret = ScriptSource.CaretOffset;
        var source = document.Source;
        try
        {
            var entries = await document.CompleteAsync(caret, pending.Token);
            if (pending.IsCancellationRequested || caret != ScriptSource.CaretOffset || document.Source != source ||
                entries.Length == 0 || !ScriptSource.IsKeyboardFocusWithin)
            {
                return;
            }
            var window = new CompletionWindow(ScriptSource.TextArea)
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
        if (args.Key == Key.Space && ScriptSource.IsKeyboardFocusWithin)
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
        ScriptTitle.Text = document.Node?.Label + (HasUnappliedChanges ? "  •" : "");
        ToolTip.SetTip(ScriptTitle, document.Node?.Label);
    }

    private void ShowFailure(Exception error)
    {
        DiagnosticIcon.Kind = "Warning";
        DiagnosticIcon.Foreground = CodeUi.Error;
        DiagnosticText.Text = error.Message;
        DiagnosticText.Foreground = CodeUi.Error;
        ToolTip.SetTip(CodeDiagnostics, DiagnosticText.Text);
    }

    private void UpdateCursor()
    {
        var caret = ScriptSource.TextArea.Caret;
        CursorPosition.Text = UiLanguage.Format("CodeCursor", caret.Line, caret.Column);
    }

    private void RefreshLabels()
    {
        UpdateCursor();
        Ports.RefreshLabels();
        if (DiagnosticIcon.Kind == "Clock")
        {
            DiagnosticText.Text = UiLanguage.Get("CodeChecking");
        }
        else if (DiagnosticIcon.Kind == "Check")
        {
            UpdateMessage();
        }
    }

    private void UpdateMessage()
    {
        var issues = analysis?.Diagnostics ?? [];
        NextDiagnostic.IsVisible = issues.Length > 1;
        if (issues.Length == 0)
        {
            DiagnosticIcon.Kind = "Check";
            DiagnosticText.Text = UiLanguage.Get("CodePassed");
            DiagnosticText.Foreground = CodeUi.Success;
        }
        else
        {
            DiagnosticIcon.Kind = "Warning";
            var item = issues[issue];
            var count = issues.Length > 1 ? $"{issue + 1}/{issues.Length}  " : "";
            var file = item.FilePath is { } path ? Path.GetFileName(path) + "  " : "";
            DiagnosticText.Text = $"{count}{file}{item.Id}  ({item.Line}, {item.Column})  {item.Message}";
            DiagnosticText.Foreground = item.IsError ? CodeUi.Error : CodeUi.Warning;
        }
        DiagnosticIcon.Foreground = DiagnosticText.Foreground;
        ToolTip.SetTip(CodeDiagnostics, DiagnosticText.Text);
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
        ScriptSource.TextArea.Focus();
    }

    private void MoveCaret(int number, int column)
    {
        var line = ScriptSource.Document.GetLineByNumber(Math.Clamp(number, 1, ScriptSource.LineCount));
        column = Math.Clamp(column, 1, line.Length + 1);
        ScriptSource.CaretOffset = line.Offset + column - 1;
        ScriptSource.ScrollTo(line.LineNumber, column);
    }
}
