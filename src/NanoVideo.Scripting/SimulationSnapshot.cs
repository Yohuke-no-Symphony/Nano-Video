namespace NanoVideo.Scripting;

internal sealed record SimulationSnapshot(SimulationKey Key, long Step, byte[] State);
