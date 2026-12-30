using NanoVideo.Core.Frames;

namespace NanoVideo.Scripting;

// The worker computes only full time steps. Keep committed state in the host so seeking survives worker restarts.
internal sealed class SimulationHistory
{
    private readonly ComponentHistory<SimulationKey, SimulationSnapshot> history =
        new(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 512);
    private readonly Lock sync = new();

    internal SimulationSnapshot? Find(SimulationKey key, long target)
    {
        lock (sync)
        {
            return history.Find(key, target)?.State;
        }
    }

    internal void Remember(SimulationSnapshot snapshot)
    {
        lock (sync)
        {
            var cost = snapshot.State.LongLength + 256L + sizeof(char) * (snapshot.Key.InputVersion.Length +
                snapshot.Key.Version.Length + (snapshot.Key.InstancePath?.Length ?? 0));
            history.Remember(snapshot.Key, snapshot.Step, snapshot, cost);
        }
    }
}
