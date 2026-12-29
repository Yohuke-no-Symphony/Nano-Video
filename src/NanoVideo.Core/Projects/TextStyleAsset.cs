using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record TextStyleAsset(Guid Id, TextStyle Style) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Style?.Family is null)
        {
            throw new JsonException(nameof(TextStyleAsset));
        }
    }
}
