using NanoVideo.Application.Tasks;
using NanoVideo.Media;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

// Windows in one host share a queue and memory budget. Each project has its own disk cache.
internal sealed class TimelineAudioLibrary(IStudioTaskService tasks)
{
    private const long CACHE_BYTES = 64L << 20;
    private readonly Dictionary<(string Directory, string Hash), TimelineAudioSession> sessions = [];
    private readonly TimelineAudioLru<(TimelineAudioSession, int, bool), TimelineAudioBlock> blocks = new(CACHE_BYTES);
    private readonly TimelineAudioLru<(TimelineAudioSession, TimelineTileKey), TimelineAudioTile> tiles = new(CACHE_BYTES);
    private readonly Lock blockGate = new();

    public TimelineAudioSession Acquire(TimelineAudioView view, string directory, string path, string hash,
        MediaImportSettings? settings = null)
    {
        if (!sessions.TryGetValue((directory, hash), out var session))
        {
            session = new(this, tasks, directory, path, hash, settings);
            sessions.Add((directory, hash), session);
        }
        session.Attach(view);
        return session;
    }

    public void Release(TimelineAudioSession session)
    {
        sessions.Remove((session.Directory, session.Hash));
        tiles.RemoveWhere(key => key.Item1 == session);
        lock (blockGate)
        {
            blocks.RemoveWhere(key => key.Item1 == session);
        }
    }

    public TimelineAudioTile? Find(TimelineAudioSession session, TimelineTileKey tile) => tiles.Get((session, tile));

    public void Publish(TimelineAudioSession session, TimelineAudioTile tile) =>
        tiles.Add((session, tile.Key), tile, tile.Bytes);

    public async Task<TimelineAudioBlock> ReadAsync(TimelineAudioSession session, TimelineAudioSource source,
        int index, bool spectrum, CancellationToken token)
    {
        var key = (session, index, spectrum);
        lock (blockGate)
        {
            if (blocks.Get(key) is { } cached)
            {
                return cached;
            }
        }
        var block = await source.ReadAsync(index, spectrum, token).ConfigureAwait(false);
        lock (blockGate)
        {
            if (!session.Disposed)
            {
                blocks.Add(key, block, block.ByteSize);
            }
        }
        return block;
    }
}
