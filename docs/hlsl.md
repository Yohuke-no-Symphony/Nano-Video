# HLSL shaders and offscreen rendering

English · [简体中文](hlsl.zh-CN.md)

NanoVideo uses standalone `.hlsl` shaders. Start from a filter, transition, vertex and pixel, or compute template, then put shared functions in `.hlsli` files. See [HlslTemplates.cs](../src/NanoVideo.Graph/HlslTemplates.cs) for templates and [Compositing](rendering.md) for built-in frame parameters.

## Write a filter

This pixel shader reads the current layer and varies highlights with audio energy. The upper left target pixel has `position.xy` of `(0.5, 0.5)`. Divide by the pass output dimensions to sample corresponding positions even when input and output sizes differ.

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
float2 resolution;
float energy;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    float2 uv = position.xy / resolution;
    float4 color = inputLayer.Sample(linearSampler, uv);
    float highlight = 0.3 * saturate(energy) * exp(-8.0 * abs(uv.y - 0.66));
    return float4(lerp(color.rgb, color.aaa, highlight), color.a);
}
```

Layer textures and output use premultiplied RGBA. Use `inputLayer.Load(int3(position.xy, 0))` for integer coordinates. Check bounds yourself or use a sampler with addressing if coordinates may fall outside the image.

## Entry points and resources

| Template | Entry and behavior |
| --- | --- |
| Filter | `PSMain` takes `SV_Position` and returns `SV_Target`. Without `VSMain` the built-in vertex shader emits a full-screen triangle and `TEXCOORD0` |
| Transition | `PSMain` reads `inputLayer`, `inputLayerB` and `progress`. See [two-input transitions](rendering.md#two-input-hlsl-transition) |
| Vertex and pixel | Using only `SV_VertexID` without requesting a mesh draws a full-screen triangle. `float2 POSITION` and `float2 TEXCOORD0` give clip coordinates and UVs on a rectangular grid |
| Compute | `CSMain` uses `SV_DispatchThreadID` to write `RWTexture2D<float4> outputLayer`. The runtime reads `[numthreads(x,y,1)]` and rounds group count up. Check boundaries in the shader |
| Shared functions | `INCLUDE` provides a luminance function with header guards. The project expands references before compilation |

`RuntimeEffectPass` defaults to a pixel entry, automatically selecting compute when only `CSMain` exists. A file can declare multiple entries. An explicit material pass `ComputeEntry` takes priority. `VertexEntry` and `PixelEntry` select graphics entries.

The workbench checks each combination of enabled material passes, entries and keywords. Two materials sharing a `.hlsl` file can use different combinations. If one fails to compile, check timelines using that material. Other combinations can continue. Relative `#include` paths resolve from the referring file's directory. Diagnostics try to locate the actual `.hlsli` file, line and column. Recheck texture inputs after include or keyword changes before comparing preview and export.

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
RWTexture2D<float4> outputLayer;
float2 resolution;

[numthreads(8, 8, 1)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= uint2(resolution))) return;
    float2 uv = (id.xy + 0.5) / resolution;
    outputLayer[id.xy] = inputLayer.SampleLevel(linearSampler, uv, 0);
}
```

- Ordinary parameters may be globals or `cbuffer` members, supporting 32-bit `float`, `int`, `uint` and corresponding 2-, 3- and 4-component vectors. Names are case-sensitive. Reflection reads compiled output, excluding resources removed by optimization. Direct calls zero unspecified ordinary custom values on each new frame.
- Textures use `Texture2D<float4>`. Unbound layers and custom textures read as transparent black. Callers must provide the raw texture for `score`. Separate `SamplerState` declarations default to linear filtering and edge clamping. Names or material sampling settings containing `Point` or `Nearest` use nearest-neighbor filtering, `Repeat` or `Wrap` selects repetition and `Mirror` selects mirrored repetition. Matching ignores case.
- Read-only `StructuredBuffer<float>`, `StructuredBuffer<float2>`, `StructuredBuffer<float3>` and `StructuredBuffer<float4>` work in vertex, pixel and compute stages. Pass contiguous `float[]` data in element order through `MaterialAsset.Values`, instance parameters or `RuntimeEffectPass.Draw(values: ...)`. Supply at least one complete element per buffer. The runtime pads to SPIR-V stride. Data providers bind buffers, hidden from the regular parameter panel.
- Compute can also write `RWStructuredBuffer<float>` through `RWStructuredBuffer<float4>` and named `RWTexture2D<float4>` resources. Order writers before readers. `MaterialPass.ElementCount` sets structured buffer length.
- Custom structures, matrices, constant arrays, push constants and external vertex buffers currently lack bindings. Textures are single-sample and single-level. Graphics outputs default to RGBA8. Compute and material intermediate passes use RGBA32F. Compositing onto a regular 8-bit canvas still quantizes results.

Material programs pass intermediate images as floating-point textures. When chaining passes manually, use `new RuntimeEffectPass(source, highPrecision: true)` and draw to an `SKColorType.RgbaF32`, `SKAlphaType.Premul` Skia surface. Compute `outputLayer` clears to transparent black before dispatch. Other named compute resources can persist across frames through history.

### Animate vertices over time

Set `MaterialPass.MeshColumns = 32` and `MeshRows = 18` or pass both to `RuntimeEffectPass`. Vertices are row-major. The upper left has `POSITION` of `(-1, 1)` and `TEXCOORD0` of `(0, 0)`. This shader moves interior vertices and triangle interpolation deforms the texture. For batched draws, read `SV_InstanceID` in the vertex function and pass `instanceCount` when drawing. Construct the pass with `blendInstances: true` to composite instances using premultiplied alpha.

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
float time;

float4 VSMain(float2 p : POSITION, float2 uv : TEXCOORD0, out float2 tex : TEXCOORD0) : SV_Position
{
    tex = uv;
    p.y += 0.12 * sin(8 * p.x + time) * (1 - p.y * p.y);
    return float4(p, 0, 1);
}

float4 PSMain(float2 tex : TEXCOORD0) : SV_Target
{
    return inputLayer.Sample(linearSampler, tex);
}
```

### Compute results and history

Set `ComputeEntry = "CSMain"` and `ElementCount = 257` on the first pass. One-dimensional work uses `[numthreads(x,1,1)]`. The runtime supplies `uint elementCount`. Extra threads in the last group must return early. Each element here increments per frame from an initial read of zero.

```hlsl
StructuredBuffer<float4> previous_points;
RWStructuredBuffer<float4> points;
uint elementCount;

[numthreads(64, 1, 1)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= elementCount) return;
    float value = saturate(previous_points[id.x].r + 0.01);
    points[id.x] = float4(value, 0, 0, 1);
}
```

Declare `StructuredBuffer<float4> points` in a later pass's separate file to read those elements. Similarly, write with `RWTexture2D<float4> trail`, read with `Texture2D<float4> trail` and always access the previous frame with `Texture2D<float4> previous_trail`. The `previous_` prefix is reserved for history. Shader authors must prevent conflicting writes to the same address by multiple threads.

For standalone `MaterialProgram.Draw` use one `ShaderHistory` per instance. Omitting history starts each draw empty. `Advance` updates state alone. `Capture` and `Restore` save and restore checkpoints within one process and device. Dispose of snapshots and history after use. Repeating a frame recalculates from the state preceding it. Before discontinuous jumps restore a checkpoint or `Reset` and replay sequentially. The timeline manages separate history for each precomposition instance. Frozen versions and separate export processes reconstruct from design data. Passes sharing intermediate resources only within a frame can set `TransientStorage = true` to avoid chronological warm-up.

### Editable shader graphs

Handwritten HLSL nodes in visual graphs expose `float3` and `float4` as `Vector3` and `Vector4` ports. Parameter comments supply names and defaults, for example `// @color "Light Color" default=#FF804000`. Wire ports or enter comma-separated values in Inspector. Clear an instance input to restore defaults. Graph inputs, subgraphs and wrapped effects preserve channel width.

`ShaderGraphs.Create` builds vertex output, source sampling and pixel output. `ShaderGraphs.ForStage` lists nodes by stage. `ShaderGraphs.CreateSubgraph` creates reusable computations. Main graphs and subgraphs reference shader subgraphs with `Subgraphs.Instance`. Subgraph inputs and outputs support `Number`, `Vector2`, `Vector3`, `Vector4`, `Texture2D` and `StructuredBuffer`. Pass project graphs as `definitions` to `ShaderGraphs.Compile`.

Stable graph input node IDs address component overrides. Generated HLSL names default to `nv_p_` followed by the node ID as 32 hexadecimal digits. `Settings["Name"]` sets an explicit name. `ShaderGraphProgram.Uniforms` maps parameter names to input IDs. A `ShaderFunction` node points `ScriptId` to project HLSL. `Settings["Function"]` selects a function and `ShaderGraphs.Function` derives ports from its signature. Functions accept float scalars, float vectors of length 2–4 and `Texture2D<float4>` and return a float scalar or vector.

A material may point `ShaderId` at a shader graph, leave `Passes` empty and call `ShaderGraphProgram.Bind` for runtime passes. Components may also attach a graph directly with `EffectRole.ShaderGraph`. Project versions freeze shaders, function files and texture dependencies. Ordinary and shader subgraph execution environments are checked separately.

### Sample a linear buffer using 2D coordinates

Here each row-major element is a three-component color. `columns` sets elements per row. Check bounds before computing the index for a short final row and pixels outside the data.

```hlsl
StructuredBuffer<float3> colors;
uint columns;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    uint count, stride;
    colors.GetDimensions(count, stride);
    uint2 p = uint2(position.xy);
    if (columns == 0 || p.x >= columns) return 0;
    if (p.y > (count - 1) / columns) return 0;
    uint index = p.y * columns + p.x;
    if (index >= count) return 0;
    return float4(colors[index], 1);
}
```

Before pipeline creation, the runtime validates resource types and vertex/pixel interfaces, then checks device limits on texture sizes, descriptors, compute groups and buffer ranges. Reading structured buffers requires `robustBufferAccess`. Shaders must still check indices, image bounds and loop termination.

## Build, select backends and publish

Prepare the native SDK using the [build steps](../README.md). Run these commands at the repository root.

```sh
pwsh -NoProfile -File ./build-native.ps1 -Configuration Release
dotnet restore NanoVideo.sln
dotnet build NanoVideo.sln -c Release --no-restore
```

The [native build](../native/rendering/CMakeLists.txt) downloads and caches SHA256-verified DXC interfaces, SPIRV-Reflect, SPIRV-Headers and Vulkan-Headers under `.dependencies/hlsl/` by default. The standalone CMake entry for verifying clean builds accepts `-DNV_HLSL_HEADERS=...` for another cache. The [NuGet version manifest](../Directory.Packages.props) pins runtimes. DXC in HLSL 2021 mode compiles Shader Model 6.0 entries to SPIR-V for Vulkan 1.1. For development only, set `NANOVIDEO_GLSLC` to an external glslc executable to test shaderc. The default path preserves original DXC diagnostics.

[RuntimeEffectPass](../src/NanoVideo.Rendering/RuntimeEffectPass.cs) compiles and reflects stages at construction and creates pipelines at first draw. Default `ShaderBackend.Auto` tries the GPU first, then SwiftShader after initialization failure or a device error during drawing, preserving `FallbackReason`. Forced `Gpu` or `Cpu` reports failures directly. After a successful draw `Backend` identifies the actual backend.

| Environment | Graphics device | CPU fallback |
| --- | --- | --- |
| macOS arm64 | Bundled MoltenVK over Metal | Bundled SwiftShader |
| Windows x64 | System Vulkan loader and graphics driver | Bundled SwiftShader |

The native library obtains Vulkan entry points from the target driver directly, leaving process Vulkan ICD environment variables untouched. Each pass reuses pipelines, descriptors, images and transfer buffers and rebuilds affected images on resize. Contiguous matching CPU images upload directly. Skia repacks padded rows or converts formats. Batch recording and single passes on explicit backends can use `nv_hlsl_input_staging` to borrow mapped upload buffers matching driver, binding, dimensions and format for direct Skia writes. Binding and recording share a lock. First allocation, specification changes, a missing entry point and automatic single-pass fallback use independent inputs to avoid invalid references during pipeline rebuild.

Skia and Vulkan use separate devices. Passes in one material exchange images and buffers in Vulkan, synchronously reading back only the final image for Skia. History snapshots pin current and previous frames. Each active history recycles at most two sets of storage without readers. Before rewriting, check device and full layout, then copy the preceding frame or clear. Snapshots retain no idle pool. Rebuild history on an available device after device loss.

`scripts/publish.ps1` checks dynamic libraries, exported symbols, platform architecture and dependencies, writes per-platform runtime digests to the release manifest and collects package licenses and native notices. Windows supplies GPU drivers. See [Third-party notices](../THIRD-PARTY-NOTICES.md).

## Validation and timing

```sh
dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build --filter FullyQualifiedName~HlslTimingTests --logger 'console;verbosity=detailed'
```

[Rendering tests](../Tests/NanoVideo.Rendering.Tests/HlslPipelineTests.cs) draw first, middle and last frames for all 30 built-in transitions on SwiftShader and check endpoint colors. Separate tests cover custom entries, shared vertex and pixel constants, textures and samplers, partial compute groups, resizing and missing parameter reset. [Intermediate tests](../Tests/NanoVideo.Rendering.Tests/HlslIntermediateTests.cs) use consecutive passes to check preservation of negative values, 174000.25 and 0.125 across Vulkan and Skia, plus scaling and keyword-enabled passes. [Resource tests](../Tests/NanoVideo.Rendering.Tests/HlslResourceTests.cs) cover incompatible interfaces, disposed textures, dynamic buffer sizes and stage bindings. Set `NANOVIDEO_TEST_METAL=1` on Mac for MoltenVK template, precision and timing tests.

These baselines predate batched Vulkan multi-pass submission. [HlslTimingTests](../Tests/NanoVideo.Rendering.Tests/HlslTimingTests.cs) ran independently on Apple M5 Max, macOS 27.3 and .NET 10 Release on 2026-12-29. Both used RGBA8 input, one filter template pass at 1080p and three sequential passes with two full-size RGBA32F intermediates at 4K. First-draw timing includes compilation and pipeline creation. Per-frame timing includes input reads, Vulkan upload and execution, synchronous readback and final Skia compositing.

| Size and workload | Backend | First | Later samples | Later median | Later P95 |
| --- | --- | ---: | ---: | ---: | ---: |
| 1920 × 1080, one pass | MoltenVK | 50.32 ms | 60 | 1.25 ms | 1.50 ms |
| 1920 × 1080, one pass | SwiftShader | 40.60 ms | 60 | 4.83 ms | 5.96 ms |
| 3840 × 2160, three passes | MoltenVK | 104.57 ms | 20 | 17.72 ms | 20.33 ms |
| 3840 × 2160, three passes | SwiftShader | 171.61 ms | 20 | 56.05 ms | 60.96 ms |

Under the same 4K load, clearing, drawing and snapshotting a Skia surface per pass previously yielded medians of 36.83 ms GPU and 70.60 ms CPU. The next pass now reads immutable images directly. This single run on one machine excludes timeline evaluation, video decoding, display and encoding.

A separate macOS test directory without MoltenVK verified automatic CPU fallback. No running GPU device loss was induced. Windows x64 passed Zig 0.15.2 `x86_64-windows-gnu` cross-compilation and DLL link checks. Windows host execution and installer verification remain outstanding.
