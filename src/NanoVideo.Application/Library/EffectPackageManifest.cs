namespace NanoVideo.Application.Library;

public sealed record EffectPackageManifest(int Version, Guid EntryId, string Name, string[] Capabilities,
    EffectPackageInput[] Inputs, EffectPackageFile[] Files);
