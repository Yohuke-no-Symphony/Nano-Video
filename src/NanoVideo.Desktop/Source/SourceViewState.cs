using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Source;

internal sealed record SourceViewState(SourceSelection Selection, VideoTime Position, VideoTime Start, VideoTime End,
    bool Spectrum, double Scale)
{
    public static string Location(string directory, ProjectFile file, Guid assetId)
    {
        var project = Path.GetFullPath(file.Path);
        if (OperatingSystem.IsWindows())
        {
            project = project.ToUpperInvariant();
        }
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project)));
        return Path.Combine(directory, "SourceViews", key, $"{assetId:N}.json");
    }

    public static SourceViewState Read(string? path, SourcePlayer source)
    {
        var duration = source.DurationSeconds;
        if (File.Exists(path))
        {
            try
            {
                var state = JsonFile.Read<SourceViewState>(path);
                if (state.Selection is { } selection && selection.Accepts(source.Asset, duration) &&
                    (selection.Streams != SourceStreams.AudioOnly || source.HasAudio) && double.IsFinite(state.Position) &&
                    state.Start >= 0 && state.End > state.Start && state.End <= duration && state.Scale is >= 0 and <= 32)
                {
                    return state with { Position = Math.Clamp(state.Position, 0, duration) };
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                // Failure to load local browsing history must leave the media accessible.
            }
        }
        return new(new(source.Asset.Id, 0, duration), 0, 0, duration, false, 0);
    }

    public void Save(string path)
    {
        try
        {
            JsonFile.Write(path, this);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Named ranges can still be saved in the project if local settings are read-only.
        }
    }
}
