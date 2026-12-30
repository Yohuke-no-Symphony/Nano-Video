using System.Text.Json;

namespace NanoVideo.Core.Projects;

/// <summary>Recognizes event score structure to avoid registering JSON settings in the same folder as scores.</summary>
public static class EventScoreFormat
{
    public static bool Matches(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !PositiveNumber("duration") || !PositiveNumber("bpm") ||
            !PositiveInteger("beatsPerBar") || !PositiveInteger("bars") ||
            root.TryGetProperty("offset", out var offset) &&
            (offset.ValueKind != JsonValueKind.Number || !double.IsFinite(offset.GetDouble())) ||
            !root.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (var track in tracks.EnumerateArray())
        {
            if (track.ValueKind != JsonValueKind.Object || !track.TryGetProperty("name", out var name) ||
                name.ValueKind is not (JsonValueKind.String or JsonValueKind.Null) ||
                !track.TryGetProperty("notes", out var notes) || notes.ValueKind != JsonValueKind.Array)
            {
                return false;
            }
        }
        return true;

        bool PositiveNumber(string key) => root.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.GetDouble() is > 0 and < double.PositiveInfinity;

        bool PositiveInteger(string key) => root.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) && count > 0;
    }
}
