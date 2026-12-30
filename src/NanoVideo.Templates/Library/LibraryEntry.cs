using NanoVideo.Localization;

namespace NanoVideo.Application.Library;

public sealed record LibraryEntry(string Name, string Path, bool BuiltIn, bool IsTemplate)
{
    internal string? NameId { get; init; }
    public const int DEFAULT_PREVIEW_SECONDS = 8;
    public int PreviewSeconds { get; init; } = DEFAULT_PREVIEW_SECONDS;
    public string TemplateCategory { get; init; } = "";
    public int TemplateOrder { get; init; } = int.MaxValue;
    public string? TemplateHint { get; init; }

    // Record equality uses the stable name stored by the catalog, even across a language change.
    public string Name { get => NameId is null ? field : LanguageCatalog.Get(NameId); init; } = Name;
    public string KindLabel => LanguageCatalog.Get(IsTemplate ? "ProjectTemplate" : "NodeGroup");
    public string OriginLabel => LanguageCatalog.Get(BuiltIn ? "LibraryBuiltIn" : "LibraryPersonal");

    public override string ToString() => Name;
}
