namespace NanoVideo.Desktop.Assets;

internal sealed record BuiltinChoice(string Id, string Name, string Icon, bool Selected, Action Select)
{
    public AssetChoice Describe(int index) => new(index, null, Name, "", Icon)
    {
        Kind = AssetChoiceKind.Builtin, Type = Id, BuiltinId = Id
    };
}
