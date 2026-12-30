using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineViewStore
{
    private readonly string? path;
    private readonly Dictionary<Guid, Dictionary<Guid, TimelineTrackView>> timelines = [];
    private bool dirty;

    public TimelineViewStore(string localDirectory = "", string projectFilePath = "", TimelineViewStore? previous = null)
    {
        if (previous is not null)
        {
            timelines = previous.timelines;
            dirty = true;
        }
        if (string.IsNullOrEmpty(projectFilePath) || string.IsNullOrEmpty(localDirectory))
        {
            return;
        }
        var project = Path.GetFullPath(projectFilePath);
        if (OperatingSystem.IsWindows())
        {
            project = project.ToUpperInvariant();
        }
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project)));
        path = Path.Combine(localDirectory, "TimelineViews", key + ".json");
        if (previous is not null || !File.Exists(path))
        {
            return;
        }
        try
        {
            using var input = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<Dictionary<Guid, Dictionary<Guid, TimelineTrackView>>>(input);
            if (data is not null && data.Values.All(tracks =>
                    tracks is not null && tracks.Values.All(view => view is not null && view.IsValid())))
            {
                timelines = data;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // Corrupt or unreadable local view state must not prevent opening the project.
        }
    }

    public TimelineTrackView Get(Guid timelineId, Guid trackId) =>
        timelines.GetValueOrDefault(timelineId)?.GetValueOrDefault(trackId) ?? TimelineTrackView.Default;

    public void Set(Guid timelineId, Guid trackId, TimelineTrackView view)
    {
        if (!timelines.TryGetValue(timelineId, out var tracks))
        {
            tracks = [];
            timelines.Add(timelineId, tracks);
        }
        tracks[trackId] = view;
        dirty = true;
    }

    public void Save()
    {
        if (path is null || !dirty)
        {
            return;
        }
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                using (var stream = File.Create(temp))
                {
                    JsonSerializer.Serialize(stream, timelines);
                }
                File.Move(temp, path, true);
                dirty = false;
            }
            finally
            {
                File.Delete(temp);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Keep the view in memory and retry on the next save.
        }
    }
}
