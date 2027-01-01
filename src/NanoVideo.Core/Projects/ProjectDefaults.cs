using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

/// <summary>Initial values for newly created clips and newly imported media.</summary>
public sealed record ProjectDefaults
{
    public double ImageSeconds { get; init; } = 5;
    public double TransitionSeconds { get; init; } = 1;
    public MediaImportSettings? Image { get; init; }
    public MediaImportSettings? Video { get; init; }
    public MediaImportSettings? Audio { get; init; }

    public MediaImportSettings? For(AssetKind kind) => kind switch
    {
        AssetKind.Image => Image,
        AssetKind.Video => Video,
        AssetKind.Audio => Audio,
        _ => null
    };

    public void Validate()
    {
        if (ImageSeconds <= 0 || TransitionSeconds <= 0 || !double.IsFinite(ImageSeconds) ||
            !double.IsFinite(TransitionSeconds))
        {
            throw new InvalidDataException(LanguageCatalog.Get("InvalidNumber"));
        }
        Image?.Validate();
        Video?.Validate();
        Audio?.Validate();
    }
}
