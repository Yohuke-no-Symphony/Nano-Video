using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed class DriverSourceLabels(PropertyDriver[] drivers, Func<IEnumerable<DriverSource>> sources)
{
    private Dictionary<(PropertyReference?, Guid?, string), string>? labels;

    public string Describe(PropertyDriver driver) => driver switch
    {
        { Operation: DriverOperation.Clamp } => $"{driver.Minimum} … {driver.Maximum}",
        { Source: null, ControllerId: null } => driver.Value.ToString(),
        _ => (labels ??= Resolve()).GetValueOrDefault((driver.Source, driver.ControllerId, driver.Output)) ??
            UiLanguage.Get("MusicMissing")
    };

    private Dictionary<(PropertyReference?, Guid?, string), string> Resolve()
    {
        var wanted = drivers.Where(driver => driver.Operation != DriverOperation.Clamp &&
                (driver.Source.HasValue || driver.ControllerId.HasValue))
            .Select(driver => (driver.Source, driver.ControllerId, driver.Output)).ToHashSet();
        Dictionary<(PropertyReference?, Guid?, string), string> result = [];
        // Keep the first match per address and stop before enumerating unrelated tracks.
        foreach (var source in sources())
        {
            var key = (source.Address, source.ControllerId, source.Output);
            if (wanted.Remove(key))
            {
                result.Add(key, source.Label);
                if (wanted.Count == 0)
                {
                    break;
                }
            }
        }
        return result;
    }
}
