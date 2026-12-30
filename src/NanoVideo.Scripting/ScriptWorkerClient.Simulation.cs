using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed partial class ScriptWorkerClient
{
    // 只控制单条 IPC 消息的调度粒度。长距离跳转继续分批重放，取消时仅保留已完成的批次。
    private const int STEPS_PER_BATCH = 64;

    private async Task<ScriptResult> SimulateAsync(ScriptRequest message, FrameRate rate, ComponentSimulation? simulation,
        SimulationHistory cache, TimeSpan timeout, CancellationToken token, Action<ScriptLog>? onLog)
    {
        var frame = message.Frame;
        var inputs = message.Component!;
        var start = simulation?.StartSeconds ?? 0;
        var count = (frame.SourceSeconds - start) * rate.Numerator / rate.Denominator;
        if (!double.IsFinite(count) || count < 0 || count >= long.MaxValue)
        {
            return ScriptResult.Failure("VM2017", LanguageCatalog.Get("ScriptSimulationState"));
        }
        // 直接调用时输入视为常量。工程管线提供不可变时间线的版本，曲线每步独立采样。
        var inputVersion = simulation is null
            ? Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                inputs, frame.CanvasWidth, frame.CanvasHeight
            })))
            : simulation.Revision.ToString("N");
        var key = new SimulationKey(message.Artifact!.Build.Key, message.ScriptId!.Value,
            inputs.InstanceId, inputs.ObjectId, inputs.InstancePath, inputVersion, rate, start);
        var target = checked((long)Math.Floor(Math.BitIncrement(count)));
        var previous = cache.Find(key, target);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var first = previous?.Step + 1 ?? 0;
            var length = (int)Math.Min(target - first + 1, STEPS_PER_BATCH);
            var steps = new SimulationStep[length];
            for (var index = 0; index < steps.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var step = first + index;
                var time = start + step * (double)rate.Denominator / rate.Numerator;
                var sample = simulation?.SampleAt(time);
                var data = sample.HasValue ? SnapshotComponent(sample.Value.Inputs) : inputs;
                if (!key.Matches(data))
                {
                    return ScriptResult.Failure("VM2017", LanguageCatalog.Get("ScriptSimulationState"));
                }
                var at = sample?.Frame ?? frame with
                {
                    AnimationSeconds = time, MediaSeconds = time, LocalSeconds = time,
                    ClipSeconds = time, ClipSourceSeconds = time
                };
                steps[index] = new(at with { FrameIndex = step, FrameRate = rate }, data);
            }
            var end = first + length - 1;
            var batch = new SimulationBatch(key, previous, steps, end == target);
            var result = await SendAsync(message with { Simulation = batch }, timeout, token, onLog).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!result.Success)
            {
                return result;
            }
            if (result.Simulation is not { State: not null } next || next.Step != end || next.Key != key)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ScriptSimulationState"));
            }
            cache.Remember(next);
            if (batch.Present)
            {
                return result with { Simulation = null };
            }
            previous = next;
        }
    }
}
