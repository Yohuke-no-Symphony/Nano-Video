using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

// Standard input carries the next evaluation and replies to on-demand reads. Only the active script invocation may enter the request loop.
internal sealed class WorkerAssets(TextReader input, TextWriter output)
{
    private readonly Lock gate = new();
    private readonly AsyncLocal<object?> caller = new();
    private object? active;
    private long revision;
    private long sequence;
    private readonly Dictionary<(Guid Id, AssetReadKind Kind), AssetReadResult> metadata = [];
    private AssetReader reader = AssetReader.Empty;
    private EditorSnapshot? windowSnapshot;

    public ScriptResult Execute(ScriptRequest request, CompiledProject? project, CompiledScript? current)
    {
        if (request.Window is not null)
        {
            windowSnapshot = request.Editor ?? windowSnapshot ?? throw new InvalidDataException(nameof(EditorSnapshot));
            request = request with { Editor = windowSnapshot };
        }
        if (request.AssetRevision is not { } version)
        {
            return Run(request);
        }
        if (request.Directory is { } directory)
        {
            revision = version;
            metadata.Clear();
            reader = new(directory, read => Read(version, read));
        }
        if (revision != version)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
        }
        List<EditorAction>? actions = null;
        var invocation = new object();
        active = caller.Value = invocation;
        try
        {
            var frame = request.Frame with { AssetDatabase = reader, Ping = Ping };
            var editor = request.Editor is { } original
                ? original with { AssetDatabase = reader, Editor = new(Enqueue) } : null;
            var result = Run(request with { Frame = frame, Editor = editor });
            lock (gate)
            {
                if (result.Success && actions is not null)
                {
                    if (actions.Any(action => !action.ValidFor(reader, result.Changes)))
                    {
                        throw new InvalidDataException(LanguageCatalog.Get("AssetNotFound"));
                    }
                    return result with { EditorActions = [.. actions] };
                }
                return result;
            }
        }
        finally
        {
            lock (gate)
            {
                active = caller.Value = null;
            }
        }

        ScriptResult Run(ScriptRequest message) =>
            message.ScriptId is { } id ? project!.Execute(id, message) : current!.Execute(message);

        void Ping(Guid id)
        {
            // Ping is outside the rendering dependencies. A trimmed offline snapshot may omit this object.
            if (reader.GetAssetInfo(id) is not null)
            {
                Enqueue(new(EditorActionKind.Ping, id));
            }
        }

        void Enqueue(EditorAction action)
        {
            lock (gate)
            {
                if (active != invocation || caller.Value != invocation)
                {
                    throw new InvalidOperationException(nameof(EditorCommands));
                }
                (actions ??= []).Add(action);
            }
        }
    }

    private AssetReadResult Read(long version, AssetReadRequest request)
    {
        lock (gate)
        {
            if (active is null || caller.Value != active || version != revision)
            {
                throw new InvalidOperationException(nameof(AssetReader));
            }
            var cache = request.Kind is AssetReadKind.MediaInfo or AssetReadKind.Hash or AssetReadKind.Length;
            var key = (request.Id, request.Kind);
            if (cache && metadata.TryGetValue(key, out var existing))
            {
                return existing;
            }
            var read = new ScriptAssetRead(revision, ++sequence, request);
            output.WriteLine(JsonSerializer.Serialize(new ScriptResponse { AssetRead = read }));
            var line = input.ReadLine() ?? throw new EndOfStreamException();
            var reply = JsonSerializer.Deserialize<ScriptAssetReply>(line);
            if (reply is null || reply.Revision != revision || reply.Sequence != sequence)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
            var result = reply.Result ?? throw new IOException(reply.Error);
            if (cache)
            {
                metadata.Add(key, result);
            }
            return result;
        }
    }
}
