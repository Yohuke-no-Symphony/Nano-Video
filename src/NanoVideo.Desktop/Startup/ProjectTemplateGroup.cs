namespace NanoVideo.Desktop.Startup;

internal sealed class ProjectTemplateGroup
{
    public ProjectTemplateGroup(IEnumerable<ProjectChoice> choices, string path = "")
    {
        Path = path;
        var items = choices.OrderBy(choice => choice.Template is not null)
            .ThenBy(choice => choice.Template?.TemplateOrder ?? int.MaxValue).ToArray();
        Choices = items.Where(choice => choice.Category == path).ToArray();
        var start = path.Length == 0 ? 0 : path.Length + 1;
        Children = items.Where(choice => choice.Category != path)
            .GroupBy(choice =>
            {
                var end = choice.Category.IndexOf('/', start);
                return end < 0 ? choice.Category : choice.Category[..end];
            })
            .Select(group => new ProjectTemplateGroup(group, group.Key)).ToArray();
    }

    public string Path { get; }
    public ProjectChoice[] Choices { get; }
    public ProjectTemplateGroup[] Children { get; }
}
