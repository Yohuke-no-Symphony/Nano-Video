using SkiaSharp;
using VisualMusic.Core.Projects;

namespace VisualMusic.Rendering;

public sealed record SceneSample(SceneDefinition Scene, int Index, double Elapsed, double Duration)
{
    public float Progress => (float)Math.Clamp(Elapsed / Duration, 0, 1);
    public float Opacity
    {
        get
        {
            if (Index <= 0 || Scene.TransitionSeconds <= 0)
            {
                return 1;
            }
            var position = Elapsed / Scene.TransitionSeconds;
            if (!Scene.CenteredTransition)
            {
                return (float)Math.Clamp(position, 0, 1);
            }
            var t = (float)Math.Clamp(position + .5, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }

    public SceneSample Background(IReadOnlyList<SceneDefinition> scenes, double duration)
    {
        if (Index >= 0 && Index + 1 < scenes.Count)
        {
            var next = scenes[Index + 1];
            var relative = Scene.StartSeconds + Elapsed - next.StartSeconds;
            if (next.CenteredTransition && relative >= -.5 * next.TransitionSeconds)
            {
                var end = Index + 2 < scenes.Count ? scenes[Index + 2].StartSeconds : duration;
                return new(next, Index + 1, relative, Math.Max(double.Epsilon, end - next.StartSeconds));
            }
        }
        return this;
    }

    public static SceneSample At(IReadOnlyList<SceneDefinition> scenes, double seconds, double duration)
    {
        var index = scenes.Count - 1;
        while (index >= 0 && scenes[index].StartSeconds > seconds)
        {
            index--;
        }
        var scene = index >= 0 ? scenes[index] : new SceneDefinition(Guid.Empty, "", 0);
        var end = index + 1 < scenes.Count ? scenes[index + 1].StartSeconds : duration;
        return new(scene, index, seconds - scene.StartSeconds, Math.Max(double.Epsilon, end - scene.StartSeconds));
    }

    public SKRect Camera(SKSizeI image, SKSizeI canvas)
    {
        var t = Progress * Progress * (3 - 2 * Progress);
        var zoom = Scene.StartZoom + (Scene.EndZoom - Scene.StartZoom) * t;
        var time = (float)(Scene.StartSeconds + Elapsed);
        var phase = Index * 1.7f;
        var drift = Scene.Drift;
        zoom *= 1 + drift * (.51f * MathF.Sin(.197f * time + phase) + .22f * MathF.Cos(.117f * time));
        var scale = zoom * Math.Max((float)canvas.Width / image.Width, (float)canvas.Height / image.Height);
        var x = (canvas.Width - image.Width * scale) / 2 + Scene.PanX * canvas.Width * t;
        var y = (canvas.Height - image.Height * scale) / 2 + Scene.PanY * canvas.Height * t;
        x -= canvas.Width * drift * .36f * MathF.Sin(.124f * time + phase);
        y -= canvas.Height * drift * .16f * MathF.Cos(.145f * time - phase);
        return SKRect.Create(x, y, image.Width * scale, image.Height * scale);
    }

    public SKPoint Anchor(SKSizeI image, SKSizeI canvas)
    {
        var rect = Camera(image, canvas);
        return new((rect.Left + rect.Width * Scene.AnchorX) / canvas.Width,
            (rect.Top + rect.Height * Scene.AnchorY) / canvas.Height);
    }
}
