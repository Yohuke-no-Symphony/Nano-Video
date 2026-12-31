namespace NanoVideo.Core.Projects;

public sealed record RigParameterInput(IReadOnlyDictionary<Guid, double> Values, IReadOnlyList<RigParameterWrite> Writes)
{
    public static RigParameterInput Empty { get; } = new(new Dictionary<Guid, double>(), []);
}
