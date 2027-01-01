using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Core.Assets;

/// <summary>Looks up and reads resources only from the owning project snapshot. The logical catalog stays resident and the host supplies content on demand.</summary>
public sealed class AssetReader
{
    internal const int BLOCK_BYTES = 64 * 1024;
    private static readonly JsonSerializerOptions json = new()
    {
        DefaultBufferSize = BLOCK_BYTES, Converters = { new JsonStringEnumConverter() }
    };
    private readonly AssetDirectory directory;
    private readonly Dictionary<Guid, AssetInfo> byId;
    private readonly Dictionary<string, AssetInfo> byPath;
    private readonly ILookup<Guid, Guid> references;
    private readonly Func<AssetReadRequest, AssetReadResult>? read;

    public AssetReader(AssetDirectory directory, Func<AssetReadRequest, AssetReadResult>? read = null)
    {
        this.directory = Copy(directory);
        this.read = read;
        byId = this.directory.Assets.ToDictionary(item => item.Id);
        byPath = this.directory.Assets.Where(item => item.ParentAssetId is null && item.Path is { Length: > 0 })
            .ToDictionary(item => item.Path!.Normalize(), StringComparer.OrdinalIgnoreCase);
        references = this.directory.Dependencies.SelectMany(pair => pair.Value.Select(id => (id, pair.Key)))
            .ToLookup(edge => edge.id, edge => edge.Key);
    }

    public static AssetReader Empty { get; } = new(AssetDirectory.Empty);
    public SettingsValues Settings => directory.Settings;
    public AssetDirectory Directory => Copy(directory);

    private static AssetDirectory Copy(AssetDirectory input) => new([.. input.Assets],
        input.Dependencies.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()))
    {
        Settings = input.Settings, Usages = [.. input.Usages], Subclips = [.. input.Subclips]
    };

    public AssetInfo? GetAssetInfo(Guid id) => byId.GetValueOrDefault(id);

    public AssetInfo? GetAssetInfo(string path)
    {
        var item = byPath.GetValueOrDefault(path.TrimEnd('/').Normalize());
        return path.EndsWith('/') && item?.Type != AssetType.Folder ? null : item;
    }

    public AssetInfo[] GetSubAssets(Guid parentId) =>
        directory.Assets.Where(item => item.ParentAssetId == parentId).ToArray();

    public AssetInfo? GetMainAssetAtPath(string path)
    {
        var owner = GetAssetInfo(path);
        return owner is null ? null : GetSubAssets(owner.Id).FirstOrDefault(item => item.IsMainOutput) ?? owner;
    }

    public AssetInfo[] LoadAllAssetsAtPath(string path) =>
        GetAssetInfo(path) is { } owner ? [owner, .. GetSubAssets(owner.Id)] : [];

    public Guid AssetPathToGUID(string path) => GetAssetInfo(path)?.Id ?? Guid.Empty;

    public string? GUIDToAssetPath(Guid id) => GetAssetInfo(id) is { ParentAssetId: { } parent }
        ? GetAssetInfo(parent)?.Path : GetAssetInfo(id)?.Path;

    public string? GetAssetPath(Guid id) => GUIDToAssetPath(id);

    public string? GetAssetPath<T>(AssetRef<T> reference) where T : class => GetAssetPath(reference.Id);

    public bool AssetPathExists(string path) => GetAssetInfo(path) is { Missing: false };

    public AssetType? GetMainAssetTypeAtPath(string path) => GetMainAssetAtPath(path)?.Type;

    public bool IsValidFolder(string path) => GetAssetInfo(path) is { Type: AssetType.Folder, Missing: false };

    public string[] GetAllAssetPaths() => [.. directory.Assets.Select(item => item.Path).OfType<string>()];

    public string[] GetSubFolders(string path) =>
        GetAssetInfo(path) is { Type: AssetType.Folder } parent
            ? [.. directory.Assets.Where(item => item.Type == AssetType.Folder && item.FolderId == parent.Id &&
                item.Id != parent.Id).Select(item => item.Path!)] : [];

    public string GenerateUniqueAssetPath(string path)
    {
        var split = path.LastIndexOf('/');
        if (split < 0 || GetAssetInfo(path[..split]) is not { Type: AssetType.Folder, Path: { } folder } ||
            path[(split + 1)..] is "" or "." or ".." || path.Contains(':') || path.Contains('\\') ||
            path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(LanguageCatalog.Format("ProjectInvalidFileLocation", path), nameof(path));
        }
        var name = path[(split + 1)..];
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        var candidate = $"{folder}/{name}";
        for (var i = 2; GetAssetInfo(candidate) is not null; i++)
        {
            candidate = $"{folder}/{stem} {i}{extension}";
        }
        return candidate;
    }

    public Guid[] FindAssets(string filter = "", string[]? searchInFolders = null) =>
        Search(new(filter), searchInFolders, null);

    public Guid[] FindAssets<T>(string filter = "", string[]? searchInFolders = null) =>
        Search(new(filter), searchInFolders, typeof(T));

    private Guid[] Search(AssetQuery query, string[]? folders, Type? type)
    {
        var roots = folders?.Select(path => path.TrimEnd('/').Normalize()).ToArray();
        var result = new List<Guid>();
        var matchedFolders = new HashSet<Guid>();
        foreach (var item in directory.Assets)
        {
            var inherited = matchedFolders.Contains(item.FolderId);
            if (item.Type == AssetType.Folder && (inherited || query.MatchesName(item)))
            {
                matchedFolders.Add(item.Id);
            }
            if (item is { Type: AssetType.Folder, Path: "Assets" } || type is not null && !Supports(item, type))
            {
                continue;
            }
            if (roots is { Length: > 0 } && !roots.Any(root =>
                item.Folder.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                item.Folder.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            var direct = directory.Dependencies.GetValueOrDefault(item.Id);
            if (query.Matches(item, inherited, target => direct?.Contains(target) == true))
            {
                result.Add(item.Id);
            }
        }
        return [.. result];
    }

    public Guid[] GetDependencies(Guid id, bool recursive = true) => Traverse(id, recursive, false);

    public Guid[] GetReferences(Guid id, bool recursive = false) => Traverse(id, recursive, true);

    public AssetUsage[] GetUsages(Guid id) => [.. directory.Usages.Where(item => item.AssetId == id)];

    public NamedSubclip[] GetSubclips(Guid id) => [.. directory.Subclips.Where(item => item.Selection.AssetId == id)];

    public Guid[] GetMissingDependencies(Guid id) => [.. GetDependencies(id).Where(target => GetAssetInfo(target) is not { Missing: false })];

    public Guid[] FindUnusedAssets()
    {
        var used = directory.Subclips.Select(clip => clip.Selection.AssetId).ToHashSet();
        return [.. directory.Assets.Where(item => item.Type is not (AssetType.Timeline or AssetType.Folder) &&
            !references.Contains(item.Id) && !used.Contains(item.Id)).Select(item => item.Id)];
    }

    private Guid[] Traverse(Guid id, bool recursive, bool reverse)
    {
        var seen = new HashSet<Guid> { id };
        var result = new List<Guid>();
        var current = id;
        var index = 0;
        while (true)
        {
            var edges = reverse ? references[current] : directory.Dependencies.GetValueOrDefault(current, []);
            foreach (var target in edges)
            {
                if (seen.Add(target))
                {
                    result.Add(target);
                }
            }
            if (!recursive || index >= result.Count)
            {
                return [.. result];
            }
            current = result[index++];
        }
    }

    public string GetAssetDependencyHash(Guid id)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var target in GetDependencies(id).Append(id).Order())
        {
            hash.AppendData(target.ToByteArray());
            hash.AppendData(Convert.FromHexString(Read(new(target, AssetReadKind.Hash)).Hash!));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public AssetRef<T> GetReference<T>(Guid id) where T : class =>
        GetAssetInfo(id) is { } item && Supports(item, typeof(T)) ? new(id) : default;

    public AssetRef<T> GetReference<T>(string path) where T : class =>
        LoadAllAssetsAtPath(path).OrderByDescending(item => item.IsMainOutput)
            .FirstOrDefault(item => Supports(item, typeof(T))) is { } item ? new(item.Id) : default;

    public T? LoadAssetAtPath<T>(string path) where T : class => LoadAllAssetsAtPath(path).OrderByDescending(item => item.IsMainOutput)
            .Where(item => Supports(item, typeof(T))).Select(item => LoadAsset<T>(item.Id)).FirstOrDefault();

    public T? LoadAsset<T>(AssetRef<T> reference) where T : class => LoadAsset<T>(reference.Id);

    public T? LoadAsset<T>(Guid id) where T : class
    {
        if (GetAssetInfo(id) is not { Missing: false } item || !Supports(item, typeof(T)))
        {
            return null;
        }
        if (typeof(T) == typeof(TextAsset))
        {
            return new TextAsset(ReadAllText(id)) as T;
        }
        if (typeof(T) == typeof(AssetInfo))
        {
            return item as T;
        }
        if (typeof(T) == typeof(AssetFolder))
        {
            return new AssetFolder(id, item.Path == "Assets" ? null : item.FolderId, item.Name) as T;
        }
        if (typeof(T) == typeof(AssetMediaInfo))
        {
            return GetMediaInfo(id) as T;
        }
        if (typeof(T) == typeof(MaterialAsset) || typeof(T) == typeof(TextStyleAsset))
        {
            return ReadJson<T>(id);
        }
        if (typeof(T) == typeof(DataAssetDocument) || IsDataAsset(typeof(T)) ||
            typeof(T) == typeof(RigAnimation) || typeof(T) == typeof(RigAnimator) || typeof(T) == typeof(RigMask))
        {
            var text = ReadAllText(id);
            DataAssetDocument? document;
            if (item.DataType is RigAnimation.TYPE_ID or RigAnimator.TYPE_ID or RigMask.TYPE_ID)
            {
                document = RigMotionData.Read(text, item.DataType);
                if (!document.Data.TryGetProperty(nameof(RigAnimation.Id), out var key) ||
                    key.ValueKind != JsonValueKind.String || !key.TryGetGuid(out var embedded) || embedded != id)
                {
                    throw new InvalidDataException(LanguageCatalog.Get("AssetRelinkTypeMismatch"));
                }
            }
            else
            {
                document = DataAssetDocument.Parse(text);
            }
            return typeof(T) == typeof(DataAssetDocument) ? document as T : document?.Read<T>();
        }
        using var stream = new AssetReadStream(this, id, AssetReadKind.Typed);
        return JsonSerializer.Deserialize<T>(stream, json);
    }

    public bool TryLoadAsset<T>(Guid id, [NotNullWhen(true)] out T? asset) where T : class
    {
        try
        {
            asset = LoadAsset<T>(id);
            return asset is not null;
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException)
        {
            asset = null;
            return false;
        }
    }

    public static bool Supports(AssetInfo item, Type target)
    {
        if (target == typeof(DataAssetDocument))
        {
            return item.DataType is not null;
        }
        if (target == typeof(RigAnimation) || target == typeof(RigAnimator) || target == typeof(RigMask))
        {
            var type = target == typeof(RigAnimation) ? RigAnimation.TYPE_ID :
                target == typeof(RigMask) ? RigMask.TYPE_ID : RigAnimator.TYPE_ID;
            return item.Type == AssetType.DataAsset && item.DataType == type;
        }
        if (IsDataAsset(target))
        {
            var id = target == typeof(EventScoreAsset) ? EventScoreAsset.TYPE_ID :
                target.GetCustomAttributes(typeof(IDataAssetType), false).OfType<IDataAssetType>().FirstOrDefault()?.Id ?? target.FullName;
            return item.DataType is not (null or RigAnimation.TYPE_ID or RigAnimator.TYPE_ID or RigMask.TYPE_ID) && item.DataType == id;
        }
        return Supports(item.Type, target);
    }

    private static bool IsDataAsset(Type type) => !type.IsAbstract && typeof(DataAsset).IsAssignableFrom(type);

    public static bool Supports(AssetType type, Type target)
    {
        if (target == typeof(AssetInfo))
        {
            return true;
        }
        return type switch
        {
            AssetType.TextAsset => target == typeof(TextAsset) || target == typeof(ProjectResource),
            AssetType.Folder => target == typeof(AssetFolder),
            AssetType.Timeline => target == typeof(TimelineDocument),
            AssetType.Graph => target == typeof(GraphAsset),
            AssetType.Shader or AssetType.Script => target == typeof(ScriptAsset),
            AssetType.Image or AssetType.Audio or AssetType.Video or AssetType.Midi =>
                target == typeof(ProjectAsset) || target == typeof(AssetMediaInfo),
            AssetType.Material => target == typeof(MaterialAsset) || target == typeof(ProjectResource),
            AssetType.DataAsset => target == typeof(ProjectResource) || target == typeof(DataAssetDocument) ||
                target == typeof(RigAnimation) || target == typeof(RigAnimator) || target == typeof(RigMask) || IsDataAsset(target),
            AssetType.TextStyle => target == typeof(TextStyleAsset) || target == typeof(ProjectResource),
            _ => target == typeof(ProjectResource)
        };
    }

    public bool TryLoadAsset<T>(string path, [NotNullWhen(true)] out T? asset) where T : class =>
        TryLoadAsset(GetReference<T>(path).Id, out asset);

    public AssetMediaInfo GetMediaInfo(string path) => GetMediaInfo(GetReference<AssetMediaInfo>(path).Id);

    public AssetMediaInfo GetMediaInfo(Guid id) => Read(new(id, AssetReadKind.MediaInfo)).MediaInfo
        ?? throw new InvalidDataException(LanguageCatalog.Get("AssetRelinkTypeMismatch"));

    public long GetFileSize(string path) => GetFileSize(AssetPathToGUID(path));

    public long GetFileSize(Guid id) => Read(new(id, AssetReadKind.Length)).Length;

    public string ReadAllText(string path) => ReadAllText(AssetPathToGUID(path));

    public string ReadAllText(Guid id)
    {
        using var reader = new StreamReader(OpenRead(id), new UTF8Encoding(false, true), true, BLOCK_BYTES);
        return reader.ReadToEnd();
    }

    public string[] ReadAllLines(string path) => ReadAllLines(AssetPathToGUID(path));

    public string[] ReadAllLines(Guid id)
    {
        using var reader = new StreamReader(OpenRead(id), new UTF8Encoding(false, true), true, BLOCK_BYTES);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }
        return [.. lines];
    }

    public T? ReadJson<T>(string path) => ReadJson<T>(AssetPathToGUID(path));

    public T? ReadJson<T>(Guid id) => JsonSerializer.Deserialize<T>(ReadAllText(id), json);

    public Stream OpenRead(string path) => OpenRead(AssetPathToGUID(path));

    public Stream OpenRead(Guid id) => new AssetReadStream(this, id, AssetReadKind.Bytes);

    public byte[] ReadAllBytes(string path) => ReadAllBytes(AssetPathToGUID(path));

    public byte[] ReadAllBytes(Guid id)
    {
        using var stream = OpenRead(id);
        return ReadBlock(stream, stream.Length);
    }

    public byte[] ReadBytes(string path, long offset, int count) => ReadBytes(AssetPathToGUID(path), offset, count);

    public byte[] ReadBytes(Guid id, long offset, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        using var stream = OpenRead(id);
        stream.Position = offset;
        return ReadBlock(stream, Math.Clamp(stream.Length - offset, 0, count));
    }

    private static byte[] ReadBlock(Stream stream, long length)
    {
        var result = new byte[checked((int)length)];
        stream.ReadExactly(result);
        return result;
    }

    public AssetReadResult Read(AssetReadRequest request)
    {
        if (GetAssetInfo(request.Id) is not { Missing: false, Type: not AssetType.Folder })
        {
            throw new FileNotFoundException(LanguageCatalog.Get("AssetNotFound"), request.Id.ToString());
        }
        ArgumentOutOfRangeException.ThrowIfNegative(request.Offset);
        ArgumentOutOfRangeException.ThrowIfNegative(request.Count);
        if (!Enum.IsDefined(request.Kind) || request.Count > BLOCK_BYTES)
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }
        return read?.Invoke(request) ?? throw new InvalidOperationException(LanguageCatalog.Get("AssetNotFound"));
    }
}
