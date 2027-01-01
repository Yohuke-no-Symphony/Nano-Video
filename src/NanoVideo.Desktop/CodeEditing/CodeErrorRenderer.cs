using System.Globalization;
using Avalonia;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using NanoVideo.Scripting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.CodeEditing;

internal sealed class CodeErrorRenderer : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Text;
    public ScriptDiagnostic[] Diagnostics { get; set; } = [];

    public void Draw(TextView view, DrawingContext context)
    {
        if (!view.VisualLinesValid || view.Document is null || Diagnostics.Length == 0)
        {
            return;
        }
        var pen = WorkbenchTheme.Stroke("WorkbenchError", 1.3);
        var shown = new HashSet<int>();
        foreach (var issue in Diagnostics.Where(d => d.IsError && d.Line > 0 && d.Line <= view.Document.LineCount))
        {
            var line = view.Document.GetLineByNumber(issue.Line);
            if (view.GetVisualLine(issue.Line) is null)
            {
                continue;
            }
            var start = Math.Clamp(line.Offset + issue.Column - 1, line.Offset, line.EndOffset);
            var length = Math.Clamp(issue.Length, 0, line.EndOffset - start);
            var segment = new TextSegment { StartOffset = start, Length = length };
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(view, segment))
            {
                var y = rect.Bottom - 1;
                for (var x = Math.Max(0, rect.Left); x < Math.Min(view.Bounds.Width, Math.Max(rect.Right, rect.Left + 5)); x += 4)
                {
                    context.DrawLine(pen, new(x, y), new(x + 2, y - 2));
                    context.DrawLine(pen, new(x + 2, y - 2), new(x + 4, y));
                }
            }
            if (!shown.Add(issue.Line))
            {
                continue;
            }
            var end = view.GetVisualPosition(new TextViewPosition(issue.Line, line.Length + 1), VisualYPosition.LineMiddle)
                - view.ScrollOffset;
            var text = new FormattedText(issue.Message.Split('\n')[0], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                Typeface.Default, 11.5, CodeUi.Error);
            context.DrawText(text, new(end.X + 18, end.Y - text.Height / 2));
        }
    }
}
