using System.Collections.Immutable;
using System.Text.Json;

namespace NanoVideo.Core.Projects;

/// <summary>Independent immutable page snapshots, including settings from temporarily unavailable plug-ins.</summary>
public sealed record SettingsValues : System.Text.Json.Serialization.IJsonOnDeserialized
{
    public ImmutableDictionary<string, JsonElement> Pages { get; init; } = ImmutableDictionary<string, JsonElement>.Empty;

    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
    {
        if (Pages is null || Pages.Any(page => string.IsNullOrWhiteSpace(page.Key) ||
            page.Value.ValueKind != JsonValueKind.Object))
        {
            throw new JsonException(nameof(Pages));
        }
    }

    public SettingsValues Set(string id, JsonElement values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (values.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException(id);
        }
        if (Pages.TryGetValue(id, out var previous) && JsonElement.DeepEquals(previous, values))
        {
            return this;
        }
        return this with { Pages = Pages.SetItem(id, values.Clone()) };
    }
}
