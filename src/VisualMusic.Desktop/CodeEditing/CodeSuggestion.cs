using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using VisualMusic.Scripting;

namespace VisualMusic.Desktop.CodeEditing;

internal sealed class CodeSuggestion(ScriptCompletion completion) : ICompletionData
{
    public IImage? Image => null;
    public string Text => completion.Name;
    public object Content => completion.Name;
    public object Description => completion.Description;
    public double Priority => 0;

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        textArea.Document.Replace(completionSegment, Text);
    }
}
