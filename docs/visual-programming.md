# Generate pictures, process clips and create transitions with graphs

English · [简体中文](visual-programming.zh-CN.md)

For a simple dissolve between images, work directly on the [timeline](timelines.md). Put images end to end, drag Built-in Presets → Basic Editing → Cross Dissolve to the cut and adjust duration. Open a graph for beat-synced fades, notes falling continuously across shots or reusable processing across clips.

## Choose a graph type

| Project file | Placement | Example wiring |
| --- | --- | --- |
| Effect Graph → Generator | Empty visual track area, creating an effect clip | Audio Input → Spectrum Analysis → Spectrum Bars → Picture Output, or MIDI Input → Note Bars → Picture Output |
| Effect Graph → Filter | Visual clip or group | Replace the default connection with Picture Input → Layer Transform → Picture Output |
| Effect Graph → Transition | Clip start, end or cut on the same visual track | Mix Picture A and Picture B with Transition Progress and connect to Picture Output |
| Property graph | Clip property graph component | Wire time and vector calculations to graph output. Select the output when adding a driver |
| Shader graph | Clip shader graph component or main material graph | Texture sample to pixel output. Edit vertex and compute stages as needed |
| Particle graph | Clip or empty track | Drop built-in Snow and adjust emission, lifetime and wind separately |
| Visual script | Clip script machine | Connect clip entry, markers or beats to conditions and emission counts, then drive particles |

Choose a starting template in Project → Create → Node Graph. Generator, filter and transition graphs used as timeline effects require a single `Layer` output and can expose additional outputs such as numbers for nodes. Double-click files for shared logic. For separate audio or MIDI per instance, choose Bind by Effect Instance on the node, then select the timeline instance and specify a track in Inspector. Expose parameters through Graph Interface → Graph Input, select `Number` or `Vector2`, enter name and defaults, then set instance values or keys.

See [Components and graphs](components.md) for port types, overrides, copying built-ins and particle force fields.

### Use a graph as a node

Open the destination graph and drag another project graph onto its canvas, choose Add Node → Referencable Graphs or right-click a graph in Project and select Add to Node Graph. Double-click an instance to enter the shared graph. Return via the path above. One file can serve as a timeline effect and appear repeatedly in multiple graphs. Each node stores independent inputs.

For example, drag a filter graph into a generator, wire Image to the filter picture input and connect its picture output to the parent's. Expose additional results through Graph Interface → Graph Output. For nested transitions the parent supplies pictures A and B and progress. Enter numbers and vectors directly or connect parent calculations. Unwired media inputs can use assets already selected in the graph.

Select connected nodes and choose Extract Selected Nodes as Graph to reuse them. The editor generates inputs and outputs for crossing edges, preserves outside connections and replaces the selection with a graph node. Undo once to restore the original graph.

Candidates require compatible ports and execution environments. A property graph may provide numbers to a picture graph. An event-dependent script requires event support. Shader graphs expose function results via Graph Output. References bring in only dependencies of those results. Vertex, pixel and compute stages stay in the original graph. Circular references display a reference path.

### Adjust shaders and particles in Inspector

Click a graph file in Project to inspect the whole graph. Selecting a canvas node switches Inspector to that node. Use the upper-right close button on its card to deselect. A pinned Inspector keeps edits on its original target even when other graphs have identically named nodes.

- A clip supplies the shader graph's fixed layer input. To use an image, select the input node, choose “…” → Convert to Texture Property in Inspector, then drop an image on the texture field or use its round picker button. Existing sampling connections continue using that input.
- Particle graph stage cards adjust emission, motion, collision and drawing. Connected channels show their sources. Unconnected axes remain individually editable. Particle textures and collision masks accept still images only.
- On built-in particle presets, use the stage card's upper-right open button for read-only details. Choose “…” → Copy to Project and Edit on the asset overview or node details header to edit a new copy.

## Publish graph inputs from the blackboard

1. Open Blackboard in the graph and use + to add a variable. Enter a name and choose a type. For numeric inputs enter defaults directly. Enter or focus loss commits and Esc cancels. Existing custom Graph Input nodes also appear here.
2. Drag left handles vertically to reorder. Drag onto the canvas or choose Read Blackboard Variable to use a value in multiple places. You can also wire the original graph input directly. Renaming and reordering preserve references.
3. For nested nodes, wire or enter values on the parent graph instance. For timeline effects, select the clip or track, then the instance in Inspector. Set values or bind audio, notes and visual sources in blackboard order. The timeline supplies the filter input picture and transition A, B and progress.
4. Graph defaults affect all instances without overrides. Instance numbers support keys, with curves taking precedence. Reset beside a number clears that instance's value and keys for the input in one undoable edit. Choose the first source dropdown item to unbind.

Deleting a variable removes matching reader nodes and wiring. Disconnect before changing type. Remove any parent graph or timeline instance assignments, connections and keys before type changes or deletion. Recreating the same name assigns a new ID.

### Connect vectors

Create a blackboard `Vector2` position input and fill X and Y. Wire the reader output to Layer Transform position or expand the port to connect separate numbers for X and Y. Use either one vector wire or component wires on an input. A connected component is read-only. The other remains editable by typing or label dragging for preview. `CombineVector2` combines numbers and `SplitVector2` separates a vector.

Subgraph inputs and outputs and same-frame variables support vectors. Readers and writers sharing a name must agree on type. Custom vector ports use `portID.X` and `portID.Y`. Built-in layer transforms and similar nodes keep earlier component identifiers, connections and manual values. Empty pixel pivots use canvas center.

### Write to the current timeline from C#

Use `NanoVideo.Timeline.EffectInputs` with the effect instance `Id` and graph input node `Id`. Reader nodes have different IDs. These operations return fresh project snapshots. Callers must apply or save them.

```csharp
var speed = GraphBlackboard.Inputs(graph.Graph).Single(node => node.Label == "速度");
project = EffectInputs.SetNumber(project, effect.Id, speed.Id, 1.25);
var position = GraphBlackboard.Inputs(graph.Graph).Single(node => node.Label == "位置");
project = EffectInputs.SetVector(project, effect.Id, position.Id, new(120, 40));
project = EffectInputs.Bind(project, effect.Id, audioInput.Id, audioTrack.Id);
project = EffectInputs.Reset(project, effect.Id, speed.Id);
```

`GraphBlackboard` lives in `NanoVideo.Graph`. Keep the input ID after first lookup. Project overloads check track locks and source compatibility. Also pass `TransitionPresets.All` for built-in transitions. For a standalone instance, use `GraphAsset` and `EffectInstance` as the first two arguments. Callers then validate source project membership and write access.

## Custom transitions

1. To change an existing cut, select the transition and choose Duplicate and Replace. For a reusable file, right-click a read-only preset and choose Copy to Project or create a transition graph. New transition graphs already have Cross Dissolve wired.
2. Find Picture A, Picture B, Transition Progress and Easing Exponent. A is the preceding clip and B the following one. Each already has its own clip transforms and filter graphs. Transition progress advances from 0 toward 1 independently of range animation mode.
3. Insert Range Mapping → Cubic Smooth between Transition Progress and the HLSL node's matching input. Set input and output ranges to 0–1 and keep easing exponent at 1. Preview should slow at both ends and move faster through the middle. For custom pixel blending see [Two-input HLSL transition](rendering.md).
4. Drop the graph at different cuts. Vary Easing Exponent per instance or expand the parameter and add keys. Editing the graph updates all references. Review copied scripts before enabling execution.

## Practice movement, color changes and copies with a generator

Build the first three examples sequentially in one generator graph. Try the fourth separately if desired. All exercises use node wiring only.

### Prepare the canvas

1. Choose File → New Project → Blank Project with width 640, height 360 and rate 30. Create a generator graph and drag it to second 0 of a visual track. Set clip duration to three seconds for frames 0–89. Double-click the graph and delete the default particle node, keeping Picture Output.
2. Use Assets → Import Media for two transparent 640 × 360 PNGs. Cyan and Orange each have a 48 × 48 rounded square with upper left (40, 156) and center (64, 180). Alternatively use your own pictures with transparent padding so copies remain visible.
3. Right-click blank canvas space to open the node library. Add nodes by the paths below. Drag a right-side output onto a matching left-side input. Each input accepts one connection. Rewiring replaces it. Right-click an input to disconnect.

Click an unwired numeric box and enter a value. Enter accepts, Esc cancels and clearing restores defaults. Connected values come from upstream. Names like Move and Fade are custom labels. Edit Name in properties and apply. Enter matching names for variables and loops in the **name box at the top of the node card**.

## 1 Move Cyan right and fade in over frames 6–30

Add Input and Analysis → Assets → Image input and name it Cyan. Set Bound Asset to the matching PNG and apply. Then add these nodes.

| Library path | Name | Settings |
| --- | --- | --- |
| Time and Numbers → Time | Time | Use Frame output |
| Time and Numbers → Range Mapping → Cubic Smooth | Fade | Input 6–30, output 0–1, clamp 1 |
| Time and Numbers → Math → Multiply × | Offset | B = 192 |
| Layers → Layer Transform | Move | Other inputs default |
| Existing graph output | Picture Output | Type `Layer`, only one in graph |

| Output | Connect to input |
| --- | --- |
| Time · Frame | Fade · Value |
| Fade · Result | Offset · A and Move · Opacity |
| Offset · Result | Move · Horizontal Offset |
| Cyan · Layer | Move · Layer |
| Move · Layer | Graph output's Picture Output port |

Cyan is transparent at frame 6. Its center reaches (160, 180) with opacity 0.5 at frame 18, then (256, 180) with opacity 1 at frame 30. Default clamping holds the end position. Use a negative B on Offset for leftward movement.

## 2 Switch layers at frame 45

Add another Image input named Orange bound to the orange PNG. Add Logic and Flow → Compare → Greater Than or Equal ≥ named Switch Time with B = 45. Add Logic and Flow → Conditional → Layer Branch named Switch.

| Output | Connect to input |
| --- | --- |
| Time · Frame | Switch Time · A |
| Switch Time · Result | Switch · Condition |
| Cyan · Layer | Switch · False |
| Orange · Layer | Switch · True |
| Switch · Layer | Move · Layer, replacing Cyan's direct connection |

Zero selects False and nonzero selects True. Jump between frames 44 and 45 to check that color switches in place. Greater Than > switches one frame later. Use Number Branch in the same menu to switch numbers alone.

## 3 Make four copies and increase spacing each frame

Keep Move from the previous step. Between frames 30 and 60, increase spacing between adjacent blocks by one pixel per frame. Pass spacing through a same-frame variable and calculate each offset from the loop index.

| Library path | Name | Settings |
| --- | --- | --- |
| Time and Numbers → Range Mapping → Linear | Expand | Input 30–60, output 64–94, clamp 1 |
| Variables → Write Variable, Read Variable | Write Spacing, Read Spacing | Pair both with the name Spacing |
| Logic and Flow → Loop → Loop Input, For Loop | Loop Input, For Loop | Pair both with the name Row. Set For count to 4 and initial value to 1 |
| Time and Numbers → Math → Multiply × | Copy Offset | Wire both inputs |
| Time and Numbers → Math → Subtract − | Reduce Opacity | B = 0.15 |
| Layers → Layer Transform | Copy | Other inputs default |

| Output | Connect to input |
| --- | --- |
| Time · Frame | Expand · Value |
| Expand · Result | Write Spacing · Value |
| Loop Input · Index | Copy Offset · A |
| Read Spacing · Result | Copy Offset · B |
| Copy Offset · Result | Copy · Horizontal Offset |
| Move · Layer | Copy · Layer |
| Loop Input · Accumulator | Copy · Opacity and Reduce Opacity · A |
| Reduce Opacity · Result | For Loop · Next Value |
| Copy · Layer | For Loop · Iteration Layer |
| For Loop · Layer | Graph output's Picture Output port, replacing Move's direct connection |

Indices are 0, 1, 2 and 3. Each iteration draws and subtracts 0.15 from the next accumulator. At frame 45 spacing is 79 pixels. The four orange centers have X coordinates 256, 335, 414 and 493, with opacities 1, 0.85, 0.7 and 0.55.

## 4 Follow beats and spectrum

Insert Layer Transform between a foreground that should flash with music and Layer Composite. Add Beat and Pulse from Time and Numbers. Connect Beat · Phase to Pulse · Phase and Pulse · Envelope to Layer Transform · Opacity.

Set BPM to 120 and pulse width to 0.5 with attack 0. Each beat lasts 0.5 seconds. The foreground lights immediately on the beat, fades to transparent over 0.25 seconds and waits for the next beat. For a first beat at 0.2 seconds set Offset Seconds to 0.2. To keep the foreground visible insert Range Mapping before opacity and set output start to 0.4.

| Library path | Inputs and outputs |
| --- | --- |
| Input and Analysis → Analysis → Band Value | Connect Data from Spectrum Analysis or Dual-Window Spectrum. Start and end are relative 0–1 positions, defaulting to the first quarter. RMS weights bins by overlap. Peak uses maximum absolute value in range. Both return 0 without data or when end ≤ start |
| Time and Numbers → Beat | Enter positive BPM and seconds offset. Beat count is continuous. Beat index floors from zero and phase advances from 0 to just below 1 per beat. The rhythm extends backward with negative indices before the offset |
| Time and Numbers → Oscillator | Frequency in Hz defaults to one cycle per second. Phase shift uses cycles, with 0.25 advancing a quarter cycle. Sine, triangle and square output 0–1. Phase works as a sawtooth |
| Time and Numbers → Pulse | Width is the pulse's fraction of a cycle, default 0.25. Attack is its rising fraction, default 0. The rest decays linearly. Gate is 1 during the pulse and 0 otherwise |

Unconnected Beat and Oscillator Seconds inputs use animation time. An unconnected Pulse phase repeats once per second. To sync a short with the original track, connect Time · Source Seconds to Beat · Seconds. For bass-driven particles connect Band Value · RMS to Particles · Energy and adjust range and gain for the song. Upstream analysis determines actual frequencies for relative positions.

## Control effects with markers

Current Chapter supplies active chapter index, elapsed seconds, duration, progress and active state. To fade titles in over each chapter's first two seconds, map Elapsed Seconds from 0–2 to 0–1, multiply by Active and connect to opacity. Active is 0 without a chapter. For a specific instant or range use Markers and Ranges and select a marker on the instance. Markers live on the timeline. Moving artwork preserves chapter positions.

## Units and limits

- Frame, Seconds and Progress follow [animation time mode](timelines.md). Source Excerpt uses full timeline position and duration. Standalone Short starts at zero and computes progress over the range. Progress clamps to 0–1 and defaults to 0 without duration. The last frame usually starts before total duration.
- Layer offsets use canvas pixels, positive right and down. Horizontal and vertical offsets default to 0, scale to 1 and rotation to 0 degrees. Empty center X and Y use canvas center. Opacity defaults to 1. Zero hides and one fully displays.
- Variables permit one writer per name and multiple readers. No wire is needed between writer and reader. Default pairing names atop nodes are Variable and Loop. Give multiple loops distinct names.
- Loop count defaults to 1 and must be a nonnegative integer. Initial value defaults to 0. Next Value passes to the next iteration of this frame. Result gives the final accumulator. Loop inputs belong only to a matching loop body. Ordinary node cycles are invalid. Variables and loops recalculate each frame, so jumping straight to frame 45 matches playback from the start.

## Get an editable example

Prepare the .NET SDK and media tools using the [README](../README.md). From the repository root run the following. The test generates a silent WAV, two PNGs, a complete generator graph and effect clip and exports a short through desktop `--export`.

```sh
NANOVIDEO_AUTOMATION_DIR="$PWD/artifacts/examples" \
  dotnet test Tests/NanoVideo.Export.Tests -c Release --filter FullyQualifiedName~AutomationRecipeTests
```

Open `artifacts/examples/运动控制/运动控制.nvproj` beside the video, preview images and `sources/`. Choose another output location if that directory exists. Omit the environment variable for temporary verification only. The test samples ten frames and compares position, color and opacity with reverse-seek preview, allowing slight color variation from lossy compression.
