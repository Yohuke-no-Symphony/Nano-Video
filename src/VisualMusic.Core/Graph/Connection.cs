namespace VisualMusic.Core.Graph;

public sealed record Connection(Guid From, string Output, Guid To, string Input);
