using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed record RigHandles(RigPlayback Playback, RigFrame Frame, Matrix Matrix)
{
    private RigAsset Asset => Playback.Binding.Asset;

    public static RigHandles? Resolve(PreviewOutline shape, FramePipeline? pipeline = null)
    {
        if (shape.Clip is not { ContentDisabled: false, Rig: { } instance } clip || !shape.Matrix.HasInverse ||
            shape.Area.Width <= 0 || shape.Area.Height <= 0)
        {
            return null;
        }
        try
        {
            var rig = pipeline?.RigFor(shape.Project, clip) ?? new RigPlayback(shape.Project, instance);
            var asset = rig.Binding.Asset;
            var layer = LayerChannels.At(clip, shape.Time);
            var pose = rig.Evaluate(layer.Rig!, clip.SourceTime(clip.Start + shape.Time));
            var transform = Matrix.CreateScale(shape.Area.Width / asset.Width, shape.Area.Height / asset.Height) *
                Matrix.CreateTranslation(shape.Area.X, shape.Area.Y) * shape.Matrix;
            return new(rig, pose, transform);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private Point Screen(Vector2 p) => Matrix.Transform(new(p.X, p.Y));
    private Point Tip(RigBone bone) => Screen(Frame.Joints[bone.Id].Transform(new(bone.Length, 0)));

    public void Draw(DrawingContext context)
    {
        foreach (var bone in Asset.Bones)
        {
            var end = Tip(bone);
            context.DrawLine(TimelinePaint.Active, Screen(Frame.Joints[bone.Id].Origin), end);
            context.DrawEllipse(TimelinePaint.Text, TimelinePaint.Edge, end, 4, 4);
        }
        foreach (var ik in Asset.Constraints)
        {
            var target = Screen(Frame.Values[RigChannels.Target(ik.Id)].Vector);
            context.DrawEllipse(Frame.Unreachable.Contains(ik.Id) ? WorkbenchTheme.Brush("WorkbenchWarning") : TimelinePaint.Accent,
                TimelinePaint.Edge, target, 7, 7);
        }
    }

    private static double Distance(Point a, Point b) => ((Vector)(a - b)).Length;

    public string? Hit(Point pointer, string? selected = null, bool includeOrigins = false, bool preferOrigins = false)
    {
        string? nearest = null;
        var bestDistance = double.PositiveInfinity;
        var bestRank = -1;
        void Consider(Point screen, double radius, string channel, bool origin = false)
        {
            var distance = Distance(screen, pointer);
            var rank = (origin && preferOrigins ? 2 : 0) + (channel == selected ? 1 : 0);
            // A tip and its child origin can project to the same pixel after different transforms.
            var tied = Math.Abs(distance - bestDistance) < 1e-7;
            if (distance <= radius && (tied ? rank > bestRank : distance < bestDistance))
            {
                nearest = channel;
                bestDistance = distance;
                bestRank = rank;
            }
        }
        foreach (var ik in Asset.Constraints.Reverse())
        {
            var target = RigChannels.Target(ik.Id);
            Consider(Screen(Frame.Values[target].Vector), 10, target);
        }
        foreach (var bone in Asset.Bones.Reverse())
        {
            Consider(Tip(bone), 8, RigChannels.Rotation(bone.Id));
        }
        if (includeOrigins)
        {
            foreach (var bone in Asset.Bones.Reverse())
            {
                Consider(Screen(Frame.Joints[bone.Id].Origin), 8, RigChannels.Position(bone.Id), true);
            }
        }
        return nearest;
    }

    public PropertyValue Drag(string key, Point pointer)
    {
        var local = Matrix.Invert().Transform(pointer);
        var position = new Vector2(local.X, local.Y);
        if (RigChannels.IsVector(key))
        {
            return position;
        }
        var joint = Frame.Joints[RigChannels.Id(key)];
        var bone = Asset.Bones.First(b => b.Id == RigChannels.Id(key));
        var delta = RigJoint.Direction(position - joint.Origin) - joint.Rotation;
        return Math.Clamp(Frame.Values[key].Scalar + Math.IEEERemainder(delta, 360), bone.MinRotation, bone.MaxRotation);
    }
}
