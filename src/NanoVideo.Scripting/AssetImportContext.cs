using System.Diagnostics;
using System.Text;
using NanoVideo.Core.Assets;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

/// <summary>Reads a source snapshot and proposes outputs. Only the host publishes files.</summary>
public sealed class AssetImportContext
{
    private readonly AssetImportRequest request;
    private readonly ScriptBuild build;
    private readonly Dictionary<string, ImportedObject> outputs = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> dependencies = [];
    private string? main;
    private string? error;

    internal AssetImportContext(AssetImportRequest request, ScriptBuild build, AssetReader assets)
    {
        this.request = request;
        this.build = build;
        AssetDatabase = assets;
    }

    public Guid SourceId => request.SourceId;
    public string AssetPath => request.Path;
    public AssetReader AssetDatabase { get; }
    public EventScoreAsset? BuiltInScore => request.BuiltInScore;
    public ReadOnlyMemory<byte> Source => request.Bytes;
    public Stream OpenRead() => new MemoryStream(request.Bytes, writable: false);

    public string ReadAllText()
    {
        using var reader = new StreamReader(OpenRead(), new UTF8Encoding(false, true));
        return reader.ReadToEnd();
    }

    public void DependsOnSourceAsset(string path) => DependsOnSourceAsset(AssetDatabase.AssetPathToGUID(path));

    public void DependsOnSourceAsset(Guid id)
    {
        if (id == Guid.Empty || id == SourceId || AssetDatabase.GetAssetInfo(id) is not { Missing: false })
        {
            throw Invalid();
        }
        dependencies.Add(id);
    }

    public void AddObjectToAsset(string key, DataAsset asset, string? name = null, string? icon = null) =>
        Add(new(key, name ?? key, false, build.Document(asset, icon), null, null));

    public void AddMedia(string key, string extension, byte[] bytes, string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        ArgumentNullException.ThrowIfNull(bytes);
        var suffix = extension.TrimStart('.').ToLowerInvariant();
        if (suffix is "" or "nvasset" || !suffix.All(char.IsAsciiLetterOrDigit))
        {
            throw Invalid();
        }
        Add(new(key, name ?? key, false, null, "." + suffix, bytes.ToArray()));
    }

    public void SetMainObject(string key)
    {
        if (main is not null || !outputs.ContainsKey(key))
        {
            throw Invalid();
        }
        main = key;
    }

    public void ReportProgress(double fraction, string message = "")
    {
        if (!double.IsFinite(fraction) || fraction is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(fraction));
        }
        Debug.Current.Value?.Write("Progress", message, new StackTrace(true), fraction);
    }

    public void LogImportWarning(string message) => Debug.LogWarning(message);

    public void LogImportError(string message)
    {
        error = message;
        Debug.LogError(message);
    }

    private void Add(ImportedObject output)
    {
        if (string.IsNullOrWhiteSpace(output.Name) || string.IsNullOrWhiteSpace(output.Key) ||
            output.Key.Any(char.IsControl) || !outputs.TryAdd(output.Key, output))
        {
            throw Invalid();
        }
    }

    internal AssetImportResult Finish(bool preprocess)
    {
        if (error is not null)
        {
            throw new InvalidDataException(error);
        }
        if (main is null && !preprocess)
        {
            throw Invalid();
        }
        return new([.. outputs.Values.Select(output => output with { IsMain = output.Key == main })], [.. dependencies.Order()]);
    }

    private static InvalidDataException Invalid() => new(LanguageCatalog.Get("ScriptExtension.InvalidOutput"));
}
