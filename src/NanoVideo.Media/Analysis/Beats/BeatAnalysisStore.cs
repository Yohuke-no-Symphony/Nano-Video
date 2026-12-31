using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Cache automatic analysis for the specified track. The project owns user corrections.</summary>
public sealed class BeatAnalysisStore(string projectDirectory, MediaImportSettings? settings = null)
{
    private const int VERSION = 1;
    private readonly TimelineAnalysisStore audio = new(projectDirectory, settings);
    private readonly string root = Path.Combine(Path.GetFullPath(projectDirectory), "caches", "beats");

    public Task<BeatMap> AnalyzeAsync(string path, CancellationToken token = default) =>
        AnalyzeAsync(path, new BeatAnalysisOptions(), token);

    public async Task<BeatMap> AnalyzeAsync(string path, BeatAnalysisOptions options, CancellationToken token = default)
    {
        options.Validate();
        using var source = await audio.OpenAsync(path, token).ConfigureAwait(false);
        return await AnalyzeAsync(source, options, token).ConfigureAwait(false);
    }

    public async Task<BeatMap> AnalyzeAsync(TimelineAudioSource source, BeatAnalysisOptions options,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        options.Validate();
        var directory = Path.Combine(root, source.Key);
        var minimum = BitConverter.DoubleToUInt64Bits(options.MinimumBpm);
        var maximum = BitConverter.DoubleToUInt64Bits(options.MaximumBpm);
        var file = Path.Combine(directory, $"onset-v{VERSION}-{minimum:x16}-{maximum:x16}.json");
        if (await ReadAsync(file, source, options, token).ConfigureAwait(false) is { } cached)
        {
            return cached;
        }

        Directory.CreateDirectory(directory);
        await using var lease = await ClaimAsync(file + ".lock", token).ConfigureAwait(false);
        if (await ReadAsync(file, source, options, token).ConfigureAwait(false) is { } ready)
        {
            return ready;
        }
        var map = await Task.Run(() => BeatEstimator.Analyze(source, options, token), token).ConfigureAwait(false);
        var entry = new BeatAnalysisCache(VERSION, source.Key, source.SampleCount, options, map);
        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                16384, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(output, entry, cancellationToken: token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, file, overwrite: true);
            return map;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static async Task<BeatMap?> ReadAsync(string path, TimelineAudioSource source, BeatAnalysisOptions options,
        CancellationToken token)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var entry = await JsonSerializer.DeserializeAsync<BeatAnalysisCache>(stream, cancellationToken: token)
                .ConfigureAwait(false);
            if (entry is { Version: VERSION, Map.IsValid: true } && entry.SourceKey == source.Key &&
                entry.SampleCount == source.SampleCount && entry.Options == options &&
                (entry.Map.Points.Length == 0 || entry.Map.Points[^1] < source.SampleCount / (double)AudioMix.SAMPLE_RATE))
            {
                return entry.Map;
            }
        }
        catch (Exception error) when (error is JsonException or IOException)
        {
            // Rebuild cleared, truncated or obsolete caches from the source PCM.
        }
        return null;
    }

    private static async Task<FileStream> ClaimAsync(string path, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException error) when ((error.HResult & 0xffff) is 11 or 32 or 33 or 35)
            {
                await Task.Delay(25, token).ConfigureAwait(false);
            }
        }
    }
}
