using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ProjectDocument? dragDocument;
    private long previewGeneration;

    private void BeginNumberDrag()
    {
        if (dragDocument is null)
        {
            dragDocument = Document;
            previewGeneration++;
            transport.BeginScrub();
        }
    }

    private void FinishNumberDrag(Action? commit)
    {
        if (dragDocument is not { } original)
        {
            return;
        }
        dragDocument = null;
        SequenceEditor.FieldPreview = null;
        previewGeneration++;
        try
        {
            if (original == Document && commit is not null)
            {
                _ = RunAsync(() =>
                {
                    commit();
                    return Task.CompletedTask;
                });
            }
        }
        finally
        {
            if (Document == original)
            {
                TryRefreshFrame(Document);
            }
            transport.EndScrub();
        }
    }

    private void PreviewGraph(NodeGraph? draft)
    {
        if (draft is null)
        {
            FinishNumberDrag(null);
            return;
        }
        BeginNumberDrag();
        if (dragDocument == Document && CurrentDefinition is not null && !IsPreset)
        {
            TryRefreshFrame(WithGraph(draft));
        }
    }

    private double? NumberFallback(VisualNode node, string port)
    {
        if (NodeInputs.UsesClock(node, port))
        {
            return Document.Range.RestartAnimation ? position : position + Document.Range.Start;
        }
        if (node.Kind == "Transform" && port is "pivotX" or "pivotY")
        {
            return (port == "pivotX" ? Document.Width : Document.Height) * .5;
        }
        if (NodeInputs.Endpoints(node).FirstOrDefault(p => !p.IsOutput && p.Id == port)?.DefaultValue is { } initial)
        {
            return initial;
        }
        if (node.Kind is "Code" or "Draw")
        {
            var parameter = NanoVideo.Scripting.ScriptLanguage.Analyze(node.Source).Ports
                .FirstOrDefault(p => !p.IsOutput && (p.Id == port ||
                    p.IsVectorInput && (p.Id + ".X" == port || p.Id + ".Y" == port)));
            if (parameter?.VectorDefaultValue is { } vector)
            {
                return port.EndsWith(".X", StringComparison.Ordinal) ? vector.X : vector.Y;
            }
            return parameter?.DefaultValue;
        }
        return NodeInputs.Value(node, port);
    }
}
