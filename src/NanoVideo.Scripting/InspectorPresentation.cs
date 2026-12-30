using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

public sealed record InspectorPresentation(InspectorControl[] Controls, Dictionary<string, InspectorValue> Changes)
{
    public EditorAction[] EditorActions { get; init; } = [];

    public bool ValidFor(InspectorRequest request)
    {
        bool Allowed(string key) => request.Values.ContainsKey(key) && (request.Field is null ||
            request.Field == key || key.StartsWith(request.Field + "/", StringComparison.Ordinal));
        if (Changes is null || Controls is null || EditorActions is null ||
            request.Action is null && (Changes.Count > 0 || EditorActions.Length > 0) ||
            Controls.Any(item => item is null || string.IsNullOrWhiteSpace(item.Key) ||
                (!item.IsButton ? !Allowed(item.Key) : string.IsNullOrWhiteSpace(item.Label))) ||
            Controls.DistinctBy(item => (item.Key, item.IsButton)).Count() != Controls.Length ||
            request.Action is not null && request.ButtonSource is null &&
                !Controls.Any(item => item.IsButton && item.Key == request.Action))
        {
            return false;
        }
        return Changes.All(pair => Allowed(pair.Key) && pair.Value is not null &&
            !Controls.Any(item => item.ReadOnly && (item.Key == pair.Key ||
                pair.Key.StartsWith(item.Key + "/", StringComparison.Ordinal))));
    }
}
