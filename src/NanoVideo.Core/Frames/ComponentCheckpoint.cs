namespace NanoVideo.Core.Frames;

internal sealed record ComponentCheckpoint<TKey, TState>(TKey Key, long Tick, TState State, long Bytes);
