# Script API and C# worker

English · [简体中文](scripting.zh-CN.md)

For script creation, graph integration and Rider editing see the [workbench and IDE tutorial](script-projects.md). This page covers ports, per-frame data, drawing and workers. See the [asset database API](asset-database.md) for asset queries, reads, navigation and file edits.

For project sources, `NanoVideo.Scripting --compile-worker` performs Roslyn analysis and builds a host-generated MSBuild target with the .NET 10 SDK. Development builds use the selected local SDK. Packages include a private SDK for offline compilation. The target references the runtime, `NanoVideo.Core`, `NanoVideo.Builtins`, `NanoVideo.Scripting` and the declared assembly dependencies. It skips package restore, project-supplied MSBuild files and automatic response files. The editor creates Roslyn semantic models on demand. Legacy single-node snippets still use the direct Roslyn API.

## Invocation

Each `ScriptWorkerClient` starts the adjacent `NanoVideo.Scripting --script-worker` on first execution. Windows adds `.exe`. One client serializes requests. A project script version shares assembly generation and loading while nodes get independent instances per frame. Dispose of the client asynchronously to stop the worker.

```csharp
await using var worker = new ScriptWorkerClient();
var frame = new FrameContext(30, new FrameRate(60));
var result = await worker.ExecuteAsync(
    "return frame.TimeSeconds + energy;",
    frame, 1.25, TimeSpan.FromSeconds(10), cancellationToken);
```

This method-body invocation returns `Value = 1.75`. Code is a C# method body. `frame` supplies project frame number and time. `energy` is a finite caller-supplied value defaulting to zero. Return a finite number, a `DrawCommand` or a sequence of commands. Drawing uses project canvas coordinates and straight ARGB colors.

For a full project, check all scripts with `ProjectScripts.CompileProject(document.Scripts, document.Resources, readLibrary, runtimeOnly: true, token: cancellationToken, projectDirectory: file.CacheProjectDirectory)` and verify `Success` before registering the result with `worker.SetProject(build)`. Select nodes with named argument `scriptId: asset.Id` in `ExecuteAsync`. Recompile and update the worker's project version after any file change. The workbench generates assemblies and debug symbols. Only authorized workers load and execute user code.

The `readLibrary` callback reads a declared managed DLL from the same validated asset snapshot as the sources. Supply `null` when no assembly declares binary references. For editor registrations set `runtimeOnly` to `false`. The project stores each DLL, portable PDB, diagnostics and registration metadata in `Caches/ScriptAssemblies/<key>/`. A local user key authenticates the build before reuse. A missing or invalid signature triggers recompilation. Standalone builds without a project directory use the user cache. A valid hit skips parsing and compilation. Input changes invalidate downstream consumers, while unrelated assemblies can build concurrently. The execution worker loads a version's images together into a collectible context after authorization. A worker process is not a security sandbox.

A project can cache several builds of one assembly. Recompiling with a different input key leaves earlier builds available for reuse. After a script is deleted, a successful full asset scan can remove locally verified builds containing its GUID. There is no age or count limit. To reclaim all compiled versions, close the project and remove only `Caches/ScriptAssemblies/`. The next build recompiles from source.

`DebugSymbolsFor(scriptId)` locates the owning assembly's PDB. Trusted preview keeps the last successful source set, assembly definitions and checksummed managed libraries in the user cache. Render snapshots contain only runtime assemblies' inputs. A clean build starts additional processes. A warm build reuses matching DLLs without launching MSBuild.

## Component preparation and disposal

Ordinary live components need only `Evaluate(FrameContext frame, ComponentInputs inputs)`. For each frame the worker creates an evaluation object, fills instance parameters and references and reads outputs. Backward scrubbing, skipping frames and parallel export may alter call order. Compute results from the current frame.

For expensive lookup tables or read-only resources, also implement [IComponentPreparation](../src/NanoVideo.Core/Scripting/IComponentPreparation.cs). Before first evaluation, the worker calls `Prepare(ComponentPreparationContext context)` on a separate object. Return an `IDisposable`. In `Evaluate` cast `inputs.Resources` back to your type to read it. Ordinary fields on the preparation object never transfer to the evaluation object.

Resources are isolated by compiled version, script, host, component instance and precomposition instance path. Sampling again after pause can reuse resources. Preview and offline export prepare separately. Treat resources as read-only and avoid storing previous frame results. Switching versions and normal shutdown dispose of old resources. A forced timeout or crash cannot guarantee `Dispose`. Resources are prepared again on next startup.

## Runtime logs

Call `NanoVideo.Scripting.Debug.Log(message)`, `LogWarning(message)` or `LogError(message)` in `Evaluate`. Console → Runtime Logs displays messages with level filters and source details. Custom callers can receive `ScriptLog` through `ExecuteAsync`'s `onLog` argument.

Select a host clip or track and expand Current Frame Debug in Inspector for frame number, inputs, outputs, compiled version and worker PID. This reads existing results without executing scripts. Click diagnostics for file, line and column. Attach a debugger by PID and click `Project.pdb` to copy that version's symbol file path. Recheck PID and version after worker restart.

## Errors and recovery

- Check `ScriptResult.Success` first. Roslyn diagnostics include ID, message and one-based original source line and column. Warnings allow execution.
- Runtime exceptions, invalid return values and unavailable processes map to `VM1000`, `VM1001` and `VM1002` respectively, with zero line and column. After exit the next call restarts the worker.
- Timeouts begin once execution is granted and include startup, compilation and execution. Timeout throws `TimeoutException` and cancellation throws `OperationCanceledException`. Interrupting active work stops the worker. Cancelling queued work leaves the current frame intact.

**Execute trusted code only.** The worker isolates exceptions, timeouts and unexpected exits and has current user system privileges. Callers should control execution when opening external projects. The compilation reference list cannot restrict file, network or process access.

## Verification

Run `dotnet test Tests/NanoVideo.Scripting.Tests -c Release` from the repository root. Tests cover separate processes, frame rates and energy inputs, drawing, error locations, unexpected exits, cancellation, timeouts and recovery.

For a self-contained package, start the worker in the actual desktop release directory, write one UTF-8 JSON line to standard input and close input. Expect `Value = 1.75` and `Success = true`.

```json
{"Source":"return frame.TimeSeconds + energy;","Frame":{"FrameIndex":30,"FrameRate":{"Numerator":60,"Denominator":1}},"Energy":1.25}
```

## Edit in the workbench

Double-clicking a script in Project opens the external IDE by default. Right-click and choose Open With → Built-in Editor to stay in the workbench. Select a C# compute, C# drawing or HLSL node and use Code → Edit Selected Node. Click bottom diagnostics to navigate to errors. Type a period or press Ctrl/⌘+Space for completion and Enter to accept. See [Shaders](hlsl.md) for HLSL entries, parameters, sampling and backends.

The workbench C# editor edits complete source files. This class outputs both a number and a layer.

```csharp
using NanoVideo.Core.Frames;
using NanoVideo.Scripting;

namespace MyShow;

[NodeMenu("舞台/电平条")]
public sealed class LevelMeter
{
    [Input("level", "强度", 0.5)]
    [Range(0, 1)]
    public double Level { get; set; }

    [Output("value", "结果")]
    public double Value { get; set; }

    [Output("layer", "图层")]
    public DrawCommand[] Layer { get; set; } = [];

    public void Evaluate(FrameContext frame)
    {
        Value = Level * Level;
        Layer = [new DrawCommand(20, 20, (float)(600 * Value), 30, 0xFF73D8C1)];
    }
}
```

- The first `Input` or `Output` argument is a port ID unique within the script, the second a display name. Preserve the ID when renaming labels or C# members. Input properties require public `get` and `set`. Declare at least one output of type `double`, `Vector2`, `Vector3` or `DrawCommand[]`.
- Numeric inputs use `double` with optional defaults and `Range`. Series inputs use `float[]` for spectrum or waveform data. An unconnected series is empty. Check `Length` before indexing. Series reject numeric defaults and `Range`.
- The port panel can add numeric and vector inputs and outputs, series inputs and layer outputs. Use Write to Code to update declarations. Edit inherited properties in the declaring base class file.
- The editor saves and compiles automatically. Ctrl/⌘+Enter checks immediately. Bottom diagnostics show file, line and column. Current-file errors have red squiggles and end-of-line notes. Compilation failures preserve previous ports and connections. Fixes update all references.
- `ScriptWorkerClient.ExecuteAsync` takes numeric dictionaries in `inputs` and `IReadOnlyDictionary<string, float[]>` in `series`. Pass 2D and 3D vectors through `vectors` and `vectors3` and read `ScriptResult.Vectors` and `ScriptResult.Vectors3`. All dictionaries use port IDs. Omitted numbers use declared defaults. Out-of-range values return `VM1004`. Read results by ID from `ScriptResult.Outputs` and `ScriptResult.Layers`.

### Add a position offset

Use `NanoVideo.Core.Projects.Vector2`. Input defaults specify X then Y, zero when omitted. `Range` checks each component. Vectors support addition, subtraction, componentwise multiplication and division and scalar scaling. For three channels use `NanoVideo.Core.Projects.Vector3`, for example `[Input("point", "位置和半径", 80, 45, 12)] public Vector3 Point { get; set; }`. Connect `Vector3` to an HLSL `float3` input to use all channels.

```csharp
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

public sealed class MovePoint
{
    [Input("position", "位置")]
    public Vector2 Position { get; set; }

    [Input("offset", "偏移", 12, 4)]
    public Vector2 Offset { get; set; }

    [Output("result", "结果")]
    public Vector2 Result { get; set; }

    public void Evaluate(FrameContext frame)
    {
        Result = Position + Offset;
    }
}
```

Connect the blackboard position to `position`. Wire `result` to layer transform position or `offset` in this HLSL. Coordinates use canvas pixels. Subtracting the offset from sample coordinates moves content right and down.

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
float2 resolution;
float2 offset;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    return inputLayer.Sample(linearSampler, (position.xy - offset) / resolution);
}
```

## FrameContext, playback clock and canvas

Audible preview follows audio position and silent preview uses a monotonic clock. Export advances frame by frame at a rational rate. Both pass range-relative frame numbers to `VideoRange.Map`. Scripts reproduce a frame from its `FrameContext` without accumulating time from the start on seeks.

| Field | Meaning |
| --- | --- |
| `frame.TimeSeconds`, `frame.FrameIndex` | Animation time and frame number. Source excerpt preserves original time and standalone short starts at zero |
| `frame.TimelineSeconds`, `frame.TimelineProgress` | Seconds from range start and progress within it |
| `frame.SourceSeconds`, `frame.SourceProgress` | Absolute timeline position including the in point and normalized progress |
| `frame.ClipSeconds` | Seconds since visual clip start. Generator and processing graphs can restart animation on each occurrence |
| `frame.ClipSourceSeconds` | Source in point plus `ClipSeconds × Speed`. Groups and transitions lack a single source, leaving both clip times at defaults |
| `frame.Chapter` | Chapter at full timeline position with `Index`, `Title`, `ElapsedSeconds`, `DurationSeconds` and `Progress`. First index 0, inactive −1 |
| `frame.Anchor.X`, `frame.Anchor.Y` | Normalized focus of the instance's focus source visual track or clip. Defaults to (0.5, 0.5) when unbound or inactive |
| `frame.CanvasWidth`, `frame.CanvasHeight` | Current timeline canvas size in pixels |

Two seconds into a range starting at 20 seconds, `TimelineSeconds` is 2 and `SourceSeconds` is 22. `TimeSeconds` is 2 for a standalone short and 22 for a source excerpt. If a chapter starting at 15 is still active, `Chapter.ElapsedSeconds` is 7 in both modes. For stem alignment, bind audio or MIDI inputs to tracks and let the pipeline apply clip trimming and speed.

Chapters run from their marker to the next chapter or full timeline end. Use the Markers and Ranges node for points and intervals and connect Active or Progress to numeric script inputs. Focus includes fill cropping and base transforms through clip and track hierarchy. A whole-track source uses A in the first transition half and B in the second. Read `Vector2 focus = frame.Anchor;` and multiply `focus * new Vector2(frame.CanvasWidth, frame.CanvasHeight)` for pixels. Older scripts can still read `frame.Anchor.X` and `frame.Anchor.Y` separately.

Canvas origin is upper left, positive right and down. For glow set `DrawCommand.Gradient` to a `RadialGradient`. The center is position 0 and the edges along either half-axis are 1. Color and position arrays must have equal lengths of at least two. Positions increase strictly within 0–1. Drawing width and height must be positive. `Additive = true` adds light spots on the current canvas. Default blending uses ordinary alpha. See [Spectrum glow](script-projects.md) and [2D drawing](drawing.md).

## Read the current timeline instance

`frame.Blackboard` is a read-only snapshot of the current instance after its parent inputs have been evaluated. It contains the current timeline's private and public entries. A child sees only values passed into its own inputs. Typed methods such as `TryGetNumber`, `TryGetColor`, `TryGetVector2` and `TryGetString` accept a name or a GUID. A missing entry or a type mismatch returns false. Read again on each frame for animated values. Use [editor tools](inspector-api.md) for reviewed changes to project data.

## Repeatable evaluation and lighting

`frame.RandomValue(seed, stream)` returns the same sample for the same frame number and two integer arguments, useful for independent particles or per-frame flicker. Roslyn warns with `VM2004` for common uses of the system clock, unseeded `Random` and mutable static fields. This warning cannot prove repeatability of arbitrary code across execution orders.

The HLSL node's input layer maps to `Texture2D<float4> inputLayer`. Transition graphs can also connect picture B and transition progress to `inputLayerB` and `progress`. See [Two-input transitions and parameters](rendering.md). This filter adjusts color band intensity from the first frequency band and energy. `motion` controls speed.

```hlsl
Texture2D<float4> inputLayer;
Texture2D<float4> spectrum;
SamplerState linearSampler;
float4 tint;
float time;
float energy;
float motion;
float2 resolution;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    float2 uv = position.xy / resolution;
    float y = 0.5 + 0.3 * sin(time * motion);
    float bass = spectrum.Load(int3(0, 0, 0)).r;
    float amount = saturate((bass + energy) * exp(-30.0 * abs(uv.y - y)));
    return lerp(inputLayer.Sample(linearSampler, uv), float4(tint.rgb, 1.0), amount);
}
```
