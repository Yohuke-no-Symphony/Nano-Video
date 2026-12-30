using NanoVideo.Core.Frames;

namespace NanoVideo.Scripting;

// 工作进程只计算完整的时间步。宿主保存已提交的状态，工作进程重启不会丢失定位依据。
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
