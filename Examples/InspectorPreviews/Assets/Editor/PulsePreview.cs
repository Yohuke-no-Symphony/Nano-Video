using System;
using NanoVideo.Scripting;

[CustomEditor(typeof(Pulse))]
public sealed class PulsePreview : IInspectorPreview
{
    public void Draw(InspectorPreviewContext preview)
    {
        var data = preview.Load<Pulse>()!;
        var canvas = preview.Canvas;
        var input = canvas.Event;
        preview.Duration = Math.Max(0, data.Seconds);
        if (input.Button == "Left" && input.Kind is "down" or "drag")
        {
            preview.Pause();
            preview.Seek(Math.Clamp(input.X / canvas.Width, 0, 1) * preview.Duration);
        }
        if (input.Kind == "wheel")
        {
            var step = (double)preview.FrameRate.Denominator / preview.FrameRate.Numerator;
            preview.Pause();
            preview.Seek(Math.Clamp(preview.Position + input.Delta * step, 0, preview.Duration));
        }
        if (input.Kind == "key" && input.Key == "Space" && preview.Duration > 0)
        {
            if (preview.IsPlaying)
            {
                preview.Pause();
            }
            else
            {
                if (preview.Position >= preview.Duration)
                {
                    preview.Seek(0);
                }
                preview.Play();
            }
        }
        var center = canvas.Height / 2;
        var phase = preview.Duration > 0 ? preview.Position / preview.Duration : 0;
        var x = 40 + 920 * phase;
        var y = center - Math.Sin(phase * Math.PI * 4) * center * .6;
        canvas.Line(40, center, 960, center, "WorkbenchBorder", 2);
        var radius = 8 * canvas.Width / preview.Width;
        canvas.Ellipse(x - radius, y - 8, radius * 2, 16, "WorkbenchAccent");
    }
}
