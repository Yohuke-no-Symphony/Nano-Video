using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed class MusicSignals : IDisposable
{
    private Dictionary<Guid, MusicBinding>? bindings;

    private MusicSignals(Dictionary<Guid, MusicBinding> bindings)
    {
        this.bindings = bindings;
    }

    public static Task<MusicSignals> LoadAsync(ProjectFile file, CancellationToken token = default) =>
        LoadAsync(file, [], token);

    public static async Task<MusicSignals> LoadAsync(ProjectFile file, IEnumerable<PropertyDriver> extra,
        CancellationToken token, bool parallelSpectrum = false)
    {
        token.ThrowIfCancellationRequested();
        var sequence = file.Document.Sequence;
        var bindings = new Dictionary<Guid, MusicBinding>();
        if (sequence.Controllers.Length == 0)
        {
            return new(bindings);
        }
        var drivers = ProjectReferences.Drivers(sequence).Where(driver => driver.Enabled).Concat(extra)
            .Where(driver => driver.ControllerId.HasValue && driver.Operation != DriverOperation.Clamp)
            .ToLookup(driver => driver.ControllerId!.Value);
        foreach (var controller in sequence.Controllers)
        {
            if (!controller.IsValid || !drivers.Contains(controller.Id))
            {
                continue;
            }
            var requests = new HashSet<MusicRequest>();
            foreach (var driver in drivers[controller.Id])
            {
                if (MusicRequest.TryCreate(driver, out var request))
                {
                    requests.Add(request);
                }
            }
            if (requests.Count == 0)
            {
                continue;
            }
            Clip[] clips = [];
            if (controller.TrackId is { } id)
            {
                if (!sequence.Tracks.Any(track => track.Id == id))
                {
                    continue;
                }
                // Analysis runs independently of monitoring. Track, group and clip mute or solo settings have no effect on music drivers.
                clips = sequence.Tracks.Where(t => sequence.Hierarchy(t).Any(parent => parent.Id == id))
                    .SelectMany(t => t.Clips)
                    .Where(c => c.AssetId.HasValue && c.Kind is ClipKind.Audio or ClipKind.Video or ClipKind.Midi)
                    .OrderBy(c => c.Start).ThenByDescending(c => c.Id).ToArray();
            }
            bindings.Add(controller.Id, new(controller, [.. requests], clips));
        }
        var assets = file.Document.Assets.ToDictionary(asset => asset.Id);
        var groups = bindings.Values.SelectMany(binding => binding.AssetIds.Select(id => (Id: id, Binding: binding)))
            .ToLookup(item => item.Id, item => item.Binding);
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            MusicSource source;
            if (group.Key == Guid.Empty)
            {
                var end = sequence.Tracks.SelectMany(t => t.Clips).Select(clip => clip.End).DefaultIfEmpty().Max();
                var last = group.Max(binding =>
                    (binding.Controller.Beats?.Points.LastOrDefault() ?? 0) + binding.Controller.PulseSeconds);
                source = new(Math.Max(last, Math.Max(end, file.Document.Range.End ?? 0)));
            }
            else
            {
                if (!assets.TryGetValue(group.Key, out var asset) || asset.Kind == AssetKind.Image)
                {
                    continue;
                }
                var path = AssetCatalog.ResolvePlayback(file, asset);
                if (!File.Exists(path))
                {
                    continue;
                }
                source = await MusicSource.LoadAsync(file.CacheProjectDirectory, path, asset, group, token, parallelSpectrum)
                    .ConfigureAwait(false);
            }
            await Task.Run(() =>
            {
                foreach (var binding in group)
                {
                    token.ThrowIfCancellationRequested();
                    var controller = binding.Controller;
                    var beats = controller.BeatsFor(group.Key);
                    var routed = beats == controller.Beats ? controller : controller with { Beats = beats };
                    binding.Sources.Add(group.Key, new(source, routed, binding.Requests, token));
                }
            }, token).ConfigureAwait(false);
        }
        return new(bindings);
    }

    public PropertyValue? Sample(DriverSignal signal)
    {
        var current = Volatile.Read(ref bindings);
        ObjectDisposedException.ThrowIf(current is null, this);
        if (!double.IsFinite(signal.Time) || signal.Driver.ControllerId is not { } id ||
            !current.TryGetValue(id, out var binding) || !MusicRequest.TryCreate(signal.Driver, out var request))
        {
            return null;
        }
        var value = binding.Sample(request, signal.Time);
        return value.HasValue && double.IsFinite(value.Value) ? new PropertyValue(value.Value) : null;
    }

    public void Dispose() => Interlocked.Exchange(ref bindings, null);
}
