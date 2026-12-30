# Timeline compositing, 2D drawing and HLSL

English · [简体中文](rendering.zh-CN.md)

Preview and export share `FramePipeline` frame evaluation and [component lifecycles](components.md). C# evaluates bar endpoints, durations and hit times for each frame. `GeometryPass.Draw` draws rectangles, lines, ellipses, SVG paths, text and images in [drawing command](drawing.md) order using straight ARGB colors. Layers support further transforms, alpha masking and compositing. See the [no-code guide](visual-programming.md) for wiring.

## Per-frame composition order

1. `TimelineEngine.At` determines active clips, transitions and chapters in full timeline seconds. `LayerLayout` fits images and video into local boxes. Images can cache nontransparent pixel bounds after decoding. `TextPass` and `ShapePass` draw text and shapes. Child compositions evaluate on transparent canvases at their own size and rate before layout as clip content. Video selects frames by clip source time and original presentation timestamps, reusing the decoder during sequential playback and seeking on backward or distant jumps. Generator graphs supply effect clip pictures.
2. Evaluate per-character animation on text layout clusters. Apply content material, local effects and masks in clip space, base transforms and overall offsets, canvas effects in bottom-to-top expanded timeline order, then opacity and entrance or exit. Only enabled processing graphs within their local active ranges participate. Insert a sortable transform effect between any two processing graphs.
3. Single-sided transitions use transparency on one side. Adjustment layers use the composite below. Two-picture transitions receive processed images A and B. Progress equals `(current time − start of B) / transition duration`. Overlapping videos decode independently and advance at their own sample times. Bypassed transitions show A below 0.5, then B.
4. Apply track transforms and processing graphs to the track result. Visible siblings stack bottom to top by default, with manual queue overrides. Adjustment layers process lower siblings' composite. See [Materials and styles](materials-and-styles.md). Nested groups recursively composite children before group transforms and processing graphs. Group opacity applies once to the whole. Two completely overlapping opaque layers inside a 50% group show the upper layer at 50% over the external background.
5. Draw the result over the canvas background. Export follows this order. Video, particles, HLSL or script workers require sequential evaluation to avoid sharing decoders or execution state across frames.

Dynamic Background is a built-in drawing node with color, motion and audio inputs. Combine it with spectra, waveforms and particles in a generator graph. Create HLSL shaders in any asset folder in Project. See [Templates and execution backends](hlsl.md). `RuntimeEffectPass` reuses compiled effects until pipeline disposal.

## HLSL parameters

Declare only parameters in use. The default pixel entry `float4 PSMain(float4 position : SV_Position) : SV_Target` returns premultiplied color. `Draw` covers a rectangle of the specified size in local canvas coordinates with existing transforms, clipping and default source-over blending.

| Declaration | Input |
| --- | --- |
| `float time;` | Animation seconds `frame.TimeSeconds` following range animation mode |
| `float clipTime;` | Visual clip local seconds `frame.ClipSeconds` |
| `float sourceTime;` | Clip source seconds `frame.ClipSourceSeconds` including source in point and rate |
| `float chapter;` | Zero-based chapter index, −1 when none active |
| `float chapterTime;` | Elapsed chapter seconds |
| `float chapterProgress;` | Normalized chapter progress |
| `float2 anchor;` | Bound normalized picture focus, centered by default |
| `float progress;` | Transition progress number input, wired to its namesake graph input in transitions |
| `float2 resolution;` | Pass target width and height |
| `float energy;` | Energy input times gain |
| `float motion;` | Node motion parameter |
| `float4 tint;` | Node color |
| `float bandCount;` | Number of data samples, 0 when disconnected |
| `Texture2D<float4> spectrum;` | Single grayscale row. Read sample i with `spectrum.Load(int3(i, 0, 0)).r`. Values clamp to 0–1 and quantize to 8 bits. Empty data returns black |
| `Texture2D<float4> inputLayer;` | Sample with `inputLayer.Load(int3(position.xy, 0))`. Transparent black when absent |
| `Texture2D<float4> inputLayerB;` | Second layer sampled with `inputLayerB.Load(int3(position.xy, 0))`. Transparent black when absent |
| `Texture2D<float4> score;` | Experimental direct drawing API only. Requires an explicit data texture when declared. Desktop nodes lack this input |

Expose custom vectors with declarations such as `float2 offset;`. Variable names are port IDs. Reserve `anchor`, `resolution` and other built-ins. Only active compiled declarations bind. Comments create no ports. A two-component vector reaches the shader as two single-precision numbers. Use `float` for custom scalars. See the [vector example](scripting.md#add-a-position-offset).

While dragging a numeric label the desktop evaluates a temporary project at the current playhead, reusing compatible decoders, shaders and script processes. Preview coalesces pending motion requests. Release commits once and cancellation restores the picture. Save and export read committed project data.

Construction reports compilation errors, reserved-name collisions and unsupported resource types. `inputLayer` and `inputLayerB` are checked separately and get offscreen surfaces as needed. Timing, track and hit calculations stay on the geometry path to avoid missing events from backend differences in data texture ranges.

## Two-input HLSL transition

In a [transition graph](visual-programming.md), connect Picture A, Picture B and Transition Progress to the HLSL node's Layer, Layer B and Transition Progress. Connect its layer output to graph output. This shader mixes premultiplied layers with a smooth curve. Input 0 shows A alone and 1 shows B alone.

```hlsl
Texture2D<float4> inputLayer;
Texture2D<float4> inputLayerB;
float progress;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    float t = smoothstep(0.0, 1.0, progress);
    float4 a = inputLayer.Load(int3(position.xy, 0));
    float4 b = inputLayerB.Load(int3(position.xy, 0));
    return lerp(a, b, t);
}
```

Use progress at the cut. Each adjacent clip has its own local time, so a transition graph has no single clip time. To start one picture moving before the transition, keyframe position or scale on that clip.

## Retest

Complete the [native build](hlsl.md#build-select-backends-and-publish), then run regular tests from the repository root. Metal tests skip by default.

```sh
dotnet test Tests/NanoVideo.Rendering.Tests -c Release
```

On a Metal-capable Mac, run the following. Tests create the default GPU's command queue and a Skia Metal context, check the actual backend and read offscreen pixels. Once enabled, GPU context creation failure fails the tests.

```sh
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --logger 'console;verbosity=detailed'
```

## Measurements

Offscreen tests used SkiaSharp 3.119.4 on Apple M5 Max. SwiftShader on CPU and MoltenVK on GPU composited onto Skia CPU and Metal surfaces respectively.

| Data or picture | CPU | Metal |
| --- | --- | --- |
| `RgbaF32` raw values | All preserved | All preserved |
| `Rgba8888` fixed-point control | All preserved | All preserved |
| Bars and lighting | Position, color and glow passed | Position, color and glow passed |

The data probe reads 2 × 2 adjacent records spanning row changes, negatives, large fractional coordinates and a fourth channel other than 1. The target canvas uses sRGB. Raw floats, fixed-point controls and geometry placement must pass on both backends. The control multiplies samples by 256 and stores little-endian signed integers, one sample per texel, only for validating this input.

`ScoreProbe.Draw` used a 1920 × 1080 logical canvas at 60 fps. Row 808 at frames 2388, 2400 and 2412 showed left edges at 1020, 960 and 900 pixels respectively, width constant at 300 pixels. Color changed on contact at frame 2400. Scrubbing back to 2399 and advancing one frame moved the edge from 965 back to 960. Comparing unlit geometry against compositing confirmed glow outside the bar.

The macOS release package also ran `NanoVideo.Desktop --verify-preview`. Real Metal window readback at frames 2388, 2400 and 2412 returned edges of 1020, 960 and 900 pixels. This probe requires an active display and closes automatically. Window scaling, sustained playback frame rate and Windows GPU need separate validation.
