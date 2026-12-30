using System.Text;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Pipeline;
using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    private void RegisterAssetTools()
    {
        const string TARGET = """{"assetId":{"type":"string"},"path":{"type":"string"}}""";
        const string IDENTIFY = " Supply exactly one assetId or project-relative Assets/ path.";
        const string SEARCH = """
            {
              "folderId":{"type":"string"},"folder":{"type":"string"},"recursive":{"type":"boolean","default":false},
              "kind":{"type":"string"},"missing":{"type":"boolean"},"query":{"type":"string"}
            }
            """;
        Register("list_assets", McpAccess.Read, "Page through assets. Combine folderId or folder, kind, missing and " +
            "query (name, t:, ext:, path:, guid:, ref:, exclusions).", PageSchema(SEARCH), QueryAssetsAsync);
        Register("list_asset_folders", McpAccess.Read, "List project folders with optional parent folderId or folder and query.",
            PageSchema(SEARCH), QueryAssetsAsync);
        Register("list_unused_assets", McpAccess.Read, "Find assets with no recorded references. Dynamic loads can still use them.",
            PageSchema(SEARCH), QueryAssetsAsync);
        Register("get_asset", McpAccess.Read, "Look up asset metadata in the working copy." + IDENTIFY,
            Schema(TARGET), QueryAssetsAsync);
        Register("get_media_info", McpAccess.Read, "Probe the registered media without reading raw audio or video bytes." + IDENTIFY,
            Schema(TARGET), QueryAssetsAsync);
        Register("list_dependencies", McpAccess.Read, "List direct or recursive dependencies, including missing IDs." + IDENTIFY,
            PageSchema("""{"assetId":{"type":"string"},"path":{"type":"string"},"recursive":{"type":"boolean","default":true}}"""),
            QueryAssetsAsync);
        Register("read_asset", McpAccess.Read, "Read project text, JSON or a base64 byte range. Continue with nextOffset and version." + IDENTIFY,
            Schema("""
                {"assetId":{"type":"string"},"path":{"type":"string"},"format":{"enum":["text","json","base64"]},
                 "offset":{"type":"integer","minimum":0},"count":{"type":"integer","minimum":1,"maximum":65536},
                 "version":{"type":"string"}}
                """), QueryAssetsAsync);
        Register("get_asset_selection", McpAccess.Read, "Read the project panel selection without changing it.",
            Schema("{}"), NavigateAssetsAsync);
        Register("ping_asset", McpAccess.Lifecycle, "Reveal and briefly highlight an asset without inspecting it." + IDENTIFY,
            Schema(TARGET), NavigateAssetsAsync);
        Register("select_assets", McpAccess.Lifecycle, "Select assets in order and inspect the selection. An empty array clears it.",
            Schema("""{"assetIds":{"type":"array","items":{"type":"string"},"uniqueItems":true}}""", "assetIds"), NavigateAssetsAsync);
        Register("open_asset", McpAccess.Lifecycle, "Open an asset in the workbench. Scripts may specify a 1-based line." + IDENTIFY,
            Schema("""{"assetId":{"type":"string"},"path":{"type":"string"},"line":{"type":"integer","minimum":1}}"""),
            NavigateAssetsAsync);
    }

    private static async Task<object> NavigateAssetsAsync(McpCall call)
    {
        var studio = call.Studio;
        object Selection() => new { assetIds = studio.SelectedAssetIds, studio.ActiveAssetId, studio.ActiveFolderId };
        if (call.Name == "get_asset_selection")
        {
            return Selection();
        }
        if (call.Name == "select_assets")
        {
            if (!call.Args.TryGetProperty("assetIds", out var array) || array.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("assetIds");
            }
            var ids = array.EnumerateArray().Select(item =>
                item.ValueKind == JsonValueKind.String && item.TryGetGuid(out var id) && id != Guid.Empty
                    ? id : throw Invalid("assetIds")).ToArray();
            call.EnterCommit();
            if (!studio.SelectAssets(ids))
            {
                throw new McpFailure("invalid_reference", "Select distinct assets from this project.");
            }
            return Selection();
        }
        var assetId = OptionalId(call.Args, "assetId") ?? ResolveAsset(call.Args,
            new AssetReader(new(AssetDatabase.DescribeAssets(studio.Document), []))).Id;
        if (call.Args.TryGetProperty("assetId", out _) && call.Args.TryGetProperty("path", out _))
        {
            throw Invalid("assetId/path");
        }
        int? line = null;
        if (call.Args.TryGetProperty("line", out var value))
        {
            line = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0
                ? number : throw Invalid("line");
        }
        call.EnterCommit();
        var success = call.Name == "ping_asset" ? studio.TryPingAsset(assetId) : await studio.OpenAssetAsync(assetId, line);
        if (!success)
        {
            throw new McpFailure("invalid_reference", "The asset is unavailable for this operation.", new { assetId });
        }
        return new { assetId, pinged = call.Name == "ping_asset", opened = call.Name == "open_asset" };
    }

    private static AssetInfo ResolveAsset(JsonElement args, AssetReader reader)
    {
        var path = OptionalText(args, "path");
        var id = OptionalId(args, "assetId");
        if (id.HasValue == (path is not null))
        {
            throw Invalid("assetId/path");
        }
        return (id is { } key ? reader.GetAssetInfo(key) : reader.GetAssetInfo(path!))
            ?? throw new McpFailure("invalid_reference", "No matching asset in this project.", new { assetId = id, path });
    }

    private static async Task<object> QueryAssetsAsync(McpCall call)
    {
        var studio = call.Studio;
        var file = studio.File!;
        var snapshot = file with { Document = TimelineFiles.Capture(studio.Document) };
        var revision = studio.Revision;
        var result = await Task.Run(() =>
        {
            try
            {
                return QueryAssets(call, ScriptAssetsSession.Create(snapshot, call.Token));
            }
            catch (FileNotFoundException error)
            {
                throw new McpFailure("asset_missing", error.Message);
            }
            catch (JsonException error)
            {
                throw new McpFailure("invalid_json", error.Message);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or
                NotSupportedException or DecoderFallbackException)
            {
                throw new McpFailure("asset_unavailable", error.Message);
            }
        }, call.Token);
        call.Check();
        if (!ReferenceEquals(studio.File, file) || studio.Revision != revision)
        {
            throw new McpFailure("revision_conflict", "The working copy changed during the query. Read it again.");
        }
        return result;
    }

    private static object QueryAssets(McpCall call, AssetReader reader)
    {
        var args = call.Args;
        if (call.Name is "list_assets" or "list_asset_folders" or "list_unused_assets")
        {
            var folderId = OptionalId(args, "folderId");
            var folder = OptionalText(args, "folder")?.TrimEnd('/');
            if (folderId is { } parent)
            {
                if (folder is not null || reader.GetAssetInfo(parent) is not { Type: AssetType.Folder } info)
                {
                    throw Invalid("folderId");
                }
                folder = info.Path;
            }
            var recursive = Flag(args, "recursive");
            var kind = OptionalText(args, "kind");
            var missing = args.TryGetProperty("missing", out _) ? Flag(args, "missing") : (bool?)null;
            var folders = call.Name == "list_asset_folders";
            var unused = call.Name == "list_unused_assets" ? reader.FindUnusedAssets().ToHashSet() : null;
            var matches = reader.FindAssets(OptionalText(args, "query") ?? "").Select(id => reader.GetAssetInfo(id)!)
                .Where(asset => folders == (asset.Type == AssetType.Folder) && unused?.Contains(asset.Id) != false &&
                    (folder is null || string.Equals(asset.Folder, folder, StringComparison.OrdinalIgnoreCase) ||
                        recursive && asset.Folder.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)) &&
                    (kind is null || kind.Equals(asset.Type.ToString(), StringComparison.OrdinalIgnoreCase)) &&
                    (missing is null || missing == asset.Missing));
            return call.Page(matches.Select(McpAssetSummary.From), folders ? "folders" : "assets");
        }
        var item = ResolveAsset(args, reader);
        return call.Name switch
        {
            "get_asset" => new { asset = McpAssetSummary.From(item), subclips = reader.GetSubclips(item.Id) },
            "get_media_info" => new { assetId = item.Id, media = reader.GetMediaInfo(item.Id) },
            "list_dependencies" => call.Page(reader.GetDependencies(item.Id, Flag(args, "recursive", true))
                .Select(id => new { assetId = id, missing = reader.GetAssetInfo(id) is not { Missing: false },
                    asset = reader.GetAssetInfo(id) is { } entry ? McpAssetSummary.From(entry) : null }), "dependencies"),
            "read_asset" => ReadAsset(args, item, reader),
            _ => throw Invalid("tool")
        };
    }

    private static object ReadAsset(JsonElement args, AssetInfo asset, AssetReader reader)
    {
        var assetId = asset.Id;
        if (asset.Linked || asset.Type is AssetType.Audio or AssetType.Video or AssetType.Folder)
        {
            throw new McpFailure("asset_unavailable", "Raw contents are unavailable. Use get_asset or get_media_info.", new { assetId });
        }
        var format = OptionalText(args, "format") ?? "text";
        if (format is not ("text" or "json" or "base64") ||
            format != "base64" && (args.TryGetProperty("offset", out _) || args.TryGetProperty("count", out _)))
        {
            throw Invalid("format");
        }
        var offset = 0L;
        var count = 65536;
        if (args.TryGetProperty("offset", out var start) &&
            (start.ValueKind != JsonValueKind.Number || !start.TryGetInt64(out offset) || offset < 0))
        {
            throw Invalid("offset");
        }
        if (args.TryGetProperty("count", out var size) &&
            (size.ValueKind != JsonValueKind.Number || !size.TryGetInt32(out count) || count is < 1 or > 65536))
        {
            throw Invalid("count");
        }
        var expected = OptionalText(args, "version");
        if (offset != 0 && expected is null)
        {
            throw Invalid("version");
        }
        var length = reader.GetFileSize(assetId);
        if (offset > length)
        {
            throw Invalid("offset");
        }
        var version = reader.Read(new(assetId, AssetReadKind.Hash)).Hash!;
        if (expected is not null && expected != version)
        {
            throw new McpFailure("asset_version_conflict", "Asset content changed. Start over at offset 0.");
        }
        if (format == "base64")
        {
            var data = reader.ReadBytes(assetId, offset, count);
            var end = offset + data.Length;
            return new { assetId, version, length, offset, data, nextOffset = end < length ? end : (long?)null };
        }
        var text = reader.ReadAllText(assetId);
        return format == "json"
            ? new { assetId, version, length, json = JsonSerializer.Deserialize<JsonElement>(text) }
            : new { assetId, version, length, text };
    }
}
