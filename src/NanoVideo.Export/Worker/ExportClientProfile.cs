using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NanoVideo.Export.Worker;

internal sealed class ExportClientProfile(ExportProfile profile, ExportPreparation preparation)
{
    private readonly long started = Stopwatch.GetTimestamp();
    internal long CopyStarted { get; set; }
    internal long FontsCopied { get; set; }
    internal long Launch { get; set; }
    internal long Sent { get; set; }
    internal long Exited { get; set; }
    internal long Committing { get; set; }

    internal void Save(Guid jobId, JsonObject sample)
    {
        static double Ms(long first, long last) => Stopwatch.GetElapsedTime(first, last).TotalMilliseconds;
        var finished = Stopwatch.GetTimestamp();
        try
        {
            // Stopwatch uses the same monotonic source in both processes on the same host.
            var beginning = preparation.Started == 0 ? started : preparation.Started;
            if (sample["workerStarted"] is not JsonValue clock || !clock.TryGetValue<long>(out var workerStarted) ||
                sample["workerMs"] is not JsonValue elapsed || !elapsed.TryGetValue<double>(out var workerElapsed))
            {
                return;
            }
            var beforeWorker = Ms(beginning, workerStarted);
            sample.Remove("workerStarted");
            sample["jobId"] = jobId;
            if (preparation.Started != 0)
            {
                sample["freezeMs"] = Ms(beginning, preparation.Frozen);
                sample["freeze"] = JsonSerializer.SerializeToNode(preparation.Freeze);
                sample["queueMs"] = Ms(preparation.Frozen, preparation.Dequeued);
                sample["frozenInputCheckMs"] = Ms(preparation.Dequeued, started);
                sample["freezeScriptCacheHit"] = preparation.ScriptCacheHit;
            }
            sample["fontCopyHashMs"] = Ms(CopyStarted, FontsCopied);
            sample["serializeAndValidateMs"] = Ms(FontsCopied, Launch);
            sample["processStartMs"] = Ms(Launch, workerStarted);
            sample["processStartAndSendMs"] = Ms(Launch, Sent);
            sample["beforeWorkerMs"] = beforeWorker;
            sample["firstFrameSubmittedMs"] = beforeWorker + sample["workerFirstFrameSubmittedMs"]?.GetValue<double>();
            sample["firstPacketMs"] = beforeWorker + sample["workerFirstPacketMs"]?.GetValue<double>();
            sample["workerTeardownMs"] = Ms(workerStarted, Exited) - workerElapsed;
            sample["commitMs"] = Ms(Committing, finished);
            sample["totalMs"] = Ms(beginning, finished);
            profile.Save(jobId, sample);
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or JsonException)
        {
            // Optional telemetry cannot make a successful commit fail.
        }
    }
}
