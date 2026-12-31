using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigCanvas
{
    private static readonly IBrush flipped = new SolidColorBrush(Color.FromArgb(160, 244, 66, 86));
    private static readonly IBrush stretched = new SolidColorBrush(Color.FromArgb(150, 255, 167, 36));
    private static readonly IBrush[] heat = Enumerable.Range(0, 101).Select(i =>
        new SolidColorBrush(Color.FromArgb(120, (byte)Math.Min(255, 5 * i),
            (byte)(210 - 3 * Math.Abs(i - 50)), (byte)Math.Min(255, 5 * (100 - i))))).ToArray();

    private void DrawDiagnostics(DrawingContext context, RigEditorViewModel vm)
    {
        var boneIds = vm.Draft.Bones.Select(b => b.Id).ToHashSet();
        foreach (var slot in vm.Draft.Slots)
        {
            var inspect = vm.ShowDiagnostics;
            var selected = slot.Id == vm.Slot?.Id;
            var showHeat = vm.ShowInfluence || selected && vm.WeightMode && vm.Heatmap;
            if (!vm.ShowLayer(slot.Id) || !inspect && !showHeat)
            {
                continue;
            }
            var vertices = slot.Mesh.Vertices;
            var indices = slot.Mesh.Indices;
            var points = vertices.Select(v => vm.TestMode && vm.Binding is { } binding && vm.Frame is { } frame
                ? binding.Skin(v, frame) : v.Position).ToArray();
            var weights = vertices.Select(v => v.Weights.FirstOrDefault(w => w.BoneId == vm.Bone.Id).Weight).ToArray();
            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                var a = indices[i];
                var b = indices[i + 1];
                var c = indices[i + 2];
                if ((uint)a >= points.Length || (uint)b >= points.Length || (uint)c >= points.Length)
                {
                    continue;
                }
                IBrush? fill = null;
                var average = (weights[a] + weights[b] + weights[c]) / 3;
                if (showHeat && (average > 0 || selected && vm.WeightMode) && double.IsFinite(average))
                {
                    fill = heat[(int)Math.Clamp(Math.Round(average * 100), 0, 100)];
                }
                if (inspect)
                {
                    var issue = RigEditorDiagnostic.Compare(vertices[a].Position, vertices[b].Position, vertices[c].Position,
                        points[a], points[b], points[c]);
                    if (issue.Flipped)
                    {
                        fill = flipped;
                    }
                    else if (issue.Stretch > vm.StretchLimit)
                    {
                        fill = stretched;
                    }
                }
                if (fill is not null)
                {
                    var triangle = new StreamGeometry();
                    using (var path = triangle.Open())
                    {
                        path.BeginFigure(Screen(points[a]), true);
                        path.LineTo(Screen(points[b]));
                        path.LineTo(Screen(points[c]));
                        path.EndFigure(true);
                    }
                    context.DrawGeometry(fill, null, triangle);
                }
            }
            if (inspect)
            {
                var pen = new Pen(Brushes.Magenta, 3);
                for (var i = 0; i < vertices.Length; i++)
                {
                    if (RigEditorDiagnostic.Unbound(vertices[i], boneIds))
                    {
                        context.DrawEllipse(null, pen, Screen(points[i]), 9, 9);
                    }
                }
            }
        }
    }
}
