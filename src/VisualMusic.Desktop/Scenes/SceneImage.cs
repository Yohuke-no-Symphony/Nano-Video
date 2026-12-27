namespace VisualMusic.Desktop.Scenes;

internal sealed record SceneImage(Guid? Id, string Name, string? Path)
{
    public override string ToString() => Name;
}
