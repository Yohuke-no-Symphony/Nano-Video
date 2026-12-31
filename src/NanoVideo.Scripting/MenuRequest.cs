namespace NanoVideo.Scripting;

public sealed record MenuRequest(string Path, Guid? Context = null, bool Validate = false);
