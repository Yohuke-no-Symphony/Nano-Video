using NanoVideo.Core.Assets;

namespace NanoVideo.Core.Projects;

/// <summary>Stable identities shared by the distributed font files and their project copies.</summary>
public static class DefaultFonts
{
    public static Guid SansId { get; } = new("04543b5c-4f89-4047-ba4a-128a27a4514c");
    public static Guid SerifId { get; } = new("0920412b-bf5a-4e3c-ad4c-1d42732004d0");

    public static IReadOnlyList<ProjectResource> Resources { get; } = Array.AsReadOnly<ProjectResource>(
    [
        new(SansId, "Assets/NotoSansSC.ttf"),
        new(SerifId, "Assets/NotoSerifSC.ttf")
    ]);

    public static string? PathFor(Guid id)
    {
        var file = Resources.FirstOrDefault(item => item.Id == id);
        return file is null ? null : Path.Combine(AppContext.BaseDirectory, "Fonts",
            Path.GetFileNameWithoutExtension(file.Name), file.Name);
    }

    public static AssetInfo? Describe(Guid id) =>
        Resources.FirstOrDefault(item => item.Id == id) is { } font
            ? new(id, font.Name, AssetType.Font, null, Guid.Empty, "") : null;

    public static ProjectResource[] Choices(ProjectDocument document) =>
    [
        .. Resources.Where(font => document.Resources.All(item => item.Id != font.Id)),
        .. document.Resources.Where(item => item.IsFont && !item.Missing)
    ];
}
