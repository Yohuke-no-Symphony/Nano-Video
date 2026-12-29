namespace NanoVideo.Core.Projects;

public readonly struct FrameMaterials
{
    public MaterialInstance CreateInstance(Guid materialId) => new(materialId);
}
