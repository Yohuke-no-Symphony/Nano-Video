namespace NanoVideo.Desktop.Compositions;

internal sealed record CompositionResourceRow(string Heading, string Icon, string Text, bool Created)
{
    public bool GroupStart => Heading.Length > 0;
}
