using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    public bool KeyRigOnDrag { get; set; } = true;

    public void InsertRig(ProjectResource resource)
    {
        var binding = new RigBinding(RigResources.Read<RigAsset>(resource));
        var name = Path.GetFileNameWithoutExtension(resource.Name);
        var clip = new Clip(Guid.NewGuid(), name, ClipKind.Rig, Math.Max(0, Now), 5)
        {
            Rig = new(binding.Asset.Id)
        };
        var track = new Track(Guid.NewGuid(), name, TrackKind.Standard) { Clips = [clip] };
        Commit(s => s with { Tracks = [track, .. s.Tracks] });
        Select(new(track.Id, clip.Id));
    }

    private TimelineSequence? rigPreview;

    internal void ClearRigPreview()
    {
        if (FieldPreview == rigPreview)
        {
            FieldPreview = null;
        }
        rigPreview = null;
    }

    internal void ChangeRig(Clip clip, string property, PropertyValue value, double time, bool previewOnly)
    {
        ClearRigPreview();
        Commit(s =>
        {
            var next = TimelineProperties.ChangeClip(s, clip.Id, c =>
            {
                if (c.Rig is not { } rig || !RigChannels.IsChannel(property))
                {
                    return c;
                }
                if (KeyRigOnDrag || c.Curves.Any(curve => curve.Property == property))
                {
                    return c with { Curves = TimelineProperties.SetNumericKey(c.Curves, property, time, value) };
                }
                return c with { Rig = rig.With(property, value) };
            });
            if (previewOnly)
            {
                FieldPreview = rigPreview = next;
            }
            return next;
        }, previewOnly);
    }

    internal IEnumerable<(string Key, string Label)> RigRows(Clip clip)
    {
        if (clip.Rig is not { } instance)
        {
            return [];
        }
        try
        {
            var asset = Pipeline?.RigFor(Document, clip)?.Binding.Asset ??
                new RigBinding(RigResources.Get<RigAsset>(Document, instance.RigId)).Asset;
            var labels = asset.Bones.Select(b => (b.Id, b.Name))
                .Concat(asset.Slots.Select(s => (s.Id, s.Name))).Concat(asset.Constraints.Select(c => (c.Id, c.Name)))
                .ToDictionary(item => item.Id, item => item.Name);
            return RigChannels.Defaults(asset).Keys.Select(k =>
                (k, $"{labels[RigChannels.Id(k)]} · {UiLanguage.Get("Rig." + k[37..])}"));
        }
        catch (InvalidDataException)
        {
            return LayerChannels.Properties(clip).Where(RigChannels.IsChannel).Select(k => (k, k));
        }
    }

    private PropertyValue? RigValue(Clip clip, string property)
    {
        if (clip.Rig is { } rig && RigChannels.IsChannel(property))
        {
            try
            {
                var playback = Pipeline?.RigFor(Document, clip) ?? new RigPlayback(Document, rig);
                var values = playback.Evaluate(rig, clip.SourceTime(Now)).Values;
                return values.TryGetValue(property, out var value) ? value : null;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
        return null;
    }
}
