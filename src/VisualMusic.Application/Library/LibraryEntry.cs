namespace VisualMusic.Application.Library;

public sealed record LibraryEntry(string Name, string Path, bool BuiltIn, bool IsTemplate)
{
    public string KindLabel => IsTemplate ? "工程模板" : "节点组";
    public string OriginLabel => BuiltIn ? "内置" : "个人";

    public override string ToString() => Name;
}
