using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Projects;

public sealed record ComponentDescriptor(EffectRole Role, string LabelId, ComponentStage Stage,
    GraphKind? Graph = null, bool DisallowMultiple = false, ClipKind? Requires = null, bool CanChangeSpace = false)
{
    public ComponentParameter[] Parameters { get; init; } = [];

    public bool CanAttach(Track track) =>
        track.Kind is TrackKind.Standard or TrackKind.Group &&
        Role is EffectRole.Graph or EffectRole.MaterialEffect &&
        (!DisallowMultiple || track.Effects.All(effect => effect.Role != Role));

    public bool CanAttach(Clip clip) => Compatible(clip.Kind) &&
        (!DisallowMultiple || clip.Effects.All(effect => effect.Role != Role)) &&
        (Stage != ComponentStage.Transition || clip.HasPicture);

    public bool Compatible(ClipKind kind) =>
        (!Requires.HasValue || kind == Requires) && (Role != EffectRole.ContentMaterial ||
            kind is ClipKind.Text or ClipKind.Image or ClipKind.Video or ClipKind.Shape or ClipKind.Composition or ClipKind.Effect or ClipKind.Rig);

    public EffectInstance Create(Guid id, Guid graphId = default)
    {
        var effect = new EffectInstance(id, graphId)
        {
            Role = Role,
            Local = Stage == ComponentStage.Local
        };
        foreach (var input in Parameters)
        {
            if (input.Default.Count == 1)
            {
                effect.Parameters.Add(input.Key, input.Default.Scalar);
            }
            else
            {
                effect.VectorParameters.Add(input.Key, input.Default.Vector);
            }
        }
        return effect;
    }
}
