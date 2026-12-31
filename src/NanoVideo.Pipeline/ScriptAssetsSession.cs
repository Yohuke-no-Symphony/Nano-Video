using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal static class ScriptAssetsSession
{
    public static AssetReader Create(ProjectFile file, CancellationToken token = default)
    {
        return AssetDatabase.Open(file, Probe, token, directory: file.Document.FrozenAssets);

        AssetMediaInfo Probe(string path)
        {
            var kind = Path.GetExtension(path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase)
                ? AssetKind.Midi : AssetCatalog.CandidateKind(path);
            switch (kind)
            {
                case AssetKind.Image:
                    using (var codec = SKCodec.Create(path) ??
                        throw new InvalidDataException(LanguageCatalog.Get("AssetRelinkTypeMismatch")))
                    {
                        return new(0, codec.Info.Width, codec.Info.Height, false, false);
                    }
                case AssetKind.Midi:
                    var score = EventScore.LoadAsync(path, token).GetAwaiter().GetResult();
                    return new(score.DurationSeconds, 0, 0, false, false);
            }
            var info = MediaProbe.ReadAsync(path, token).GetAwaiter().GetResult();
            return new(info.DurationSeconds, info.Width, info.Height, info.HasAudio, info.HasVideo,
                info.FrameRate, info.SampleRate, info.Channels);
        }
    }
}
