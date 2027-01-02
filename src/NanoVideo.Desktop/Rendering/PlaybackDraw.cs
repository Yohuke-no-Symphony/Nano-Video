namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PlaybackDraw(Guid Session, long Generation, long? Slot, long TextureId,
    long LockStarted, long LockAcquired, long Selected);
