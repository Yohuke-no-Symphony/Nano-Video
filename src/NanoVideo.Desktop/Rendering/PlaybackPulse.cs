namespace NanoVideo.Desktop.Rendering;

// Taken on the UI thread before a new request replaces the previous one.
internal readonly record struct PlaybackPulse(Guid Session, long Generation, long Wake, long Selected,
    string Source, double Position, long Due, long? Next, long? Pending, int InFlight, long? Active, int Queued,
    (long Played, int Queued, long EmptyTransitions)? Audio, TimeSpan GcPause);
