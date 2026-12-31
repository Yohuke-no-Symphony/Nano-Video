using NanoVideo.Core.Assets;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

// Retain only compiled code. A replacement always draws against a fresh, read-only asset snapshot.
internal sealed record ScriptPreviewCheckpoint(long Generation, AssetInfo Asset, InspectorRegistration Registration,
    ProjectScripts Build)
{
    internal bool Matches(long generation, AssetInfo item, InspectorRegistration? candidate) =>
        Generation == generation && !item.Missing && !item.MissingReference &&
        Asset.Id == item.Id && Asset.Type == item.Type && Asset.DataType == item.DataType &&
        Asset.GraphKind == item.GraphKind && Asset.ParentAssetId == item.ParentAssetId && Asset.LocalKey == item.LocalKey &&
        (candidate is null || candidate.SourceId == Registration.SourceId && candidate.Target == Registration.Target);
}
