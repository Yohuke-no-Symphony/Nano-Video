using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal readonly record struct MusicRequest(MusicOutput Output, VideoTime Attack, VideoTime Release)
{
    internal static bool TryCreate(PropertyDriver driver, out MusicRequest request)
    {
        var attack = driver.Mapping?.Attack ?? 0;
        var release = driver.Mapping?.Release ?? 0;
        if (double.IsFinite(attack) && double.IsFinite(release) && attack >= 0 && release >= 0 &&
            Enum.TryParse<MusicOutput>(driver.Output, true, out var output) && Enum.IsDefined(output))
        {
            request = new(output, attack, release);
            return true;
        }
        request = default;
        return false;
    }

    internal bool NeedsAudio => Output is MusicOutput.Energy or MusicOutput.Peak or MusicOutput.Rms
        or MusicOutput.BandPeak or MusicOutput.BandRms;
}
