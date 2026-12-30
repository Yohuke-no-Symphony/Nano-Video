namespace NanoVideo.Core.Projects;

public sealed record ComponentParameter(string Key, string LabelId, PropertyValue Default, double? Minimum = null,
    double? Maximum = null);
