using System.Collections.Immutable;

namespace NanoVideo.Core.Projects;

/// <summary>Read-only input values for one frame of the current composition instance.</summary>
public sealed record BlackboardSnapshot(ImmutableArray<BlackboardEntry> Entries)
{
    public static BlackboardSnapshot Empty { get; } = new([]);

    public static BlackboardSnapshot From(TimelineBlackboard board) => board.Variables.Length == 0
        ? Empty : new([.. board.Variables.Select(v => new BlackboardEntry(v.Id, v.Name, v.Kind, v.DefaultValue))]);

    public bool TryGet(Guid id, out BlackboardValue value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id) is { } entry)
        {
            value = entry.Value;
            return true;
        }
        value = new();
        return false;
    }

    private Guid Find(string name) => Entries.FirstOrDefault(item => string.Equals(item.Name, name,
        StringComparison.OrdinalIgnoreCase))?.Id ?? Guid.Empty;

    public bool TryGet(string name, out BlackboardValue value) => TryGet(Find(name), out value);

    public bool TryGetNumber(string name, out double value) => TryGetNumber(Find(name), out value);

    public bool TryGetNumber(Guid id, out double value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Number)?.Value.Value?.X is { } found)
        {
            value = found;
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetVector2(string name, out Vector2 value) => TryGetVector2(Find(name), out value);

    public bool TryGetVector2(Guid id, out Vector2 value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Vector2)?.Value.Value?.Vector is { } found)
        {
            value = found;
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetVector3(string name, out Vector3 value) => TryGetVector3(Find(name), out value);

    public bool TryGetVector3(Guid id, out Vector3 value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Vector3)?.Value.Value?.Vector3 is { } found)
        {
            value = found;
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetVector4(string name, out PropertyValue value) => TryGetVector4(Find(name), out value);

    public bool TryGetVector4(Guid id, out PropertyValue value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Vector4)?.Value.Value is { } found)
        {
            value = found;
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetColor(string name, out uint value) => TryGetColor(Find(name), out value);

    public bool TryGetColor(Guid id, out uint value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Color)?.Value.Value?.X is { } found)
        {
            value = (uint)found;
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetBoolean(string name, out bool value) => TryGetBoolean(Find(name), out value);

    public bool TryGetBoolean(Guid id, out bool value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Boolean)?.Value.Value?.X is { } found)
        {
            value = found != 0;
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetString(string name, out string value) => TryGetString(Find(name), out value);

    public bool TryGetString(Guid id, out string value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.String)?.Value.Text is { } found)
        {
            value = found;
            return true;
        }
        value = "";
        return false;
    }

    public bool TryGetAsset(string name, out Guid value) => TryGetAsset(Find(name), out value);

    public bool TryGetAsset(Guid id, out Guid value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Asset or BlackboardKind.Font)?.Value.AssetId is { } found)
        {
            value = found;
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetEnum(string name, out int value) => TryGetEnum(Find(name), out value);

    public bool TryGetEnum(Guid id, out int value)
    {
        if (Entries.FirstOrDefault(item => item.Id == id && item.Kind is BlackboardKind.Enum)?.Value.Value?.X is { } found)
        {
            value = (int)found;
            return true;
        }
        value = default;
        return false;
    }
}
