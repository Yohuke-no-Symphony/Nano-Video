namespace NanoVideo.Scripting;

internal sealed record SimulationBatch(SimulationKey Key, SimulationSnapshot? Before, SimulationStep[] Steps, bool Present);
