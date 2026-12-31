namespace NanoVideo.Core.Projects;

/// <summary>Project-local settings of a scripted importer, keyed by its registered identifier.</summary>
public sealed record ImportProfile(string Importer, string Settings);
