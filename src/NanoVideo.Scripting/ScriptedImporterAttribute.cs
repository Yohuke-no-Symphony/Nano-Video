namespace NanoVideo.Scripting;

/// <summary>Registers an editor importer for source extensions, optionally alongside the built-in importer.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ScriptedImporterAttribute(int version, params string[] extensions) : Attribute
{
    public int Version { get; } = version;
    public string[] Extensions { get; } = extensions;
    public string? Id { get; set; }
    public bool Preprocess { get; set; }
}
