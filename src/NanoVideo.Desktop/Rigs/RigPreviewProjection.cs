using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

// Project sampled channels only. Source curves, controller state and target bind defaults stay independent.
internal sealed class RigPreviewProjection
{
    private readonly Dictionary<Guid, Guid> forward = [];
    private readonly Dictionary<Guid, Guid> reverse = [];
    private readonly RigInstance instance;
    private readonly string[] channels;

    internal RigPreviewProjection(ProjectDocument document, RigBinding source, Guid target, IEnumerable<string> properties)
    {
        instance = new(target);
        Playback = new(document, instance);
        var mapping = new RigMappingViewModel(source.Asset, Playback.Binding.Asset, source.Bind.Values.Keys,
            new Dictionary<Guid, Guid>());
        foreach (var group in mapping.Rows.Where(row => row.Selected.Id != Guid.Empty).GroupBy(row => row.Selected.Id))
        {
            // A name shared by multiple sources must not silently merge their keys.
            if (group.Count() == 1)
            {
                var id = group.First().From.Id;
                forward.Add(id, group.Key);
                reverse.Add(group.Key, id);
            }
        }
        var requested = properties.Distinct().ToArray();
        channels = requested.Where(property => forward.ContainsKey(RigChannels.Id(property))).ToArray();
        Warning = UiLanguage.Format("RigPreview.Matched", channels.Length, requested.Length);
        var missing = requested.Except(channels).ToLookup(RigChannels.Id, property => UiLanguage.Get("Rig." + property[37..]));
        if (missing.Count > 0)
        {
            List<string> labels = [];
            HashSet<string> conflicts = [];
            foreach (var row in mapping.Rows.Where(row => missing.Contains(row.From.Id)))
            {
                var label = $"{row.From.Label} ({string.Join(", ", missing[row.From.Id])})";
                if (row.Selected.Id != Guid.Empty || row.Choices.Count(choice => choice.Label == row.From.Label) > 1)
                {
                    conflicts.Add(label);
                }
                else
                {
                    labels.Add(label);
                }
            }
            if (conflicts.Count > 0)
            {
                labels.Insert(0, UiLanguage.Format("RigPreview.Ambiguous", string.Join(", ", conflicts)));
            }
            Warning += " · " + UiLanguage.Format(channels.Length == 0 ? "RigPreview.NoMatch" : "Rig.MissingMap",
                string.Join(", ", labels));
        }
        HasMatches = requested.Length == 0 || channels.Length > 0;
    }

    internal RigPlayback Playback { get; }
    internal string Warning { get; } = "";
    internal bool HasMatches { get; }
    internal string? Source(string channel) => reverse.ContainsKey(RigChannels.Id(channel))
        ? RigChannels.Map(channel, reverse) : null;
    internal string? Target(string channel) => forward.ContainsKey(RigChannels.Id(channel))
        ? RigChannels.Map(channel, forward) : null;

    internal RigFrame Evaluate(RigFrame source, IEnumerable<string>? staged = null)
    {
        var values = instance.Overrides;
        values.Clear();
        foreach (var channel in channels)
        {
            values[RigChannels.Map(channel, forward)] = source.Values[channel];
        }
        if (staged is not null)
        {
            foreach (var channel in staged)
            {
                if (Target(channel) is { } mapped)
                {
                    values[mapped] = source.Values[channel];
                }
            }
        }
        return Playback.Evaluate(instance, 0);
    }
}
