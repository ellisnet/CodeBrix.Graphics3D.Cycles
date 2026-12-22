# Registered Cycles device and wavefront queue

The `native/cycles` implementation registers `DEVICE_WEBGPU` with the original
Cycles device factory and implements `DeviceQueue`: Cycles' own scene
preparation and wavefront scheduler drive WGSL kernels through the unchanged
CodeBrix.WebGpu.Native package. The maintained [C host and .NET
wrapper](host/README.md) drive it; the earlier [snapshot renderer](README.md)
remains a separate, working image reference.

Status in brief (each line points to where it is kept current):

- Coverage of the target (stock Cycles-with-Metal minus OSL, OpenVDB/NanoVDB,
  OpenSubdiv and USD/Alembic/Hydra): `docs/PARITY.md` "Parity estimate", the
  share of the target's opcodes, closures, device kernels and passes the device
  implements, with the rows outside the target listed.
- What is refused, each by name and never approximated: the permanent
  refusals and the host's own are `AGENT-README.txt` "RENDER-TIME REJECTIONS",
  which the capability report (`cbc_host_capabilities_json`,
  `backendScope.*.renderTimeRejections`) states in the same words; a refusal
  in the source that is not on that list is an open item below.
- Judging: WGSL films and states against the pinned Cycles CPU kernels on
  Linux x64, the practical criterion required and strict differences
  reported ("Validation reference policy"); the full passes are recorded under
  `native/evidence/` ("First full pass on Cycles v5.3.0", at the end of the
  last section, describes the last one; "Device checkpoint 1" the last one at
  the previous pinned revision).
- The pinned Cycles source is the released Cycles v5.3.0. What that changed in
  the pinned kernels and what the device does about each change: "Re-pin to
  Cycles v5.3.0", the last section. Sections written before it describe the
  previous pinned revision wherever they say "the pinned kernel"; where the
  release changed the behaviour they describe, a bracketed "At Cycles v5.3.0"
  note says so in place.
- Open work and rulings: "Open device items" (numbered; resolved items stay in
  the list as records). The one limitation of correct scenes that the claim
  carries is item 52, a driver fault in heterogeneous-volume renders on Intel
  graphics.
- Platforms: this device is the GPU backend on eight of the nine RIDs,
  including macOS on Intel (osx-x64), where the WebGPU runtime reaches the GPU
  through Metal; macOS on Apple Silicon (osx-arm64) renders with Cycles' own
  Metal device and never uses it ([host/MACOS_ARM64.md](host/MACOS_ARM64.md)).
  Linux x64 is validated in full; the device sections for the other platforms
  are records of their last runs.

The sections below are in the order the work was done. Each keeps the test
scope and limitations it had when it was written; a limitation stated in an
early section may be lifted by a later one.

## Current session milestone

Prove that Cycles’ native scene preparation and render scheduler can drive a
complete, repeatable GPU render through the shipped CodeBrix.WebGpu.Native
runtime. Full Cycles functionality remains the longer-term objective, with
all previously requested RIDs retained, including Windows ARM64 and Linux
RISC-V64. This session does not include Metal development.

Acceptance criteria:

- Native scene preparation and native shader compilation feed a complete WGSL
  render loop with multiple bounces and selected rough diffuse, translucent,
  transparent, emissive and mixed materials.
- Images and intermediate path states are compared against the original CPU
  kernels, with recorded tolerances and failures.
- At least one ForestCommunity model renders using the supported material subset.
- The relevant GPU workload runs on Linux and the three Android test devices,
  including API 33, through unchanged shipped WebGPU binaries. Native scene
  replay establishes GPU portability; native Cycles Android host builds are
  a separate milestone.
- Unsupported features fail explicitly; tests, runtime hashes and provenance
  make the result reproducible.

Status: the bounded rendering proof passes on Linux, with complete command replay
on all three Android devices. The [native-render checkpoint](evidence/native-render/validation.json)
records the acceptance results. This does not establish full Cycles parity.
The current host uses filtered source and independent Apache-2.0 atomics.
See the root release-license plan for dependency and package audit status.

## Complete native scheduler render

`render_gate.cpp` prepares a real `Scene` on `WebGPUDevice`, compiles its shader
graphs through Cycles, and drives the original scheduler's camera, closest,
surface and background entries until all paths terminate. The selected surface
kernel includes closure sampling/mixtures, emission, holdout, roulette throughput,
ray offsets and native queue/film updates. It uses buffer-backed closure scratch.
It does not use the earlier snapshot renderer as a scheduler substitute.

Two 64 x 48, 8-sample fixtures pass independent original-CPU image comparisons:

| Fixture | Kernel stages | Path invocations | Surface shaders | Max bounce / transparent counter | Max CPU image error |
| --- | ---: | ---: | ---: | ---: | ---: |
| Mixed-material enclosure | 157 | 136,344 | 21 | 5 / 3 | 5.43594e-5 |
| ForestCommunity bench, rough clay | 120 | 165,304 | 1 | 5 / 0 | 1.19209e-6 |

Each fixture renders twice on the Linux native host with bitwise-identical GPU
film. The first run also compares intermediate state and film to the original
CPU kernels from identical incoming state. A separate CPU path loop supplies the
independent final image. Integer state and counters are checked exactly; floats
use `5e-5 + 2e-4 * abs(reference)`. Stricter `1e-7 + 1e-7 * abs(reference)`
diagnostics still report differences, so this is not strict numerical parity.

The bench has one explicitly recorded shared-edge exception: CPU primitive 178
and GPU primitive 179 at stage 47/path 752. Both are flat, constant-clay triangles
of the same object/material, share an edge, and have matching hit position and
geometric normal. Only their primitive ID and two barycentrics use this semantic
check; independent film comparison remains unchanged. `run.shared-edges.json`
retains both intersections. This exception does not apply to smooth/textured
geometry or material/attribute seams. The triangle dot adapter preserves the
original SSE CPU reference's y/z-first addition grouping.

That frozen isolated surface integration gate additionally passes 19 cases / 18,360
paths, 1,478,656 integer and 2,510,736 float checks, plus 20 explicit rejection
cases. Maximum absolute float error is 7.53403e-5 within the relative/absolute
tolerance; stricter differences, including film accumulation order, remain.

`RenderCapture` records the second native render's actual uploads, clears,
dispatch parameters and scheduling readbacks. The small native replay driver
checks every scheduling readback before proceeding and never injects expected
results. The mixed scene has 901 commands / 346 exact readbacks; the bench has
688 commands / 272 exact readbacks. Both pass on Linux and all Android devices:

| GPU target | API | Mixed-scene maximum CPU film error | Bench maximum CPU film error |
| --- | --- | ---: | ---: |
| Linux x64 Intel UHD | Vulkan | 5.43594e-5 | 1.19209e-6 |
| Pixel 4 XL ARM64 Adreno 640 | Android 33 | 3.05176e-5 | 2.14577e-6 |
| Samsung SM-X700 ARM64 Adreno 730 | Android 36 | 3.05176e-5 | 2.14577e-6 |
| HP Android x64 Intel Xe | Android 33 | 5.43594e-5 | 9.53674e-7 |

All replay films compare against the independent CPU image at the same tolerance.
Every terminal path slot is zero, device error words are zero and native scene
tables remain unchanged. Package runtime hashes and loaded paths are checked.
Android executes complete GPU command sequences captured from the Linux native
host; a complete native Cycles host on Android remains a separate gate.

The preview at `work/render/bench-preview/ForestCommunity-bench-clay-1024x768-32spp.png`
is 1024 x 768 at 32 samples. It uses a blue constant world (RGB 0.25/0.4/0.6,
strength 0.8), no lamps, and rough diffuse clay in an open-front enclosure.
Original textures/materials are not represented. Raw linear film is retained;
the display preview uses Reinhard mapping and gamma 2.2, not a finished OCIO
display pipeline. Preview mode is not the independent-CPU proof mode.

Reproduce the full gate with `python3 native/tools/render_gate.py run` after
preparing the bench geometry as documented in `parity/ASSETS.md`. It rebuilds,
runs earlier regressions, native proof fixtures and four-device replays. `collect`
validates existing working outputs and tests that a changed expected scheduling
readback is rejected. `archive` creates `evidence/native-render` once and refuses
to overwrite it. No executable or native dependency library is archived.

General lighting/MIS, tiled/sparse image paths, most closures, volumes, motion,
curves/points, guiding, MNEE and general film/session modes still require work.
The broad roadmap is the project plan, kept outside the repository;
full functionality on all nine requested RIDs remains its target, through this
device on every RID except osx-arm64, which uses Cycles' Metal device.

## What is implemented

`Scene::device_update` runs directly against `WebGPUDevice`. Native Cycles
builds the BVH and SVM programs and uploads its original device tables. The
backend keeps their raw layouts, including `KernelData`, and assigns virtual
byte addresses to `device_ptr` values. Scene data is no longer prepared on a
CPU device for this test. Scene preparation itself remains native host work,
as it does with other Cycles GPU devices.

The first allocator uses one WebGPU storage-buffer arena with 16-byte aligned
allocations, coalescing free ranges, stable virtual addresses and GPU-to-GPU
growth copies. Zero/copy/readback operations respect queue order. It is bounded
by the device's single storage-binding limit; paging or multiple arenas will
be needed before claiming large-scene support. This is not a performance gate.

The original `PathTraceWork::create` selects `PathTraceWorkGPU` for this device.
The original GPU scheduler allocates its native structure-of-arrays state,
uploads `IntegratorStateGPU`, queues reset and reads its queue counters through
the new backend. No CPU rendering or alternate scheduler stands in for these
operations.

Twelve scheduler kernels have WGSL implementations:

- Reset both main and shadow path queues.
- Select queued main/shadow paths, active main paths, terminated main/shadow
  paths, and main/shadow paths needing compaction.
- Compute shader-count prefix sums and select sorted paths with deferred work
  when a dispatch limit is reached.
- Compact main and shadow states.

WGSL's 32-bit atomic storage also carries Cycles' 8-bit and 16-bit fields.
Masked atomic updates prevent adjacent state writes from overwriting each
other. State-copy descriptors come from the original state templates and native
`sizeof` values; all allocated fields are copied, including vector payloads
and array members. MNEE's cross-path ownership repair was explicitly rejected
at this checkpoint; it is implemented since "Manifold next-event estimation
(caustics)" below.

## Control checkpoint

The [Linux report](evidence/device-queue/linux-x64/validation.json) records:

| Check | Result |
| --- | --- |
| Device discovery, type names and factory creation | Pass |
| Original GPU path-work selection, allocation and reset | Pass |
| Original scene tables uploaded and read back unchanged | 11 |
| Reset sizes, including zero and partial workgroups | 7 |
| Path-selection modes, membership/counts and guards | 7 |
| Sorting limits, including zero and partial buckets | 6 |
| Main and shadow compaction versus original helpers | 2 |
| Native state fields / state slots exercised | 123 / 4,099 |
| Invalid inputs, unsupported MNEE and invalid GPU sort key | 7 rejected |
| Camera dispatch at this earlier checkpoint | Explicit error; implemented below in the next checkpoint |
| Cycles allocation accounting after cleanup | Zero bytes |

The prefix-sum and sorted-index references execute the original upstream
helpers. State compaction executes the untouched original state-copy/move
function bodies using host arrays, with MNEE disabled in that oracle. Every
byte of every tested state field is compared, including untouched guards.
Selection membership is compared exactly; atomic reservations may produce a
different valid order within a shader bucket, so sorting verifies bucket
membership, unique indices, counts, deferred counters and output guards.

Additional tests force arena growth after a queued GPU write and verify its
result at the same virtual address. They check range reuse, a host upload
following a pending kernel, and an unaligned partial-byte readback. A bad sort
key reaches the GPU check and is reported through the queue's status word.

The main gate made 30 compute dispatches. Its numerous host transfers inspect
individual fields for correctness; their counts are not a production workload
or a throughput measurement. Only Linux x64/Intel Vulkan has executed this
new registered-device gate. The previous four-device image evidence remains
valid for the snapshot renderer, not for these new scheduler kernels.

## Camera entry through the original scheduler

`DEVICE_KERNEL_INTEGRATOR_INIT_FROM_CAMERA` now runs WGSL against the original
native `KernelData`, sampler/filter tables and `IntegratorStateGPU` arrays.
The original scheduler's `enqueue_work_tiles` uploads the actual work tiles,
dispatches the camera entry, reads the queue counters, and selects
`INTERSECT_CLOSEST` next. No CPU-prepared per-path rays or replacement scheduler
are involved. Native `offsetof`/`sizeof` values generate the WGSL layout
constants for the current ABI.

This entry implements static perspective pinhole rays, tabulated Sobol, pixel
filter or explicit jitter, clipping, compact ray differentials, path state
initialization and the queue transition. It also implements atomic film sample
reservation, the existing adaptive-pixel skip flag, and indexed camera retries.
Other camera modes, motion/depth of field and optional initialization features
(volumes, guiding, denoising, light linking and portals) are explicitly rejected.
Reading adaptive skip flags is not a complete adaptive-sampling implementation.

The [camera report](evidence/camera-queue/linux-x64/validation.json) records:

| Check | Result |
| --- | --- |
| Configurations, covering four scrambling distances and both work orderings | 24 |
| Initialized paths across multi-tile dispatches | 22,972 |
| Indexed retry paths and queue-counter transitions | 65 |
| Integer/state/guard comparisons | 3,422,188 |
| Floating-point comparisons | 254,276 |
| Untouched state bytes checked | 11,734,032 |
| Unsupported configurations, invalid film/pointers/tiles/indices | 12 rejected |
| Original scheduler selects closest intersection next | Pass |
| Cycles allocation accounting after cleanup | Zero bytes |

The reference executes the unchanged original CPU camera, path initialization
and film functions on the same prepared scene data. All non-ray state and film
bytes must match exactly. Atomic sample assignment can reorder samples among
lanes: the test first proves one-to-one membership in the independently computed
CPU `(pixel, sample)` set, then compares every resulting state. Untouched slots
and skipped pixels retain their expected bytes.

Ray checks retain the earlier camera tolerance, `5e-5 + 2e-4 * abs(reference)`.
Maximum absolute errors were `9.53674e-7` for position/direction/time/minimum
distance, `6.70552e-8` for compact differentials, and `0.000244141` for maximum
distance (the fixture uses a 1,000-unit clip length). The separate strict
`1e-7 + 1e-7 * abs(reference)` comparison reports **7,668 failing components**;
strict numerical parity has not passed. These are retained in the evidence,
not excluded or hidden by a changed tolerance.

The twelve scheduler-control kernels and six package-audit tests also pass with
this expanded backend. Their rerun is saved alongside the camera evidence. The
control gate now uses the still-unimplemented intersection entry to verify
unsupported dispatch rejection at that checkpoint. This integrated camera gate has run only on
Linux x64/Intel Vulkan; it does not establish Android or Metal camera parity.

## Closest intersection and shader queues

`DEVICE_KERNEL_INTEGRATOR_INTERSECT_CLOSEST` now reads the original native BVH2,
triangle, object, shader and path-state arrays. It traverses static triangles
and static native instances, including nonuniform and negative scales. Object
and primitive identities remain separate for self-hit rejection. Node and
primitive visibility checks preserve Cycles' transmission and reflection rules.
The triangle-intersection arithmetic is generated from the pinned upstream AST;
the BVH traversal and stage scheduling are WGSL adaptations of the original
functions. Camera and intersection share native state access and Sobol helpers.

The stage writes intersection records, makes Russian-roulette and AO bounce
termination decisions, and transitions paths to background, surface or raytrace
surface queues. Emissive hits preserve the original deferred-termination flags.
It writes the original GPU shader-sort keys and counters; the original scheduler
then consumes those counters using its prefix and sorted-path entries. Selecting
a raytrace shader queue does not implement AO/bevel material evaluation itself.
Likewise, the complete roulette path still needs shading's throughput handling.

The [closest-intersection report](evidence/closest-queue/linux-x64/validation.json)
records:

| Check | Result |
| --- | --- |
| Original scheduler camera → closest dispatch | Pass |
| Configurations / paths | 22 / 36,226 |
| Native instance leaves / distinct hit objects | 3 / 5 |
| Surface hits / misses | 4,107 / 32,119 |
| Terminated paths | 8,496 |
| Fractional continuation probabilities / emissive deferred termination | 1,700 / 390 |
| Raytrace surface queue selections | 568 |
| Original scheduler consumes surface and raytrace sort counters | 2 cases |
| Direct dispatch sizes, without an index array | 1, 63, 64, 65, 193 |
| Exact state/guard comparisons / float comparisons | 3,009,016 / 144,904 |
| Unsupported or invalid inputs | 16 rejected |
| Cycles allocation accounting after cleanup | Zero bytes |

The original CPU `integrator_intersect_closest` runs on the same scene and ray
inputs. For this stage comparison, both implementations receive the GPU camera
rays, which isolates intersection from camera rounding; the separate camera
regression still compares against the original CPU camera. The oracle enables
Cycles' optional local-struct initialization hook to make otherwise undefined
CPU miss fields deterministic. Original function bodies are unchanged. GPU-only
sorting keys/counters are checked against the original sorting formula, and
the original scheduler's sort routines verify their consumption.

The maximum intersection/continuation absolute error is `9.53674e-7`. The
existing `5e-5 + 2e-4 * abs(reference)` gate passes; the separately retained
`1e-7 + 1e-7 * abs(reference)` check has **370 failing components**. This does
not resolve the earlier strict numerical failures. All nonnumeric state,
queue counters, shader-sort counters and untouched guards must match exactly.
The camera and control regression gates retain their previous results.

Motion geometry, curves, points, volumes, shadow catchers/linking, MNEE,
non-tabulated samplers and forward light intersection remain explicitly
unsupported in this entry. It is not a complete Cycles render yet. Traversal
uses the upstream 192-entry stack and a 1,048,576-iteration failure guard; large
scene limits and performance remain work items. Invalid indices, roots,
geometry references and leaf types report errors. Only Linux x64/Intel Vulkan
has executed this integrated gate, using the unchanged package binary.

## Background entry and native film

The registered backend now runs `integrator_shade_background` for Cycles'
constant-emission world fast path. A native Cycles scene goes through the
original GPU scheduler's camera, closest-intersection and background entries
to the original film layout: 64 x 48 pixels at eight samples per pixel. This
world-only scene exercises the complete implemented sequence; surface shading
and full `Session` rendering remain unfinished.

The film port implements combined RGB/transparency, the background pass,
lightgroups, diffuse/glossy/transmission direct and indirect routing, light
clamping, AO background scaling, adaptive auxiliary accumulation and background
depth/position/object/material passes. Shader visibility exclusions follow
Cycles' path flags. Float accumulation uses integer compare-and-swap on the
existing storage arena, with no optional GPU features or runtime changes.
As in Cycles, combined alpha storage accumulates transparency; it is not final
display alpha. Original CPU `integrator_shade_background` supplies the oracle.

The Linux gate covers 26 cases and 55,681 paths, including noncontiguous queues,
partial workgroups and 4,096 paths accumulating to one pixel. All 3,940,352
state comparisons and 3,833,856 film comparisons pass the existing tolerance
`5e-5 + 2e-4 * abs(reference)`. An initial run had 195 stricter float failures
at `1e-7 + 1e-7 * abs(reference)`, with maximum absolute error 0.000244141;
atomic accumulation order can change those counts. This is not bitwise parity.
Twelve rejection cases leave the film and queue counters unchanged, and Cycles
allocations return to zero after cleanup. Controls, camera and closest-stage
regressions run alongside it.

The SVM extension below handles selected nonconstant world shaders.
Sun forward/MIS, background MIS, volumes, shadow catchers, denoising, path guiding,
light/shadow linking and the background motion pass are explicitly unsupported
in this entry. Later surface and opaque-shadow progress is recorded below; full
direct lighting and transparent shadows remain open. The earlier standalone snapshot renderer's material
support is not yet connected to this registered shading entry.

The root [license inventory](../THIRD-PARTY-NOTICES.txt) records the filtered
source, independent atomic replacement and current dependency audit scope.
These development results do not certify future native packages.

## Native SVM world shaders

The background entry interprets Cycles' original typed SVM bytecode in WGSL.
Native Cycles compiles each graph and uploads its `svm_nodes` table unchanged;
the backend derives node sizes, field offsets and enum values from the same
compiled C++ headers. The per-path stack stores 32-bit words, preserving integer
values whose bit patterns would be NaNs when viewed as floats. It checks stack
initialization, bytecode bounds and a 65,536-instruction limit. Unsupported
opcodes report an error with a diagnostic mask.

The current subset covers 25 opcodes: shader/conditional jumps and termination,
scalar/vector constants, geometry and selected world texture coordinates,
scalar/vector math, conversions, clamp, vector components, checker and gradient
textures, gamma/invert/brightness-contrast, closure weights, mixed closures,
and background/emission accumulation. Derivative variants, image textures and
the rest of SVM are unfinished. This interpreter currently sets up background
shader data only; it does not establish surface or volume shader support.

The Linux x64 gate renders 20 nonconstant graphs compiled by Cycles, each at
64 x 48 pixels and one sample, through the original camera → closest → background
scheduler. A further 161 typed bytecode programs cover all 41 scalar operations,
30 vector operations and eight conversion kinds, conditional jump outcomes,
zero divisors, signed/zero/unit directions and inverse-trigonometric endpoints.
The original CPU background/SVM code receives identical state and bytecode.
Across 102,817 paths, all 25,948,160 state checks and 2,224,128 film comparisons
pass the existing `5e-5 + 2e-4 * abs(reference)` tolerance. The initial successful
run recorded 7,483 stricter float differences and maximum absolute error
0.0000610352; this remains approximate numerical parity. Ten invalid programs
are rejected with the expected diagnostic bits, unchanged single-path film and
queue counters. That check does not guarantee rollback of a multi-path batch.
Cycles allocation accounting returns to zero after cleanup.

This gate exposed an arcsine difference beyond the accepted tolerance on the
Intel GPU. Original CodeBrix adapters now use a Taylor series on a reduced
interval and half-angle identities for arcsine/arccosine. The comparison
tolerance was retained, and endpoint/threshold cases were added. WGSL permits
implementation-dependent accuracy within its specified limits; see the
[WGSL floating-point accuracy rules](https://www.w3.org/TR/2026/CRD-WGSL-20260921/#floating-point-accuracy).
The change is entirely in our generated shader; the shipped WebGPU binary
remains unchanged. This integrated SVM gate has run on Linux x64/Intel Vulkan
only. Android, other GPU vendors, shader-stack cost and performance still need
validation. The previews are clipped linear PPM images, not color-managed output.

## Native surface shader-data preparation

`wavefront_shader_data.wgsl` implements the static-triangle portion of Cycles'
`shader_setup_from_ray`. It reads the original intersection state, vertex
indices/positions, object transforms, flags, shader IDs and packed normal table.
It reconstructs the hit position, geometric and smooth normals, incoming
direction, backface flags, parameter tangents, compact ray differentials and
UV differentials. Vertex and corner normals use the pinned revision's
octahedral 32-bit encoding. Signed position/normal offsets are preserved.
Motion/other primitive types and invalid references are rejected explicitly.

The Linux gate compares every defined output field with the original CPU
function, including actual camera → closest-intersection hits and controlled
rays across nine objects. It covers flat/smooth/corner normals, shared instances,
nonuniform and mirrored transforms, transforms baked into vertices, all three
differential projection axes, backfaces, triangle vertices/edges, dense and
sparse inputs, zero work and signed offsets. Across 11 cases and 12,066 hits,
84,462 integer checks, 337,848 float comparisons and 1,576,960 unchanged path-state
checks pass. All 5,324 output guard bytes remain unchanged. Twelve malformed or
unsupported inputs are rejected before writing a result. Cycles allocation
accounting returns to zero. There are 451 differences at the stricter float
tolerance; maximum absolute error is 0.000000476837.

A portable replay harness executes the same compiled WGSL and a captured
1,314-hit native buffer set using the unchanged package runtime on four devices:

| Device | System | Result at existing tolerance | Stricter float differences |
| --- | --- | --- | --- |
| Linux Intel UHD | Linux x64 / Vulkan | Pass | 49 |
| Pixel 4 XL, Adreno 640 | Android ARM64 / API 33 | Pass | 3 |
| Samsung SM-X700, Adreno 730 | Android ARM64 / API 36 | Pass | 3 |
| HP laptop, Intel Xe | Android x64 / API 33 | Pass | 49 |

Each replay checks 36,792 float values, 9,198 integers and all 4,661,736 bytes
outside the output range. The maximum float error on each device is
0.000000476837. The driver compiles for Android API 33, and deployed/loaded
WebGPU binary hashes match the package. This is GPU kernel portability
evidence: native scene preparation still runs on Linux. The full Cycles
Android host, complete surface SVM coverage and surface-bounce scheduler
entry remain unfinished. The probe calls reusable shader-data functions;
it does not register a substitute for `integrator_shade_surface`.

## Native surface SVM evaluation

`wavefront_svm.wgsl` now evaluates selected surface programs using the same
native bytecode as the world interpreter. The GPU first constructs shader data
from original scene and intersection tables. It then sets up Lambert, Oren-Nayar,
translucent and transparent closures, holdout, emission, mixed/additive graphs,
selected surface texture coordinates and explicit normal updates. CPU-prepared
closure inputs are not substituted for this evaluation.

The Linux gate executes the original CPU `shader_setup_from_ray` and
`surface_shader_eval<KERNEL_FEATURE_NODE_MASK_SURFACE>` as its oracle. Twenty
Cycles-compiled graphs and fourteen typed test programs cover 8,874 evaluations
in 23 cases. All 603,432 integer checks, 7,463,034 float comparisons, 3,297,280
unchanged state checks and 2,944 guard bytes pass at the existing
`5e-5 + 2e-4 * abs(reference)` tolerance. There are 1,513 differences at the
stricter `1e-7 + 1e-7 * abs(reference)` tolerance; the maximum absolute error is
0.00000762939. These are tolerance comparisons, not bitwise float parity.

The cases include closure capacities 0, 1, 2 and 64; more than 64 requested
lobes; holdout flags after exhaustion; repeated transparent lobes with signed
weights; negative/tiny BSDF weights; termination, emission and shadow modes;
zero/explicit normals; dense/sparse indices and zero work. Roughness tests
straddle the Lambert/Oren-Nayar threshold and include values outside [0, 1].
RNG initialization reads the original packed 16-bit RNG offset. Undefined
holdout normal/sample-weight fields are omitted from the semantic comparison
and represented as zeros in the test record. All eleven unsupported/malformed
program or closure-storage checks report the expected error and leave output untouched. Cycles'
allocation accounting returns to zero.

The threshold tests exposed cancellation amplification in Oren-Nayar's
energy-compensation term. An original CodeBrix binary32 addition adapter
preserves separate rounding for its product sums using integer significands,
guard bits and ties-to-even rounding. Constants are explicitly binary32.
No CPU reference or comparison tolerance was changed, and no additional math
library or runtime modification was introduced.

The portable capture contains 1,020 evaluations of the twenty compiled graphs,
including near-threshold roughness. It passes on Linux x64, Pixel 4 XL ARM64
API 33, Samsung SM-X700 ARM64 API 36 and HP Android x64 API 33 using the unchanged
shipped runtime. Each replay compares 857,820 floats and 69,360 integers, verifies
all 3,655,680 closure scratch bytes against the output records, and checks that
12,018,384 bytes outside those two ranges remain unchanged. Maximum absolute
error is 0.00000762939 on every device. Strict float differences are 219 on Linux
and HP, 598 on Pixel and 627 on Samsung.

The initial function-local 64-closure array caused pipeline creation failures
on both ARM64 devices; Pixel's compiler reported register spilling. Closures
now occupy bounded per-path storage in the same GPU arena, with explicit bounds
and alignment checks, while retaining the 64-closure capacity. This change fixes
both drivers without changing WebGPU, weakening comparisons or reducing the
supported closure count. It also removes the large private result copy.
CPU tests verify the 64-lobe exhaustion case; this replay has mixed materials
with fewer live lobes, and is not a mobile 64-lobe stress benchmark.
The capture validates GPU evaluation from a Linux-prepared scene; it does not
establish Android native host support. This probe is not a registered surface
queue entry, BSDF sampling, a surface bounce, or a complete render. Image textures,
derivatives/bump, generated-attribute tangents, volume coordinates and other
closure families still require implementation; unsupported programs fail
explicitly. Production performance and shader compilation cost remain open.

## Native SVM texture, colour and utility nodes

`wavefront_svm_nodes.wgsl` translates the pinned `kernel/svm` node bodies for
32 further opcodes, sharing the surface and world interpreter:

| Family | Opcodes and modes |
| --- | --- |
| Procedural textures | `NODE_TEX_NOISE` (1-4D; fBM, multifractal, hybrid, ridged, hetero terrain; detail, roughness, lacunarity, offset, gain, distortion, normalize, colour), `NODE_TEX_VORONOI` (1-4D; F1, F2, smooth F1, distance to edge, n-sphere radius; Euclidean, Manhattan, Chebychev, Minkowski; fractal octaves, normalize), `NODE_TEX_WHITE_NOISE` (1-4D), `NODE_TEX_WAVE` (bands/rings, every direction and profile, distortion), `NODE_TEX_MAGIC` (depth 0-10), `NODE_TEX_BRICK` |
| Mapping and ranges | `NODE_MAPPING` (point, texture, vector, normal), `NODE_TEXTURE_MAPPING`, `NODE_MIN_MAX`, `NODE_MAP_RANGE` and `NODE_VECTOR_MAP_RANGE` (linear, stepped, smoothstep, smootherstep, clamp) |
| Colour | `NODE_MIX` (legacy), `NODE_MIX_COLOR` (all 20 blend types, factor/result clamps), `NODE_MIX_FLOAT`, `NODE_MIX_VECTOR`, `NODE_MIX_VECTOR_NON_UNIFORM`, `NODE_HSV`, `NODE_SEPARATE_COLOR`/`NODE_COMBINE_COLOR` (RGB, HSV, HSL), `NODE_RGB_RAMP`, `NODE_CURVES`, `NODE_FLOAT_CURVE` (inline tables, interpolation/extrapolation), `NODE_BLACKBODY` |
| Shading information | `NODE_FRESNEL`, `NODE_LAYER_WEIGHT`, `NODE_VECTOR_ROTATE`, `NODE_VECTOR_TRANSFORM` (world/object/camera, motion-aware), `NODE_NORMAL`, `NODE_OBJECT_INFO`, `NODE_CAMERA`, `NODE_SCENE_TIME`, `NODE_LIGHT_PATH` |

Each family is a scene-driven specialization region (`SVM_NODE_*` feature bits
35-52 in `pipelines.h`; bits 30-31 are reserved for the shadow-terminator lane; shared helpers sit in `SVM_NODES_*` regions kept when
any user is reachable). The census also walks ramp/curve tables. A scene that
uses none of these nodes compiles byte-identical modules to the previous tree;
its handlers and their layout/enum constants are removed textually.
`NODE_LIGHT_PATH` serves ray-type flags, backfacing and ray length in every
surface, background and shadow evaluation, and the bounce depths in the
surface and background stages (the host adds `PATH_RAY_EMISSION` there); the
depths in shadow evaluations and every output in volume evaluations come with
bit 77 (open item 173). The deferred opcodes report unsupported (error 2); invalid node
parameters report error 16 and truncated ramp tables error 4.

Exactness. The x86-64 oracle compiles the SSE4.2 branches of `noise.h` and
`util/math_float*.h`; the WGSL follows their association (vector fade, lane
order of Perlin interpolation, truncating float3/float4 `fmod`, exact scalar
`fmodf`, `dpps` dot order). Hashes are wrapping 32-bit integer Jenkins/PCG
code with a nearest-even integer-to-float conversion. Products that the host
rounds before an addition in noise, distortion, hash offsets and wave go
through `rounded_add`, so a driver cannot contract them into a fused
multiply-add: before this, high-octave and distorted noise differed by up to
1% on Intel. Hashes of float bits (white noise, 1D Voronoi) and high-octave
noise amplify a one-ulp input difference, so the SVM gate quantizes texture
coordinates to 1/64 (exact on both sides); the render variant keeps raw
positions with well-conditioned parameters. Magic texture at depth 9-10 with
distortion 1.6 exceeds the tolerance on a few paths (GPU `sin`/`cos` accuracy
amplified by the chain) and is gated at distortion 1.0. Cycles'
`make_float4(float3)` sets w to 1, so the 3D Voronoi W output is 1/scale.

`native/tools/nodes_gate.py` builds `codebrix_cycles_nodes_{svm,world,render}_gate`
(fixture `nodes_fixture.h`) and runs each with specialization on and off:

- SVM: 60 Cycles-compiled graphs and typed programs for every opcode and mode
  (394 cases, 29,715 evaluations, 2,020,620 integer and 51,614,955 float
  checks) against original `surface_shader_eval`; 10,985 strict differences,
  maximum absolute error 9.67e-5; 31 rejections (11 shared + 20 node cases).
- World: 20 compiled worlds (43 opcodes) through the original camera →
  closest → background scheduler, 2,224,128 film checks, 7,754 strict
  differences, maximum 6.10e-5.
- Render: independent CPU image, bitwise repeat and capture with 61 surface
  shaders, 144 stages, 146,933 paths; maximum stage error 7.73e-5 (0.51 of the
  practical bound), 4,208 strict image differences, maximum image error 1.75e-4.
- Specialized and unspecialized films and world images are bit-identical. At session close the
  node render and the worlds still are; the SVM probe is validated specialized only (open item 11).

Compile cost (Linux Intel UHD, cold): a render scene using every node family
compiles `prepare_surface` in about 25 s and `shade_background` in about 15 s
specialized. The unspecialized module grows: inlined `prepare_surface` 1.30 MB
→ 1.88 MB and `shade_background` 1.35 MB → 1.94 MB; unspecialized compiles take
92-102 s and 20-26 s (38 s and 5 s before). Glass, render and world scenes compile
byte-identical modules (the glass film is unchanged by the nodes) with unchanged compile times. Scene specialization, already required on
Android, keeps other scenes unchanged. Device results are in "Materials on the devices and scene-specialized
probe modules" below.


### Wavelength and wireframe (M3, 2026-10-20, Linux)

Two further opcodes run in the same interpreter, each in its own
specialization region after the reconciled table (`SVM_NODE_WAVELENGTH` bit 53,
`SVM_NODE_WIREFRAME` 54; bits 30-31 stay reserved for the shadow-terminator
lane, Principled uses 32-34 and the nodes above 35-52). Scenes without them
compile byte-identical modules.

- `NODE_WAVELENGTH` (`wavelength.h`, `svm_math_wavelength_color_xyz`): the
  pinned `cie_color_match` rows are switch constants (no private array and no
  new table upload); truncation, the extrapolated (-1,0) row range, the zero
  colour outside the table and NaN follow the host; `xyz_to_rgb` reads
  `film.xyz_to_r/g/b`.
- `NODE_WIREFRAME` (`wireframe.h`): triangle corners come from the existing
  vertex tables (motion triangles included) and the object or motion
  transform of the shading point; pixel size uses the compact `dP`
  differential; bump offsets (centre/dx/dy) are honoured. World and volume
  evaluations have no primitive and return 0, as on the host.

`native/tools/nodes_gate.py` now covers 63 compiled graphs, the typed
wavelength (11) and wireframe (12) programs, 32 rejections and 22 compiled
worlds. The render variant keeps the 60-triangle scene with the wavelength
graph in a visible slot and leaves wireframe out: wireframe is a step function
of the hit point, which the independent CPU image reproduces only to the last
bits (it is gated by the SVM gate on identical hit inputs and the world gate).

`NODE_TEX_GABOR` was ported and passed the node SVM, world and render gates,
but with its code present the unspecialized SVM probe module (which every SVM
gate compiles whole) made the Intel Mesa 25.0.7 driver mis-evaluate Principled
paths (SVM stack error 8, wrong closure values or a lost device in
`principled_svm`; a stubbed Gabor body passes). It was therefore not shipped.
Update (lane L, 2026-10-22): the cause is the Intel Mesa 25.0.7 16-bit
instruction/register limit, and Gabor now ships on the scene-specialized path
("Linux reference fixes on the updated Mesa"). `NODE_RADIAL_TILING` stays
deferred; AOV output needs a render-buffer path from the SVM evaluation.

### Bump stages and derivative variants (M4, 2026-10-20, Linux)

The bump node and the dual-number derivative variants run in the same
interpreter (`wavefront_svm_derivatives.wgsl`; mapping variants in
`wavefront_svm_nodes.wgsl`), each in its own specialization region after the
M3 table: `SVM_NODE_BUMP` bit 55, `SVM_NODE_BUMP_STATE` 56,
`SVM_NODE_GEOMETRY_DERIVATIVE` 57, `SVM_NODE_TEX_COORD_DERIVATIVE` 58,
`SVM_NODE_VALUE_DERIVATIVE` 59 (value f/v, conversion, separate/combine
vector), `SVM_NODE_VECTOR_MATH_DERIVATIVE` 60, `SVM_NODE_MAPPING_DERIVATIVE` 61;
`SVM_DERIVATIVE_ANY` holds the shared dual helpers. `SF_ALL=(1<<62)-1`; bits 62
and 63 are the last free bits of the 64-bit mask.

- `NODE_SET_BUMP` (`displace.h`): the surface normal is perturbed from the
  centre/dx/dy heights with `differential_from_compact(Ng, dP)` (or the saved
  full differential), strength, distance, invert and object space. Background
  evaluation stores zero, as the host background node mask has no bump feature.
- `NODE_ENTER/LEAVE_BUMP_EVAL` (`bump.h`) save and restore P and dP, and the
  undisplaced-position branch moves the shading point to
  `ATTR_STD_POSITION_UNDISPLACED` with its full differential saved for
  `NODE_SET_BUMP`. It is ported with true displacement (the
  `SVM_BUMP_UNDISPLACED` region, bit 142). Only a Both displacement shader
  requests that attribute (`Shader::update`), and a scene with one compiles the
  region (bit 142 comes from `SD_HAS_BUMP_FROM_DISPLACEMENT`), so the error-16
  fallback of a module without it is not reached.
- Derivative variants keep (value, d/dx, d/dy) in adjacent stack slots and
  apply the first-order bump offsets. Geometry: P/N/Ng/I/uv (tangent reports
  16). Texture coordinates: object, normal (smooth `triangle_smooth_normal`
  with the du/dv taps; motion-triangle smooth normals report 16), reflection,
  camera, window, object-with-transform and dupli outputs; the plain and
  derivative opcodes share one `svm_texco` call site. Vector math: all 28
  operations with the `math_dual.h` product, quotient and chain rules.

`native/tools/nodes_gate.py` now covers 65 compiled graphs (graphs 63/64:
procedural bump from a geometry-position height and from an object-coordinate
height with linked normal, invert and object space), 112 new typed programs
(geometry 30, texture coordinate 32, value/conversion 3, vector math 28,
mapping 6, set bump 10, bump state 1) and 23 compiled worlds (world 22: bump
in a background). The render variant is unchanged.

Opcode coverage at session close, computed from the `case` labels of the merged
WGSL dispatch (plus `NODE_END`) against `compatibility/opcodes.json` (111
entries; `NODE_NONE`, `NODE_PAD1` and `NODE_NUM` are not opcodes): 89 of the
108 opcodes are implemented. Not implemented: set displacement, displacement,
vector displacement, volume coefficients, Principled volume, particle/hair/point
info, sky, Gabor (withheld), light falloff, IES, radial tiling, bevel, ambient
occlusion, raycast and the three AOV opcodes.

Intel Mesa 25.0.7: with these handlers present the whole unspecialized SVM
probe module compiles for about 9 minutes and then mis-evaluates unrelated
graphs (SVM error mask 24 on the noise graphs), the class seen with Gabor. The
SVM probe gates therefore use the scene-specialized probe module ("Materials on
the devices and scene-specialized probe modules" below): `nodes_svm` compiles
only the regions its uploaded programs reach, and `refresh_probe` rebuilds the
module when typed programs reach a further region. The specialized results equal
those of the earlier probe feature mask. Unspecialized modules were an open item
(see "Session close: specialization-off status" below); the superset mode of lane
L replaces them for the on/off check ("Linux reference fixes on the updated Mesa").

## Build and reproduce

Use the pinned source/dependency setup from the prototype instructions, then:

```sh
python3 native/tools/device_gate.py run
python3 native/tools/camera_queue_gate.py run
python3 native/tools/closest_queue_gate.py run
python3 native/tools/background_queue_gate.py run
python3 native/tools/svm_world_gate.py run
python3 native/tools/shader_data_gate.py run --android
python3 native/tools/svm_surface_gate.py run --android
python3 native/tests/test_webgpu_audit.py
```

The build uses a separate CMake directory, `native/work/cycles-build`. A
generated overlay changes three upstream files: the device enumeration,
factory/discovery functions and report name. The reference checkout remains
clean. The exact patch, generated files, compiler commands, source snapshots,
reference helpers, package audit and results are saved in
`evidence/device-queue`; `device_gate.py archive` creates this checkpoint once
and refuses to overwrite it. No native dependency binaries are archived.
The camera runner also rebuilds and reruns the control gate. Its separate
`camera_queue_gate.py archive` checkpoint is `evidence/camera-queue`, with source
hashes, original reference headers, compiler commands, runtime identity and
both test reports. It also refuses to overwrite an existing checkpoint.
`closest_queue_gate.py run` includes both previous gates, then the closest-stage
checks. Its `archive` command creates `evidence/closest-queue` once, including
the generated shader/translation evidence, original reference headers and all
three reports. The reference checkout remains unmodified.
`background_queue_gate.py run` includes those three gates before checking
background shading and native film. Its `archive` command creates
`evidence/background-queue` once, including the root provenance/license records,
generated shaders, reference headers and four sets of results. It saves hashes
of the native dependencies, not their binaries.
`svm_world_gate.py run` includes all four preceding gates and the six runtime
audit tests, then checks the SVM extension. Its `archive` command creates
`evidence/svm-world` once, with the original SVM headers, generated shaders,
native bytecode/previews, license records and all five test reports. Earlier
checkpoints remain unchanged.
`shader_data_gate.py run` includes those five gates, checks surface shader data
and runs a Linux buffer replay. Add `--android` to replay on the three connected
devices listed above. Its `archive` command creates `evidence/shader-data` once.
That checkpoint includes the captured arena, parameters and original CPU
results, plus each device's result records, source/runtime hashes and all six
native gate reports. The large input arena and replay records are compressed;
the manifest explains how to reconstruct and hash each complete output arena.
No executable or native dependency library is copied into the checkpoint.

The package remains `CodeBrix.WebGpu.Native.MitLicenseForever` 1.0.290.1433.
During this gate the sibling repository received an external documentation
change in `include/codebrix_wgpu_procs.rs`: an updated Rust inclusion example.
All nine native binaries and every C header still match the NuGet archive and
cache. The new builder explicitly permits only whole-line comment differences
in that unused Rust helper; it records both hashes and the exception. Package
cache bytes must still match the archive exactly. Rust code, C-header and
native-binary differences still reject the build; six audit tests verify these
boundaries. Earlier builders retain their strict all-files identity check.

## Native static-triangle attributes

`attribute_gate.py` extends native scene-table transport and the surface SVM
interpreter with named/standard attribute lookup, 64-bit identity, object-map
chains, signed offsets and checked table access. Object/mesh/face/vertex/corner
values include float/float2/float3/float4, packed normals and byte colors. Native
Rec709 conversion, UV seams, generated-coordinate fallback, interpolation,
attribute bump offsets and stored derivatives are compared with unmodified CPU
`shader_setup_from_ray` and `surface_shader_eval`.

The Linux gate has 49 Cycles-compiled graphs and 436 typed programs, 437 cases /
6,408 evaluations (with the quaternion and spherical-harmonics kinds of item 260;
the error figures below were measured before them), seven rejected malformed/unsupported inputs, unchanged state
and output guards, and zero Cycles allocations after cleanup. Maximum absolute
error is 1.78814e-7; 17 component differences exceed the strict diagnostic bound.
The captured 49-graph workload has 1,176 evaluations; the derivative/rejection
programs currently execute only on Linux.

A complete native 64x48/8-spp UV-checker scene exercises 156 stages / 135,912
paths, five bounces and three transparent bounces. Its independent CPU film
passes the existing `5e-5 + 2e-4 * abs(reference)` criterion and the GPU repeat
is bitwise identical, with no shared-edge equivalence. Maximum absolute film
error is 0.000137329; 840 components exceed the strict diagnostic bound.
This is procedural shading through native UV attributes, not image sampling or
original glTF material fidelity. Existing synthetic/clay regressions also pass.

```bash
python3 native/tools/attribute_gate.py run
python3 native/tools/attribute_gate.py collect
python3 native/tools/attribute_gate.py archive
```

`run` includes the existing regression chain and replays both the native graph
capture and complete UV-render commands on Linux, Pixel, Samsung and HP Android.
Each replay checks runtime identity, original CPU output and immutable scene
bytes; the complete render also verifies every scheduler readback. `collect`
checks existing results without rerunning passing workloads. `archive` creates
`native/evidence/native-attributes` once and refuses to overwrite it. The first
capture invocations were recorded after direct execution while the collection
driver was being implemented; their invocation metadata states this explicitly.

Other geometry domains, matrix/volume consumers, production image coverage, general bump
state and full native Android hosts remain unfinished. Strict discrepancies are
retained, and no all-feature or all-RID completion claim is made.

## Resident native images

The resident image backend now stores native `device_image` pixels in the same
bounded GPU arena and publishes Cycles `KernelImageInfo` plus checked allocation
bounds. Logical texture/UDIM descriptors remain native Cycles tables. ImageManager
continues to prepare pixels; the WebGPU backend does not replace host decoding
or conformance. Queue initialization and image updates publish current descriptors,
and image frees remove their ownership records. Large scenes remain bounded by
the single storage-binding arena; sparse and tiled cache paths remain unfinished.

`image_gate.py` validates eight resident formats (float/half/byte/ushort, scalar
and RGBA), nearest/linear/cubic/Smart filters and repeat/extend/clip/mirror modes.
The native ImageManager fixture has 128 images/compiled graphs. Original CPU
sampling covers 115,650 cases, including boundaries, negative coordinates,
UDIM hits/misses, HDR, alpha unassociation and compressed-sRGB decoding. Fourteen
malformed-input cases check descriptor/range/format/coordinate errors, explicit
tiled-cache rejection and untouched output. Another 176 typed programs exercise
flat/sphere/tube/box image projections, both environment projections, color/alpha
outputs, and derivative opcodes. Resident images follow native non-mip sampling;
this is not proof of tiled footprints, stochastic mip selection or cache retries.

The initial Linux sampling comparison passes the unchanged absolute/relative
criterion. Its largest absolute difference is 0.328125 at CPU value 225665.84375
(after HDR/near-transparent unassociation and sRGB conversion); the largest
ratio to the allowed error across the corpus is 0.00727692016. Strict failures
remain recorded. The graph/typed corpus has 1,824 evaluations and retains its
strict discrepancies. The complete `--images` native render compares independent
CPU film and exact GPU repetition. `image_gate.py run` includes the complete
attribute/prior-render regression chain and four-device sampler, graph and full
render replay; `collect` rechecks saved evidence; `archive` refuses to overwrite
`native/evidence/native-images`.

All four devices pass the 115,650-case sampler and 768-evaluation native graph
captures. The typed projection/derivative and malformed-input programs currently
execute on Linux only. The complete native image render has 155 stages and
136,029 path invocations, with bitwise-identical Linux GPU repetition and no
shared-edge equivalence. Its recorded loop passes on Linux x64, Pixel API 33,
Samsung API 36 and HP Android x64 API 33: 890 commands, 377 dispatches and 342
exact scheduling readbacks per replay. The maximum independent CPU-film error is
3.67164612e-5 on Linux/HP and 3.05175781e-5 on Pixel/Samsung. Strict image failures
remain (2,202 / 2,205 / 1,844 / 1,850, respectively). All scene bytes remain
unchanged and every path terminates. Earlier attribute, selected-material and
clay-bench regressions also pass. The [image checkpoint](evidence/native-images/validation.json)
contains these results and fresh earlier regressions; historical checkpoints are
preserved. Android results establish GPU command replay, with native Android
Cycles hosts still pending.

```bash
python3 native/tools/image_gate.py run
python3 native/tools/image_gate.py collect
python3 native/tools/image_gate.py archive
```

These initial fixtures use generated input pixels through native ImageManager.
The next section extends validation to encoded file inputs and replacements.
Production OCIO configurations, additional file/animation/UDIM coverage, broader
edit and resize stress, sparse 3D images, tiled cache residency, original
ForestCommunity materials, general closures and native Android hosts remain open.

## File-image and replacement validation

`native/tools/image_file_gate.py` exercises the existing native ImageManager and
reviewed OIIO/OCIO build with eighteen encoded PNG, JPEG and OpenEXR fixtures.
One through four channels, byte/ushort/half/float precision, five alpha modes and
five color selections produce 450 parameter variants. Its original OCIO matrix
configuration is validated, serialized and loaded from disk. Known source pixels
also verify lossless decoding, channel expansion, image orientation and the
matrix conversion independently of the CPU sampler; JPEG remains a lossy-codec
transport comparison, with no exact pre-encoding pixel claim.

Sixteen native replacement cycles change dimensions and precision while an old
image read is queued. Each verifies the old result, the newly loaded pixels,
native handle deduplication, logical descriptor reuse, animation-frame update
signals and unchanged unrelated image storage. This tests replacement by native
handle release/re-add, not a completed host application edit API. Both `<UDIM>`
and `<UVTILE>` filename patterns build native three-tile mappings. Missing and
corrupt inputs retain the original missing-image behavior. Cleanup leaves zero
Cycles allocation bytes and no image owners or image-info/bounds tables.

The Linux gate checks 154,931 samples, including 34,483 known lossless texels
(maximum error 5.96046448e-8). The final 116,352-case snapshot is the four-device
GPU replay corpus, now passed on Linux, Pixel API 33, Samsung API 36 and HP Android
x64 API 33. Actual file decoding, OCIO setup, replacement/lifetime and
known-texel assertions currently execute on Linux only. Recorded diagnostics
separate very large HDR values after near-zero-alpha unassociation/sRGB conversion
from ordinary-color errors; the same absolute/relative tolerances apply.

The TIFF plugin remains deliberately excluded by the reviewed dependency profile;
this gate records that gap rather than enabling excluded implementation code.
A compatible TIFF/LZW path and other unavailable format paths remain required.
No dependency revision or imported implementation was added for this work.
Production OCIO configurations, cache/mip residency, broader animation/lifetime
stress, original material renders and all native platform hosts remain open.

```bash
python3 native/tools/image_file_gate.py run
python3 native/tools/image_file_gate.py collect
python3 native/tools/image_file_gate.py archive
```

`archive` creates `native/evidence/native-image-files` once, preserving file
fixtures, the OCIO configuration, captures, replay arenas and test sources. Prior
native-image rendering evidence remains separately frozen; the collector checks
identity of its native implementation and four earlier native executables for
that historical checkpoint. After renderer edits, the normal gate supplies a
fresh image/attribute/render regression chain with matching source hashes.
For separate collection after that fresh regression, use
`python3 native/tools/image_file_gate.py collect --regression native/work/images/validation.json`.
Without that option, the standalone file gate retains its original strict
renderer-identity requirement and rejects changed renderer binaries.
The [file-image checkpoint](evidence/native-image-files/validation.json) records
the results and explicit proof limits.

## Native normal maps and tangents

`python3 native/tools/normal_gate.py run` checks native static-triangle
normal-map spaces (tangent, object, world and Blender object/world), both green
channel conventions, original/displaced base normals, strengths below zero and
above one, missing attributes, zero colors and out-of-range finite colors.
Native Mesh tangent generation supplies standard/named UV frames. Shared mesh
instances, nonuniform/mirrored transforms, front/backfaces, flat/smooth/corner
normals and separate undisplaced normals feed the original CPU SVM comparison.
Radial/UV tangents include analytic dx/dy and FLOAT2/FLOAT3 attribute consumers.

The Linux corpus has 48 compiled graphs, 398 typed programs and 10,704 surface
SVM evaluations. Ten malformed/degenerate cases must set an error without writing
an output record. A degenerate plain tangent produces nonfinite values in the
original implementation; this backend explicitly rejects it. The derivative
zero-frame semantics are separate. Full bump state, motion and other geometry
remain open. No original asset material-fidelity claim is made.

The gate also runs a complete 64x48, 8-sample native image-normal-mapped render,
checks independent CPU film, repeats the GPU film bitwise, and replays the graphs,
selected nonzero tangent derivatives and full recorded render on four GPUs.
It reruns previous image/attribute/render gates and file-image checks following
renderer edits. `collect` rechecks existing results; `archive` freezes
`native/evidence/native-normals` once. Android replay validates the recorded GPU
work; native Android Cycles hosts remain pending. Strict diagnostics are retained
alongside the unchanged 5e-5 + 2e-4*abs(reference) acceptance criterion.

## GGX reflection work in progress

The current GGX reflection changes are not a frozen rendering checkpoint. The
native setup corpus passes 167 cases and 16 malformed-input rejections. The
earlier full native render stopped on a sharp-GGX PDF comparison. At the retained
stage-6 input, a one-step difference between host `cosf` and correctly rounded
binary32 cosine changes the sampled half-vector enough to exceed the unchanged
PDF tolerance. The original CPU reference and acceptance limits remain intact.
The corrected bounded adapter now uses the MIT option of Arm Optimized Routines
v25.01, pinned at 3752b981a6f3b89b5468476a87568a29fd9e0822. The four original
source/data files and selected MIT grant are retained under
`third_party/arm-optimized-routines`, with hashes/license basis in
`third_party/arm-math-import.json`. Original CodeBrix two-component arithmetic
evaluates the polynomial in WGSL without requiring binary64. This adds no linked
math library. `tools/arm_math_source.py` verifies the subset before native builds
and source auditing; root and native notices retain Arm attribution.

Its development backend passes the unchanged full native gate (149 stages /
140,006 paths, independent CPU film and bitwise repeat) and all 34,838 scalar
checks on four GPUs. The integrated build still requires fresh native/device and
broader regression validation. `native/tools/native_trig_gate.py` supplies a
larger corpus with independent platform `sinf`/`cosf` calls. The original Taylor
adapter and its rounded-binary64 gate remain separate.

The composed surface shader also exposed execution-layout sensitivity on the
tested Linux Intel GPU: size 64 reproduces incorrect packed state and ray
directions. Its size-1 variant passes Linux and Samsung, but HP aborts in the
vendor compiler and Pixel exceeds the 600-second test timeout. The current path
therefore separates preparation/closure evaluation (size 64) from sampling and
state updates (size 1), with a 208-byte GPU-private record per invocation. The
ready word is cleared before validation and set only after the complete record
is written. The native scheduler retains one surface operation and its existing
queue transitions; no CPU readback connects these two GPU dispatches.

The captured split, including the actual native-generated module, passes all
77,824 integer checks, 110,592 float comparisons, film, queue and guard checks on
Linux, Pixel, Samsung and HP with unchanged package binaries. Strict differences
remain reported. The current native GGX bounce gate passes 22 valid cases /
21,420 paths and 21 invalid-input checks. The generic bounce gate passes 18 valid
cases / 17,340 paths and the same 21 rejections. These results predate the newly
integrated native trig adapter. Broader regression
and performance assessment remain open. A retained branchless arithmetic variant
fails Linux, so it is not the production default. Working diagnostics are under
`native/work/microfacet`; older immutable evidence describes its own source pins.

Global closure capacity now requires 1..MAX_CLOSURE, matching native Scene's
minimum of one. The previously injected global-zero positive case can leave the
CPU with a BSDF flag but no allocated closure, making sampling undefined. All
1,020 original paths are retained as a rejection case, with the same flags,
weights, film allocation and queue counts; every path field, film value and
counter must remain unchanged. Minimum-capacity-one and local zero-storage SVM
evaluation remain covered. This reclassification leaves historical evidence
intact and does not change numerical acceptance.

A complete image diagnostic records exactly one practical state-float mismatch
(the PDF above), zero integer-state mismatches and zero CPU/GPU queue-count
differences over 149 stages / 140,006 path invocations. Its independent CPU film
passes the existing tolerance, with maximum error 1.90735e-6 and 173 strict
differences; repeated GPU film is bitwise identical. It explicitly reports
`diagnosticOnly=true` and `stageGatePassed=false`. Four-device replay of this fixed
capture checks scheduling and film; it cannot establish the failed stage gate.
Single-kernel replay now allows 600 seconds by default, matching full-render
replay, after Pixel exceeded the previous 180-second compilation/execution limit.

Dispatch sizes are explicit in native recording and replay. Command-stream v2
adds kind 5: the existing three-word header contains kind, entry and invocation
count, followed by a workgroup-size word and the 128-byte parameter block. Kind 3
retains its original implicit size 64, so v1 captures remain replayable. Entry 5
selects `prepare_surface` from `surface.wgsl`; entry 4 selects `shade_surface`.
Tests
cover an actual size-1 surface dispatch, old and converted full-render captures,
invalid sizes/grid counts, truncated records and unknown command kinds. Expected
scheduling readbacks remain assertions and are never injected into GPU state.

## Next integration

The earlier bounded surface-bounce and complete scheduler-loop checkpoints pass
for their recorded sources and fixtures; GGX reflection has since passed bounded
native-render regressions. Point/sun NEE and shadow-path creation now have bounded
native-render coverage below. Next are transparent shadows, remaining emitters,
forward/MIS and broader rendering features.
Use the existing Linux and Android hosts for relevant feature regressions.
The maintainer's 2026-10-19 priority defers additional platform ports and release packaging
until rendering functionality is complete, unless a concrete feature needs them.
The existing WGSL rendering functions provide tested behavior to adapt, but
the existing complete-path shader must not be disguised as those individual
kernels. Queue transitions, counters, shadow-path creation, film writes and
compaction need end-to-end comparison through the original scheduler.

Full session rendering, texture bindings, other GPU platforms, large scenes,
shared-device handoff and final NuGet/RID packaging remain unfinished. All
unimplemented kernel IDs currently produce a named error rather than a
fallback render. Full rendering parity remains the objective.

`svm_surface_gate.py run --android` includes the prior six native gates and the
surface evaluation comparisons, then replays the compiled material capture on
Linux and the three connected Android devices. Its `archive` command creates
`evidence/svm-surface` once, preserving capture/replay data, input hashes,
reference sources and prior-gate reports. It never overwrites checkpoints or
archives a complete upstream checkout or native dependency binaries. All such
evidence remains subject to the release review in `../docs/RELEASE-LICENSE-PLAN.md`.

## Registered opaque shadow stages (2026-10-19)

The registered queue now implements `INTEGRATOR_INTERSECT_SHADOW` and
`INTEGRATOR_SHADE_SHADOW` for opaque static triangles and native instances.
Originating and light primitives are excluded by their native object/primitive
identities. The stages preserve native shadow-state and queue-counter semantics
and write combined, adaptive auxiliary, light-group and surface direct/indirect
film passes. Transparent shadows, volumes, AO, shadow linking and shadow catchers
remained explicit errors at this checkpoint. This initial shadow-stage checkpoint preceded the
point/sun light-sampling and shadow-state integration recorded below; stage tests
alone do not prove a complete direct-light render.

A boundary test exposed ordinary WGSL division rounding an exact depth of 4 to
3.999999761581421. The existing binary32 rounding helper now computes BVH inverse
directions and generated triangle depth division. This preserves ray bounds;
the original failed decision and independent scalar probes are retained.

Run the shadow stage and affected traversal/GGX regressions with a new output
folder:

```bash
python3 native/tools/shadow_gate.py --output native/work/shadow-check-local
```

The initial successful run is `native/work/shadow-stages/linux-v4/validation`.
It passes 60 cases/3,846 paths against unmodified original CPU shadow kernels,
with 1,204,320 exact state checks, 1,111,680 film-component checks and 18 invalid
case rejections. Shadow film comparisons have zero strict differences, maximum
absolute error 5.960464477539063e-8. Existing closest-intersection and GGX full
render regressions also pass; closest-stage strict floating diagnostics remain
reported separately.

`native/work/shadow-stages/android-v1/validation` records the same native test
on Pixel ARM64, Samsung ARM64 and HP Android x64: all pass with the same coverage
and film-error results through unchanged shipped WebGPU binaries. These isolated
feature builds reuse the existing reviewed Android dependency prefixes. Payload,
compiler/header/archive and ELF reviews pass; no new platform port or release
package is implied. Full direct-light and transparent-shadow integration remains
required.

The recorder/replayer now includes shadow intersection and shading as pipeline
IDs 6 and 7. Captures using these entries have format `native-command-stream-v3`
and include `shadow.wgsl`; existing v1/v2 captures retain their original pipeline
IDs and shader requirements. Capture metadata records film stride, workload and
shadow queue bounds. Validation checks all shadow paths terminate and compares
every film pass against the original CPU reference. A shadow-stage replay is
reported separately from a full render. `shadow_gate.py` now records and replays
one direct and one indexed shadow batch on Linux as part of its acceptance run;
both pass in `native/work/shadow-capture/linux-v1`, alongside the original shadow,
closest-intersection and GGX render gates. Each replay verifies four scheduling
readbacks, all 4,096 shadow slots terminated and 9,264 film components, with zero
strict film differences.

`native/work/shadow-capture/compatibility-v2` passes nine additional replays:
historical v1/v2 and the current render capture on Linux, plus both shadow batches
on Pixel, Samsung and HP Android. The shadow batches have zero strict film
differences on all devices, maximum absolute error 5.960464477539063e-8.
Historical full-render strict diagnostics remain reported (1,230 v1 and 173 v2);
their practical image criteria pass unchanged. Altering an expected scheduling
readback is rejected, as is a nonterminal shadow slot. Source, binary, runtime and
capture input hashes remained unchanged throughout validation. These Android
runs are command replay; the separate native-host shadow proof above remains the
native execution evidence. An initial work-runner import-path error is retained
with its original source/log; the corrected compatibility run passes.

## Native point/sun next-event estimation (2026-10-19)

The native surface stage now samples the original light CDF and point/sun records,
evaluates supported diffuse/translucent/GGX mixtures, applies light termination,
and allocates shadow paths through the original native scheduler. Point lights
support zero radius, disk and sphere geometry; sun lights support finite cones.
Constant emission, cast-shadow switches, bounce limits and existing shadow film
passes use native semantics. CPU table copies only validate capabilities; GPU
kernels perform the rendering work.

Full forward/MIS, light trees, triangle/area/spot emitters, nonconstant light
shaders and transparent shadows remain explicitly unsupported (smooth
shadow-terminator offsets were added in Phase E3; see below). These remain required work. The direct-light contribution
is generated by native scene preparation and WGSL kernels without changing the
shipped WebGPU library.

```bash
python3 native/tools/lighting_gate.py --output native/work/lighting-check-local
```

`native/work/direct-light/linux-v4` passes eight 32x24, 8-sample scenes against
unmodified original CPU integrator/shadow kernels. The test exercises 29,527 CPU
reference shadow paths (2,707 blocked, 26,820 visible) and 49,152 film comparisons,
with maximum absolute error 8.344650268554688e-6. All practical comparisons pass;
5,616 strict differences remain reported. Seven scenes repeat bitwise; the
light-termination scene has six differing repeated GPU components, maximum
1.1920928955078125e-7. This is not a determinism fix or a strict-parity claim.

All eight complete native command streams replay successfully on Linux, including
shadow allocator readbacks and terminal main/shadow queues. Existing shadow,
closest, surface, background and GGX render regressions pass; their strict
numerical diagnostics remain intact. Earlier failed fixture/reference-wrapper
runs and the test scheduler overload mistake are retained in linux-v1/v2/v3.
The corrected test uses the full native scheduling method, including shadow
compaction and allocation bookkeeping.

Actual native tests on Samsung ARM64 API36 and HP Android x64 API33 pass all eight
scenes and 49,152 film comparisons per device, with byte-identical generated WGSL.
Samsung reports maximum image error 6.020069122314453e-6 and 2,342 strict
differences; HP reports 8.344650268554688e-6 and 5,584 strict differences. Both
exercise the same 29,527 reference shadow paths as Linux and leak no native
allocations. The light-termination scene repeats with five differing components
on Samsung (maximum 2.384185791015625e-7) and eight on HP (1.1920928955078125e-7).
Other scenes repeat bitwise.

Pixel ARM64 API33 timed out after 900 seconds in its first GPU scene, after the
CPU reference film completed. The Android coordinator is retained as failed in
`native/work/direct-light/android-v1`; this feature is not yet validated on Pixel.
Separate post-timeout review confirms unchanged source/binary/runtime pins.
The process is absent and its CPU film is retained. Pipeline timing diagnosis is
underway; no numerical acceptance criteria were loosened. The first diagnostic
attempt rejected a stale existing replay binary before device execution; the
next diagnostic builds an isolated current harness. These are functionality
tests on existing RIDs, with no new platform or release-package claim.

## Native perspective camera motion

The camera entry now reads Cycles' native decomposed camera-motion array and
shutter inverse-CDF table. WGSL performs translation/rotation/scale interpolation,
perspective FOV motion and top-to-bottom rolling shutter, including durations
zero and one. Native scene preparation still computes the decomposed transforms
and shutter table. Existing object/deformation-motion and curve guards remain;
this is camera motion against static triangle geometry, not complete motion blur.

`python3 native/tools/camera_motion_gate.py --output NEW_DIRECTORY` builds and
runs the original CPU camera/path-state oracle, malformed-configuration checks,
a stationary image control and eight independent CPU/GPU moving-camera images.
The images exercise multiple bounces and transparent/diffuse/GGX materials. The
runner requires both CPU and GPU moving images to differ measurably from the
stationary control, records unchanged source/binary/runtime hashes, and retains
strict diagnostics alongside the established practical tolerances. Camera state
cases include two/three/five transform steps, small/large rotations, scale/shear,
nonuniform shutter curves, FOV changes, rolling shutter and indexed retries.

The first rotating-image attempt was correctly rejected by the independent film
comparison even though camera-state and per-stage tolerances passed. The camera
port now uses paired binary32 quaternion dot/normalization and an original
bounded Taylor acos adapter with the existing precise sin/cos helper. The failed
attempt remains in `native/work/camera-motion-v1`; subsequent raw films are saved
before image comparisons so a failed comparison cannot discard its evidence.

Linux development evidence is recorded under `native/work/camera-motion-v2`.
No Android camera-motion execution or complete platform coverage is claimed by
this lane. Depth of field, other camera models, object/deformation motion, hair,
subdivision and motion-vector passes require their own implementations and tests.

## Parallel functionality integration (2026-10-19)

The main source now includes three separately validated Linux slices: registered
point/sun forward lighting and MIS; single-scatter GGX glass/refraction; and native
perspective camera motion. Their isolated gate results and sealed source deltas
are recorded in the sibling `.parallel/{lighting,materials,geometry}` worktrees.
Their shared scene layouts, canonical closure records, shader assembly and recorder
entries are combined in the main source. Main-source regression and combined-scene
validation passes in `native/work/parallel-integration/validation-v1`: the full
point/sun MIS and no-MIS corpus, glass/GGX state and image checks, camera-motion
corpus and 24 complete command replays. The eight combined scenes check 49,152
film components, with maximum absolute error 3.337860107421875e-5; 5,769 strict
differences and five differing repeated-film components remain recorded.

`native/tools/feature_combination_gate.py` exercises all three slices in eight
native scenes with independent original CPU films and full command replay.
`lighting_mis_gate.py`, `glass_gate.py` and `camera_motion_gate.py` retain their
independent feature corpora and existing regression checks. Strict diagnostics
and repeated-film differences are reported under unchanged comparison criteria.

Forward sphere/disk lamp hits, finite suns and their NEE/forward MIS weights now
have integrated Linux evidence. Broader emitters, light trees, environment MIS,
nonconstant emitter shaders and transparent shadows remain required. Glass covers
single-scatter GGX reflection/transmission, backfacing IOR, TIR, mixtures and pass
classification; thin film, multi-GGX glass and full Principled remain required.
Camera motion is limited to perspective pinhole cameras and static triangles.
Focused native Android builds pass for ARM64/x64 using the existing toolchains.
Static and moving-camera tests pass on Pixel, Samsung and HP. Forward-light state
checks pass on Samsung and HP. Glass remains unresolved: HP aborts during shader
compilation with Scudo allocation exhaustion; Samsung fails a near-singular
refraction PDF comparison. Neither reaches the combined-image corpus. The failed
coordinator, per-device outputs and unchanged post-failure source/binary checks are
retained in `native/work/parallel-integration/android-v1/validation`.

Every WebGPU test uses the unchanged runtime from
`CodeBrix.WebGpu.Native.MitLicenseForever` 1.0.290.1433. Staged hashes are checked
against the package, and successful native runs verify the loaded library path.
Copied-shader SVM-storage diagnostics also timed out on Pixel and HP; they have
not been promoted to production or counted as passed features.

## Spot and area lighting extension (2026-10-19, Linux main validation passed)

Registered NEE, lamp intersections and forward MIS now include constant spot
lights and rectangle/ellipse/disk area lights with native shape/spread sampling.
The sealed lighting lane passed 4,096 independent native sampler probes, six
invalid-input checks, 53 broad-light state cases, 12 independent CPU/GPU images,
point/sun and combined glass/camera regressions, and 20 complete command replays.
Its first rectangle-image mismatch was fixed by preserving native float operation
order and bounded trigonometric evaluation; failed attempts remain retained.

The source delta is integrated with reviewed in-repository derivations and
attribution. `python3 native/tools/broad_lighting_gate.py --output NEW_DIRECTORY`
builds and executes the maintained corpus. Main validation passes all 26 reports
in `native/work/parallel-integration/lighting-round2-v1`, with source, executable
and runtime pins unchanged. The 12 new scenes exercise 2,141 forward-light paths
and 27,285 shadow paths; all 73,728 film comparisons pass the practical criterion.
Maximum absolute image error is 1.010894775390625e-4; 6,253 strict differences
and 13 repeated-film component differences remain recorded. All native
allocations are released. Build-input review covers 263 compilation entries,
1,296 compiler-observed headers, 11 static archives and six gate executables;
the source-license audit passes 25,610 files with zero errors.

No Android spot/area claim is made yet. Mesh/environment emitters,
textured light shaders, light trees and degenerate area dimensions remain
guarded. Transparent shadows now pass the integrated corpus below. No WebGPU
runtime or numerical tolerance was changed.


## Integrated handoffs and current limits (2026-10-19)

The working tree combines the sealed transparent-shadow, deforming-triangle and
finite homogeneous-volume slices. The combined Linux regression is PASS in
`native/work/parallel-integration/all-lanes-validation-v2`: 29 targets built,
78 independent CPU/GPU scene comparisons and 45 exact command replays with
22,789 scheduling readbacks. It includes the new feature corpora and shared
world-volume, glass/GGX, camera-motion and broader-lighting regressions. All
production source, executable and package-runtime hashes stayed unchanged during
testing. Strict differences and repeated-film differences remain recorded.

The first combined run crashed in Intel's Vulkan compiler while creating the
transparent-shadow pipeline. Reducing that shading workgroup from 64 to 1,
with matching dispatch sizing, passes the unchanged corpus. Opaque traversal
retains 64; the original crash/backtraces are preserved in `all-lanes-crash-v1`.
Large-scene performance and wider driver coverage remain unmeasured.

- Transparent/colored shadows support static, moving and deforming triangles and
  bounded hit storage with resumed traversal. Volume shadow attenuation and shadow
  linking remain guarded. The stable
  GPU queue gather scans path capacity serially; large-scene cost is unmeasured.
- Deforming triangles use native motion frames, interpolated vertex/corner
  normals, instance transforms and opaque-shadow traversal. Curves, points,
  subdivision, animated emitters and transparent-shadow/volume combinations
  remain unsupported or unvalidated; their guards are retained.
- Finite homogeneous volumes include native GPU density preparation, camera-
  inside stack initialization, entry/exit and overlapping HG media. Volume
  NEE/MIS, emission/light passes, shadow attenuation, heterogeneous media and
  moving scenes remain guarded. Mixed-anisotropy duplicate compaction is
  rejected because the independent native CPU closure assignment loses HG data
  in padding; the original failure is preserved and the oracle is unchanged.
- These handoffs now have combined Linux evidence. Their new Android paths
  remain unvalidated. Full Cycles lighting/MIS is not complete: mesh/environment
  sampling and MIS, light trees, textured emission and remaining interactions
  still require implementation and proof.

All tests continue to use the unchanged CodeBrix.WebGpu.Native.MitLicenseForever
1.0.290.1433 binaries, independent original CPU references and unchanged practical
and strict diagnostic criteria. Recorder v5 uses slots 9 (ShaderData), 10 (volume
stack), 11 (volume transport), 12 (transparent shadows), 13 (surface lighting)
and 14 (homogeneous density); earlier capture formats remain supported.


## Wrap-up: triangle-light candidate deferred (2026-10-19)

All completed sub-agent handoffs above remain integrated.
A subsequent primary-agent triangle-light/MIS candidate passes focused sampler,
surface and four static-image/replay checks, but its final transparent-lighting
regression crashes. The candidate and failure evidence are preserved under
`native/work/mesh-light-v1/deferred-candidate`; it is excluded from production.
The validated pre-extension source was restored by exact hash, retaining the
original triangle-light guards and recorder v5. Restoration and follow-up results
are recorded under `native/work/mesh-light-v1` and in section 44 of the maintainer's plan.
Before reintegration, resolve the transparent-lighting regression and the retained
instanced-emitter image mismatch, then validate moving emitters and broader
interactions. Environment/textured emission, light trees and remaining full MIS
work are unfinished. No percentage increase or new Android coverage is claimed.
Superseded: the transparent-lighting crash was diagnosed and the candidate was
reintegrated; see the integration section below.

## Compiler pressure: scene specialization, light-stage split and pipeline tiers (2026-10-19)

Vulkan drivers inline every WGSL function into each entry point. The generic SVM
interpreter therefore gave the driver one function of about 2.3 MB of inlined
WGSL for `prepare_surface`, `shade_background`, `shade_volume` and the
transparent-shadow stage. The HP Intel compiler (Mesa 24.0.8) crashed or exhausted
Scudo's 256 MiB size-class regions on these entries, and the Pixel 4 XL Adreno
compiler needed minutes (509 s for `prepare_surface`).

- **Scene-driven specialization** (`native/cycles/pipelines.{h,cpp}`). Optional
  handlers are comment regions (`//#if FEATURE else FALLBACK` ... `//#endif`); the
  unspecialized module keeps every handler. Before creating a pipeline the device
  decodes the uploaded `svm_nodes` exactly as the WGSL interpreter does (shader
  headers, shader and conditional jumps, node, BSDF-data and texture-transform
  record sizes) and keeps only reachable SVM node handlers and closure setups,
  plus area-light and object/camera-motion code when the uploaded lights, object
  flags or camera use them. A removed handler's fallback reports error bit 2; it
  never produces substitute radiance. Enabled features only grow during a device
  lifetime, so a scene update reaching a new handler recompiles the affected
  pipelines. `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0` compiles every handler.
  Captures record the module the device actually compiles.
- **Direct-lighting split.** Light sampling and BSDF/MIS/shadow connection run
  in separate pipelines (`shade_surface_light`, `connect_surface_light`); the
  sample is stored bit-exactly in the GPU-private stage record. Recorder v6 adds
  pipeline entry 15; earlier formats replay unchanged. The integrated partition
  is described in the next section.
- **Call-site consolidation** (unchanged arithmetic and order): one image call for
  all image node layouts, one `attribute_fetch` call in `attribute_read`, one
  `svm_image_sample` in box projection.
- **Tiers and reporting.** Each pipeline creation is timed against a declared
  budget (60 s default, `CODEBRIX_CYCLES_PIPELINE_BUDGET_MS`); an overrun marks the
  session degraded with a warning but never changes the variant. A non-fatal
  creation failure retries once in the conservative tier (workgroup size 1, which
  can change last bits on Linux Intel but must meet the practical criterion);
  device loss and driver crashes are reported with the stage name (a scoped signal
  breadcrumb names the stage if the driver terminates the process). Gate and
  replay JSON carry `pipelineReport` (tier, degraded, warnings, compile times).
  The shipped runtime exposes no pipeline-cache API; Linux Mesa's disk cache is
  the only warm path observed (41 s cold, 8 ms warm); HP and Pixel shell
  processes recompile every time.
- Measurements and the original HP/Pixel validations are in the B3 handoff; the
  integrated tree's Linux validation is described in the next section and its
  Android device results in the two sections after it.

## Integrated lighting, specialization and ARM adapters (2026-10-19)

The working tree now combines three further slices on Linux x64 with the
unchanged CodeBrix.WebGpu.Native.MitLicenseForever 1.0.290.1433 runtime. Linux
validation ran every corpus with a fresh, empty Mesa shader cache, so driver
compile failures cannot be hidden by the disk cache; outputs are in
`native/work/phaseC/` and the frozen checkpoint
`native/evidence/native-integration-20261019/`.

- **Scene-driven specialization and pipeline tiers** (`native/cycles/pipelines.{h,cpp}`)
  as described in the previous section, now also covering emissive triangles
  (`LIGHT_TRIANGLE`: any triangle in the light distribution or any shader flagged
  as a MIS emitter) and the triangle-light private object-motion code
  (`MOTION_OBJECT`). Uploading the light distribution counts as a scene change.
  `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0` still compiles every handler. Gate
  probes that compile their own copy of the surface module specialize it the
  same way.
- **Emissive triangle lights.** Flat-CDF constant emission with native
  solid-angle/area sampling, centre-area selection, sidedness and forward-hit
  MIS (`wavefront_triangle_light.wgsl`), including moving and deforming emitters.
  The triangle sampler keeps private copies of the motion arithmetic it needs; the
  shared motion shader is unchanged. Static instanced emitters remain rejected:
  the GPU matches the CPU at identical inputs, but closest-hit barycentrics differ
  by 1-3 ULP (driver FMA contraction and the oracle's SSE reciprocal), which flips
  edge-grazing samples. Light trees, environment and textured/nonconstant
  emission remain unimplemented.
- **Direct-lighting split.** `shade_surface_light` samples the lamp or emissive
  triangle and the forward-hit triangle MIS weight; `connect_surface_light`
  applies holdout, emission, roulette and the sampled light's BSDF/MIS/shadow
  setup. The GPU-private surface record carries the weight and the 13-word light
  sample. (An alternative partition that sampled lights after emission and
  roulette inside one entry produced wrong moving-emitter images on Linux Intel
  only when the area-light handler was specialized away, and compiled for 149 s;
  it was not adopted.)
- **Transparent-shadow split.** A GPU-only `prepare_shadow_shader_data` stage
  (workgroup 64) caches per-hit ShaderData for `shade_shadow_transparent`
  (workgroup 1), which avoids an intermittent Intel Mesa 25.0.7 compiler crash
  (`brw_opt_combine_constants`) on the combined entry.
- **ARM64 oracle rounding.** `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE` (from
  `__KERNEL_SSE__` on the oracle host) selects per-component division or
  reciprocal-length multiplication for ShaderData normals, matching each CPU
  oracle's `normalize(float3)`. Cosine-hemisphere sampling and the specular
  valid-normal adjustment use the existing rounding adapters, which are bit-exact
  on Intel and Adreno; on Linux these only move results closer to the CPU oracle.

Command recorder formats (replay reads every format):

| Format | Adds pipeline entries |
| --- | --- |
| v1 | 0 control, 1 init_camera, 2 intersect_closest, 3 shade_background, 4 shade_surface, 5 prepare_surface (implicit size 64) |
| v2 | explicit dispatch sizes (kind 5 commands) |
| v3 | 6 intersect_shadow, 7 shade_shadow |
| v4 | 8 shade_light_forward |
| v5 | 9 prepare_shader_data, 10 intersect_volume_stack, 11 shade_volume, 12 shade_shadow_transparent, 13 shade_surface_light, 14 shader_eval_volume_density |
| v6 | 15 connect_surface_light |
| v7 | 16 prepare_shadow_shader_data |

Remaining guards and gaps: static instanced triangle emitters; moving
transparent shadows; volume NEE/MIS, shadow attenuation and heterogeneous media;
light trees, environment MIS and textured emission; light/shadow linking, AO,
shadow catchers and MNEE. The emitter-sampling entry with object motion still
exceeds the 60 s compile budget cold on Linux (warning only). Old captures replay
with their own unspecialized modules and can still crash the driver with a cold
cache. ARM64 and Android x64 device results are in the next two sections.

## Integrated tree on ARM64 Android devices (2026-10-20)

The integrated tree ran natively on the Samsung SM-X700 (API 36, Adreno 730; the full-fidelity device) and the
Pixel 4 XL (API 33, Adreno 640; the old-hardware gauge). It used the unchanged runtime, Android ARM64 binaries
built from the same sources with NDK 29.0.14206865 at API 33, and the practical criterion unchanged.
Outputs are in `native/work/phaseC2/arm64/`.

- ARM64 oracle rounding works on the device. On the Samsung, glass_bounce (path 126), glass_render and
  microfacet_render pass with exactly the numbers recorded when the adapters were introduced. On the Pixel,
  glass_bounce and glass_render now also pass.
- Samsung passes these, with 71 on-device replays of its own v3/v6/v7 captures:
  - transparent shadows (v7) and transparent lighting;
  - point/sun/spot/area lighting, MIS and broad lighting;
  - feature combination;
  - object and deforming motion;
  - camera motion;
  - glass/GGX SVM, bounce and render;
  - shader data, closest and opaque shadows;
  - finite and closed homogeneous volumes.
  Linux Phase C v6/v7 captures replay within tolerance, except the triangle mode-2 capture (below).
- Specialized pipelines compile in at most 32.6 s on the Samsung and 70 s on the Pixel. The emissive-triangle
  `shade_surface_light` with object motion took 204.8 s on the Samsung. It still renders correctly, with a
  degraded-latency warning.
- Specialization is mandatory on Adreno. The every-handler `shade_surface_light`
  (`CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0`) crashes the Adreno 730 driver and exhausts memory on the Adreno 640.
  Bit-identity between specialized and unspecialized modules is therefore established on Linux only.
- Open on ARM64 in this run, each revisited in Phase E (sections below):
  - Emissive-triangle sampling and the emitter-sample probe failed against the on-device (bionic) oracle. Under the
    validation reference policy the probe passes and only the deforming emitter still fails the sampler gate.
  - Triangle image mode 2 diverged by one path decision on Adreno 730, even when replaying the x64 capture; it passes
    since the exact traversal.
  - On the Pixel 4 XL, object/deforming motion images, feature combination, the volume-boundary state test and the
    camera-inside closed volume failed in this run; they pass after the Adreno 640 fix described in
    "Pixel 4 XL (Adreno 640) function-scope array fix" below.

## Android x64 (HP, Intel Mesa 24.0.8) on the integrated tree (2026-10-20)

The integrated tree was built for android-x64 (NDK 29.0.14206865, API 33) and run on the HP with cold compiles
(`MESA_SHADER_CACHE_DISABLE=true`; the device has no Mesa disk cache) and the unchanged 1.0.290.1433 runtime. The
build uses SSE normalization (`NATIVE_FLOAT3_RECIPROCAL_NORMALIZE=0`). Glass/GGX (svm, bounce incl. path 126,
render), microfacet, the transparent-shadow split (v7, `prepare_shadow_shader_data`), spot/area and point/sun
lighting with MIS and forward light, feature combination, the emitter-sample probe for lamps, finite homogeneous
volumes and volume boundaries, camera motion, object motion and deforming-triangle images pass the practical
criterion at full tier with no compile-budget warnings; 65 v6/v7 command replays pass with 31,277 exact
scheduling readbacks. Evidence: `native/work/phaseC2/x64/`.

Three pipelines still exhaust Scudo's 256 MiB per-size-class regions inside the HP's Intel compiler and abort the
process, on every cold compile: the emissive-triangle `shade_surface_light` with object motion (triangle gate
mode 5), the triangle sampler gate's `emitter_sample_probe`, and the unspecialized `shade_surface_light`
(`CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0`). Emissive triangle lights are therefore not validated on the HP beyond
static triangle images 0-3 (which pass, with replays), and the specialization on/off bit-identity check cannot
run there. Phase E resolved this: the first two compile since the emissive-triangle compile-load change, and
the unspecialized configuration is refused on Android (sections below).

## Device tiers: persisted record, known adapters and init canary

WebGPU reports adapter identity and limits but not shader-compiler capacity, and
a vendor compiler crash ends the process. The WebGPU device therefore chooses
its pipeline tier once, when it is created and before any renderer pipeline
compiles (`native/cycles/device_tier.{h,cpp}`):

1. an explicit request (host API or `CODEBRIX_CYCLES_PIPELINE_TIER`), reason
   `override` (full) or `opt-in` (conservative);
2. the persisted device-identity record, reason `record`: a full-tier crash
   breadcrumb or pipeline-creation failure selects conservative; full-tier
   compiles without any failure select full (so the record overrides the table);
3. the known-adapter table, reason `table`;
4. full fidelity, reason `default`.

The optional init canary then compiles one representative module (the surface
module with no optional handlers, entry `prepare_surface`) in the full tier. A
canary failure selects conservative before the scene compiles (reason `canary`);
a canary crash leaves a breadcrumb, so the next run starts conservative from the
record; a canary over its budget (10 s, `CODEBRIX_CYCLES_PIPELINE_CANARY_BUDGET_MS`)
only warns. During rendering a non-fatal creation failure still retries in the
conservative tier (reason `failure`) and is recorded. A slow compile never
changes the tier: it warns and marks the session degraded, because the
conservative tier (workgroup size 1) is not bit-identical to full fidelity. The
only exception is the explicit old-hardware opt-in
`CODEBRIX_CYCLES_PIPELINE_BUDGET_ACTION=conservative` (reason `budget-opt-in`,
never recorded). Full-tier WGSL is unchanged by this mechanism.

Known-adapter table (`known_adapters()`; device and driver are substrings of the
WebGPU adapter device name and driver description):

| Entry | Device | Driver | Tier |
| --- | --- | --- | --- |
| Pixel 4 XL Adreno 640 | `Adreno (TM) 640` | any | full tier, 20 s compile budget, not a reference device, verdicts per the device reference policy |
| Samsung SM-X700 Adreno 730 | `Adreno (TM) 730` | any | full |
| Samsung Galaxy S20 FE Adreno 650 | `Adreno (TM) 650` | any | full tier, 20 s compile budget (warnings only), not a reference device; refuses the texture, colour and utility node region `SVM_NODES_ANY` ("Adreno 650 lane"); caustic (MNEE) scenes are refused before any pipeline compiles ("Manifold next-event estimation (caustics)") |
| HP Intel Xe (Android x64) | `Intel(R) Xe Graphics` | `Mesa 24.0.8` | full |
| Linux Intel UHD ADL-S | `Intel(R) UHD Graphics (ADL-S GT1)` | `Mesa 25.0.7` | full |
| AMD GPU on Metal (untested precaution; Apple builds only) | `AMD` | any | **conservative**: osx-x64 policy "not supported, may work" for AMD GPUs in Intel Macs; no AMD GPU tested, and the Intel Metal compiler miscompiles `prepare_surface` with more than one invocation per workgroup (docs/TESTING-MACOS-X64.md, M2) |

An unknown mobile adapter (Android build, or a Qualcomm, ARM, Imagination,
Samsung or Apple vendor id or Adreno/Mali/PowerVR/Xclipse device name) starts
full with a 20 s compile budget instead of 60 s (warnings only). A table entry
may carry its own budget: the Pixel 4 XL entry is full with 20 s, because full
tier meets the practical criterion there and the conservative tier was not
faster (see below). One table entry selects the conservative tier: AMD GPUs on
Metal, compiled into Apple builds only (on Windows and Linux AMD adapters are
untouched), as an untested precaution (docs/TESTING-MACOS-X64.md). Otherwise the
conservative tier remains a reactive fallback after a crash breadcrumb or a
creation failure, or an explicit opt-in. Because the table starts it
conservative, the persisted record never collects full-tier compiles for such an
adapter, so the record cannot switch it back to full; only an explicit request
does. An explicit `CODEBRIX_CYCLES_PIPELINE_BUDGET_MS` replaces any budget.
A table entry may also name one shader feature region the adapter refuses
(`refused_region`, a name from `shader_feature_names()`): a scene whose referenced
shaders reach it is refused in `shader_features()` before any pipeline compiles,
with a message naming the GPU and the features (as unimplemented Principled
features are), and the tier report's `knownAdapter` carries `refusedRegion` and
`refused`. Only the Adreno 650 entry uses it. `CODEBRIX_CYCLES_TEST_ADAPTER`
applies it too, so the refusal can be exercised on Linux.

**Persisted record.** Enabled only when the application supplies a writable
directory (`cbc_host_tier_config`, or `CODEBRIX_CYCLES_DEVICE_RECORD_DIR`); missing
directories are created; problems become warnings and never fail rendering. The
file is `codebrix-cycles-device-<fnv1a64 of vendor, architecture, device,
driver description, vendor id, device id>.txt`, UTF-8 text, one `key=value` per
line, fields free of newlines and `|`:

```
codebrix-cycles-device-record 1
vendor=<WGPUAdapterInfo.vendor>
architecture=<WGPUAdapterInfo.architecture>
device=<WGPUAdapterInfo.device>
description=<WGPUAdapterInfo.description (driver)>
runtime=codebrix-api=<n>;wgpu-native=<v>;wgpu-core=<v>;target=<triple>;patches=<list>
shaderHash=fnv1a64:<16 hex digits over every production WGSL module>
stage=<tier>|<module>|<entry>|<successes>|<failures>|<last ms>|<max ms>
breadcrumb=<tier>|<module>|<entry>|signal or interrupted|<signal>|<unix time>
failure=<tier>|<module>|<entry>|<message>
```

Unknown keys are ignored; at most 16 breadcrumbs and 16 failures are kept. A
record whose identity, runtime or shader hash differs is reported
(`identity-mismatch`, `stale-runtime`, `stale-shader-hash`), never applied, and
replaced by the next write. Writes take an advisory `flock` on `<record>.lock`,
re-read the file and rename a temporary copy, so concurrent processes merge.
Before each pipeline creation the device writes `<record>.pending-<pid>-<device>-<serial>`
(runtime, shader hash, tier, module, entry, time); the crash handler appends
`signal=<n>`; the file is removed when creation returns. A pending file whose
process no longer runs becomes a breadcrumb on the next start (`interrupted` if
no signal was written, which includes out-of-memory kills and forced stops while
compiling). Delete the record to start again at full fidelity.

**Host C API (additive; ABI 1).** `cbc_host_tier_config(const CBCTierConfig *,
const char *record_directory)` sets the process-wide request (`CBC_TIER_AUTO`,
`CBC_TIER_FULL`, `CBC_TIER_CONSERVATIVE`) and flags (`CBC_TIER_RECORD_OFF`,
`CBC_TIER_RECORD_READ_ONLY`, `CBC_TIER_CANARY`) for hosts created afterwards;
`CBCTierConfig` is size/ABI/reserved checked. `cbc_host_device_report_json`
returns the capability report: backend, adapter identity, tier, reason and
detail, known-adapter entry, compile budget and its source, record mode, path,
status and breadcrumbs, canary result, environment overrides, warnings and
compiled pipelines. The .NET wrapper exposes `CyclesHost.ConfigureTiers` and
`DeviceReportJson`. Gate and replay JSON carry the same decision under
`pipelineReport.decision`; the pipeline log adds `tierReason`.

**Environment overrides (gates).** `CODEBRIX_CYCLES_PIPELINE_TIER=full|conservative|auto`,
`CODEBRIX_CYCLES_DEVICE_RECORD_DIR=<dir>`,
`CODEBRIX_CYCLES_DEVICE_RECORD=on|off|ignore|readonly` (`ignore` reads and reports
without applying or writing), `CODEBRIX_CYCLES_PIPELINE_CANARY=1|0`, and the
existing `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0`. Test hooks used only by
`native/tools/tier_gate.py`: `CODEBRIX_CYCLES_TEST_ADAPTER` (simulated identity for
the decision; the real adapter still compiles), `CODEBRIX_CYCLES_TEST_CRASH_PIPELINE`
(raise `SIGABRT` inside the breadcrumb scope of the named stage, or
`canary:prepare_surface`) and `CODEBRIX_CYCLES_TEST_CANARY=fail` (a canary
module the WebGPU front end rejects).

`native/tools/tier_gate.py` runs each scenario as a separate process of
`tests/host/tier_consumer.c` on Linux: fresh device, record reuse, a real crash
breadcrumb followed by a conservative start, stale shader hash and runtime,
table lookups (including the real adapter and an unknown mobile adapter),
record-over-table, overrides, canary pass/slow/failure/crash and a slow compile
that keeps the full tier. Every film meets the practical criterion against the
original CPU session.

**Device confirmation (2026-10-20).** Android builds of the merged tree (NDK
29.0.14206865, API 33, unchanged runtime) report these adapters and decisions,
with glass_render, transparent_lighting and lighting_mis passing the practical
criterion (outputs in `native/work/phaseC4/`):

| Device | Adapter device / driver description | Decision | Tier warnings |
| --- | --- | --- | --- |
| Samsung SM-X700 | `Adreno (TM) 730` / Adreno driver EV031.36.08.33 | full, `table` | none |
| HP Android x64 | `Intel(R) Xe Graphics (TGL GT2)` / `Mesa 24.0.8` | full, `table` | none |
| Pixel 4 XL | `Adreno (TM) 640` / Adreno driver EV031.31.04.01 | full, `table` (20 s budget) | compile-budget warnings only |

- On the Pixel 4 XL, the conservative tier (the former table entry) and the
  full tier (`CODEBRIX_CYCLES_PIPELINE_TIER=full`) give the same image errors and
  strict counts (glass_render film bit-identical); the conservative tier was not
  faster to compile (`shade_surface_light` up to 79 s against up to 70 s in
  transparent_lighting, 444 s against 410 s wall). The opt-in canary compiled in 2.0 s
  against its 10 s budget.
- The Samsung and HP glass_render films are bit-identical across runs with and
  without a device record. Specialized against unspecialized bit-identity cannot
  be checked on these devices, because the unspecialized surface module does not
  compile there (see "Open device items").
- A device record in a shell-writable folder under `/data/local/tmp` is created
  with the documented format, reused (`full`, reason `record`), and its
  `<record>.lock` serializes writers: with another process holding
  `flock(LOCK_EX)` for 60 s, a gate's record writes waited for it (about 56 s
  longer wall time) and the stage counts merged.
- On the HP, `CODEBRIX_CYCLES_TEST_CRASH_PIPELINE=prepare_surface` aborted the
  process; Android's signal chaining still let the handler append `signal=6` to
  the pending file. The next run consumed it as a breadcrumb and started
  conservative (reason `record`, workgroup size 1, practical criterion met, film
  bit-identical to full tier); after deleting the record the device returned to
  full (reason `table`).
- The Android x64 host gate passes on the HP with 38 exports.

## Managed WebGPU renders on Android and the 48-export host (2026-10-20)

Android builds of the ABI 1 tree (D2 typed API, D3 48 exports; NDK 29.0.14206865,
API 33, unchanged WebGPU runtime) pass `android_host_gate.py` on the Samsung
SM-X700 and the HP (48 exports in both binary reviews; 1,579 films each, 0
practical failures, 0 required strict differences; GPU lifecycle repeats within
the strict criterion). The validation app gained a WebGPU mode
(`android_app_gate.py --mode webgpu`, see MAINTAINER-README.txt): inside the
installed app the typed API renders three scenes (glass sphere, diffuse with a
sun, textured plane through image upload; 32x24, 16 samples;
`tools/hosttests/WebGpuScenes/WebGpuValidationScenes.cs`) on `CyclesBackend.Gpu`
and on `CyclesBackend.CpuReference`, and the runner recomputes every comparison
from the extracted films (outputs in `native/work/phaseD5/android/`):

| Device | Glass max / strict | Diffuse+sun max / strict | Textured plane max / strict | Practical | Tier decision | Compile-budget warnings | App time |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Samsung SM-X700 (Adreno 730) | 2.32e-6 / 301 | 4.17e-7 / 549 | 2.38e-7 / 30 | 0 | full, `table` (60 s budget) | none | 178 s |
| HP Android x64 (Intel Xe, Mesa 24.0.8) | 3.71e-5 / 319 | 1.43e-6 / 567 | 2.38e-7 / 32 | 0 | full, `table` (60 s budget) | none | 195 s |
| Pixel 4 XL (Adreno 640), optional gauge | 2.26e-6 / 315 | 4.17e-7 / 537 | 2.38e-7 / 35 | 0 | full, `table` (20 s budget) | `shade_surface_light` 121-125 s; `shade_surface` 24 s, `prepare_surface` 25 s, `shade_background` 21 s | 641 s |

Strict counts are out of 3,072 floats per film. On every device the GPU render
reported native progress events, a render cancelled from its first progress
event threw `OperationCanceledException` without faulting the device, and a
re-render on the same scene met the practical criterion. GPU render times are
dominated by first-use pipeline compiles (Samsung 40-48 s, HP 37-64 s, Pixel
135-181 s per scene). The ARM64 CPU reference films are bit-identical between
the Samsung and the Pixel. Smooth-shaded objects in these scenes used a zero
shadow-terminator geometry offset at the time; Phase E3 implemented the offsets
and the scenes now keep the default (confirmed on all three devices in the Phase E merge).

## Emissive-triangle compile load and the Android oracles' C library (2026-10-20)

**Compile load.** Drivers inline every WGSL call, and `shade_surface_light`
with `MOTION_OBJECT` + `LIGHT_TRIANGLE` held four copies of the emissive-triangle
vertex computation (the forward-hit MIS weight and the emitter sample each needed
the path-time and centre-time vertices, each with the object-motion transform,
its 30-step double-word arccosine and the motion sine/cosine). That entry inlined
to 3.35 MB of WGSL and ran the HP's Intel Mesa 24.0.8 compiler out of memory
(Scudo); the Samsung took 205 s and Linux 65-75 s cold. The sampler now reads
vertices from `triangle_light_prefill`, which computes every set an invocation can
use, in the original order, from one call site; the arccosine, the motion
sine/cosine and its disk sine/cosine are triangle-light-private copies whose
Horner series run as loops (the same operations in the same order). The shared
motion and trigonometry helpers are unchanged. Inlined size: mode-5
`shade_surface_light` 3.35 -> 1.32 MB, triangle without motion 1.60 -> 1.16 MB,
the triangle sampler gate's probe 2.15 -> 1.20 MB. Every Linux result is
byte-identical (triangle sampler and emitter-sample bins, all five triangle
images' GPU/CPU/repeat films and command streams). Cold single-pipeline compiles:

| Entry (cold, one pipeline per process) | Linux Intel Mesa 25.0.7 | HP Intel Xe, Mesa 24.0.8 | Samsung Adreno 730 |
| --- | --- | --- | --- |
| `shade_surface_light`, triangle + object motion (mode 5) | 75.3 -> 24.3 s | Scudo OOM at 2.25 GB after 21 s -> 27.4-27.6 s / 2.08 GB (2 of 2) | 203.9 s / 3.28 GB -> 29.4-30.0 s / 0.49 GB |
| `shade_surface_light`, triangle, no motion (mode 1) | 14.9 -> 14.7 s | 24.9 s / 2.61 GB -> 20.5 s / 1.84 GB | 34.1 s / 0.54 GB -> 20.1 s / 0.39 GB |
| `emitter_sample_probe` (triangle sampler gate) | compiled cold in both | Scudo OOM at 1.85 GB after 13 s -> 21.9-22.0 s / 1.99 GB (2 of 2) | 80.5 s / 1.47 GB -> 24.4-24.7 s / 0.41 GB |
| `connect_surface_light` (mode 5) | unchanged | 10.8 -> 10.9 s / 0.32 GB | 1.7 -> 1.7 s |
| `prepare_surface` (mode 5) | unchanged | 5.9 -> 5.9 s / 0.34 GB | 2.6 -> 2.6 s |

**Android oracles use bionic's arccosine and arcsine.** The Samsung triangle
sampler failures (24 in 22 of 4,096 samples) and the emitter-probe area-light
pdf (1.10 times the tolerance) are not SSE-versus-scalar float3 arithmetic. At
all 18 failing samples on static emitters the ARM64 oracle's
`acosf(cos_alpha)` (`kernel/light/triangle.h`, `safe_acosf`) differs from the
correctly rounded value, which glibc returns and the WGSL reproduces; the
probe's pdf difference is one `asinf` in the rectangle solid angle
(`kernel/light/area.h`), 2 ulp in one term reproducing both oracle pdfs exactly.
Over every binary32 input in [-1, 1], bionic arm64 `acosf` differs from the
correctly rounded result at 5,387,136 inputs and `asinf` at 682,540; bionic
x86_64 (the HP) differs at 5,717,766 and 4,220,748 with different results again;
glibc is correctly rounded. Evidence for this section: `native/work/e1/` in the E1 worktree (`libm/`, `analysis/`, `logs/probe-table-*.jsonl`, `runs/`); the sealed handoff is in `native/evidence/phaseE-merge-20261020/laneE1/`. Matching these
oracles on the GPU would mean reproducing bionic's libm (a separate, licensed
implementation, different per Android ABI). The decision taken instead is the
validation reference policy below: the correctly rounded glibc reference decides,
bionic is a diagnostic.

**Specialization off on Android.** `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0` is now
refused on Android when the WebGPU device is created, with a message naming the
variable, before any pipeline compiles. It remains a desktop A/B diagnostic.

**Device results with these changes** (unchanged runtime, cold compiles, practical
criterion unchanged). HP: the triangle sampler gate now compiles (22 s); the
surface gate and all five triangle images pass, including the moving/deforming
emitter (mode 5) and the static-instanced rejection, with five on-device replays
and the five Linux triangle captures replayed exactly. Samsung: the surface gate,
triangle images 0 and 1 and the Linux captures of modes 0, 1, 3 and 5 pass
(the mode-5 capture's `shade_surface_light` now compiles in 29 s). On both,
glass_render, lighting_mis and transparent_lighting match the previous device runs
(glass bit for bit; the others within each run's own repeat variation).

## Pixel 4 XL (Adreno 640) function-scope array fix (2026-10-20)

The three Pixel-only failure families from the integrated-tree run were one driver defect class: the Adreno 640
compiler (driver EV031.31.04.01) miscompiles dynamically indexed arrays held inside function-scope aggregates in
large entries. Each family was reproduced by replaying the unchanged Linux x64 Phase C captures on the Pixel
(`native/work/e2/probe/`): the first scheduling readback that differs isolates the stage, and arena dumps after
each dispatch, compared with the same replay on Linux after injecting the Linux state, isolate the field.

- **feature_combination (error 512).** `prepare_surface` raised the microfacet lookup-table bounds error in
  `microfacet_lut3` (generalized Schlick for glass) because `table_count` read 0: the table-descriptor address
  `p(14)` arrived with its low 16 bits cleared (0x270000 instead of 0x27E7F0). Coordinates, offsets and the table
  were correct; adding an atomic probe hid the fault. The B3-era capture of the same scene replays cleanly; the
  larger `prepare_surface` after the ARM rounding adapters exposed the latent fault.
- **Object and deforming motion images (zero film).** `prepare_surface` produced no closures: its
  stage record held `count=0, remaining=0` where Linux has `count=1, remaining=11`, so shading created no shadow rays
  and the film stayed zero.
  The B3-era deforming capture fails the same way; the fault predates B3 (motion images had not run on the Pixel).
- **Volume-boundary state and camera-inside closed volume (integer stack mismatches).** In
  `intersect_volume_stack` every entry of the function-local `array<NativeHit,64>` read back as the last hit
  appended, so the sort and the enclosure test picked the wrong object for the initial volume stack.

The fix keeps every computation and comparison unchanged:
- `wavefront_svm.wgsl`: the SVM value stack and its initialization mask live in one module-scope
  `var<private>` array (`svm_stack`, words 0..254 and mask words 255..262) instead of two arrays inside the
  function-local `SvmState`; the mask is cleared with constant-index stores at the start of every evaluation
  (evaluations never nest). Two separate private arrays lost mask bits on this driver (error 8), and an
  in-struct vector mask still failed, so the single array is deliberate.
- `wavefront_volume_stack.wgsl`: hits are parallel scalar arrays (t, object, prim) filled through a pointer; a
  pointer-passed array of structs still failed.

Results with the fix (Pixel, full tier by table, 20 s budget, warnings only):

| Corpus (Pixel, single confirmation run) | Before | After |
| --- | --- | --- |
| feature_combination (+1 replay) | error 512 | PASS; replay 408 readbacks, max 3.87e-7 |
| object/deforming motion images, moving and stationary (+2 replays) | zero film, all four | PASS, all four; replays 414/420 readbacks |
| volume_boundary state test | `volume_stack[0].object` mismatch | PASS |
| camera-inside closed volume (+1 replay) | `volume_stack[1].object` mismatch | PASS; replay 1,116 readbacks, max 1.53e-5 |
| regression: lighting_mis, glass_bounce, glass_render, transparent shadow/lighting, camera static/motion, GGX set | passed in C2 | PASS; lighting_mis (8), glass_render and transparent (8) films bit-identical to the C2 Pixel films |

Linux x64 results are unchanged: every deterministic film of the affected gates is bit-identical before and after,
the only differing films are atomic-accumulation cases whose own repeat differs within the run, the glass film is
unchanged with specialization on and off, and all-lanes passes. The conservative tier does not change these outcomes
(emulated on the pre-fix WGSL with workgroup-1 modules and dispatches, the same failures occur), so it is still never
selected for this adapter. The fix does not change compile times: on the Pixel the motion entries still take
50-73 s (`intersect_closest`, `intersect_shadow`, `prepare_surface`, `prepare_shader_data`) and the surface/camera
entries 21-31 s against the 20 s budget, as warnings. Evidence: `native/work/e2/` in the E2 worktree.

## Validation reference policy (2026-10-20)

Decision (2026-10-20): Android device validation judges the device GPU against a **correctly
rounded CPU reference**. Today that is the Linux x64 glibc CPU oracle; Linux ARM64 glibc (a
Raspberry Pi 5) and macOS are planned to confirm it in Phase F. The CPU reference a gate computes on
the Android device itself, with Android's bionic C library, is kept as a **diagnostic** column: its
deviation from the glibc reference is reported per gate and it never decides pass or fail. No libm
code is imported or emulated.

**Two gold standards (2026-10-24).** The unmodified pinned Cycles CPU kernels and the unmodified pinned
Cycles Metal backend (the osx-arm64 product device) are both accepted reference evidence. Metal films
are never judged against CPU films for pass or fail, and their differences from the CPU (path
divergence, hardware texture filtering, MetalRT motion interpolation; `native/host/MACOS_ARM64.md`) are
characteristics of the Metal reference, not deviations. The WGSL device (every candidate backend) is
judged against the CPU gold standard, the only one available where it runs; WGSL-versus-Metal pairs
are reported as information (`native/oracle/compare.py`, `native/oracle/README.md`). The earlier
2026-10-19 record of Metal's texture filtering as a bounded deviation (`native/host/MACOS_ARM64.md`,
"Results and findings (2026-10-19)") stays as history; this rule supersedes its wording.

**Per-ISA gold standard for Android ARM64 films (Option A).** On Android ARM64 the WGSL device's
product default (no `CODEBRIX_CYCLES_REFERENCE_ORACLE`) reproduces the rounding of the scalar ARM64
Cycles CPU kernel (normalize as `v * (1 / len)`, `float3 / float` as a multiply by the reciprocal,
the scalar triangle arithmetic), not the x64 SSE4.2 kernel. Such a film is judged against the
**Linux ARM64 CPU oracle** (`cpu-arm64-linux`: the unmodified pinned Cycles CPU kernels at the
fixed ARM64 baseline, GCC 14 and glibc 2.41; `native/evidence/linux-arm64-cpu-oracle-20261031/`,
docs/TESTING-LINUX-ARM64-ORACLE.md), which is the gold standard for ARM64 and is re-rendered at the
commit under test whenever CPU-kernel or host scene-preparation code changes. A film rendered with
`CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2` (the device gates on reference import and the
managed app's bundle mode with a Linux reference film) reproduces the x64 SSE4.2 kernel and keeps
gating against the Linux x64 CPU oracle; Android x64 films always do. The device states which
arithmetic it generated in its device report (`wgslArithmetic`: `arm64-scalar` or `x64-sse4.2`,
native/host/ABI.md); the oracle runner and the managed app's bundle mode record it, with the RID,
in each film's `meta.json`, and `native/oracle/compare.py` gates the film against the CPU film of
that ISA family. A film without the field (made before it was recorded) is judged as x64, and the
comparison says so. Host-API and oracle-corpus renders have no device-scene reference: the
tablet's scene preparation matches Linux ARM64's.

**ARM64 rounding rule (the maintainer's ruling).** ARM64 rounding is acceptable on an ARM64 device when
the render matches what ARM64 CPU-only rendering gives, or what Cycles-with-Metal gives on Apple Silicon
(unless Cycles-with-Metal is known to render that scenario badly); the device does not have to emulate the
x64 arithmetic. On Android ARM64 this governs every check: the gating runs use the product-default
arithmetic (`arm64-scalar`). The oracle corpus is judged against the Linux ARM64 CPU oracle
(`cpu-arm64-linux`); the device gates and their replays are judged against the device's own CPU kernels
(bionic ARM64), which on the Samsung SM-X700 render the oracle corpus within the practical criterion of
`cpu-arm64-linux` (no practical difference on the 17 scenes compared, maximum 6.4e-6). Runs with
`CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2` (the x64 adapters, judged against Linux x64) are
reported cross-checks only: they mix the x64 GPU arithmetic with the device's ARM64 scene preparation and
no consumer renders that way, so their differences are recorded findings, not failures. Criteria do not
change (practical must pass, strict reported, NaN/Inf fail). Host scene preparation is not changed to
imitate another ISA. Android x64 keeps the x64 references.

**Tablet sampler and light-tree gates (the maintainer's ruling).** The exception to the device-CPU judgement above: on
the Samsung SM-X700, `triangle_sample`, `emitter_sample` and `light_tree` are gated on the **product flow**: the GPU in
`arm64-scalar` against an ARM64 glibc reference, on the scene the tablet prepared (tables below). The x64 flow is reported
beside it, and so are the numbers against the tablet's own CPU; neither is gated. The reason is the one below: these
probes run `acosf` and `atan2f` paths where the tablet's bionic libm is not correctly rounded, while the WGSL and the
ARM64 gold standard (glibc 2.41) are. The criterion is unchanged. In the x64 flow the GPU generates the reference oracle's
arithmetic (`CODEBRIX_CYCLES_REFERENCE_IMPORT`), as every other device-scene gate does. Results of the x64 flow on the tablet:

| Gate | Components | GPU vs glibc: practical / strict / maximum | Tablet CPU vs glibc: practical / maximum |
| --- | --- | --- | --- |
| `triangle_sample` | 45,056 | 0 / 865 / 4.88e-4 | 67 / 0.743 |
| `emitter_sample` | 13,442 | 0 / 132 / 9.06e-6 | 1 / 0.202 |
| `light_tree` (8 cases, films and samples) | 548,864 | 0 / 17,774 / 1.45e-2 | 15 / 0.0555 |

The same gates in the product-default arithmetic against the tablet's CPU stop at their first difference and are
reported: `triangle_sample` `Emitter sample=43 field=2 got=0.181877 expected=0.181771`, `emitter_sample` `Emitter
sample=4093 field=8 got=920.510071 expected=920.712097`, `light_tree` `Sample field=4 probe index=513 got=2.203171
expected=2.200990`.

**Which arithmetic each flow of these three gates covers.** Both flows run on the tablet, on the scene the tablet
prepared, and judge the GPU against a glibc CPU computed from that scene. They differ in the arithmetic on both sides,
so only the second one gates what a consumer renders on this device:

| Flow | GPU arithmetic | CPU reference | Gates the product arithmetic? |
| --- | --- | --- | --- |
| x64 flow (the table above) | `x64-sse4.2` (reference import selects it) | Linux x64 glibc gate binary | No |
| Product flow | `arm64-scalar`, the Android ARM64 product default (`CODEBRIX_CYCLES_WGSL_ARITHMETIC=arm64-scalar`, which takes precedence over the reference import) | Linux ARM64 glibc gate binary, cross-built at the oracle baseline, under `qemu-aarch64` | Yes |

Results of the product flow on the tablet, with the x64 flow of the same build beside it:

| Gate | Components | Product flow: practical / strict / maximum | x64 flow: practical / strict / maximum | Tablet CPU vs ARM64 glibc: practical / maximum | Tablet CPU vs x64 glibc: practical / maximum |
| --- | --- | --- | --- | --- | --- |
| `triangle_sample` | 45,056 | 0 / 866 / 4.88e-4 | 0 / 865 / 4.88e-4 | 24 / 1.53e-3 | 67 / 0.743 |
| `emitter_sample` | 13,442 | 0 / 128 / 9.06e-6 | 0 / 132 / 9.06e-6 | 1 / 0.202 | 1 / 0.202 |
| `light_tree` (8 cases, films and samples) | 548,864 | 0 / 17,886 / 1.45e-2 | 0 / 17,774 / 1.45e-2 | 0 / 2.86e-5 | 15 / 0.0555 |

The eight `light_tree` replays in the product arithmetic pass against the same reference (largest error 1.22e-4). Mixing
the arithmetics fails, in both directions: the GPU in `arm64-scalar` against x64 glibc gives 44, 0 and 9 practical
failures, and the GPU in `x64-sse4.2` against ARM64 glibc gives 44, 0 and 9 (`triangle_sample` stops at sample 319,
`light_tree` at case 1). `emitter_sample` cannot tell the two arithmetics apart. A reference with one value multiplied by
1.001 fails each of the three gates, including one numeric sample field and one film value of `light_tree`.

The reference pass is run on the x64 machine:

- Build the gates and the oracle runner for Linux ARM64 (`native/tools/build_cycles_linux_arm64.py --target
  codebrix_cycles_host --target codebrix_cycles_triangle_sample_gate --target codebrix_cycles_emitter_sample_gate
  --target codebrix_cycles_light_tree_gate`; the runner as in docs/TESTING-LINUX-ARM64.md).
- Prove QEMU first, at the commit under test: render committed scenes with `cpu-arm64-linux` through the runner under
  `qemu-aarch64 -L /usr/aarch64-linux-gnu` and compare every film bitwise with
  `native/evidence/linux-arm64-cpu-oracle-<date>/`. One film that is not identical means QEMU is not usable for this, and
  the reference must come from a native ARM64 machine.
- `native/tools/android_reference.py scene-reference --bin DIR` then takes a DIR of wrappers named like the gates, each
  running the ARM64 gate under QEMU with `CODEBRIX_CYCLES_EXCHANGE_CPU_DEVICE=1`. There is no GPU adapter under QEMU, and
  this variable makes the exchange passes prepare the scene on the Cycles CPU device (native/cycles/reference_policy.h).
  The loaded tables replace what the preparation made: on Linux x64 the references from the CPU device and from the
  WebGPU device are byte-identical for the three gates (18 of 18 files).

**Why bionic is a diagnostic.** Cycles calls the C library's binary32 functions (`safe_acosf` and
`safe_asinf` in light and emitter sampling, `atan2f`/`sinf`/`cosf`/`tanf`/`expf`/`logf`/`powf` in
closures, camera, SVM nodes and scene preparation). glibc 2.41 returns the correctly rounded
`acosf`, `asinf`, `atanf`, `atan2f`, `tanf` and `sqrtf`, and the WGSL kernels reproduce those values.
bionic does not, and arm64 and x86_64 bionic differ from each other. Measured with
`native/tools/libm_probe.py` (records in the X1 worktree's `native/work/x1/libm/`; the Linux record of the merge is `native/work/merge1/reference/libm-linux-x64-glibc.json`):

| Function (domain) | Linux x64 glibc 2.41 | Samsung SM-X700 bionic arm64 | HP 87FE bionic x86_64 |
| --- | --- | --- | --- |
| `acosf` (all 2,130,706,434 binary32 in [-1,1]) | 0 | 5,387,132 | 5,717,762 |
| `asinf` (same) | 0 | 682,532 | 4,220,746 |
| `atanf` (every 16th binary32, 267,386,880) | 0 | 394,660 | 394,660 |
| `tanf` (same) | 0 | 18,985,998 | 18,985,998 |
| `atan2f` (2^24 pairs in [-8,8]^2) | 0 | 2,708,169 | 2,708,169 |
| `sinf` / `cosf` (every 16th binary32) | 1,836,020 / 1,764,666 | same values as glibc | 1,836,018 / 1,764,664 (other results) |
| `expf` / `logf` / `powf` | 10,698 / 26,322 / 10,435 | same values as glibc | same values as glibc |
| `sqrtf` | 0 | 0 | 0 |

Counts are inputs whose result differs from the correctly rounded one (at most 1 ulp everywhere);
inputs within 2^-50 of a rounding midpoint are counted separately as undecidable (at most 10 per
function). glibc's own `sinf`/`cosf`/`expf`/`logf`/`powf` are not correctly rounded either; for those
the Linux reference is glibc's result, which the Samsung's bionic matches bit for bit. The decisive
functions for the earlier Android failures are `acosf`/`asinf`: all 18 static-emitter triangle-sampler
failures and the emitter-probe area-light pdf are 1-ulp bionic errors (Phase E1).

**Two routes by which the device C library reaches a result.** The device's CPU *kernels* (the local
reference) call bionic, and the device's *scene preparation* (light records, transforms and motion
decompositions, BVH, lookup tables, the gates' own fixed inputs) runs on the device too and is what the
GPU consumes. A reference prepared on Linux therefore differs from the GPU's inputs: on the HP the
emitter probe's light records differ in 8 words and the GPU result follows them (24 practical
differences against a Linux-prepared reference, 0 against the reference computed from the HP's own
scene). The authoritative comparison is therefore the **device-scene flow**:

1. the device runs the gate once with `CODEBRIX_CYCLES_SCENE_DUMP` (no GPU work): it writes the scene
   tables it prepared, `KernelData`, the gate's fixed inputs and its local CPU reference;
2. Linux x64 runs the same gate binary with `CODEBRIX_CYCLES_SCENE_LOAD` (CPU only) and exports the
   glibc reference computed from exactly that scene (`native/tools/android_reference.py
   scene-reference`, which also records per table how the device-prepared inputs differ from Linux's);
3. the reference is pushed beside the staged binaries and the device runs the gate with
   `CODEBRIX_CYCLES_REFERENCE_IMPORT` and `CODEBRIX_CYCLES_SCENE_VERIFY` (its local reference must equal
   the dump pass's bit for bit, so the imported reference belongs to these inputs); the gate compares
   its GPU output with the imported reference and appends the local-versus-glibc deviation to
   `reference-diagnostic.jsonl`;
4. the host recomputes every comparison from the pulled files (`android_reference.py compare`):
   GPU versus glibc (authoritative, must agree with the device's verdict), local versus glibc and GPU
   versus local (diagnostics, the latter being the comparison used before this policy).

Provenance per reference: Linux gate binary SHA-256, glibc version, source pins, device and Linux scene
SHA-256, every reference file's SHA-256 and the set digest (`oracleSha256`). Without any of these
environment variables every gate behaves exactly as before (Linux results unchanged).

Reference data flow per Android gate:

| Gate (Android) | Before | After |
| --- | --- | --- |
| `triangle_sample`, `emitter_sample` (sampler arrays), `light_tree` (sampler arrays and films) | on-device bionic CPU | device-scene glibc reference; bionic diagnostic. On the Samsung SM-X700: gated on the product flow against ARM64 glibc, the x64 flow reported beside it ("Which arithmetic each flow of these three gates covers") |
| Image gates from `lighting_gate.cpp` (`lighting`, `lighting_mis`, `broad_lighting`, `transparent_lighting`, `triangle_lighting`, `feature_combination`, `object_motion_render`, `deforming_motion_render`) | on-device bionic CPU film | device-scene glibc film; bionic film diagnostic |
| `render_gate.cpp` independent image (`glass_render`, `microfacet_render`, `render`, volume renders) | on-device bionic CPU film | Linux-prepared glibc film (`android_reference.py export`); no scene exchange yet |
| `render_gate.cpp` lockstep stage checks (in the device-scene flow) | on-device bionic CPU, with the device's own arithmetic adapters on the GPU | **stage-state exchange** (2026-10-23): the device run records every stage's GPU input and output; the Linux x64 glibc gate judges them from the device's dumped scene (`android_reference.py stage-judge`); the GPU uses the reference oracle's adapters; `CODEBRIX_RENDER_LOCAL_LOCKSTEP=1` keeps the earlier local check as a diagnostic |
| State gates (`surface`, `closest`, `shadow`, `shader_data`, glass/microfacet `svm`/`bounce`, `principled_bounce`, `camera`, `volume`, `volume_boundary`, `light_state`, `broad_light_state`, `transparent_shadow`, `svm_world`) | on-device bionic CPU | **unchanged (local)**: not yet routed through the policy (open item 5) |
| Command replays of the device's own captures and of Linux captures (`render_replay`) | the capture's recorded readbacks and film | unchanged: no CPU reference on the device; the Linux captures carry the Linux x64 film |
| `android_host_gate.py` (host API films) | Linux reference run (`host_gate.py`) | unchanged: already a Linux reference; the GPU 64-sample film (`run.3`) is judged practical-required with strict recorded since merge wave 7 (see "Merge wave 7") |
| `android_app_gate.py` CPU suite | Linux references packaged in the APK | unchanged |
| `android_app_gate.py --mode webgpu` (managed API) | in-app CPU film (device scene, bionic) | `--linux-reference`: Linux glibc CPU films rendered by `GpuRenderTests` with `CODEBRIX_CYCLES_REFERENCE_EXPORT` (Linux-prepared scene; the managed API has no scene exchange); in-app CPU film diagnostic |

Results under the policy in the X1 worktree, before E1 and X2 were merged (unchanged 1.0.290.1433 runtime;
strict counts are of the reached cases; the merged-tree results are in "Merged tree on the devices"):

| Device / gate | GPU vs glibc reference (authoritative) | Local bionic CPU vs glibc (diagnostic) | Before (GPU vs local bionic) |
| --- | --- | --- | --- |
| Samsung `emitter_sample` | **PASS**, 135 strict, max 9.06e-6 | 1,192 floats differ, 1 practical (the area-light pdf) | FAIL (sample 4093 pdf) |
| Samsung `triangle_sample` | **FAIL**: 0 failures on the static emitters; 41 practical in 24 samples, all on the deforming emitter | 4,620 floats differ, 65 practical | FAIL, 24 practical in 22 samples (18 static, libm) |
| Samsung `triangle_lighting` | modes 0-1 PASS; **mode 2 FAIL** (component 1484, 0.351310 vs 0.311020; passes since the exact traversal); modes 3-5 not reached | 1,973 floats differ, 0 practical | same mode-2 failure |
| Samsung `glass_render` / `lighting_mis` / `transparent_lighting` | PASS: 98 image strict / 1,162 / 974 | 2,280 / 4,509 / 5,108 floats differ, 0 practical | PASS; glass film `8199ad80...` bit for bit as C2/E1 |
| HP `emitter_sample` | **PASS**, 235 strict, max 5.1e-3 | 617 floats differ, 0 practical | PASS |
| HP `triangle_sample` | not reached: compiler memory (compiles since the E1 change; passes in the merged tree) | - | same |
| HP `triangle_lighting` | modes 0-3 PASS (699 strict); mode 5 not reached (passes in the merged tree) | 195 floats differ, 0 practical | same |
| HP `glass_render` / `lighting_mis` / `transparent_lighting` | PASS: 152 image strict / 2,769 / 1,933 | 168 / 10 / 317 floats differ, 0 practical | PASS; glass film `bafd466d...` bit for bit as C2/E1 |
| Linux v6 triangle captures replayed | Samsung tri0/1/3/4 PASS, tri2 FAIL (passes in the merged tree); HP tri0-3 PASS, tri4 compiler memory (passes in the merged tree) | - | same |
| Managed WebGPU mode (glass, diffuse+sun, textured plane) | Samsung and HP PASS against Linux films, 0 practical (max 2.8e-5 / 2.3e-6) | in-app CPU films differ from Linux's (up to 41 strict differences per film), 0 practical | PASS against the in-app film |

The Samsung's remaining sampler failures are on the deforming emitter only. There the Samsung's own CPU
reference and the glibc reference computed from the Samsung's scene disagree in 44 fields, and against
the Linux-prepared reference the HP's x86_64 bionic CPU agrees bit for bit on 561 of the emitter's 731
samples where the Samsung's agrees on 108: it is ARM64
float3 arithmetic (the `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE` class from B2), not libm, which an x64
reference cannot reproduce. Re-judged against glibc, Phase E1's HP sampler run (with E1's compile
fix) has no static-emitter failure either; it keeps 5 practical differences on the
deforming emitter. The Linux ARM64 glibc reference (Pi 5, Phase F) is the lane that confirms or
refutes this; macOS confirms the libm part on a second correctly rounded library.

Reproduce: `python3 native/tools/libm_probe.py android-arm64 OUT.json --serial SERIAL` (or
`android-x64`, `linux`); `python3 native/tools/android_reference.py export|scene-reference|compare
--help`. The device runner used for these results is `native/work/x1/tools/run_corpus.py
--device-scene --reference <export>` (copied for the merge as `native/work/merge1/tools/run_corpus.py`).

### Reference devices and the publish rule (2026-10-27)

A reference device is one where everything ported so far must pass, judged under
this policy, before the platform package for its RID is published: every host-gate
step, every device gate, every oracle scene and bench scene the device renders, and
the managed tests. "Not ready to publish" is that platform's answer while any of them
fails there; it does not hold back the packages of other platforms (2026-11-08,
MAINTAINER-README.txt, "PACKAGING").
Functionality not yet ported (volume rendering on the WebGPU device) is outside
"ported so far"; a driver workaround that gives the CPU kernels' images (W1,
M2) counts as passing, a refused or masked feature does not.

| Device | RID | GPU route | Correctly rounded reference |
| --- | --- | --- | --- |
| Linux x64 desktop (Intel UHD ADL-S, Mesa 25.0.7) | linux-x64 | WGSL on Vulkan | itself (glibc 2.41) |
| Samsung SM-X700 (Adreno 730) | android-arm64 | WGSL on Vulkan | Linux x64, device-scene flow; `triangle_sample`, `emitter_sample` and `light_tree` gated against Linux ARM64 glibc (product flow) |
| HP 87FE (Intel Xe, Mesa 24.0.8) | android-x64 | WGSL on Vulkan | Linux x64, device-scene flow |
| **Mac mini 2018 (Intel UHD 630)** | osx-x64 | WGSL on Metal (runtime 1.0.300.210, precise math) | Linux x64 (docs/TESTING-MACOS-X64.md) |

The Apple Silicon Mac mini (M2 Pro) is not a WGSL reference device: osx-arm64
ships Cycles' own Metal device, not the WGSL device. It is the comparison
between the pre-existing Cycles GPU target (Metal) and the device developed
here; its Metal films are reference evidence of their own (the two gold
standards above) and are reported beside the WGSL films, never judged against
them.

Apple's libm is not correctly rounded either: on the Intel Mac the in-process
CPU reference disagrees with glibc on `linux-gates/triangle-lighting-2` (3
practical failures) and in the `light_tree`, `microfacet_render` and `mnee`
device gates, while the Mac GPU agrees with glibc (the scene exchange, the
render stage exchange and, new on 2026-10-27, the MNEE stage-state exchange in
`mnee_gate.cpp` - `CODEBRIX_CYCLES_STAGE_RECORD` on the device,
`CODEBRIX_CYCLES_STAGE_JUDGE` with `android_reference.py stage-judge` on Linux;
the same flow serves the Android devices, closing open item 5 for that gate). The Mac is therefore judged
like an Android device: the Linux x64 reference decides, the Mac's own CPU
reference is a diagnostic. The 2026-10-27 reference was produced in a Linux
container with the same toolchain (`native/evidence/linux-x64-docker-reference-20261027/`:
Debian 13, GCC 14.2.0, clang 19.1.7, CMake 3.31.6, glibc 2.41), with
`native/tools/macos_x64_reference_exchange.py` running the exchanges against the
container of `native/tools/linux_reference/`.

**Linux x64 reference rule (2026-10-29).** Linux x64 and Android testing
and validation are done on the dedicated Linux x64 machine only, and every Linux
x64 reference other platforms compare against comes from that machine: the newest `native/evidence/linux-x64-reference-<date>/` (now
`linux-x64-reference-20261114`, recorded on Cycles v5.3.0, for the oracle and bench films and the host gate; see
"First full pass on Cycles v5.3.0". Four further items are either supplied by 20261114 or have NOT been re-made on
Cycles v5.3.0:
overlay hashes: supplied by 20261114; libm record: supplied by 20261114; host-gate reload rounds: supplied by 20261114 as a list of file hashes; managed reference films: NOT re-made.
Where an item is not re-made, its copy in `linux-x64-reference-20261101` is of the previous pinned Cycles revision and
is no reference for the current source. `linux-x64-reference-20261107` and 20261101 are records of the previous pinned
revision; 20261101 supersedes `linux-x64-reference-20261030`,
`linux-x64-reference-20261029` and the Docker set; its CPU films are bitwise identical to
theirs for every scene they share, apart from the wall-clock render-time pass), with the Android counterpart
`native/evidence/android-reference-20261029/` (made at commit `686f79282`; the
2026-10-30 fixes changed the WGSL modules, so the tablet and the HP are owed a run
at the 2026-10-30 tree). The Docker route is not used for new
evidence. Devices without a Linux x64 side (Windows, the Intel Mac, the Raspberry
Pi) run the device-gate exchanges as a two-visit hand-off with that machine,
`native/tools/reference_exchange_handoff.py` (`device-dump`, `linux-reference`,
`device-import`, `linux-judge`; docs/TESTING-WINDOWS-ARM64.md, "Device-gate
exchange with the Linux x64 machine"). Tests use only the
CodeBrix.WebGpu.Native.MitLicenseForever 1.0.341.200 binaries and the .NET SDK
11.0.10x (docs/TESTING-*.md, "MANDATORY TEST RULES").

## Exact traversal and intersection arithmetic (2026-10-20)

The closest, shadow (opaque and transparent) and volume-stack traversals, and
the emissive-triangle planar hit, now reproduce the CPU oracle's ray/triangle
and instance-push arithmetic bit for bit. Before, the WGSL used plain products
and sums that drivers may fuse into FMA, and an exact divide where the x86
oracle takes an approximate reciprocal.

- **Contraction-proof sums.** `c_ray_triangle_intersect` (in
  `shaders/wavefront_triangle.wgsl`) rounds every product before it reaches a
  sum, using the integer `rounded_add`. No driver can fuse it. The generated AST
  version stays in the module as `c_ray_triangle_intersect_ast` for review.
- **Oracle grouping.** A new layout constant, `NATIVE_TRIANGLE_ARITHMETIC`, is
  emitted from the source host, the same way `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`
  is:
  - **0 (scalar build, ARM64 without SSE2NEON).** `ray_triangle_dot` is
    `(x+y)+z` and the reciprocal is a correctly rounded `1/x`.
  - **1 (x86 SSE4.2 build).** `ray_triangle_dot` is `x+(y+z)`. `madd`/`msub` are
    unfused. The reciprocal is `RCPSS` followed by one Newton step,
    `r*(2-r*x)`, with each operation rounded.
  - **2 (any other SSE build, i.e. SSE2NEON or an unrecognised `RCPSS`).** SSE
    grouping with `1/x`; this mode is documented as not oracle-exact.
- **`RCPSS` model.** On the Intel i7-12850HX that produces the Linux oracle, the
  result depends only on the sign, the exponent and the top 11 mantissa bits.
  - Its 12-bit mantissa is the value nearest to `2^25/(4097+2i)`, with exponent
    `253-e`. Denormal inputs give infinity, infinities give zero, and underflow
    flushes to zero.
  - An exhaustive check of all 2^32 inputs against the instruction found no
    difference.
  - `wavefront_layout()` re-checks every mantissa class on the host before it
    emits mode 1. A host whose `RCPSS` differs, such as another x86 vendor, gets
    mode 2.
- **Instance push.** `transform_vector` and the object-motion push compute
  `transform_point`/`transform_direction` exactly as the oracle does:
  - SSE builds: transpose and accumulate `((w+z)+y)+x`.
  - Scalar builds: the float4 dot `(x+y)+(z+w)`, using a signed zero for
    directions.
  - The shared `wavefront_motion.wgsl` is unchanged.
- **Closest-stage lamp hits.** The area-light quad test (`area_light_intersect`
  plus `ray_quad_intersect`) and the spot back-face test use rounded dots, sums
  and quotients.
- **min/max.** Builtin `min`/`max` equal Cycles' `(a<b)?a:b` for every non-NaN
  input. A `select()` form also mirrors NaN inputs, but it made an intermittent
  Intel Mesa 25.0.7 backend crash (`brw_opt_combine_constants`) frequent in the
  triangle-light module.

Gates:

- **`closest_gate`.** Adds a precision fixture (`cycles/precision_fixture.h`):
  - Geometry: the Principled bench sliver (bench triangle 328, 0.62 m x 5.7 mm),
    seven synthetic slivers shared by three instances (mirrored, rotated,
    scaled), and an instanced emissive quad.
  - Rays: 8,192, aimed at edges, vertices, the quad diagonal and interiors, with
    0-2 ULP perturbations. They include the exact ray that stopped the
    Principled bench at stage 30.
  - Every hit's t, u, v, prim, object and type must equal the CPU bit for bit.
- **`shadow_gate`.** Adds 4,096 near-tangent shadow rays on the same fixture:
  - tmax is within 1e-6 of the target.
  - The aimed emitter triangle is excluded as the light.
  - The blocked decision and every state field must match exactly.
- **Triangle gate.** Now renders static instanced triangle emitters (mode 4) and
  checks them against an independent CPU image plus a replay. The renderer guard
  is lifted.

Command 574 of the Samsung triangle mode-2 replay:

- Re-dispatched on Intel with the Adreno's own arena, the shadow ray is blocked
  with the old traversal and with the exact one. With Intel's arena it is
  unblocked with both. The decision follows its inputs.
- The inputs already differ at bounce 0. The camera ray and `isect.t` are
  bit-identical, but `isect.u` is `0x3e39c8be` on the Adreno against
  `0x3e39c8c0` on Intel. That barycentric comes from the closest stage, which is
  now integer-exact on every GPU.
- Confirmed on the devices in the Phase E merge: the Samsung and the Pixel replay
  the re-recorded Linux mode-2 capture within tolerance and pass mode 2 natively
  ("Merged tree on the devices").

Cost on Linux (Intel Mesa 25.0.7, cold cache, median of three runs):

- `intersect_closest`: 0.55 s before, 1.15 s after (71.6 KB to 76.5 KB of WGSL).
- `intersect_shadow`: 0.69 s before, 1.09 s after.
- `init_camera` and `shade_shadow` are unchanged (0.74 to 0.76 s, 0.04 s).
- Every module stays on the full tier.
- Textual inlined size: `intersect_closest` +76-92 KB, `intersect_shadow`
  +76 KB, `intersect_volume_stack` +38 KB, `shade_surface_light` +21 KB.

## Shadow terminator offsets (Phase E3)

`native/shaders/wavefront_terminator.wgsl` implements the object
`shadow_terminator_geometry_offset` exactly as `light/sample.h`
`shadow_ray_offset`/`shadow_ray_smooth_surface_offset` (the shadow-ray origin of
a smooth-shaded triangle is lifted along the interpolated normal by the local
parabolic envelope, the ray then skips its own primitive only when the light is
on the geometric normal's side, and the self-intersection offset applies to
the lifted origin) and the `shadow_terminator_shading_offset` as
`closure/bsdf.h` `shift_cos_in` (after the bump term in BSDF evaluation for
`cos >= 0` and in sampling for every reflection). The cosine uses the existing
`native_disk_sincos` adapter for angles up to pi; shading offsets above 1 (multiplier
above 2, or negative above an offset of 2) take the wide cosine of
`SHADOW_TERMINATOR_WIDE` (see "Integrator features added with the BSDF port"); only a
NaN offset is rejected. Both are scene-specialized: `SHADOW_TERMINATOR_GEOMETRY`
when direct lighting, a smooth triangle and an object with a positive geometry
offset are uploaded, `SHADOW_TERMINATOR_SHADING` when an object's multiplier
exceeds 1. Gate: `native/tools/shadow_terminator_gate.py`
(`codebrix_cycles_shadow_terminator_gate`, a `lighting_gate.cpp` variant).

Results (Linux; the merged-tree numbers): `shadow_terminator_gate.py` 10/10 cases against the original
CPU kernels, 0 practical, max 1.53e-5, with 10 native command replays; the offsets change the CPU image
(sun geometry 69 components, sun shading 390, point geometry 21, point shading 384), and zero offsets
leave every deterministic image film unchanged.

**Intel Mesa recompile crash (Linux).** Creating `shade_surface_light` again when `LIGHT_AREA` or
`MOTION_OBJECT` appears later in one device lifetime intermittently crashes the Intel Mesa 25.0.7
backend (`brw_opt_combine_constants` reading a garbage register number; not a WGSL error). Area lamp
sampling now runs its arcsine series as loops (same operations and order; films unchanged), which
took the `LIGHT_AREA` recompile from 3 of 4 cold crashes to 0 of 7; a later recompile after an area
light still crashed 2 of 4, so the GPU ABI test keeps its area light on the CPU (open item 4).

## Merged tree on the devices (Phase E merge, 2026-10-20)

The Phase E changes above (emissive-triangle compile load, Pixel function-scope arrays, host edits and
shadow terminator, validation reference policy, exact traversal) were merged and validated together. The
runtime stayed the unchanged 1.0.290.1433 package; the shipped `libcodebrix_wgpu.so` was verified by hash
on each device before every corpus. Every sampler and image gate was judged with the device-scene flow of
the validation reference policy (glibc reference computed on Linux x64 from the device's own prepared
scene; the device's bionic CPU result is a diagnostic). Lockstep stage checks and state gates (surface,
closest, shadow, camera, volume, volume_boundary, transparent_shadow) still compare against the device's
own CPU. Every device ran the full tier, decided by the known-adapter table, with no tier warning.

**Linux x64.** Clean build; the maintained all-lanes corpus, the host gate, `dotnet test`, the
triangle gate with six images (static instanced emitter included), the closest/shadow
precision fixtures, the shadow-terminator and scene-edit gates and the motion, volume and
feature-combination gates all pass. Every number equals the lanes' own final runs, apart from 1-2
strict differences in atomic-accumulation cases whose own repeat films differ within the run. The
glass_render film is bit-identical with specialization on and off
(`a072683ce5d76309bdd93f81cc18a8c924c7a71260dd44c51c43871f7b0f851a`; the exact traversal changed it
from the earlier `a8e69a34...`, and Phase E4's ShaderData arithmetic later moved it to
`db8e84f9990299d2b2ce1c53a390f56e1d4beb73ec7326aa55da4c1b074802f6`).

**Samsung SM-X700 (Adreno 730).**
- Triangle image mode 2 now passes. The Linux mode-2 capture that failed at command 574 replays
  within tolerance (415 readbacks, max 6.41e-7), and the native mode-2 image passes against the glibc
  reference (0 practical, max 1.69e-5). The shadow-ray decision now follows the CPU reference: its
  bounce-0 barycentric is integer-exact (see "Exact traversal and intersection arithmetic").
- Static instanced triangle emitters (image mode 4) fail: 9 practical differences against the glibc
  reference (max 0.0127). The device's own ARM64 CPU result also differs from glibc there (6
  practical). The Linux mode-4 capture diverges at command 438, the queue count after surface
  shading (`shade_surface_light`/`connect_surface_light`/`shade_surface`). Modes 0-3 pass. Mode 5
  was not reached natively (the gate stops at the first failure); its Linux capture replays.
- The triangle sampler still fails on the deforming emitter only (41 practical; ARM64 float3
  arithmetic), as before.
- These pass against the glibc reference:
  - the emitter probe;
  - broad lighting, feature combination, lighting MIS and transparent lighting (0 practical in each);
  - the shadow-terminator gate (10 cases, 195 strict) and its 10 device replays;
  - E3's 10 Linux shadow-terminator captures replayed on the device;
  - glass_render (97 image strict);
  - object and deforming motion images.
- Finite and closed volumes, the volume-boundary state test, camera static/motion and the
  transparent-shadow gate pass against the device CPU.
- The closest/shadow precision fixtures reproduce the device CPU bit for bit (0 bit mismatches, 0
  shadow decision mismatches).
- The managed app (glass, diffuse+sun with the default shadow-terminator offset, textured plane)
  passes against the Linux films: 0 practical, max 1.38e-5.

**HP Android x64 (Intel Xe, Mesa 24.0.8).**
- The emissive-triangle corpus passes completely against the glibc reference. The sampler passes
  (0 practical, 865 strict; the bionic CPU differs from glibc by 32 practical, the earlier failure).
  All six images pass, including the static instanced emitter and the moving/deforming emitter (0
  practical), with six device replays.
- Mode 5 and the sampler probe now compile within the Scudo limit.
- The emitter probe, the shadow-terminator gate and its replays, glass_render, lighting MIS,
  transparent lighting, broad lighting, feature combination, volumes and motion pass.
- Precision fixtures: 0 bit mismatches, 0 shadow decision mismatches.
- The six re-recorded Linux triangle captures replay with the same strict counts as Linux's own replays,
  and the ten shadow-terminator captures replay.
- The managed app passes against the Linux films: 0 practical, max 2.55e-5, no capability warning.

**Pixel 4 XL (Adreno 640, old-hardware gauge; 20 s compile budget, warnings only).** One confirmation
run per corpus.
- The formerly failing E2 corpora pass against the glibc reference with their replays: feature
  combination (0 practical), lighting MIS, the four object/deforming motion images, the
  volume-boundary state test, the camera-inside closed volume, and camera static/motion.
- E3's 10 Linux shadow-terminator captures replay within tolerance.
- Triangle images 0-3 pass, and Linux captures 0-3 and 5 replay. Mode 4 fails exactly as on the
  Samsung (same component, same values), and the mode-4 Linux capture diverges at the same command
  438.
- The triangle sampler gate failed with a garbage GPU error mask. Phase E5 traced this to a GPU
  reset during the probe's single 4,096-invocation dispatch, not to an out-of-bounds store; see
  "Pixel 4 XL triangle sampler: GPU reset, not an out-of-bounds store (Phase E5)".
- Compile-budget warnings (over 20 s; warnings only, no tier change): `intersect_closest` 86-87 s and
  `intersect_shadow` 74-83 s in the motion images, `prepare_surface` 48-50 s, emissive-triangle
  `shade_surface_light` 65 s, `init_camera` 27 s, `shade_volume` 27 s, and `shade_surface` 21-23 s.
- The closest/shadow precision fixtures reproduce the device CPU bit for bit.
- The managed app passes against the Linux films (0 practical, max 1.38e-5) and reports the over-budget
  compiles as capability warnings. App time was 421 s (128 s on the Samsung, 197 s on the HP).

**Gate binaries and failed device creation.** A gate whose WebGPU device cannot be created now exits
with status 1. It prints `<gate> device creation: WebGPU device creation failed: <reason>` instead of
crashing on the failed cast (`require_webgpu_device`, `native/cycles/device.h`). Verified on both
Android devices: the specialization-off refusal, which previously ended the gate with exit 139, now
exits 1 with that message.

## Principled BSDF closures (2026-10-20, Linux)

The registered device evaluates the Principled BSDF node
(`svm_node_closure_bsdf`, `CLOSURE_BSDF_PRINCIPLED_ID`, including
`principled_bsdf_emission`) with the pinned closure setup, Fresnel models,
energy preservation and lookup tables:

| Principled component | Native closure | Device record |
| --- | --- | --- |
| Alpha | transparent | existing transparent closure |
| Sheen | `CLOSURE_BSDF_SHEEN_ID` (LTC, `sheen_ltc` table); invalid LTC becomes `CLOSURE_NONE_ID` as natively | roughness, transformA/B in `a`/`b`, frame in `T`/`multiscatter` |
| Coat (tint, normal, IOR) | GGX reflection, dielectric Fresnel, energy preservation | Fresnel model 1 |
| Emission | emission, attenuated by sheen/coat albedo and coat tint (at Cycles v5.3.0 through one layering rule, `clamp(weight - layer_albedo, 0, weight)`, with the coat tint taken at the viewing angle) | existing emission |
| Metallic | GGX reflection, F82-tint Fresnel | model 5, f0 in `multiscatter`, b in `reflection_tint` |
| Transmission | GGX glass, generalized Schlick (`exponent < 0`); at Cycles v5.3.0 anisotropic with the node's Anisotropic, Rotation and Tangent | model 4, f0 in `multiscatter` |
| Thin wall | GGX reflection (constant Fresnel) plus `CLOSURE_BSDF_THIN_GLASS_TRANSMISSION_ID`, or transparency off camera | thin-glass record (GGX of the mirrored direction) |
| Specular (IOR level, tint) | GGX reflection, generalized Schlick | model 4 |
| Thin film | Belcour/Barla Airy summation with the native `thin_film_table` for dielectric, metallic and transmissive lobes | film thickness/IOR in `a`/`b` when active |
| Diffuse | Lambert or Oren-Nayar with base colour | existing diffuse records |
| Subsurface | BSSRDF random walk (random walk, skin, legacy) and Christensen-Burley; thin-walled: diffuse and translucent, or Oren-Nayar and rough translucent | Bssrdf record (section "Subsurface scattering"); Oren-Nayar records |

Both GGX distributions are supported; multiscatter GGX uses `ggx_E`/`ggx_Eavg`
and `ggx_glass_E`/`ggx_glass_inv_E` with their averages (at Cycles v5.3.0 the three-dimensional tables are 32 cubed, where
they were 16 cubed, and the cosine axis of every energy table except the sheen table is indexed by its square root). Every lookup-table read
is bounds checked against the uploaded table (error 512), including the sheen,
generalized-Schlick and thin-film tables. The canonical closure record keeps its
112-byte size; fields are reused per kind as documented in
`native/cycles/surface_closure.h`; in modules that contain the Principled
handler the Glass node records its generalized-Schlick model and f0 the same
way (identical arithmetic, so films do not change).

**Subsurface** is implemented with the random walk methods and the Christensen-Burley method, and thin-walled
(section "Subsurface scattering").

**Specialization.** Three appended feature bits keep the code out of scenes that
cannot reach it: `SVM_BSDF_PRINCIPLED` (bit 32), `SVM_BSDF_THIN_FILM` (33) and
`SVM_BSDF_THIN_WALL` (34); `SVM_BSDF_MICROFACET` now also follows Principled.
Principled bits are counted only from shaders the scene references (triangle
shaders, lights, world): Cycles' own `default_surface` is a Principled BSDF and
would otherwise compile Principled into every scene. Existing scenes are
unchanged: the glass scene's specialized modules are byte-identical to the
pre-Principled tree and its film is unchanged by the Principled code. Specialization on/off
films were bit-identical for the Principled render until the bump/derivative opcodes (open item 11). The Principled lobes run in
native order through one loop so that the albedo estimate, energy preservation,
allocation and layering each have a single call site (drivers inline every
call).

**Validation (Linux, cold shader caches).** `principled_svm`, `principled_bounce`
and `principled_render` gate targets (fixture `principled_fixture.h`) compare
against the unmodified CPU kernels at the practical criterion: 237 SVM cases
(19,788 paths, 34.4 M floats, maximum error 9.5e-7, 966 strict differences,
19 GPU rejection cases, 3 native subsurface rejections), 29 bounce cases
(28,560 paths, practical ratio at most 0.11) and a 64x48, 8-sample image of
the 20 fixture graphs plus six Principled spheres (121,235 paths, maximum image
error 6.4e-6, bitwise repeat). The Principled
version of the ForestCommunity bench render passes with exact traversal
(183,114 paths, maximum image error 1.4e-6). Recorder captures of the Principled
render replay on Linux in the current format. Device results are in "Materials
on the devices and scene-specialized probe modules" below.

Run the three gates with `python3 native/tools/principled_gate.py --output
native/work/<new-folder>` (add `--skip-build` after building the
`codebrix_cycles_principled_{svm,bounce,render}_gate` targets). The bench variant
is `codebrix_cycles_principled_render_gate PREFIX TRIANGLES` with the prepared
bench geometry (`native/work/render/bench/triangles.bin`).

## Materials on the devices and scene-specialized probe modules (materials merge, 2026-10-20)

**Probe gates compile scene-specialized modules.** The SVM probe gates (svm_surface,
normal, attribute, image graphs and sampler, image files, and the microfacet, glass,
Principled and node SVM variants) used to compile the whole unspecialized SVM source.
After the materials merge that module made Intel Mesa 25.0.7 (Linux, UHD ADL-S)
miscompile the module-scope `svm_stack` added by the Pixel function-scope array fix:
`normal_gate` failed in all four variants with SVM error 8, while the same code passed
with M3's function-local stack and with a specialized probe. The node handlers added by
the merge are unreachable for that fixture, so the failure is the driver, of the same class
as the withheld Gabor finding. Probe modules are now built like the renderer's
pipelines:
- `gate_probe_wgsl` (`native/cycles/device.h`) specializes them for the uploaded scene.
- `refresh_probe` (`native/cycles/surface_svm_test.h`) rebuilds the probe before a
  dispatch whose programs (typed programs, rejection cases) reach a region the module
  was built without.
- Glass probes keep the Principled region, because the canonical glass records
  (Fresnel model in `roughness`, f0 in `multiscatter`) are written only there.
- `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0` still selects the unspecialized module.
- Every probe gate reports exactly the numbers it reported with the unspecialized
  module.
- The shader-data probe has no SVM interpreter and stays unspecialized: its negative
  test needs the unspecialized regions.

The unspecialized module is checked in two ways. For correctness, by the
specialization-off render runs (glass_render, principled_render and nodes_render on/off
films bit for bit); since the bump and derivative handlers not every one of them
completes on Intel Mesa 25.0.7 (see "Session close: specialization-off status").
For cost, by a compile-only smoke step that records size and cold compile time, warns
and never fails a gate:
`python3 native/tools/unspecialized_compile_smoke.py --wgsl SURFACE.wgsl --output
native/work/<new-folder>`, where SURFACE.wgsl is the unspecialized surface module: the `surface.wgsl` written by a render
gate run with `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0` (for example
`nodes_gate.py --unspecialized nodes_render`), or, when that run does not finish its compiles (the case on Cycles
v5.3.0, see "First full pass on Cycles v5.3.0"), the surface module text the same run writes into the folder named by
`CODEBRIX_CYCLES_WGSL_DUMP` before it compiles. Measurements are in that section.

**Device runs of the materials gates.** Runtime unchanged; the shipped
`libcodebrix_wgpu.so` was hash-verified before every corpus.
- Every run was on the full tier, decided by the table. The Samsung and the HP had no
  tier warning. The Pixel used its 20 s compile budget, as warnings only.
- Each device ran from scene-specialized modules.
- `principled_render` and `nodes_render` are judged against the Linux glibc export of
  the same scenes (Linux-prepared; render_gate has no scene exchange).
- The SVM, bounce and world gates have no reference exchange and compare against the
  device's own CPU.

| Gate | Samsung SM-X700 (Adreno 730) | HP (Intel Xe, Mesa 24.0.8) | Pixel 4 XL (Adreno 640) |
| --- | --- | --- | --- |
| principled_svm | device lost creating the probe pipeline | pass (237 cases, max 9.5e-7) | SVM error 8 |
| principled_bounce | device lost creating `prepare_surface` | pass (29 cases) | SVM error 8 |
| principled_render | device lost creating `prepare_surface` | pass, 0 practical vs glibc; on-device replay pass (322 readbacks, max 6.4e-6) | SVM error 8 |
| nodes_svm | typed 2D noise (fBM, variant 2): 1.792859 vs 1.791512, practical failure | pass (63 graphs, 417 cases, max 9.67e-5) | SVM error 8 and 16 |
| nodes_world | pass (22 worlds, max 6.10e-5) | pass (22 worlds, max 6.10e-5) | SVM error 8 |
| nodes_render | image component 6720 0.928481 vs glibc 0.928078, practical failure | pass, 0 practical vs glibc; on-device replay pass (320 readbacks, max 3.03e-4) | SVM error 8 and 16 |
| glass_render (specialized) | pass | pass | pass |
| specialization off | refused (exit 1) | refused (exit 1) | refused (exit 1) |
| managed app, 3 scenes | 0 practical, max 1.38e-5 | 0 practical, max 2.55e-5 | 0 practical, max 1.38e-5 (compile warnings) |

**Details.**
- On the HP each Principled bounce case recompiles `prepare_surface` (67-70 s). With the
  Mesa cache disabled the gate exceeds a 900 s job; with a per-job scratch cache (cold
  at the start, as on Linux) it passes in 979 s.
- The Pixel's E2 regression corpus passes on the merged tree against glibc, with
  replays: lighting_mis and feature_combination.
- On-device spec on/off identity cannot be measured, because spec off is refused on
  Android; bit-identity is shown on Linux.

**HP compile probes** (node render surface module, one fresh process each, cache
disabled):

| Module / entry | Time | Peak RSS |
| --- | --- | --- |
| specialized `prepare_surface` | 38.5 s | 1.43 GB |
| specialized `shade_surface_light` | 4.0 s | 0.71 GB |
| unspecialized `prepare_surface` | driver terminated (segmentation fault, about 2.58 GB RSS) | about 2.58 GB |
| unspecialized `shade_surface_light` | 40.5 s | 2.97 GB |
## Pixel 4 XL triangle sampler: GPU reset, not an out-of-bounds store (Phase E5, 2026-10-20)

The merged-tree Pixel run reported the triangle sampler gate (`codebrix_cycles_triangle_sample_gate`)
as a float written into the GPU error word. That reading was wrong. A diagnostic copy of the gate
(work folder only) timed the dispatch and dumped the output buffer and error word.
- The gate dispatches all 4,096 probe invocations at workgroup size 1 in one submission. On the
  Adreno 640 this runs for about 4 s. The submission ended after 2.05 s, and the next submission
  reported `Parent device is lost`. The error-word value read back from the lost device is not data
  that any shader wrote: it changed between runs (0x3F2823AA in the merge run, 0x3F07024E in three runs here),
  and it matches no value the probe writes.
- The same WGSL, unchanged, completes when dispatched in slices: 64 invocations take 106 ms, slices
  of 256 take 220-300 ms each (4.0 s in total), and slices of 1,024 and 2,048 take 1.0 s and 2.0 s.
  The error word stays 0, the guards are intact, and every sample is written.
- The output does not depend on how the dispatch is sliced, or on the form of E1's triangle-light
  cache. The array-of-structs cache, a struct-of-arrays copy and a copy with no cache give
  bit-identical outputs. The struct-of-arrays copy takes the same time. The copy with no cache is
  about 25% faster, still over 3 s for one dispatch. So the Adreno 640 array defect class (see
  "Pixel 4 XL (Adreno 640) function-scope array fix") is not involved.

Fix (test harness only; no shader, kernel or production change): the triangle variant of
`native/cycles/emitter_sample_gate.cpp` dispatches the probe in slices of 256 invocations. Each
slice is synchronized and its error word checked before the next. The slice start (`p[30]`) only
offsets the invocation index, so every invocation computes exactly what it did in one dispatch. The
emitter (lamp) probe still uses one dispatch. On Linux the sampler, emitter and triangle-image
outputs are bit-identical to the merged tree.

Pixel result (full tier by table, 20 s budget, glibc reference from the device's own scene):
- The sampler now runs to completion. The static, instanced and moving emitters pass: 0 practical,
  734 strict, max 4.88e-4. The 42 practical differences (25 samples, max 0.743) are all on the
  deforming emitter (object 5), the ARM64 deforming-emitter difference the Samsung also showed (24 of
  the 25 samples). The reference oracle's arithmetic (Phase E4) resolves it on the merged tree.
- The emitter probe passes (0 practical, 125 strict, max 9.06e-6).
- Triangle images 0-3 passed on the Phase E5 tree; modes 4 and 5 pass since Phase E4 (see the next
  section). After the session-close merge the deforming-emitter samples pass too (the sampler gate
  uses the reference oracle's arithmetic, Phase E4), so the whole Pixel sampler passes.
- As a check on E2's fix, feature_combination (0 practical, 1,300 strict) and the object-moving
  motion image pass, with one replay each. Deterministic films are bit-identical to the merged-tree
  Pixel run. Only feature_combination case 5 differs, by 4 values of up to 1.19e-7; that case's own
  gpu and repeat films also differ within each run.
## Static instanced emitters on the Adreno: ShaderData arithmetic and the reference oracle (Phase E4, 2026-10-20)

Triangle image mode 4 (static instanced emitters) failed on the Samsung SM-X700 and the Pixel 4 XL
with the same values. Two separate causes were found; both are fixed.

- **Contractible ShaderData arithmetic (all GPUs).** Replaying the Linux x64 mode-4 capture on the
  Samsung with arena dumps after each dispatch, and with the Linux arena injected before
  `prepare_shader_data` (command 433), localised the divergence at command 438 (queue count 343 on
  Linux, 342 on the Adreno). One light sample of path 127 lies exactly on a vertex of the instanced
  emitter, and `c_ray_triangle_intersect` hits it or misses it depending on one ULP of ShaderData
  `P.z`. With identical inputs, `prepare_shader_data` produced different `P` on Intel and Adreno:
  `sd.P=(a+u*dPdu)+v*dPdv` and the static object transform (`surface_transform_point`) were plain
  WGSL products and sums, which drivers may fuse; the transform also grouped the translation
  differently from the CPU oracle. Intel Mesa fuses them; the Adreno result already matched the
  unfused oracle. `wavefront_shader_data.wgsl` now rounds every product before its sum and uses the
  oracle grouping of the closest-stage instance push (SSE `((w+z)+y)+x`, scalar `(x+y)+(z+w)`).
  After the change `P` is bit-identical on Intel and the Adreno at command 433, and every Linux
  triangle image moved toward the CPU film (mode 4: 77 -> 10 strict, maximum 3.31e-5 -> 3.73e-7).
  Probe variants that rewrite the triangle-light cache and key arrays (the Adreno 640 array class)
  did not change the replay, so the compiler defect is not involved here.
- **Android ARM64 emitted its own scalar oracle's adapters.** The native device images were judged
  against the Linux x64 glibc reference, but the Android ARM64 build is a scalar build: its layout
  emits `CAMERA_NATIVE_VECTOR_DIVIDE` 0, `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE` 1,
  `NATIVE_TRIANGLE_ARITHMETIC` 0, `GGX_NATIVE_RECIPROCAL_NORMALIZE` 1 and
  `TRIANGLE_LIGHT_NATIVE_SSE` 0 (not mode 2 as recorded earlier). The Adreno therefore reproduced the
  device's ARM64 CPU (mode 4 component 312: GPU 0.0646473, device CPU 0.0646473, glibc 0.0658437).
  Gates whose every check uses the imported reference (`lighting_gate.cpp` images and the
  `emitter_sample_gate.cpp` samplers) now call `reference_policy::use_reference_oracle_arithmetic()`;
  on Android with `CODEBRIX_CYCLES_REFERENCE_IMPORT` this sets
  `CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2`, and `reference_oracle_sse()` (camera.cpp)
  makes an Android scalar build emit the x64 SSE4.2 oracle's five constants (triangle mode 1, the
  verified `RCPSS` model). Gates with local lockstep checks (`render_gate.cpp`) and the product keep
  the device's own oracle; selecting the x64 constants process-wide made the Samsung `glass_render`
  lockstep stage check fail against the local CPU (`path.mis_ray_pdf`), which is why the selection
  is per gate. Linux x64 and Android x64 builds are unchanged (SSE builds always use the SSE oracle).

Results (full tier by table, device-scene glibc reference, bionic CPU a diagnostic):
- Samsung SM-X700: `triangle_lighting` all six images pass (mode 4: 0 practical, 11 strict, max 3.73e-7; it
  was 9 practical, max 0.0127) with all six on-device replays; the six Linux triangle captures replay (tri4: 415
  readbacks, max 3.73e-7) and the ten terminator captures replay. Strict counts fell in every image corpus
  (broad lighting 2,184 -> 993, transparent 978 -> 693, lighting_mis 1,188 -> 1,070, motion 1,461/1,484 ->
  1,306/1,258, terminator 195 -> 124). Regression, emitter probe, precision fixtures (local CPU, 0 mismatches),
  volume and the specialization-off refusal pass. The sampler improves from 41 to 2 practical (open item 1).
- Linux x64: the triangle images move toward the CPU (2,076 -> 1,776 strict; mode 4 77 -> 10, maximum 3.31e-5 ->
  3.73e-7); every other gate passes with strict counts within a few values of before. The glass_render
  specialization on/off film is `db8e84f9...` for both (was `a072683c...`).
- Pixel 4 XL (confirmation, 20 s compile budget as warnings): all six triangle images pass (mode 4: 8 strict,
  max 3.58e-7). The sampler's error mask was a GPU reset (Phase E5, previous section); on the merged tree the
  Pixel sampler passes against glibc.
- The device's bionic CPU film is unchanged; for mode 4 it is itself 6 practical away from glibc, so on-device
  replays of image captures are judged against the same glibc reference as their source gate.

## Session close: the E4/E5/M4 merge on the devices (2026-10-20)

Merged tree: the materials merge plus Phase E4 (ShaderData arithmetic and the reference oracle), Phase E5
(sliced sampler dispatch) and the bump/derivative opcodes. Runtime unchanged; the shipped
`libcodebrix_wgpu.so` was hash-verified before every corpus. Every run was on the full tier, decided by the
table, with no tier change; adapter strings match the table rows. Image and sampler gates are judged against
the glibc reference computed from the device's own scene, and on-device replays of image captures are judged
against the same reference as their source gate (the bionic CPU film is a diagnostic). The SVM, world and
state gates compare against the device's own CPU.

| Gate | HP (Intel Xe, Mesa 24.0.8) | Samsung SM-X700 (Adreno 730) | Pixel 4 XL (Adreno 640) |
| --- | --- | --- | --- |
| triangle sampler | pass (0 practical, 865 strict) | 2 values in sample 3133 (open item 1) | pass (0 practical, 865 strict) |
| triangle images, modes 0-5, and 6 on-device replays | pass | pass | pass |
| Linux triangle (6) and terminator (10) captures | pass | pass | not run |
| emitter probe | pass | pass | pass |
| broad lighting, lighting_mis, transparent, terminator, regression | pass | not rerun | feature_combination pass |
| object-moving images | not rerun | not rerun | SVM error 8 (open item 2) |
| specialization off | refused (exit 1) | refused (not rerun) | refused (not rerun) |
| nodes_svm | pass (65 graphs) | the typed 2D noise program of item 9 | device lost creating the pipeline |
| nodes_world | pass (23 worlds) | pass (23 worlds) | SVM error 8 |
| nodes_render | pass, 0 practical vs glibc; replay pass | image component 6720 (item 9) | SVM error 8 and 16 |
| managed app, 3 scenes | 0 practical | 0 practical | 0 practical (compile warnings) |

The bump and derivative opcodes leave the Adreno 730 results unchanged (same noise program, same render
pixel) and the Adreno 640 still fails every node gate.

**Pixel 4 XL object motion under the reference oracle's arithmetic.** The object-moving motion images fail on
the Pixel with SVM error 8 when the gate runs with an imported reference. That is the only case in which
`lighting_gate.cpp` selects the x64 oracle's arithmetic adapters on an Android scalar build (Phase E4). Diagnostic
runs of the same image gate, with the same staged libraries:

| Binary | Default (device oracle) | `CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2` |
| --- | --- | --- |
| merged tree | pass | SVM error 8 |
| Phase E4 sources without the materials work | pass | SVM error 8 |

So the failure follows the x64 adapter constants on the Adreno 640 (the materials code is not involved). The
product and the gates with local checks keep the device's own oracle and pass. Phase E4 validated the adapters
on the Pixel for the triangle images only.

**Specialization-off status.** The bump and derivative handlers make the unspecialized modules larger than
Intel Mesa 25.0.7 handles reliably, so the render gates are validated with specialization on. The Linux
specialization-off runs were made once each, with a declared budget:

| Render | Result | Unspecialized `prepare_surface` cold compile |
| --- | --- | --- |
| glass_render | pass; film bit-identical to specialization on | 649 s |
| principled_render | SVM error 8 during the render (wrong evaluation) | 607 s |
| nodes_render | pass; films bit-identical to specialization on | 617 s |

`nodes_gate.py` therefore runs only `nodes_world` unspecialized by default (`--unspecialized` selects
others). The compile smoke step measured the unspecialized node-render surface module:
- `prepare_surface`: 3,447,736 inlined bytes (2.3 MB is the Intel Android danger zone), 604 s cold, 10.0 GB peak;
- `shade_surface_light`: 1,578,630 bytes, 24 s.

Both are warnings only. Restoring a reliable specialization-off check was open item 11; lane L restored it
with the superset groups ("Linux reference fixes on the updated Mesa").

## Linux reference fixes on the updated Mesa (lane L, 2026-10-22)

Linux x64 is a reference device (device reference policy, 2026-10-22): every
item must work there, with no driver exception. Lane L resolved open items 4,
11, 12 and 13 on Linux.

**Driver identity.** `vulkaninfo`: `Intel(R) UHD Graphics (ADL-S GT1)`, driverInfo
`Mesa 25.0.7-2+deb13u1`, driverVersion 25.0.7, apiVersion 1.4.305. This is the
identity recorded at session close (2026-10-20, every `adapter.txt` of the merge
runs). The package `mesa-vulkan-drivers 25.0.7-2+deb13u1` was installed on
2026-07-11; the apt run of 2026-10-22 changed no Mesa package.
`libvulkan_intel.so` sha256 `c40c2c5002eda54fbe4106339fbc64784a03c6b0b1f6291c0e10386e1c298f85`.
Kernel 6.12.113 (also the session-close kernel).

**Root cause (items 4, 11 and 12).** Mesa 25.0.7's Intel backend pass
`brw_opt_combine_constants` stores a promoted constant's virtual register (VGRF)
number and its first and last use instruction numbers (IPs) in 16-bit fields.
Upstream Mesa widened them to 32 bits in commit b7e1ac830984 (2025-09-18, issue
#9489, "In very large shaders, first_use_ip, last_use_ip, and even (register) nr
can overflow 16 bits"); 25.0.7 does not have it.
- When the VGRF number wraps, `deallocate_slots` finds no matching register and
  reaches `unreachable()`. In a release build it then reads past its array. It
  crashes when the read hits unmapped memory and corrupts register bookkeeping
  when it does not. This is the "intermittent" SIGSEGV of item 4: the E3 crash
  register number 13,056 is 78,592 modulo 65,536.
- When the IPs wrap, the constant's load can be placed after some of its uses
  (wrong code without a crash).
- Every entry point whose backend IR has more than 65,535 instructions or
  virtual registers when the pass runs is therefore at risk.

Measurement: gdb with a breakpoint on `brw_opt_combine_constants` (Mesa debug
information from the debuginfod cache) records the VGRF count and the last
instruction IP of every compile. `native/tools/intel_compile_envelope.py` does
this for every entry point of the modules a gate dumps
(`CODEBRIX_CYCLES_WGSL_DUMP=DIR`, a new diagnostic). The inlined WGSL size
(`unspecialized_compile_smoke.py` `inlined_bytes`) is about 15.5 to 19.5 bytes per
backend instruction.

| Entry (scene) | Before (IP / VGRF) | After (IP / VGRF) |
| --- | --- | --- |
| `shade_surface_light` (ABI test, point + triangle MIS) | 60,590 / 41,024 | 44,485 / 30,340 (lamp) and 42,065 / 28,213 (triangle stage) |
| `shade_surface_light` (+ area light) | 75,734 / 51,344 | as above |
| `shade_surface_light` (+ area light + object motion) | 85,885 / 58,120 | as above |
| `emitter_sample_probe` | 44,416 / 30,347 | unchanged |
| `prepare_surface`, node render with Gabor (68 triangles) | 64,996 / 40,956 | 51,579 / 31,892 |
| `prepare_surface`, Principled render | not measured | 43,235 / 28,044 |
| `shade_surface`, Principled render | not measured | 52,509 / 35,763 |
| `prepare_surface`, superset of item 11 compiled whole (Principled scene) | 136,293 / 86,119 | replaced by superset groups |
| `prepare_surface`, unspecialized | about 190,000 (3.47 MB inlined) | diagnostic only |

**Fixes.**
- *Light-stage split (item 4).* With emissive triangles in the scene
  (`LIGHT_TRIANGLE`), `shade_surface_light` samples only a selected lamp (record
  state 1 -> 5). A new entry, `shade_surface_light_triangle`, dispatched next,
  prefills the triangle vertices, computes the forward-hit MIS weight and samples
  a selected triangle (5 -> 3).
  - Both recompute the same inputs from the unchanged stage record and path
    state, and call the same functions as the combined path, which scenes
    without emissive triangles still use.
  - Recorder v8 adds pipeline entry 17. `render_replay` accepts v1 to v8.
  - The triangle lighting gate gives every numeric field of the session-close
    run (sampler, six images, six replays); only the new entry's dispatch counts
    are added.
- *Horner loops.* The 29-step `motion_acos` and the 7- and 8-step
  `precise_disk_sincos` polynomials run as loops over their coefficient pairs:
  the same operations in the same order, so results are bit-identical. The glass
  film `db8e84f9...` and the Principled film `fd3a7f2b...` are unchanged.
- *ABI test.* The GPU ABI test renders the area light on WebGPU again (point,
  spot, area and sun in one device lifetime; the area light is followed by the
  object-motion recompile). The host gate compares the four light films with the
  CPU films. The practical criterion is required and strict differences are
  recorded:
  - point and spot: about 125 and 22 (sphere-light sampling in the last bits);
  - area: 0 or 1 (the WebGPU film's atomic accumulation order varies between
    runs);
  - sun: 0.
- *Superset specialization-off mode (item 11).*
  `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=superset:G` selects every region except
  the bump/derivative and Gabor regions the scene does not reach
  (`SF_SUPERSET_SCENE_ONLY`). Compiled whole, that superset is about twice the
  16-bit range for `prepare_surface`. The device therefore compiles it in
  groups:
  - Group G is the scene plus the G-th greedy fill of the remaining superset
    regions (ascending bit order).
  - Each fill keeps every surface and background entry within 1,000,000 inlined
    bytes (`CODEBRIX_CYCLES_SUPERSET_BUDGET_BYTES`), or within the scene's own
    size when that is larger.
  - Regions that do not fit next to the scene are reported as `supersetUnfit`.
    Other gate scenes cover them.
  - Pipeline logs and reports carry `specializationMode`, `supersetGroup`,
    `supersetGroups`, `supersetGroupAdded` and `supersetUnfit`.

  `native/tools/specialization_check.py` runs every group; since 2026-11-12 it requires the CPU films and other files
  bit-identical to the specialized run and every WebGPU film within the practical criterion of the CPU film of its run, and
  reports the WebGPU films' bit identity (WebGPU films are not repeat-identical in the last bits, item 122). glass_gate.py and
  principled_gate.py (their render kinds) and nodes_gate.py (nodes_world,
  nodes_render) use it by default (`--off-mode superset`; `unspecialized` keeps
  the whole-module diagnostic, `none` skips). `=0` and `superset` are refused on
  Android like `=0` before.
- *Gabor (item 12).* `NODE_TEX_GABOR` ships on the scene-specialized path:
  - Feature bit 63 (`SF_TEX_GABOR`; only bit 62 stays free). It is a scene-only
    region in the superset mode.
  - The M3 precise-trigonometry WGSL body, census and layout.
  - Node SVM gate: compiled graphs 65 (2D, per-path orientation, anisotropy 0.6)
    and 66 (3D isotropic); 12 typed programs (2D and 3D; anisotropic, partly
    isotropic and isotropic; constant and per-path inputs; frequency clamp;
    unused outputs); rejection 20 is now an invalid Gabor type (16).
  - World gate: world 23 (3D anisotropic).
  - The late graphs of the node SVM fixture take 5 rays each (7 before) to stay
    within the state capacity.
  - With Gabor present the node-render `prepare_surface` was at 64,996 backend
    instructions, 0.8% below the 16-bit range, which is why its large modules
    mis-evaluated. The Horner loops bring it to 51,579.
- *Node render scene (item 13).* The render gate scene has 68 triangles again:
  the two Gabor graphs and six repeated continuous graphs follow M2's 60 slots.
  - It passes against the independent CPU image. The worst image component is at
    0.126 of the practical bound (component 3162), the same component and value
    as the 60-triangle scene.
  - The M3 failure (one pixel at 1.25 times the bound) was measured on a tree
    without the exact traversal (X2) and the contraction-proof ShaderData (E4).
    On the current tree the extra triangles move no visible component near the
    bound. (Inference: the original pixel's path took a last-bit hit-point
    difference that X2/E4 removed; that tree's arithmetic no longer exists to
    re-isolate.)
  - The node render film changes with the scene: `94848a0cddf9c42a...` (60
    triangles) becomes `b9d1da3fe595962cadc02925ab10378c099db2bec1c4f80993a3bb1012c419ce`.
    Its image maximum error stays at 1.03e-4.

**Results (Linux, cold Mesa caches).**

| Check | Result | Folder (`native/work/l/validation/`) |
| --- | --- | --- |
| Envelope, ABI modules (28 entries) | every entry below 60,000; worst 44,485 instructions / 30,340 VGRFs | `env-abi` |
| Envelope, material and superset modules (83 entries) | every entry below 60,000; worst 52,509 / 35,763 | `env-materials` |
| All-lanes coordinator (29 targets) | PASS, 1,256 s. 1,729 of 1,918 report fields equal session close. The rest: the new entry-17 dispatch counts, the superset records, and run-to-run atomic-order counters (broad lighting strict 3,572 to 3,569; broad_light_state strict 13 at session close, 11 here, 12 and 12 on two reruns) | `f3-all-lanes` |
| Host gate | PASS: 48 exports, 786 reference films, 3,146 comparisons (4 new light films), 0 practical failures, 148 strict differences (point/spot light films), max 1.53e-5 | `f4-host-gate` |
| Triangle lighting gate | PASS; every report field equal to session close | `f3-triangle` |
| Shadow terminator gate | PASS; every field equal to session close | `f3-terminator` |
| Scene-edit gate | PASS. GPU strict counts vary run to run, as within one run (the identical "before" scenes give 371 to 375) | `f4-scene-edit` |
| principled_gate.py (+ 8 superset groups) | PASS; every field equal to session close; film `fd3a7f2b...` | `v2-principled-gate` |
| nodes_gate.py (+ superset nodes_world 6 groups, nodes_render 1) | PASS: 67 graphs, 541 cases, 32 rejections; 24 worlds; 68-triangle render image max 1.03e-4 | `f3-nodes-gate` |
| Glass superset (4 groups) | bit-identical; glass film `db8e84f9...` unchanged | `s-glass-superset`, `f3-all-lanes/out/glass_gate` |
| ABI test GPU, 10 cold runs (area light on WebGPU) / emitter probe, 10 cold runs | 10/10 / 10/10 | `f3-abi-*`, `f3-emit-*` |
| dotnet build / test / pack | 0 warnings, 0 errors / 162 of 162 / package created | `f3-dotnet-*` |
| audit.py, notices.py --check, inventory, guards | PASS | `f3-audits` |

**Compile time and memory** (one fresh process per entry, cold cache, peak RSS
from `compile_probe`):

| Module / entry | Instructions / VGRFs | Cold pipeline | Peak RSS |
| --- | --- | --- | --- |
| Principled render, scene-specialized `prepare_surface` | 43,235 / 28,044 | 25.2 s | 1.27 GB |
| Principled superset group 0 `prepare_surface` | 48,577 / 31,160 | 30.6 s | 1.45 GB |
| Unspecialized `prepare_surface` | about 190,000 (estimate) | 1,237 s (with two gates running; 604 s at session close) | 10.26 GB |
| Item-11 superset compiled whole, `prepare_surface` | 136,293 / 86,119 | 143 s (in the render, under gdb) | not measured |

A whole superset render group compiles in 19 to 67 s (its largest pipeline takes 16.5 to 21.3 s). Glass needs
4 groups, Principled 8, nodes_world 6 (over its 24 worlds) and nodes_render 1. Together the groups place
every superset region next to at least one gate scene: the glass groups leave no region unfit.

**Re-establishment on 2026-10-22 (same driver).**
- Item 4: 0 of 10 cold ABI runs (area light on WebGPU, baseline WGSL) and 0 of 10
  cold emitter-probe runs crashed. The baseline light stage nevertheless compiled
  at 75,734 and 85,885 instructions, inside the overflow range. The crash
  depends on heap contents, so its absence in 10 runs is not a fix; the split is.
- Item 11: the item-11 superset compiled whole passed the Principled render once
  (143 s `prepare_surface`), but at 136,293 instructions it is inside the
  overflow range, like the unspecialized modules.
- Item 13: the 68-triangle scene passes on the current tree (before any lane-L
  arithmetic change).

## Samsung reference fixes (lane S, 2026-10-22)

Device reference policy (2026-10-22): the Samsung SM-X700 (Adreno 730) is the ARM64/Adreno reference device. This lane
worked on open items 1, 8 and 9, reran the object-moving motion images on the Samsung and measured item 3 there. Runtime
unchanged (shipped `libcodebrix_wgpu.so` arm64 `8113cbfa...` hash-verified before every corpus); full tier by table.

**Item 8, Principled pipelines on the Adreno 730: root cause and fix.** Creating `prepare_surface` (and the Principled
SVM probe) failed in the Adreno driver (`AdrenoVK-0: Failed to link shaders` in logcat; wgpu then reports `Parent device
is lost`). A compile-only probe on the Samsung (`native/tools/compile_probe.cpp` built for android-arm64) reproduces it
in 16 s from the specialized Principled render module. Bisection (about 45 variants): the failure needs the thin-film
Fresnel path and the thin-wall path to be live at the same time, but it is not module size (removing the Glass handler or
anisotropy still fails), not workgroup size (64/32/16/1 all fail), not WGSL runtime checks, not dynamic vector indexing
and not loop nesting. It is per-invocation private memory: with the 263-word module-scope `svm_stack` shrunk to 128 words
the module links, at 160 words it fails, and with the stack in storage memory it links. The register spills of the large
Principled handler plus the private SVM stack exceed what the driver can allocate per invocation.

Fix: the SVM value stack and its initialization mask now live in a per-invocation slot of the device arena
(`wavefront_svm.wgsl`). `WebGPUDevice` allocates 4,096 slots of 263 words (`num_concurrent_states` is at most 4,096) and
writes the region address and slot count after the error word (`p(17)+4`, `p(17)+8`). Every entry point of the modules
that contain the SVM interpreter (background, light forward, shadow, surface, volume, the SVM and emitter probes) names
its invocation first (`svm_invocation(id.x)`); an evaluation without a valid slot reports error 1 rather than sharing
memory. Reads, mask checks, error codes and results are unchanged: on Linux the glass film (`db8e84f9...`) and the
Principled film (`fd3a7f2b...`) are bit-identical. This also keeps the large stack out of private memory, the class of
the Adreno 640 function-scope array defect.

Results on the Samsung: `principled_svm` PASS (126 s) and `principled_bounce` PASS (320 s, against the device CPU as
before). `principled_render` now compiles and runs, but fails a local lockstep stage check: stage 40, path 2441,
`path.mis_ray_pdf` 1751.469 against the device CPU's 1747.274 (open item 8 below). Making the GGX masking terms, the sheen
LTC value, `principled_rotate` and the anisotropy aspect contraction-proof (rounded products before sums, operation
order as the pinned sources) leaves the Samsung value unchanged and makes Linux produce the same 1751.470 and fail the same
check: the Adreno computes the unfused arithmetic, and Linux agrees with the CPU only because Intel Mesa fuses those
products. That experiment was reverted (Linux films unchanged); the mismatch is a WGSL-versus-CPU difference to localise
on Linux with the contraction-proof forms applied.

**Device-scene references for render and SVM probe gates.** `render_gate.cpp` images and the SVM probe gates
(`surface_svm_test.h`, all `svm_surface_gate.cpp` variants) now follow the device-scene flow of the validation reference
policy when the `CODEBRIX_CYCLES_SCENE_*`/`CODEBRIX_CYCLES_REFERENCE_*` variables are set (no change without them). The
SVM probes exchange one key per evaluated case (`svm-N`): the scene tables other than the program are written once per
distinct content (`svm-base-N.scene`), each case file carries the program, `KernelData`, the selected path indices and
their path/ray/intersection state; the dump and Linux passes do no GPU work and skip the GPU-only rejection checks. The
device-prepared Principled scene differs from the Linux-prepared one in the BVH, 1,143 lookup-table words, 54 vertex words
and the object records, so Linux-prepared references are not valid inputs for the Samsung.

**Item 9 under the device-scene flow.** `nodes_world` PASS (23 worlds, 378 s). `nodes_svm` against the glibc records of
the Samsung's own scene: the same typed 2D noise program (case `svm-45`, "noise 2d type 0 variant 2") fails at path 48
(0.566344 against 0.567463); the device CPU (scalar ARM64 noise branch) also differs from glibc in that case (6 practical,
max 1.35e-3). `nodes_render` against the glibc film of the Samsung's own scene: component 6720 0.928481 against 0.928078,
the same glibc value as the Linux-prepared film, while the Samsung GPU and the Samsung CPU agree (0.928481/0.928485): the
pixel follows the device-own arithmetic adapters that `render_gate.cpp` keeps for its local lockstep checks, not the
scene preparation.

**Item 9 localised: the Adreno 730 reassociates the Perlin fade products.** The failing typed noise case was captured
on Linux (arena, parameters, specialized probe module) and replayed with `arena_replay` on both GPUs: from identical
inputs Intel reproduces the CPU record bit for bit (path 48: 0.5674633) and the Adreno gives 0.5663444 (41 of 51 paths
differ). Replaying WGSL variants on the Samsung with opaque ordering barriers (an XOR with a word that is always zero)
around single expressions isolates it to `svmn_perlin`'s fade, `(t*t)*(t*inner)`: with only that expression ordered the
Samsung matches the CPU at path 48 and every value of the case is within 0.001 of the practical bound (before: 6 values
above it, ratio up to 6.8). The fade now goes through `svmn_order` with header word 3 after the error word, which the
device keeps at zero. Linux node gates and the glass film are unchanged (`db8e84f9...`). On the Samsung the nodes_svm gate (device-scene glibc reference) now passes 512 cases, including the formerly failing typed 2D noise case, and then stops: the Vulkan driver terminates (SIGSEGV) while creating the probe pipeline for the case after "vector math derivative 29" (case 489): the cumulative scene-specialized probe module, never reached on the Samsung before (open). nodes_world passes (376 s); nodes_render still fails at component 6720 (render_gate's device-own adapters, see above).

**Item 1.** Rounding the motion step fraction (`time*(steps-1)-step`, contractible in three places) does not change sample
3133; reverted. The failing sample is on the deforming emitter (object 5, prim 4): GPU P.y 0.382186, glibc 0.379992, device
CPU 0.380744 (the device CPU is itself a practical failure there); the pdf differs by 1 ulp, so the spherical-triangle
sampling amplifies a one-ulp difference upstream of the sample.

**Object-moving motion images on the Samsung (session-close "not rerun").** Both pass, with all eight on-device replays:
with the device's own oracle against the device CPU (moving and stationary images, 521 s corpus), and with the reference
oracle's arithmetic against the glibc reference of the Samsung's own scene (host re-judged PASS, 567 s corpus).

**Item 3 measured on the Adreno 730.** `dispatch_timing` (a copy of `render_replay` in the lane's work folder that submits
every dispatch alone and waits for it) replayed the Samsung's triangle mode-4 and mode-5 captures and a Linux Principled
render capture on the Samsung. Longest single submissions: 12.4 ms (mode 4, `shade_surface_light`, 415 invocations), 22.4
ms (mode 5, `shade_surface_light`, 399 invocations, about 0.056 ms per invocation), 29.3 ms (Principled `shade_surface`,
2,543 invocations); no reset or timeout. At 0.056 ms per invocation a full 4,096-path `shade_surface_light` dispatch is
about 0.23 s, roughly an order of magnitude below the Adreno 640's 2 s reset; no slicing is needed on the Adreno 730.

Evidence: lane S handoff (`native/work/s/handoff/` in the lane worktree; device and validation records, compile bisection
log, per-dispatch timings).


## Merge wave 4: lanes L, S and P on the devices (2026-10-22)

Tree: 3392df3d plus lane L (Intel Mesa envelope: light-stage split with `shade_surface_light_triangle`, recorder v8
entry 17, superset groups, Gabor on bit 63, 68-triangle node render), lane S (SVM stack in a per-invocation arena slot,
noise fade ordering barrier, device-scene reference flow for `render_gate.cpp` images and the SVM probe gates) and
lane P (docs). Runtime unchanged (shipped `libcodebrix_wgpu.so` hash-verified before every corpus); full tier by table
on every device. Image, sampler, render and SVM-probe gates are judged against the glibc reference computed from the
device's own dumped scene; replays of image captures are judged against the same reference; state gates against the
device's own CPU. Evidence: `native/work/merge4/runs/<device>/`, tables in `native/work/merge4/device/device-tables.md`.

| Gate | Samsung SM-X700 (reference) | HP (reference, Mesa 24.0.8) |
| --- | --- | --- |
| triangle sampler | sample 3133 (open item 1) | pass |
| triangle images 0-5 + 6 replays (v8 captures) | pass | pass |
| Linux triangle (6, v8) and terminator (10) captures | pass | pass |
| emitter probe | pass | pass |
| broad lighting, lighting_mis + 4 replays | pass | pass |
| regression (glass, lighting_mis, transparent lighting) | pass | pass |
| transparent shadow + lighting + 10 replays | pass | pass |
| shadow terminator + 10 replays | pass | pass |
| specialization refusals (`=0` and `superset`) | refused (exit 1); glass spec on passes | refused (exit 1); glass spec on passes |
| object-moving/stationary images, own oracle and x64 oracle, 8 + 8 replays | pass | not run |
| principled_svm / principled_bounce | pass / pass | pass / pass |
| principled_render | stage 40 `mis_ray_pdf` (open item 2) | pass, replay pass |
| nodes_svm (67 graphs incl. Gabor) | compiled graph 44 mis-evaluates (open item 3) | pass |
| nodes_world (24 worlds incl. Gabor) | pass | pass |
| nodes_render (68 triangles) | component 6720 (open item 4) | pass, replay pass |
| Android host gate (48 exports) | pass | pass |
| managed app, 3 scenes | pass | pass |

**No HP exception is needed.** Every HP job passed, so no Mesa 24.0.8 or Bliss OS determination was required. The
specialization diagnostics (`=0` and `superset`) are refused on Android by design (the device constructor throws
before any compile), which the refusal jobs verified.

**Samsung node SVM probe: Gabor in the module breaks graph 44 (new).** Lane S's run (without Gabor) passed the
compiled graphs and 512 typed cases. With lane L's Gabor graphs in the fixture, the scene-specialized probe module
contains the Gabor handler, and graph 44 (Fresnel and two Layer Weight nodes) gives a closure weight of 0.070653
against 0.079591 (glibc; the device CPU agrees with glibc) on 27 paths of all three objects. The captured dispatch
(`native/work/merge4/diag/svm309`) replayed with `arena_replay`: on Linux the merged module matches glibc exactly; on
the Samsung the merged module, a variant with lane S's unrolled Horner steps, and a variant with the Horner arrays
replaced by a switch lookup all fail identically; a variant with the Gabor handler body emptied makes graph 44 equal
to Linux and glibc exactly. So the Adreno 730 mis-evaluates Fresnel/Layer Weight when the Gabor handler is in the
same module; the Horner loop arrays are not involved. Not fixed in the merge.

**Pixel 4 XL (Adreno 640).** Only the provisional materials jobs ran (see the lane P section): all five are not
supported. **Samsung Galaxy S20 FE 5G (Adreno 650).** Lane Q's failing jobs were rerun on the merged tree (timeout
max(600 s, 3 x this merge's Samsung wall)); the results are added to the lane Q section at the end.



## Samsung follow-up fixes (lane S2, 2026-10-22)

Samsung SM-X700 (Adreno 730), the ARM64/Adreno reference device. Runtime unchanged (shipped `libcodebrix_wgpu.so`
hash-verified before every corpus); full tier by table. Images, sampler and SVM probes are judged against the glibc
reference of the device's own dumped scene. Diagnosis used `arena_replay` of dispatches captured on the Samsung,
replayed with WGSL variants on both GPUs; the opt-in capture switches added for this are
`CODEBRIX_SURFACE_DISPATCH_STAGE` and `CODEBRIX_SURFACE_DISPATCH_ENTRY` (render_gate, any lockstep stage and the
`prepare_surface` dispatch), `CODEBRIX_EMITTER_PROBE_CAPTURE` (sampler probe slice), `CODEBRIX_SVM_PROBE_DUMP` (every
SVM probe module) and `CODEBRIX_SURFACE_ORACLE_INPUT` (this host's CPU surface oracle on captured path states).

**Node SVM graph 44 with the Gabor handler (open item 3(a)): FIXED.** Probe variants that store one intermediate of
`svm_fresnel_node` showed `backfacing` computed correctly but `eta` left at the IOR on the Adreno 730: with the Gabor
handler in the module the compiler dropped the nested `if(backfacing){eta=1.0/eta;}`. A minimal Gabor body (its input
loads, arithmetic and three stores) is enough to trigger it; loads alone or stores alone are not. The reciprocal is now
chosen with `select` (same operations): the Samsung replay of the captured dispatch has no practical failure, and the
Linux records are bit-identical to before (node render film `b9d1da3f...` unchanged).

**Node SVM driver crash after case 500 (open item 3(b)): FIXED.** The probe module that first contains the mapping
derivative region (case 501, "mapping derivative 0") terminated the Adreno 730 compiler (SIGSEGV, immediately) in
`compile_probe` too. Bisection: `svmn_dual_direction`, three `svmn_direction(mat3x3,...)` calls in one expression.
It now builds the three transform columns once and applies them (the same products and sums); the module links
(184 s). The full `nodes_svm` gate (541 cases, 67 graphs including Gabor) now passes on the Samsung (1,563 s on the final tree).

**Principled render stage 40 (open item 2): FIXED.** Path 2441 samples an anisotropic GGX lobe; the sharp coat lobes
(alpha 0.0025) evaluated at that direction make the MIS pdf ill-conditioned. Running this host's CPU oracle on the
captured stage input showed the x64 and ARM64 CPUs agree (1747.274); the GPU differed only in the closure tangent
`T` (one ULP in two components), from `principled_rotate`: (a) the quadrant-reduced angle was rounded to one float
before the disk sine/cosine, losing one ULP of `cos` against libm; (b) the rotation products were contractible, and
Intel and the Adreno contracted them differently. The reduction now keeps the two-part angle
(`precise_disk_sincos_pair`, which `precise_disk_sincos` calls with a zero residual, so its other callers are
unchanged) and the rotation rounds every product before its sum in `rotate_around_axis` order. A binary32 emulation
of the pinned function reproduces the CPU tangent exactly, and the replayed `prepare_surface` now gives it on Linux.
On the Samsung every Principled lockstep stage now passes; the render then stops at the image against glibc
(components 9114 and 9362, 1.546950 against 1.545995), where the GPU equals the device CPU image: the open item 4
class below. On Linux the Principled gate passes with fewer strict stage differences (946, before 1,025); its GPU film
changes to `e81feb12...` (glass `db8e84f9...` and node render `b9d1da3f...` unchanged).

**Node render component 6720 (open item 4): root cause shown, not fixed.** With
`CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2` (the reference oracle's arithmetic adapters) the Samsung node render
passes every lockstep stage and the image against glibc (component 6720 = 0.928078, the glibc value). The same
adapters make the Principled render fail its local lockstep at stage 1 (path 552, `mis_ray_pdf` 44.0036 against the
device CPU's 43.9791): the local stage checks then compare SSE-adapter GPU arithmetic with the scalar ARM64 CPU. So
the image follows the adapters, and fixing it under the policy needs the lockstep checks on the glibc flow as well
(open item 5).

**Triangle sampler sample 3133 (open item 1): localised, not fixed.** The sampler probe slice captured on the Samsung
and replayed on Linux Intel gives the glibc record bit for bit (P.y 0.3799915); the Samsung GPU gives 0.3821864 from
the same arena and module, so the deviation is in the Adreno 730's compilation of our WGSL, not in the dumped scene.
Probe stores trace the first difference to one ULP in the deforming instanced emitter's interpolated object transform
(row y, column x), amplified by the spherical-triangle sampling; storing intermediate values of the motion transform
makes the Samsung result correct, and ordering barriers on the quaternion products, the compose outputs, the
rotation, the interpolated rows, the motion time and the point products did not. The device's own ARM64 CPU also
misses the practical bound there (0.380744); that is a separate CPU question for the Raspberry Pi 5 glibc ARM64
reference (Phase F): evaluate sample 3133 of the dumped Samsung scene with the Pi 5 oracle and compare it with the x64
glibc record.


## Open device items (merge wave 4, 2026-10-22)

One list for the reference devices (Samsung SM-X700, Linux x64, HP). None is masked, and no tolerance was relaxed.
Old numbers (session close, 2026-10-20) are given in brackets. The Adreno 650 (S20) results are not open items of the
reference devices; see "Samsung Galaxy S20 FE 5G (Adreno 650) sweep" and "Adreno 650 lane" further below.

1. (resolved by lane S3, see "Resolved" below) Was: **Samsung triangle sampler** [1]. Sample 3133 on the deforming instanced emitter (object 5, prim 4): `P.y` 0.382186
   against the glibc 0.379992. Lane S2: the Samsung capture replayed on Linux Intel gives the glibc record bit for bit,
   so the deviation is the Adreno 730's compilation of our WGSL, entering as one ULP in the emitter's interpolated
   object transform (see "Samsung follow-up fixes (lane S2)"); not fixed. The device's own ARM64 CPU (0.380744) also
   misses the bound: the Raspberry Pi 5 glibc ARM64 oracle (Phase F) on the dumped Samsung scene decides whether that
   CPU difference is upstream ARM64 arithmetic. Reproducer: `run_corpus.py samsung triangle X 2400 900 --reference
   ../reference/linux-x64 --device-scene --jobs triangle_sample`.
2. (resolved by lane S2, see "Resolved" below)
3. (resolved by lane S2, see "Resolved" below)
4. (resolved by lane S3, see "Resolved" below) Was: **Samsung render images against glibc** [9]. Node render component 6720 (GPU 0.928481, glibc 0.928078) and, since
   lane S2's stage-40 fix, Principled render components 9114 and 9362 (1.546950 against 1.545995): in both the GPU
   equals the device CPU image. `render_gate.cpp` keeps the device's own arithmetic adapters for its local lockstep
   checks. With the reference oracle's adapters (`CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2`) the node render
   passes completely (lockstep and image), but the Principled render then fails its local lockstep at stage 1 against
   the scalar device CPU. Fixing it needs the lockstep stage checks on the glibc flow too (item 5); a design decision.
   Reproducer: `--jobs nodes_render,principled_render` as above.
5. **Checks not yet on the glibc reference** [5]. On the glibc flow (device-scene): the sampler arrays, the
   `lighting_gate.cpp` images, the SVM probe gates (`nodes_svm`, `principled_svm`) and, since lane S3, the
   `glass_render`, `principled_render` and `nodes_render` gates completely (image and every lockstep stage, through
   the stage-state exchange). Still judged against the device's own CPU: the state gates `surface`, `closest`,
   `shadow`, `shader_data`, `glass_svm`, `glass_bounce`, `microfacet_svm`, `microfacet_bounce`, `principled_bounce`,
   `nodes_world` (`svm_world`), `camera`, `volume`, `volume_boundary`, `light_state`, `broad_light_state` and
   `transparent_shadow`, and the MNEE state gate `mnee` (its images, `mnee_render`, take the device-scene flow).
   Since merge wave 6 the other `render_gate.cpp` binaries (`microfacet_render`, `render`
   static and with camera motion, `volume_render`, `closed_volume_render`) also run in the device-scene flow through
   the stage-state exchange (they pass on the Samsung and the HP). The managed-API scenes (`android_app_gate.py
   --mode webgpu` and `--mode bundle`) have no scene dump and stay outside the device-scene flow (judged against
   Linux-prepared glibc films). Follow-up: move the remaining state gates onto the glibc flow; the on-device CPU
   then judges nothing. Android builds use the oracle's no-contraction, no-reciprocal-math rule (not its ISA
   baseline): the same code prepares the scene the device's GPU renders. Linux x64 (2026-11-12): nothing of this
   item remains there; every state and image gate runs the pinned CPU kernels of the same manylinux build on this machine, which is
   the glibc reference itself, so the Linux side has no "device's own CPU" distinct from the reference.
6. **Not yet ported** [14]: the Geometry node's tangent output and motion-triangle smooth-normal derivatives are ported
   (see Resolved, item 6 of this list; the Tangent node and its derivative form were already, `NODE_TANGENT_DERIVATIVE`,
   `normal_gate`); particle/hair/point info nodes (the IES texture, light falloff
   and sky texture nodes are ported, see "Entry splits, cameras, sampling patterns, adaptive sampling and lamps";
   true displacement, with the bump-state branch that needs the undisplaced position, is ported, feature bits 140-142;
   the Volume Coefficients and Principled Volume nodes are ported, see "Shader-defined volumes"). The AOV output nodes are ported (see "Film passes, light groups, AOVs, cryptomatte and denoising
   features"). The radial tiling, bevel and raycast nodes are ported (see "Remaining SVM BSDFs and the bevel, raycast
   and radial tiling nodes"); radial tiling with two sides and a roundness strictly between 0 and 1 is refused.
7. **Feature mask** [15]. CLOSED (Step zero, 2026-10-22): the mask is 256 bits (`ShaderFeatures`, four 64-bit
   words); bits 0-61 and 63 keep their meaning, bit 62 and bits 64-255 are free. See "Step zero" below.
8. **Contractible ShaderData differentials** [16]. `du`, `dv` and `dP` still differ by ULPs between Intel and the
   Adreno; no current film depends on them.
9. (resolved by lane m1-oracle, see "Resolved" below) Was: **Milestone 1 bench against the Linux CPU oracle**. The
   bench with its original materials failed the practical criterion on Linux WGSL (47), the Samsung (51) and the HP
   (47 components of 12,288) against a Linux x64 CPU oracle built `-march=native` with FMA.
10. (resolved by lane m1-oracle, see "Resolved" below) Was: **Camera-ray last-bit parity**, and the factor-only
   bench's pixel (45,22) (3 components, max 0.0278).
11. (resolved by lane m1-lighting, see "Resolved" below) Was: **HDRI bench on WGSL** (`bench_01-hdri.json` was
   refused until environment importance sampling and MIS landed).
12. (resolved by lane m2-shrink for the bench and the HDRI bench, see "Resolved" below) Was: **Size-guard warnings on
   the bench graph** (HDRI bench `prepare_surface` 61,690 Intel backend instructions). Remaining: the textured-plane
   control's `prepare_surface` (1,114,357 bytes, 52,126 instructions) is 4,357 bytes above the size guard.
13. **First-render compile times** over the 60 s pipeline budget (warnings, the jobs pass). Since lane m2-shrink the
   bench's `prepare_surface` takes 71-74 s on the Samsung (was 116 s) and 123 s on the HP (was 147 s); first GPU
   renders bench 97 s and 189 s, HDRI bench 206 s and 270 s (were 177 s and 233 s, 344 s and 327 s). The Samsung
   `nodes_world` gate 98.3 s (merge wave 7). The HP's `principled_bounce` and `principled_render` (57-59 s) are
   within 5 percent of the budget.
   These are cold figures. A later run on the same adapter takes them from the pipeline cache (section "Pipeline cache"): the
   tablet's marching entry `shade_volume_ray_marching`, 77-83 s and over the budget cold, takes 0.02 s warm.
14. **Texture-sampling last-bit parity.** Image texture lookups still differ from the CPU in the last bit (1,356
   components at 1 spp on the bench, max 3.6e-7). The bench's closest component is at 0.59 of the practical
   tolerance on Linux, and the HP against Linux WGSL at 0.91. Recommended next small kernel follow-up.
15. (resolved, see "Resolved" below) Was: **Motion arithmetic last bits.** `motion_acos` rounds pi - acos(|x|) in two steps and is one ULP off for about
   9% of negative inputs; the shared decomposed-motion interpolation (`wavefront_motion.wgsl`) leaves strict
   differences with camera motion (1,616). Both are within the practical bound; fixing them changes motion films.
16. **macOS recipes at the fixed baseline.** The macOS arm64 and x64 recipes apply the fixed-baseline flags but are
   untested at the baseline (`native/host/MACOS_ARM64.md`, `native/host/MACOS_X64.md`).
17. (resolved, see "Resolved" below) Was: **Replays with shadow-path compaction.** The light-tree gate's case 2 (lamps and emissive triangles under an HDRI
   world, light tree on) does not replay: the native scheduler's shadow-path compaction (control op 2, modes 2 and 3)
   counts the active shadow paths above a slot index, and which slots those paths hold follows the order of the atomic
   shadow-slot allocation in `surface_direct_light`, which differs from run to run (Linux 54, 55, 57 and 59 at the
   same command). The films are unaffected (repeat differences are last-bit film accumulation only) and the case
   passes its image and probe checks on every device. What differs in the replay: only the 4-byte readbacks of the
   compaction counter after the shadow kernels (first at command 51 of the case-2 capture; recorded 54, replayed 55,
   57 or 59); the films, the light-tree probe, every lockstep state and every judgment are unaffected; the other six
   captures replay exactly. Pre-existing: the atomic shadow-slot allocator is unchanged code, and disabling the new
   `light_tree_forward` entry in a copy of the capture leaves the counts varying. Making the replay exact needs a
   deterministic shadow-slot reservation for every scene (the transparent-shadow path already has one); a design
   decision. Reproducer: run `codebrix_cycles_light_tree_gate OUT 2`, then `render_replay.run('linux-x64',
   OUT/case-2, DIR)` (`native/tools/render_replay.py`) twice. Merge wave 8: the ambient-occlusion stage reserves its shadow slots stably whenever AO is on
   (two reserved slots per surface input and the stable serial path-array scan; "Ambient occlusion"), which made its
   own replays exact; scenes without AO keep the atomic allocator unchanged, so this case still does not replay.
18. **Ambient occlusion remainder.** The AO node's `only_local` from an object without its own BVH in a scene that
   also has instanced objects renders (item 34, resolved); ambient
   occlusion with object motion and with deformation motion (AO shadow rays and the AO node) passes the AO state and
   image gates on Linux (max 1.21e-4 and 1.38e-5; "Ambient occlusion"); on the Adreno 650 the AO node and the AO
   shadow rays are refused (see "Ambient occlusion"). The bevel and raycast nodes run on the same raytrace queue
   (see "Remaining SVM BSDFs and the bevel, raycast and radial tiling nodes").
19. (resolved, see "Resolved" below) Was: **MNEE on the Adreno 730 (Samsung SM-X700).** The `INTERSECT_MNEE`
   dispatches stopped with the invalid-data error (mask 1) in `mnee` and `mnee_render`; the Adreno 650 failed the same way.
20. (resolved, see "Manifold next-event estimation (caustics)" and "Shadow linking") Was: **MNEE with the light tree (refused).** MNEE with the light tree and with light or shadow linking renders.
21. (resolved in merge wave 8 part 1c, see "Resolved" below) Was: **Volume gate rejection text (merge wave 8).** The shadow catcher with volumes now has its own refusal ("WebGPU
   shadow catcher with volumes not implemented"); `codebrix_cycles_volume_gate` rejection case 9 still expects
   "optional volume integration", so the volume gate and the all-lanes `volume_boundary_gate` (its world regression)
   stop there on Linux. The refusal itself works; the gates after case 9 were not exercised in this wave.
22. (resolved in merge wave 8 part 1c, see "Resolved" below) Was: **Host gate managed reload on Linux (merge wave 8).** `tools/hosttests/ImageModes` reads
   `imageInput.fileReading` of the capability report as a Boolean, but the Linux host reports the string
   "development-only", so the managed-reload phase of `native/tools/host_gate.py` aborts (SIGABRT). Every other phase
   passes (1,586 comparisons, 0 practical, 151 strict); the managed-reload films were not compared in this wave.
23. (resolved, see "Resolved" below) Was: **Shadow catcher with ambient occlusion (merge wave 8).** Not refused and not gated. In `shade_shadow` the AO
   branch (AO pass and fast GI's additive term) writes Combined directly and returns before the shadow catcher
   handling, while the pinned `film_write_direct_light` routes the additive term through `film_write_combined_pass`
   (shadow catcher split included). Scenes with both may differ from the CPU.
24. (resolved, see "Resolved" below) Was: **Light-tree gate driver stops at the known replay (merge wave 8).** `native/tools/light_tree_gate.py` replays the
   seven captures in order and stops at case 2 (item 17), so it exits 1 although the gate passes; replays 3-6 pass
   when run on their own.
25. **Two CPU gold standards differ on the bench (merge wave 8).** The macOS arm64 CPU films of the bench and HDRI
   bench (16 samples) differ from the Linux x64 CPU films in 32 and 67 components beyond the practical criterion
   (max 0.0042 and 0.012). With both CPU films gating, the WGSL bench and HDRI bench are "not perfect" against the
   arm64 CPU film while perfect against the Linux one; the four starter scenes are perfect against both. Resolved in
   the comparator (merge wave 8): a candidate gates against the CPU film of its own ISA family and cross-ISA pairs
   are reported, so the bench and HDRI bench read "perfect" with the Mac films present; the cross-ISA CPU difference
   itself stays recorded here (the macOS arm64 recipe is untested at the fixed baseline on this side, item 16). The
   ISA family of an Android WGSL film follows the arithmetic it was rendered with (Option A, "Validation reference
   policy"): `wgslArithmetic` `arm64-scalar` (the Android ARM64 product default) gates against the Linux ARM64 CPU
   oracle `cpu-arm64-linux`, `x64-sse4.2` (the reference-oracle arithmetic, and every Android x64 film) against
   `cpu-x64-linux`; films without the field are judged as x64 and flagged. The x64 and ARM64 CPU oracles themselves
   differ beyond the practical criterion on 14 corpus scenes (an ISA difference of the pinned kernel, scalar versus
   SSE float3 arithmetic; `native/evidence/linux-arm64-cpu-oracle-20261031/README.md`), so an ARM64 product film is
   never judged against the x64 film.
26. (resolved, see "Resolved" below) Was: **New compiler warning sites (merge wave 8).** `-Wmisleading-indentation`
   (a one-line `for`/`if` followed by a statement on the same line) in `ao_state_gate.cpp`, `light_tree_reference.cpp`,
   `shadow_catcher_gate.cpp`, `mnee_gate.cpp`, `mnee_reference.cpp` and `device.cpp` (`mnee_entry_of`).
27. (resolved, see "Resolved" below) Was: **Emissive triangle edge-on from diffuse walls (lane cov-a, 2026-10-30).**
   Isolated pixels above the practical bound with an emissive panel inside a diffuse enclosure.
28. (resolved, see "Resolved" below) Was: **Remaining driver-arithmetic sites (lane item27b, 2026-10-30).** The Intel/Mesa driver's `dot`, `/`, `sqrt`,
   `length` and contracted `a-b*c` differ from the host operations (45%, 29%, 8%, 20% and 22% of random inputs). The
   surface-shading sites were matched to the pinned kernel (Resolved, below); these remain, all within the practical
   bound, with no known failing configuration: the SVM vector-math node's division (`svm_divide`, pinned
   `safe_divide` divides correctly rounded), the translator's series `c_acos`/`c_asin` (glibc 2.41's are correctly
   rounded), `surf_bump`'s division and square root, and `surface_orthogonal` (`v*(1/len)`, pinned `normalize()`),
   which feeds the texture derivatives (the texture last-bit class of item 14).
29. **Velvet subnormal values (judged on the film).** At grazing half vectors the Ashikhmin velvet value and its
   products with the closure weight and throughput fall below FLT_MIN. The CPU keeps them subnormal, so the path
   continues with a negligible throughput; the GPU flushes them to zero and terminates the path. The WGSL applies
   flush-to-zero explicitly (`velvet_ftz`), because the driver's own flushing point depends on how it compiles the
   chain. The bounce and image gates of fixture set 3 therefore differ from the CPU oracle in path state at these paths
   (velvet only, about 100 path evaluations in the bounce gate and 12 paths in the image gate's stages). With the CPU
   oracle run with flush-to-zero set (x86 FTZ and DAZ, AArch64 FPCR.FZ), every difference disappears (0 mismatches), and the films equal the
   normal CPU films within the practical criterion (0 failures, the CPU films with and without FTZ are bit-identical).
   Such a difference is judged on the film (practical criterion), with the difference and the flush-to-zero evidence
   reported; the rule applies to the velvet closure only. The BSDF family gates implement it (`surface_gate.cpp`,
   `render_gate.cpp` with `CBC_BSDF_FIXTURE`; `original_surface_flush_to_zero` and `original_surface_velvet_paths` in
   `surface_reference.cpp`): an evaluation or lockstep stage that differs from the normal CPU oracle passes only when
   every differing path's evaluated closures contain a velvet closure, the queue counters differ only together with
   such a path's next kernel, the stage's film matches the normal CPU oracle, and the whole stage (state, film and
   counters) matches the same CPU oracle run with flush-to-zero set on the gate's thread for that call (x86-64 MXCSR
   FTZ and DAZ; AArch64 FPCR.FZ, the one bit that does both; other hosts have no such oracle and report the difference
   as a failure). The independent image of `bsdf3_render`
   is judged against the normal CPU render as before. Every accepted difference is listed (`VELVET-RULE` lines on
   stderr and `<prefix>.velvet-rule.txt`) and counted in the report (`velvetSubnormalRule`); any other difference
   fails the gate. On the Android devices the stages are recorded and judged on Linux x64 (stage-state exchange): the
   Linux stage judge applies the same rule to each recorded surface stage, with the FTZ+DAZ oracle on the recorded
   input, and its report carries the same counts. Pinned Cycles-with-Metal flushes the same way: on the Apple
   M2 Pro every binary32 arithmetic operation reads a subnormal operand as zero and writes a result below FLT_MIN as
   zero, with fast math on and off, and its velvet films are within the practical criterion of every CPU film
   (`native/evidence/cycles-oracles-macos-metal-comparison-20261031/`). On the Samsung SM-X700, whose gates judge
   against its own CPU, the AArch64 oracle accepts the same set as Linux and the HP: `bsdf3_bounce` 2,804 differences at
   104 velvet paths in 24 evaluations, `bsdf3_render` 255 at 12 paths in 10 stages, 0 FTZ mismatches in both. The negative
   controls (the velvet value or the Oren-Nayar value times 1.001, as a WGSL override) fail both gates with no
   difference accepted.
30. **Radial tiling with two sides (refused).** Sides at most 2 with a
   roundness strictly between 0 and 1: the CPU
   outputs are binary32 rounding residue (tangent and secant of the binary32 pi/2, cancellation of terms near 1e14,
   subnormal and NaN intermediates). Constant inputs are refused before any pipeline compiles; linked inputs report
   error 16. Pinned Cycles-with-Metal does not reproduce the CPU there either: it renders these scenes about 700
   practical failures away from the CPU films (pixels black where the CPU is not), while roundness 0 and 1 and three
   sides are within the practical criterion (`native/evidence/cycles-oracles-macos-metal-comparison-20261031/`). The refusal stays.
   PERMANENT: on 2026-11-21 the maintainer made a final determination that this will not be resolved, because of its
   extremely small niche applicability.
31. **`trig_atan2` below 2^-40 (resolved).** The shared correctly rounded atan2 adapter (`wavefront_trig.wgsl`) returns wrong
   values or NaN when the reduced angle is below about 2^-40 (atan2(y, x) with |y/x| or |x/y| below about 9e-13):
   `trig_product`'s scale exponent `ae+be-173` wraps as an unsigned value. Its callers in the Ashikhmin-Shirley and
   radial tiling regions guard those arguments (`family_atan`, `rt_atan2_precise`). The other caller, the
   equirectangular lookup in `wavefront_images.wgsl` (`atan2(direction.y, direction.x)`), and the lamp and IES
   coordinates now use `trig_atan2_guarded` (composite `TRIG_ATAN2_GUARD`; see "Entry splits, cameras, sampling
   patterns, adaptive sampling and lamps"). Resolved; it changes the modules of scenes with a background light map or
   an environment texture.
32. **Metallic BSDF thin film with the physical conductor (resolved).** Thickness above 0.1 or linked renders: the
   polarized conductor reflectance at the film's bottom interface (`SVM_BSDF_THIN_FILM_CONDUCTOR`, bit 156; see "Entry
   splits, cameras, sampling patterns, adaptive sampling and lamps").

33. (resolved) Was: **MNEE with a moving caustic caster (refused).** With object motion on a caustic caster, about 34 of
   5,800 walks of the state gate's fixture ended with another outcome or iteration count than the CPU's. Retried on the
   tree whose motion transforms reproduce glibc's sinf/cosf (item 15): with the refusal lifted and no other change, every
   walk of the moving-caster case (`mnee_gate` case 18: 5,959 paths, every solver outcome and iteration count) equals the
   CPU's, and the image case and its replay pass. INFERENCE: the earlier differences came from those sinf/cosf results.
   Moving casters render (`mnee/glass-sphere-moving-caster`).
34. (resolved, see "Resolved" below) Was: **AO / bevel / raycast `only_local` from a transform-applied object in a scene
   with instances (refused, error 16).** The pinned BVH2 local traversal starts at the scene root there (the object has no
   own BVH) and runs its triangle loop over the instance leaves' negative primitive addresses: the CPU result is undefined.
35. (resolved, see "Resolved" below) Was: **`surf_bump` and `c_acos`/`c_asin` arithmetic, and `trig_acos` near 0.** Host-exact versions exist (see item 28's
   resolution) but exceed the size guard (arcsine/arccosine, raytrace-node entries) or the compile envelope (`surf_bump`,
   the shadow catcher's `shade_surface`, already at 59,267 instructions). The shared
   `trig_acos` is one ULP off for some arguments near 0 (5 of 300,000 sampled on the GPU against glibc acosf, all with
   |x| < 0.05); pi/2 - asin(x) in double-float up to |x| = 0.5 fixes it (0 of 300,000) but adds one series evaluation per
   call site. These need an entry split or a smaller series before they fit.
36. (resolved) Was: **Motion pass and denoising motion features with deforming geometry (refused).** In Cycles' motion
   pass mode a deforming mesh keeps plain triangles with `SD_OBJECT_HAS_VERTEX_MOTION` and its motion steps in the
   position table after the centre positions. Now (bit 170 `FILM_MOTION_DEFORM`): those triangles are the centre
   positions for traversal and shading, and the motion data reads the pre and post steps as
   `primitive_motion_data_without_camera` (two steps: the post position is the centre through the object's inverse
   transform), then the object motion pass transforms. Evidence: `passes/motion-deforming` and
   `passes/denoising-motion-deforming` (a deforming wall and a deforming emissive panel beside moving objects and a
   moving camera) compare perfect against the CPU, the Vector, Vector Weight and denoising backward and specular
   motion passes with no practical difference.
37. **Cryptomatte with more ids per pixel than slots.** When a pixel sees more ids than `2 * cryptomatte_depth`, the
   pinned kernel adds every further weight to the last slot, which keeps the id that claimed it first: an accumulation
   order effect on any GPU (atomics), so the last slot of such pixels can hold another id than the CPU's. The oracle
   scenes keep the id count within the slots; `compare.py` compares the slots of a pixel as an id set.
   Accepted as documented: first-come slot claiming is pinned Cycles' own GPU behaviour (`__ATOMIC_PASS_WRITE__` in
   `kernel/film/cryptomatte_passes.h`, the same on Cycles' Metal device), so the WebGPU device matches it; a scene
   whose pixels see more ids than slots raises the Cryptomatte depth, as in Blender.
38. **The AO render gate's last cases above the compile envelope (resolved).** The gate renders its 27 cases on one
   device, and specialization features only grow per device, so its last case compiled every earlier case's handlers
   into the MNEE entries: `mnee_eval` 1,367,842 inlined bytes / 68,031 Intel backend instructions and `mnee_contribute`
   1,507,262 / 77,871, above the 60,000-instruction envelope and the size guard. `mnee_eval` and `mnee_contribute`
   evaluate only the caustic casters' shaders, so the INTERSECT_MNEE module now leaves out the SVM node and closure
   regions no caster shader reaches (`mnee_unused_svm_features`, as `prepare_surface_raytrace` does for the raytrace
   queue; casters found through the top-level BVH primitives of transform-applied caster objects, a scene with an
   instanced caster keeps every region). The seven INTERSECT_MNEE entry points are a module-variant region
   (`MNEE_ENTRIES`, bit 111, not a scene feature), so only that module carries them, and command captures record it
   as `surface_mnee.wgsl` (replay entries 27-33; captures without it keep them in `surface.wgsl`). In the gate's last
   case they are 750,521 / 35,138 and 853,644 / 42,349; the other MNEE entries' code is unchanged and the case's GPU
   and CPU films are bit-identical to before.
39. (resolved, see "Resolved" below) Was: **Cameras the WebGPU device refuses.** Stereo was refused by name, a texture
   coordinate node's Window output with a panoramic camera reported an unsupported parameter, and the motion pass required
   the perspective camera. Custom cameras still need OSL (outside the package).
40. **Samsung SM-X700, x64-adapter cross-check (reported, not a failure; ARM64 rounding rule above): three oracle
   scenes follow the tablet's scene preparation.** With
   `CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2` the tablet's films of `combinations/tree-triangle-lighting-2`
   (3 components beyond the practical criterion), `combinations/tree-glass-render` (2) and
   `light-motion/motion-hdri-emitter` (12) are not within the practical criterion of the Linux x64 CPU film. The GPU
   renders the scene tables the tablet prepared, and Android ARM64 prepares them with the scalar ARM64 arithmetic of the
   pinned kernel (for example `transform_point` without SSE: one ULP in two vertices of the emissive panel of
   `tree-triangle-lighting-2`, which moves a grazing shadow ray across an edge), while the x64 film comes from tables
   prepared with SSE. In the product default (judged against the Linux ARM64 CPU oracle, Option A) all three are
   within the practical criterion. Closing the item needs either x64-equal scene preparation on Android ARM64 (a
   change of host CPU arithmetic, which also changes the ARM64 CPU oracle) or a reference computed from the device's
   own prepared scene for host-API renders, which the validation reference policy does not use for oracle-corpus renders.
   Under the ARM64 rounding rule neither is wanted: the item stays a recorded finding.
41. (resolved, see "Resolved" below) Was: **Samsung SM-X700: MNEE with a moving receiver.** `mnee_render` and the
   `mnee` state gate's case 6 (object motion on the caustic receiver) missed the moving floor in both arithmetics.
42. (resolved, see "Resolved" below) Was: **The bench HDRI scene's `prepare_surface` above the size guard.**
43. (resolved, see "Resolved" below) Was: **A Principled superset group's `shade_surface` above the compile envelope.**
44. **Cryptomatte material slot order on the WebGPU device.** In the oracle scene `passes/cryptomatte` the
   `CryptoMaterial00`/`CryptoMaterial01` passes of the WebGPU film once had one pixel whose two material ids were
   stored in the other slot order than the CPU film (`slotOrderDiff` 1, judged as one practical failure per pass).
   That was one full corpus run under heavy machine load; an earlier corpus run of the same tree and three isolated
   repeats on an idle machine are perfect (`slotOrderDiff` 0; maximum 4.58e-5, 0 practical; the twelve cryptomatte
   pass files bitwise identical across the three repeats). The inference made then, that equal-weight ids were
   accumulated in a different order, was WRONG and is corrected here.
   **Cause established at Cycles v5.3.0; ACCEPTED deviation (the maintainer's ruling, 2026-11-13).** FACT: at this
   release the difference is deterministic: one pixel, (28,10), of the material layer. CPU slots: (7f59c61a 0.625)
   (0ce33ba4 0.25) (c7c244dc 0.125); WebGPU slots: (7f59c61a 0.625) (c7c244dc 0.125) (0ce33ba4 0.25). The same three ids
   and the same weights; the weights of the two ids that swap are 0.25 and 0.125, not equal. They sit on either side of
   the boundary between the `CryptoMaterial00` and `CryptoMaterial01` passes, and the comparator judges each pass as its
   own id set, so it reports one practical failure in each (`slotOrderDiff` 1 each). The combined film and the object
   and asset layers are perfect. Cause (FACT, read): the pinned post-process (`film_cryptomatte_post`,
   `kernel/film/cryptomatte_passes.h`) sorts `2 * cryptomatte_depth` slots starting at `pass_cryptomatte`, which is the
   first layer only (object); the material and asset layers keep the order in which `film_write_cryptomatte_slots`
   claimed their slots (81 pixels of the CPU film's material layer are not in descending weight order). On the CPU the
   claim order is the sample order; on a wavefront device it is the order in which the samples' first hits are shaded,
   which follows path scheduling. The release changed that scheduling: the pinned scheduler regenerates camera paths
   when fewer than a quarter of the maximum number of paths are active, where it was a half (upstream 27b4ded61,
   `min_num_active_main_paths_ = max_num_paths_ / 4`). Experiment (FACT; a temporary build with the half restored,
   removed again): pixel (28,10) then has the CPU's order, and of two repeats one differs at another pixel and one equals
   the CPU exactly, so the order follows scheduling, its timing included. There is no device arithmetic to correct, and
   sorting every layer on the device would not match the CPU either, which does not sort them. The scene, the
   comparator and the criterion are unchanged; the corpus reports this scene's two material passes as failing.
   Because the order follows scheduling, the number of such pixels can vary from run to run (FACT: one run of one tree
   showed a second pixel, (19,10), in one repeat, with the same ids and weights as the CPU's in another slot order, and two
   reruns of that tree showed only (28,10)); the accepted result is therefore one or more pixels of this kind (the
   maintainer's ruling, 2026-11-16): the material layer only, the same count in both passes, the layer's ids and
   weights at each such pixel bit for bit the CPU's, everything else in the scene perfect. Anything else is a finding.
45. **Area light spread clamp in exact arithmetic (`area_region`); device validation owed.** `area_region`
   (`wavefront_emitters.wgsl`, pinned `area_light_spread_clamp_light`) used plain WGSL arithmetic, which a driver may
   contract (`a + b*c` into an FMA: Mesa 24.0.8's Intel compiler did on the HP). It now follows the pinned association
   with the rounding adapters: `rounded_dot` for the plane distance and the local coordinates, the unfused
   `P - t*N` for the closest point, `r.P` as `rounded_add3(rounded_add3(r.P, r.U*cu), r.V*cv)` (as `area_rectangle`'s
   own centre), and the round and spread branches likewise (`rounded_sqrt`, `rounded_divide`, `PI*(r*r)`). Linux
   (Intel Mesa 25.0.7) contracted it too: the broad-lighting state gate's strict differences fell from 3,169 to
   2,711 and its maximum error from 2.0e-4 to 7.6e-6, the light-tree gate's from 32,605 to 32,408; the lighting-MIS,
   triangle-lighting and shadow-catcher gates are unchanged (identical counts), and the 51 corpus scenes with area
   lights compare within the practical bound against the CPU (their films differ from the earlier WGSL films within
   the run-to-run atomic spread). The change is shared WGSL: the tablet, the HP and the Samsung S20 renders are
   **owed** (no device was run).
46. **The Embree CPU device is a documented deviation from the BVH2 CPU oracle (accepted by the maintainer).**
   `CBC_HOST_CPU` (managed `CyclesBackend.Cpu`, capability name `cpu-embree`) leaves the BVH layout to Cycles, which
   chooses Embree. Against the CPU oracle, 17 of 20 targeted scenes are within the practical criterion; in 3 scenes one
   pixel is not: `linux-gates/closed-volumes` (29,21) blue 0.120316386 expected, 0.144943252 Embree (333 times the
   bound; 170 strict pixels of 3,072), `tree-principled` (61,7) red 0.054190658 / 0.0543723479 (2.99 times; 46 strict
   pixels), `lamps-and-mesh-lights` (61,7) red 0.252273291 / 0.252776295 (5.01 times; 121 strict pixels). Both
   backends repeat bit for bit. Inference: one path diverges through Embree's own robust triangle arithmetic against
   Cycles' BVH2 intersection (Cycles' expected Embree options are set). The CPU oracle (`CBC_HOST_CPU_REFERENCE`,
   `cpu-*` backends) stays BVH2 and its criterion is unchanged: no film is judged against Embree, and the oracle
   corpus stays bit-identical with Embree in the build. Backend `embree-cpu-x64-linux` of
   `native/oracle/render_oracles.py` reproduces the comparison; it is reported, not a gate. The host builds with
   Embree on linux-x64, linux-arm64 (cross build), android-arm64 and android-x64; the macOS and Windows recipes are
   wired, not yet compiled.
47. **A heterogeneous probe scene one pixel off the CPU (accepted by the maintainer for now; not a committed scene).** A
   probe scene with heterogeneous media keeps 3 practical differences at one pixel. A pixel-targeted lockstep found one
   path off in 2 of 76 dispatches: a primary ray with the guidance's majorant scale 518 steps through more than 100
   null collisions, and 1-2 ulp differences then select another reservoir candidate (inference: inherent last-bit
   arithmetic, the noise density and the octree extrema not being bit-identical to the CPU's). Correctly rounded
   divisions in that step did not remove it and moved a flip into a committed scene, so the validated arithmetic stays.
   Every committed heterogeneous and ray-marching scene is perfect; the exact fix is due only if this appears in a
   committed scene. It did once, on scalar ARM64: `volumes/ray-marching-heterogeneous-point` is fixed (see "Ray marching's
   channel pick on scalar ARM64" under Resolved). That fix is on the ray-marching path, so the probes stay open: in x64 WGSL
   against the x64 CPU three of the four probe variants still fail (3, 3 and 4 practical; one variant is perfect).
   - **Correctly rounded `expf` and `logf` in `vh_step` do not fix it (tested 2026-11-09, diagnostic WGSL overrides of the
     current tree).** On the four probes (failing pixel (19, 3) of `nodirect` and `object`: device 0.0340005, CPU 0.0341420;
     `const` (18, 14): 0.0241337 against 0.0233084): with the driver's functions 0 / 4 / 3 / 3 practical (b0 / const /
     nodirect / object); with correctly rounded `logf` and `expf` in the free-flight distance, the residual carry-over and the
     majorant weight, 36 / 5 / 3 / 3; with the step's divisions correctly rounded as well, 6 / 0 / 3 / 3. Each variant moves the
     flips between probes, as the correctly rounded divisions did before. FACT (this machine's glibc 2.41, 1,000,000 inputs
     each): `logf(1 - r)` for uniform r differs from the correctly rounded result on 0.72%, `expf` on 0.06-0.08%, so the CPU's
     sampling distances are not correctly rounded either, and a path with more than 100 null collisions meets such an input
     with high probability (INFERENCE: about half of them). Matching the oracle bit for bit would take glibc's own `logf` and
     `expf` algorithms, which cannot be copied into this repository (their licence is not compatible with this repository's). The operation where the two sides first part was
     not traced again (the earlier lockstep found 1-2 ulp differences that select another reservoir candidate).
   - The same class appears in two variants of committed scenes that are not committed for that reason:
     `volumes/tree-heterogeneous` with Sobol-Burley (38 practical, a 14-pixel cluster spread by the guidance's denoised passes,
     maximum 0.0782) and with light linking (3 practical at pixel (19, 3) again, maximum 0.0365); both outcomes move with the
     same overrides (3 practical, maximum 8.8e-4, and 7.1e-4). The ray-marching path, by contrast, is fixed by correctly
     rounded `expf` and `logf` (see "BSDF nodes, sampling patterns, denoising features and light linking").
48. (resolved, see "Resolved" below) Was: **Moving and deforming emissive quad: one bright film component off the CPU, without shadow linking.** Found with the shadow linking gate's former case 7 (the same scene with memberships at the defaults and set 0 gives the same numbers: component 2016 actual 1.277440, expected 0.552540; object motion alone or deformation alone pass). A next-event ray at a sample near the panel's diagonal grazes the panel's other triangle at the ray's end (blocker the light's own object, t equal to tmax in six digits): the CPU's ray is blocked, the device's is not. INFERENCE: the last bits of item 15 decide a decision in this fold. The gate then carried a moving emitter and a deforming emitter separately.
49. (resolved, see "Resolved" below) Was: **A volume scene and then a scene without volumes on one device.** The second render stopped with invalid data (mask 1), no image.
50. (resolved, see "Resolved" below) Was: **`volumes/scatter-world` and `volumes/world-volume-point` have no box medium.**
51. (replaced by item 53) Was: **Volumes with a finite spherical lamp inside the medium.** The cause is now known; item 53 carries it.
52. **Heterogeneous medium: an intermittent wrong path on Intel (Linux). Not our WGSL or host code: the Intel driver or
   hardware, determined 2026-11-06; the gates are not relaxed. Mitigated twice: the heterogeneous integration is split into
   a step entry and an evaluation entry (see "Split"), and the transparent shadow entry of a heterogeneous scene is declared
   with 64 invocations per workgroup (see "Cycles v5.3.0: back in the transparent shadow entry", the last point of this
   item). Observed again between the two (on Cycles v5.3.0, at a high rate in two scenes) and not in the measurements made
   after the second; the driver fault itself is not fixed.**
   `codebrix_cycles_volume_gate` cases 35 and 55 (equiangular sampling without MIS) sometimes fail with
   `shadow_path.throughput` NaN or a `path.bounce` integer mismatch, so a `volume_gate.py` or `volume_boundary_gate.py` run
   can fail on a good tree. Rate on the UHD Graphics 770 (ADL-S GT1, Mesa 25.0.7, i915, kernel 6.12): case 55 evaluated 20
   times in each of 6 processes, 7 of the 120 evaluations failed (paths 303, 618, 693 twice, 1302 twice, 1491) and 4 of the 6
   processes failed at least once. Failures fall on single evaluations inside one process, so neither pipeline compilation nor
   scene preparation decides it. Earlier findings that still hold: no host-load dependence; neither a wait after every
   dispatch nor `INTEL_DEBUG=sync` stops it; the source shape moves it; the same paths recur.
   - **One dispatch.** A capture of one evaluation's commands (the render recorder), replayed without Cycles, differs in 9 of
     59 repeats. `shade_volume_heterogeneous` alone, restored to the same arena before every repeat, gives a different arena
     in 5 of 99 and 10 of 100. A failing path leaves the null-scattering state machine early. Path 150's record holds a direct
     scatter whose weight is the untouched input (throughput / continuation, 0.8, 1.0667, 0.5333) with a closure count of 0,
     hence the NaN in `shade_volume_light`; its SVM stack slot and scratch closure show a last evaluation at another position.
   - **Not ours (FACT).** (1) The entry's SPIR-V as naga emits it (only the Shader capability) runs in a plain Vulkan program
     with no WebGPU: one storage buffer, one uniform, one dispatch of 9 workgroups. It differs in 19 of 200 and 35 of 300
     repeats on Intel and in 0 of 99 on llvmpipe; the gate itself passed 300 of 300 evaluations on llvmpipe. (2) Every
     invocation's write set, measured alone, is disjoint from every other's except the queue counters (atomics). It stays in
     its own record, closure slots, SVM stack slot, film pixel and path state and never touches the shared tables; 16-bit
     state stores are atomic. So no invocation can change another's inputs. (3) All 428 function variables of the SPIR-V
     have initializers. (4) The same work never fails without concurrency: one invocation alone 0 of 299, its SIMD8 thread
     0 of 299, one workgroup 0 of 299, the 9 workgroups one after another 0 of 300 in both programs, with outputs
     bit-identical to the concurrent majority. Concurrent workgroups: 2 gave 0 of 299, 4 gave 14 of 299, 9 about 1 in 10.
   - **Intel compiler knobs** (plain Vulkan program unless noted): `INTEL_DEBUG=swsb-stall` 0 of 300 (WebGPU replay 1 of
     100; verified in the assembly, 61,639 instructions become 137,885), `spill_fs` 0 of 100 (WebGPU replay), `nodualobj` 28
     of 200, `nocompact` 13 of 200. The entry compiles SIMD8: 61,639 instructions, 1,248 spills and 2,165 fills. Inference, not
     proved: a hazard in the Intel compiler or hardware (a register dependency not honoured, or the scratch the spills use)
     that shows when many threads compete for memory; nothing here separates compiler from hardware. No other Intel
     generation was tried. Inference: the earlier second face (one path left in SHADE_SHADOW after
     `shade_shadow_transparent`) is the same class in another long entry.
   - **After the volume module shrink (2026-11-09; the BSDF handler out of the volume module, the heterogeneous entry
     77,707 -> 53,400 SIMD8 instructions and 1,552 -> 1,091 spills).** Case 55 alone (`CODEBRIX_CYCLES_VOLUME_GATE_REPEAT=55:N`,
     a measurement option of the gate, never a verdict): 0 of 120 evaluations (6 processes of 20), then 4 of 300 in rounds
     alternated with the earlier WGSL text loaded into the same binary (diagnostic `CODEBRIX_CYCLES_WGSL_LOAD`), which failed
     25 of 300, then 4 of 300 on the final tree (case 55's modules unchanged). The rate fell from about 8% to about 1% (8 of
     720; 95% interval 0.48% to 2.2%), the same failure (a shadow path's throughput NaN at path 291, five times, and a path
     throughput at path 711, three times): reduced, not removed. At the earlier rate (7 in 120) 8 or fewer failures in 720
     has probability 7e-11. Step 2, the split, measured first (the entry compiled with one part stubbed out through a
     diagnostic WGSL text; SIMD8 instructions and spills, and the envelope's maxEndIp, of `volumes/heterogeneous-point`'s
     module; the gate's case-55 module in parentheses):
     | variant of `shade_volume_heterogeneous` | instructions | spills | maxEndIp |
     | --- | --- | --- | --- |
     | as built | 53,400 (53,893) | 1,091 (1,089) | 36,703 (37,440) |
     | the null-scattering loop with `vh_step`, `vh_eval` replaced by loads | 35,811 (35,811) | 360 | 27,578 |
     | without the loop (set-up and tail only) | 1,223 (SIMD16) | 0 | 1,147 |
     | without the tail (MIS weight, emission, optical depth, records, hand-off) | 41,232 (42,251) | 1,039 (1,044) | 27,804 (28,541) |
     The loop is about 98% of the entry and nearly all of its spills (the SVM evaluation inside it about a third of the
     instructions and two thirds of the spills); the tail is 21.6-22.8% of the instructions and under 5% of the spills; no part
     outside the loop reaches a quarter. Moving the loop's evaluations to another entry would take one dispatch pair per
     evaluation (hundreds per path). So the split was not made and the limitation stands with this rate.
   - **Item 47 is another class.** Its probe `probe-het-nodirect` fails the same 3 film components (one pixel, maximum
     1.415e-4) in all 4 films of 2 processes, deterministically.
   - **Reproducer** (kept by the maintainer outside the repository): the plain Vulkan program, the entry's
     SPIR-V, the arena before the dispatch, the reference arena and the 128-byte uniform. The arenas are 19.6 MB each,
     compressed.
   - **The maintainer's rulings (2026-11-06).** It is not reported upstream at this time. It is documented as a driver
     limitation (AGENT-README, "KNOWN DRIVER LIMITATION: HETEROGENEOUS VOLUMES ON INTEL GRAPHICS"). A failing run of the
     volume gates is reported, rerun once, and both results recorded. The gates are never run under a driver debug flag
     for a verdict.
   - **The HP (Intel Xe, Mesa 24.0.8, Android x64): also exposed.** Case 55 alone, 20 evaluations in each of 6 processes, on
     the tree with item 54's normalize: 4 of 120 evaluations failed the practical comparison, 4 of 6 processes at least once,
     at repeats 1, 19, 0 and 11 of their processes, so the failure lands on single evaluations as on Linux (7 of 120 there).
     Inference: the same fault. The failing values were not captured on the HP, and the plain Vulkan program was not run
     there. In the same tree's 60 scene renders on the HP, heterogeneous volumes included, nothing fell outside practical.
   - **Split (done).** `shade_volume_heterogeneous` ran `volume_integrate_heterogeneous`'s whole loop,
     with a shader evaluation per step, in one entry. It is now cut at that evaluation: `shade_volume_heterogeneous` runs
     the state machine (`vh_step`) until a step asks for the shader at a position, stores the whole `VhState` (168 words),
     the entry's context and the request in the input's split record and counts the request; `shade_volume_heterogeneous_eval`
     evaluates the shader (`vh_eval`); the host repeats the pair, in batches of 8 between two reads of the request count,
     until a step dispatch makes no request (`volume.cpp`; recorder entry 67). The operations and their order are the
     loop's. Sizes (`intel_compile_envelope.py`, `volumes/heterogeneous-point` and `curves-b/volume-heterogeneous`): step
     entry maxEndIp 29,062-29,124 and 538,852-541,162 inlined bytes, evaluation entry 9,211 and 244,271-251,086 bytes; the
     single entry was 36,703-38,276 and 732,652 bytes. Rates on the UHD Graphics 770, Mesa 25.0.7, same day:
     `curves-b/volume-heterogeneous` (16 samples, 64x48, direct renders judged practical against the CPU film): 18 of 64
     films wrong before the split (4, 5, 3 and 6 of 16 on four variants of the text: the tree as it was, with item 120's
     scatter-probability order reverted, without the surface's data-pass bookkeeping call, with the reservoir `mix` order
     of item 120's last point), 0 of 32 after it; volume gate case 55 (`CODEBRIX_CYCLES_VOLUME_GATE_REPEAT=55:20`, 15 processes): 6 of 300
     evaluations failed before (the signature above: path 291, shadow throughput NaN), 0 of 620 after. At the rates before,
     0 of 32 has probability about 3e-5 and 0 of 620 about 4e-6. Inference, not shown: the fault needs an entry of the old
     size (instructions, spills), so a later change that regrows either entry could bring it back; the second face (a
     path delayed in `shade_shadow_transparent`) was not measured here.
     With the split, the heterogeneous world scenes of item 140 (`volumes/heterogeneous-world-volume`,
     `volumes/heterogeneous-in-heterogeneous-world`): 0 of 16 direct renders wrong each.
   - **Cycles v5.3.0: back in the transparent shadow entry (2026-11-13).** FACT. On the v5.3.0 tree the fault showed again
     in `volumes/light-path-heterogeneous-equiangular` and `volumes/light-path-heterogeneous-point` (32x24, 16 samples, two
     repeats, every repeat judged practical against the CPU film): single wrong paths, finite, on different pixels from film
     to film, the same paths recurring across processes, and every film without one bitwise one of two films one unit in
     the last place apart. Rate before, UHD Graphics 770, Mesa 25.0.7, the GPU shared with other renders: 10 of 14
     renders of the first scene failed at least one repeat and 4 of 6 of the second (single renders with a cold driver
     cache); in direct renders alternated with the variants below, 30 of 60 films of the first scene held at least one wrong
     path. What was measured on that scene, as temporary texts loaded into one binary (`CODEBRIX_CYCLES_WGSL_LOAD`),
     alternated with the unchanged text in the same rounds, films with a wrong path of 16:
     | text | films with a wrong path | unchanged text, same rounds |
     | --- | --- | --- |
     | `vh_expected_steps` written inline at its two call sites (step entry and shadow entry) | 1 | 9 |
     | the same in the volume module only; in the shadow module only | 8; 6 | 7 |
     | `surface_differentials` without its ordering barriers | 11 | 9 |
     | the tail of the step entry (after the loop) run by the evaluation entry: step entry 667,308 -> 540,676 bytes | 7 | 7 |
     | `shade_volume_heterogeneous` with one invocation per workgroup; the evaluation entry too | 11; 9 | 5 |
     | `shade_shadow_transparent` with 64 invocations per workgroup | 0 | 5 |
     So the rate follows the shape of the compiled text and not its size alone (a helper call of 169 bytes moves it; a step
     entry of the size the split had left does not lower it). Inference from the last row: the wrong paths of these scenes
     are computed in `shade_shadow_transparent`, the "second face" above; with that entry at 64 invocations per workgroup
     all 16 films are one film, bitwise. The entry is 762,268 inlined bytes in these scenes and 19,271 backend instructions declared 64
     (18,426 declared 1; `intel_compile_envelope.py`), smaller than the step entry, so the entry's size is not what the
     fault needs. Inference, not shown: with one invocation per workgroup the driver runs many more concurrent threads of
     the entry, and the fault needs that concurrency (the plain Vulkan measurements above: none alone, more with more
     concurrent workgroups).
     Change: in a module with a heterogeneous medium `shade_shadow_transparent` is declared `@workgroup_size(64)`
     (`wavefront_shadow.wgsl`); every other module's text is unchanged (one invocation), Intel through Metal and the
     conservative tier build the entry with one invocation as before (`pipelines.cpp`). The entry's code, arithmetic and
     order are unchanged; the film of a heterogeneous scene can differ from the earlier one in the last place of a few
     values (the order of the per-word film additions: 2 values of 3,072 by at most 2 units in the first scene). Rate
     after, same device, same day, the GPU shared in the same way: 24 of 24 single renders of the first scene and 12 of 12
     of the second passed every repeat (48 and 24 films, each scene one film bitwise throughout); at the rates before, that has
     probability under 1e-9. One render each of `volumes/heterogeneous-point`, `volumes/motion-moving-heterogeneous`,
     `volumes/ray-marching-heterogeneous-point`, `volumes/catcher-heterogeneous`, `curves-b/volume-heterogeneous` and
     `volumes/heterogeneous-in-heterogeneous-world`: perfect. Not measured: the step entry's own rate on this tree apart from
     the shadow entry's (no film of the measurements after the change held a wrong path), other Intel generations, any
     other platform (the declaration is shared WGSL: unverified elsewhere), an idle GPU.
53. **A finite sphere lamp inside a medium: a last-bit branch on the lamp's surface (accepted by the maintainer as a documented deviation, like item 47; the two reproducer scenes are not in the corpus).** A path that hits
   the lamp from the medium continues through it, and its next segment starts on the sphere, one float past the hit.
   `point_light_sample` branches there on `d_sq > r_sq`, within rounding: the two sides give different points for
   equiangular sampling, so one path's direct light differs by a large factor (one traced case: device `direct_t` 0.359
   against 0.2265, from a ray origin 1, 1 and 16 ulps off), and the volume guiding filter then spreads that pixel. A scattering
   box with a radius 0.4 sphere inside it fails 358 of 6144 film components (max 0.0601), one with a radius 0.5 sphere across
   its top face 6 of 6144 (max 4.22e-3). A point lamp of radius 0 has no such surface, and the committed volume scenes keep
   their lamps outside the box. Inference for the last bit: the device's `expf` and `logf` in the distance chain are
   correctly rounded and glibc's are not (measured on 300,000 inputs: `logf` differs on 0.74%, `expf` on 0.07%), so
   bit-identity with one oracle would take that oracle's C library algorithms and would not hold for the others.
54. (resolved, see "Resolved" below) Was: **Volume phase sampling's normalize on scalar ARM64 (`volumes/scatter-mesh-light`).**
55. **Uninitialized bytes in uploaded scene tables (harmless so far; found by fingerprint mode).** FACT: two runs of one scene on one
    device upload different bytes in these places, all from pinned scene code: `lights` and `shaders` (table memory from `device_memory::host_alloc`
    is not cleared, and union members of another light type and padding stay as the allocator left them) and `svm_nodes` (the padding byte of
    `SVMNodeRaycast`, a stack copy). INFERENCE: the kernels never read these bytes, because the CPU kernels would then differ from run to run. Fingerprint
    mode clears the table memory in `WebGPUDevice::host_alloc`, in that mode only. `image_textures` is a fourth place: `KernelImageTexture` is a stack copy, and the
    8 bytes of padding before `transform_3d` hold whatever was on the stack (on the tablet, a host pointer); the fingerprint masks them in its hash. The raycast byte has no such
    simple mask, so `surface-nodes/raycast` and `passes/with-surface-nodes-raycast` have no stable data hash; they are listed as always run. A scene with several images can also swap two images' ids and addresses
    between runs (`assets/bench_01`: `svm_nodes` and the image uploads, with one or four workers), so such a scene is listed too, and `linux-gates/closed-volumes` on the two Android devices changes the order of its BVH, object and octree tables between runs. `volumes/tree-world` has no stable data hash on the HP either (the cause is not looked into), so it is listed too. Since 2026-11-12 the device clears these bytes in its own upload path, without a change to pinned code: `WebGPUDevice::host_alloc`
    clears table memory in every mode (fingerprint mode did already, so fingerprints do not change), and `mem_copy_to` clears the padding of every
    reachable `SVMNodeRaycast` record in `svm_nodes` before the upload (`svm_canonical_padding`: the byte after `only_local` and the three tail
    bytes after `hit_normal_offset`, found by `CODEBRIX_CYCLES_FINGERPRINT_DUMP`; `displacement/stateful-nodes` had the same unstable bytes
    through its Raycast node). No kernel reads these bytes (the WGSL reads `only_local` as a byte and `num_attributes` as a half word). The image
    upload order of scenes with several images (`assets/bench_01`) and the Android table orders are not changed.
56. **The render scheduler's clock.** FACT: `RenderScheduler::calculate_num_samples_per_update` uses measured time, so outside volume scenes (one sample per
    update, `path_trace.cpp` overlay) the command sequence of a real render is not a fixed function of its inputs. The film does not depend on that grouping
    (per-sample random numbers; `repeatBitwiseIdentical`), apart from the known run-to-run atomic family. So no hash of a real render's whole command sequence
    can be compared between runs, and fingerprint mode fixes one sample per update for its walk. Decided on 2026-11-12 (no change): what a consumer can
    observe of the clock is the grouping of samples into updates, that is how many `CBC_EVENT_PROGRESS` events a render raises and at which
    `samples_done` values, and the render time; the finished film is the same function of the scene apart from the accepted last-bit variation
    of the film adds (item 122). A fixed number of samples per update (as in fingerprint and capture modes) would make the command sequence a
    fixed function of the inputs, but it does not make WebGPU films repeat-identical (item 122: 35 to 86 film words still differ between renders
    with one sample per update) and it gives up the scheduler's throughput, so the product keeps the pinned scheduler.
65. **Curves on the reference devices: not run yet.** Static curves pass on Linux in x64 arithmetic against the x64 CPU oracle. `arm64-scalar` on Linux compiles and runs, judged against nothing here (cross-ISA, reported): the tablet and the HP have not run `curve_gate`, `curve_render_gate` or `scenes/curves/`, and the ARM64 oracle has no films for that family.
66. **Superset groups above 0 do not compile in the shadow module: RESOLVED.** `CODEBRIX_CYCLES_SHADER_SPECIALIZATION=superset:1` failed in scenes with shadow paths, with or without curves: `no definition in scope for identifier: vh_stack_shader`. FACT: the shadow module holds the shared octree tracer (`wavefront_volume_octree.wgsl`, region `VOLUME_HETEROGENEOUS`), which reads the shadow volume stack through `vh_stack_shader` and `vh_stack_object`, defined in `wavefront_shadow.wgsl` under `VOLUME_SHADOW` and `VOLUME_HETEROGENEOUS`; a superset group can add `VOLUME_HETEROGENEOUS` (not a scene-only region) without `VOLUME_SHADOW` (scene-only). Group 0 compiled. Fix (`native/tools/build_cycles.py`): the shadow module's copy of the tracer is also inside a `VOLUME_SHADOW` region (its notice lines stay outside, so every scene-specialized module keeps its text: a scene module with `VOLUME_HETEROGENEOUS` and without `VOLUME_SHADOW` did not compile before either). `specialization_check.py` now runs every superset group on scenes with shadows. Diagnostic mode only; product renders use scene specialization.
70. (resolved, see "Resolved" below)
71. **Curve transparency is baked before the object flags reach a GPU.** FACT: `ObjectManager::apply_static_transforms` sets
    `SD_OBJECT_TRANSFORM_APPLIED` in the host's `object_flag` array and `Hair::update_shadow_transparency` evaluates right after, before that
    table is copied to a device. The CPU kernels read the host array (shared memory) and see the flag; a GPU device sees the previous upload,
    transforms an already baked curve a second time, and bakes another colour wherever the shader depends on position (the curve shadow gate's
    checker: 21 of 88 words on the baked curves until fixed). The WebGPU device now uploads the flag table again before the evaluation
    (`enqueue_curve_shadow_eval`). INFERENCE, not run: the pinned GPU backends (Metal included) bake the stale way.
76. **Hair closures on the reference devices: not run yet.** The Hair BSDF and the Chiang model pass on Linux in x64 arithmetic against the x64 CPU oracle (`native/tools/hair_gate.py`, `scenes/hair/`). `arm64-scalar` on Linux compiles and runs them; no ARM64 oracle exists for this family yet, so that says nothing about correctness there. The Adreno 730 has not compiled them: the code has no arrays of its own and its loops run through one body, but it inlines `family_exp` and `family_log_parts`, which do hold constant arrays.
77. **Chiang hair at Coat 1: the independent image differs past the practical tolerance (reported, not refused).** Coat 1 puts the primary reflection's variance at its clamp (0.001, about 5e-7 after the fit), and Mp's exponent then scales a direction's last bit by about 2e6. With identical inputs the device matches the CPU kernels (the state gates and the stage-locked `hair_render` include Coat 1), but an independent CPU render reaches the hair a last bit away from the GPU's path and one film component differs by 2.6e-3 relative (`codebrix_cycles_hair_curve_render_gate OUT 15`, pixel 1499: 1.980320 against 1.985554). Coat 0.9 passes with a largest error of 2.1e-6. INFERENCE: the same holds, more weakly, for any Chiang lobe whose variance approaches the clamp; Roughness 0.002 passed. A decision for the maintainer: accept by the image rule as is, or refuse by name.
78. **Hair BSDF transmission with a sharp azimuthal lobe: the same in an independent image (reported, not refused).** The pinned `bsdf_hair_transmission_eval` takes `fast_acosf` of a cosine near -1 at the lobe's peak, where its square root turns a last-bit difference of the direction into about 2.4e-4 rad, against a lobe as narrow as RoughnessV (clamped at 0.001). The state gates (identical inputs) pass at the clamp; `scenes/hair/transmission-rough` with RoughnessV 0.0001 or 0.01 differs past the practical tolerance in one or two film components (largest relative error 8.4e-4), with 0.1 and 0.3 it matches to 1.9e-6, so the committed scene keeps 0.1. A decision for the maintainer, with item 77.
81. **Elliptical Huang hair on curves with transparent shadows.** `PrincipledHairBsdfNode::has_surface_transparent` is true for the
    Huang model when the aspect ratio is not 1 or is linked, so with the shader's transparent shadow on (the default) the scene
    evaluates the curve shadow transparency (`SHADER_EVAL_CURVE_SHADOW_TRANSPARENCY`) and traces transparent shadows through
    curves (section "Curves B: transparent shadows"). `scenes/hair/huang-default-shadows-thick` renders so on Linux within the
    practical tolerance (no practical failure, 1,332 strict differences); the other Huang curve scenes set
    `use_transparent_shadow` false. Not yet run on the reference devices (item 83).
82. **Argument evaluation order in the pinned Huang closure.** `make_float2(lcg_step_float(&lcg), lcg_step_float(&lcg))` (the
    microfacet samples of `bsdf_hair_huang_eval_residual` and `bsdf_hair_huang_sample`) leaves the order of the two draws to the
    compiler. Probed at -O0, -O2 and -O3: Debian GCC 14.2 for x86-64, which builds the Linux x64 CPU oracle, evaluates the second
    argument first; GCC 14.2 for AArch64, which builds the scalar ARM64 oracle, and clang (macOS, the Android NDK) evaluate the
    first argument first. The device follows the oracle of its arithmetic: both Huang sites draw in sequence and select x and y on
    `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE` (`arm64-scalar` draws x first, `x64-sse4.2` y first), so it matches each oracle bit for bit
    in the random number position. Corrected at device checkpoint 1 (2026-11-07): this item said that GCC builds both Linux CPU
    oracles with the second argument first, which had been checked on x86-64 only; the tablet's Huang scenes then failed against
    the ARM64 oracle films until the select was added (`native/shaders/wavefront_hair_huang.wgsl`). A CPU kernel built with clang
    or the Metal backend draws x first, so Huang films there differ from the x64 Linux CPU films beyond the tolerance: a
    gold-standard disagreement, reported, never tuned. Found at checkpoint 1, not fixed: on the HP the Huang gate's in-process CPU
    reference is built with the NDK's clang (x first) while the device runs the x64 arithmetic (y first), the same disagreement
    inside that gate.
83. **Huang hair on the reference devices: not run yet.** Linux x64 only. The arithmetic every branch and random number depends
    on goes through the rounding adapters (section "Principled Hair, Huang model"), so `arm64-scalar` needs no ISA-specific code
    in the closure; the tablet and the HP have not compiled the two entries.
84. **The sampling family room with its glass sphere differs in one pixel: RESOLVED by item 152.** `room.scene` of
    `author_sampling.py` with an empty integrator block (8 samples, 64 x 48; now committed as `sampling/tabulated-sobol-room`)
    gave 3 practical failures at x=34, y=20 (1.88 times the tolerance); it is perfect since item 152.
86. **Point clouds on the reference devices: not run yet.** Points pass on Linux in x64 arithmetic against the x64 CPU oracle (`native/tools/point_gate.py`, `scenes/points/`). `arm64-scalar` on Linux compiles and runs, judged against nothing here. No ARM64 oracle exists for this family, so that says nothing about correctness there. Checkpoint 1 and the ARM64 oracle films owe them.
87. **The pinned kernel reads an uninitialized stack for a Both displacement shader on a point or a curve: refused by the host on every backend (the maintainer's ruling).** `svm_node_set_bump` loads `bump_state_offset + 4` and `+ 7`, which `svm_node_enter_bump_eval` only stores when `ATTR_STD_POSITION_UNDISPLACED` is found, and only meshes have it (`scene/mesh.cpp`). The WGSL stack check reports it (mask 8), so the device refuses that combination by name; the CPU's result depends on what the stack held. The host now refuses it before any device sees the scene, on the CPU, Metal and WebGPU backends alike (`validate_unavailable` in `native/host/host_scene.inc`: a `used_shaders` entry of a hair or point cloud geometry with `displacement_method` `both` and a linked `Displacement` output input; `CBC_UNSUPPORTED`, "Unsupported feature: curves and points with a Both displacement shader ..."; AGENT-README.txt "RENDER-TIME REJECTIONS", every backend). The device's own refusal (`validate_curves`, `validate_points`) stays as the device's second line, which `point_gate` exercises without the host. Keep both unless the kernel changes. Evidence (2026-11-11, `curves/thick-diffuse` and `points/diffuse` with displacement/both's Both shader on the curves or points, not committed): the CPU device (BVH2, 1, 2, 4 and 8 threads, 4 threads twice) and the Embree CPU device (twice), each process rendering twice, gave 13 distinct film hashes in 14 films per scene; the two films of one process differed in 12 of 14 processes; up to 2,481 (curves) and 3,105 (points) of 12,288 film components differed, by up to 0.173 and 0.432. FACT from the pinned source: `svm_eval_nodes` declares the stack `float stack[SVM_STACK_SIZE]` without initializer (`kernel/svm/svm.h`) and Cycles' Metal device compiles the same kernel source, so its result there is not defined by the source either. Evidence at Cycles v5.3.0 on Apple Silicon (`native/evidence/macos-arm64-survey-20261113/`, row 6): the CPU films were not repeat-identical, and two Metal runs disagreed with each other (BVH2 and MetalRT) far beyond Metal's repeat noise.
98. **Device replays of Linux x64 captures: three scenes cannot pass bit for bit on another GPU (a known cross-GPU limitation;
    recorded, not fixed).** The device job `oracle-replays` replays 20 Linux x64 captures of oracle scenes on the device with every
    readback checked bit for bit. Three cannot pass on a GPU other than the one that captured them, and no product code is wrong:
    - `volumes/heterogeneous-point`: the capture's arena (142,966,848 B) is larger than the Adreno 730's storage binding limit
      (134,217,728 B), so the replay stops at the upload ("Buffer exceeds WebGPU limits"). The product caps arena growth at the
      device's own limit, and the scene passes as a corpus render on the tablet.
    - `denoise/beckmann-on`: command 1453 is the film readback for CPU denoising; 704 of its 10,752 words differ, by at most
      2.5e-5. Continued past it, the replayed film passes against the CPU film by the film criterion (largest difference 5.3e-4).
    - `sampling/adaptive-auto`: command 6441 reads one path count of 114 against the capture's 113, one path's discrete decision
      flipped by a last-bit float difference between the two GPUs (the cause is an inference).
    The three pass as corpus renders on the device. Tablet: 17 of 20 replay, these three fail. HP: the job passed. Nothing is
    refused and no criterion changes; the job's failures on exactly these scenes are recorded with this number. Earlier device
    replays (the mixed scene, the bench, the native image render) do no film readback, stay under 128 MiB and had no flip.
    Planned before device checkpoint 2: captures cap their arena growth at the smallest reference device's binding limit, and a
    film readback is judged by the film criterion instead of bit for bit; decision-flip readbacks get a design note (a fixture or
    the scheduler), and the check is never loosened.
99. **Adreno 730: the Principled SVM probe module with the Texture Coordinate handler fails to link (recorded, not fixed).** The
    device gate `principled_svm` (materials corpus) passes all 251 of its cases on the Samsung SM-X700, then the driver fails to link
    the next rejection-probe module (`AdrenoVK-0: Failed to link shaders` in logcat; wgpu then reports `Parent device is lost`),
    3 of 3 runs, with and without reference import. The module that fails is the one before it (Principled with subsurface, thin
    film, thin wall, glass, transparent, diffuse, holdout, set normal and translucent, which links) plus the Texture Coordinate
    handler: the two differ in one switch case, which calls `svm_texco` instead of `svm_error`. This is the per-invocation register
    or private-memory class of the Adreno 730 Principled device loss fixed earlier (SVM stack in a per-invocation arena slot); it is
    new because the Principled subsurface region joined the probe. INFERENCE, untested: a product Principled scene with subsurface,
    thin film, thin wall and a Texture Coordinate node may fail the same way in `prepare_surface` on the Adreno 730. Linux and the
    HP pass. Planned before device checkpoint 2: reduce the module's register or private-memory pressure, bisected on the device
    with `native/tools/compile_probe.cpp` on the failing probe module; no criterion changes and nothing is refused.
105. **Degenerate area lights and portals: replaced by item 148.** The refusal "WebGPU degenerate area light not implemented"
    is gone: an area light whose axis length underflows to zero renders as the CPU renders it (item 148), and what remains
    refused is named there (an axis of infinities without a NaN, and the narrower cases of a spread of zero, an overflowed
    axis and portals of zero extent that items 239, 233 and 238 name; the light tree at a transmissive point, a spread
    below 1e-5 in a volume, a spread of zero, an overflowed axis and portals of zero extent render since, items 222, 223,
    239, 233 and 238). FACT (2026-11-12, probe films): the inference of this item that "the NaNs fall out"
    holds for a spread above zero only; with a spread of zero the CPU's next-event direction is NaN and its microfacet
    closures turn it into finite light (item 148).
106. **Background light portals with volume direct light: RESOLVED in the same session.** With the portal strategy inlined,
    `shade_volume_segment` measured 1,320,215 bytes and `shade_volume_light` 1,535,058 bytes (size-guard estimates 66,011 and
    76,753 Intel instructions), above the compile envelope. In a scene with portals the volume light entries now come from the
    module variant with `SF_BACKGROUND_SAMPLE_ENTRY` (a background lamp is left pending in `light_sample_lamp`), and a new entry,
    `shade_volume_light_background`, dispatched before `shade_volume_light`, samples the background light at the scatter position
    (the lamp's preamble, `background_light_sample` with the portal strategy, the selection's pdf factor) into record words 128 to
    183, which `shade_volume_light` reads. Recorder entry 62. Scenes without portals compile the same modules.
    The environment gate's volume-probe cases build the probe as the volume light entries are built (with
    `SF_BACKGROUND_SAMPLE_ENTRY`, so the probe entry inlines one copy of the background sampler); a probe entry with two
    copies gives wrong samples (item 107).

107. **Two inlined copies of the portal sampler in one entry give wrong light samples on Intel: OPEN (driver); the device never builds such an entry (checked).** A compute entry that inlines `bgl_portal_light_sample` (the background
    light sample with the portal strategy) twice computes a wrong light sample on Mesa 25.0.7 (Intel), although both calls
    are the same function of the same inputs. Reproducer: the environment gate's case 17 (`hdri-mis-portals-volume-probe`: an
    HDRI world with MIS, two portals, every probe with N = 0 and the transmission flag) with its probe module specialized as
    `shader_features()|SF_VOLUME_LIGHT|SF_VOLUME_SHADOW` (no `SF_BACKGROUND_SAMPLE_ENTRY`) and the probe entry
    `var ls=light_sample_native(id.x,sd,r);{let s=light_select(id.x);ls=light_sample_lamp(id.x,sd,r,s);}`, so the
    background lamp is sampled twice and the second sample is recorded. Intel: sample 5's pdf 0.870900 against 0.871818
    from the CPU (direction identical). Recording both calls in the same invocation (`let first=ls;` before the second call)
    changes the failure: the two calls differ in 12 of 2035 valid samples (sample 159: pdf 4.976496 from the first call,
    0.008666 from the second), and the module changes what goes wrong (with the SVM nodes of earlier gate cases compiled in,
    directions that are not unit vectors). The same probe source on llvmpipe (Mesa 25.0.7, LLVM
    19.1.7; `CODEBRIX_CYCLES_WEBGPU_ADAPTER=software`) passes with no strict sample difference: sample 5's pdf is 0.871818,
    the CPU's value, against 0.870900 on Intel(R) UHD Graphics (ADL-S GT1), and 638 of the 2048 recorded pdfs differ between
    the two adapters. So it is a fault of the Intel driver (the class of item 52), not of our WGSL.
    Our state is ruled out by the module text: the 83 functions reachable from `light_select` and `light_sample_lamp` write
    no private variable and no heap word except the error word, and read none of the module's private variables. No built
    entry inlines the sampler twice: counted over the dumped modules of `world/portal-volume`,
    `world/portal-volume-heterogeneous` and `world/portal-volume-tree`, `shade_surface_light_background` and
    `shade_volume_light_background` inline it once each in the module variant that portal scenes build their light entries
    from, and every other entry of every dumped module once or not at all; the environment gate's probe inlines it once.
    **Structural since (build-time check).** `build_pipelines` counts the inlined copies of `bgl_portal_light_sample` in every
    entry it builds (`wgsl_inlined_copies`, call-tree paths as the size guard's `wgsl_inlined_bytes` walks them) and refuses an
    entry with more than one before the driver sees the text ("... inlines the portal light sampler N times ..."); every
    corpus scene's pipelines pass through it (fingerprint collection of the corpus). With every feature region on, only
    `shade_surface_light_background`, `shade_volume_light_background` and `mnee_receiver` reach the sampler, once each; with
    `SF_BACKGROUND_SAMPLE_ENTRY` off the lamp entries reach it once through `light_sample_lamp`. The environment gate checks
    the counter on a small module (one, two and three copies) and that `build_pipelines` refuses the two-copy entry
    (`portalSamplerGuardChecks` 2). Reproducer, a diagnostic of the same gate (never a verdict):
    `CODEBRIX_CYCLES_ENVIRONMENT_PORTAL_TWICE=1 codebrix_cycles_environment_gate OUT 17` builds the two-copy probe and fails
    at sample 5 (pdf 0.870900 against the CPU's 0.871818, as above); `=pruned` drops every function the two probe entries do
    not reach (the module the case writes to OUT/case-17/probe.wgsl) and fails the same way.

115. **Bake of a mesh with deformation motion on the WebGPU device: RESOLVED.** FACT: the pinned kernel places the texel on the
    mesh's static positions and marks the hit a plain triangle (`init_from_bake.h`: `triangle_point_normal`, `isect.type =
    PRIMITIVE_TRIANGLE`); the device's shading stages had read a deforming mesh's triangles only as motion triangles. The bake
    of such a mesh now sets `BAKE_DEFORM` (bit 245, `pipelines.cpp`), and `native_triangle_vertices` reads that mesh's plain
    triangles at the static positions (region `DEFORMING_PLAIN_TRIANGLES`, shared with the motion pass without motion blur);
    rays that leave the texel meet the mesh's motion triangles at the ray's time, as in a render. "WebGPU bake of a mesh with
    deformation motion not implemented" is gone. Covered by `bake_gate.py` `deformation_motion` (both backends) and the oracle
    scene `bake/deformation-motion`.
116. **A bake texel on a zero-area triangle: narrowed, see item 149.**
120. **Volume scatter probability: the defensive mix in the wrong order (RESOLVED).** Found as one failing pixel of
    `shadow-linking/volume-light-passes` ((50, 14), 25.9 times the practical tolerance). Cause (FACT): the WGSL
    `vl_scatter_probability` (`wavefront_volume.wgsl`, VOLUME_LIGHT) returned `attenuation*0.25 + guided*0.75`, where the pinned
    `volume_scatter_probability_homogeneous` returns `mix(attenuation, guided, 0.75)` and `util/math_base.h` `mix` is `a + t * (b - a)`; the
    two differ in the last bit. That bit moved one scatter distance by two ulps (pixel (52, 16), sample 2), a triangle light seen almost
    edge-on from the next surface (solid-angle sampling with `q` near 1) turned it into a 31% different light sample, the difference entered
    the volume guiding passes, and after 8 samples the RGBE word of the denoised volume scatter pass at (50, 14) read one quantum higher
    (mantissa 111 against 110), so that pixel's guided scatter probabilities changed and one high-throughput sample came out 1.6% higher. Evidence:
    per-sample render buffers of both devices; a lockstep transcription of the scene in a diagnostic gate build with the pinned guiding denoise
    between samples (bit-identical to the host CPU render at every sample); the pinned filter recomputed from each device's own buffer
    (exact on both); the GPU's light-sampling inputs against the pinned triangle sample on the CPU's state (the first difference is the shading
    point, two ulps); with the CPU's one RGBE word forced on the device, sample 8 equals the CPU's. Fix: the pinned order,
    `attenuation + 0.75 * (guided - attenuation)`, each operation rounded once. The scene is now perfect (worst ratio 0.528). Every volume
    scene with volume direct light compiles the changed `shade_volume`, `shade_volume_heterogeneous`, `shade_volume_phase` and
    `shade_volume_ray_marching`. The other sites, changed since (every `mix` of the production WGSL compared with the pinned expression it
    mirrors): the scenes without volume direct light use `volume_scatter_probability`, whose defensive mix had the same wrong order (its native
    `exp` and quotient are unchanged), and `wavefront_volume_heterogeneous.wgsl` used WGSL's built-in `mix`, whose form the WGSL specification
    does not fix, for the reservoir's emission, albedo and total weight (`volume_distance_sampling_finalize`); all four now compute
    `a + t * (b - a)` with each operation rounded once. The other mirrors of pinned `mix` and `interp` (the equiangular uniform fallback, the
    ray-marching shade offset, the Fournier-Forand Newton step, the film, curve, camera and SVM mix helpers) already had the pinned form.
121. **A scene without shadow linking after one with it, on the same device: paths sent to the dedicated light kernels (RESOLVED).** Found
    by the subsurface exit gate (`subsurface_exit_gate --one-device`). Cause (FACT): a device's specialization only grows (`pipeline_current` keeps a pipeline
    whose features are a superset), and the four SHADOW_LINKING sites that route a path to `INTERSECT_DEDICATED_LIGHT` (a surface bounce and a
    Ray Portal bounce in `wavefront_surface.wgsl`, a phase scatter in `wavefront_volume.wgsl` and `wavefront_volume_light.wgsl`) had no run-time
    test, so a later scene without `KERNEL_FEATURE_SHADOW_LINKING` queued paths for kernel 6 and the dispatch stopped with "Invalid native
    dedicated light dispatch without shadow linking" (where the pinned kernel sends them to `INTERSECT_CLOSEST`). Reproduced by shadow linking gate
    cases 21 (memberships and blocker sets reset between two renders of one scene, the consumer's scene edit) and 22 (a second scene without shadow
    linking on the same device). Fix: the pinned run-time test, `shadow_linking_scene_need_shadow_ray` (`kernel_features & KERNEL_FEATURE_SHADOW_LINKING`),
    at those four sites, inside the SHADOW_LINKING regions (modules of scenes without shadow linking are unchanged). The region's other code
    reads shadow set memberships, which are all `LIGHT_LINK_MASK_ALL` without the feature, so it already behaves as the pinned kernel's tests.
    Light linking has no such defect: every LIGHT_LINKING region tests `kernel_features` at run time (`light_link_enabled`, `vll_emission_visible`).
122. **`shadow-linking/shadow-catcher`: the Shadow Catcher pass at one pixel, from run to run: RESOLVED.** At pixel (45, 11) the CPU's
    converted Shadow Catcher value is exactly 0: no path there hit the catcher, so Combined and the Shadow Catcher Matte pass are sums of the same
    contributions, bit-equal on the CPU, and (combined - matte) / catcher is 0. The device gave 0 or a few 1e-5 (practical failure, absolute term
    5e-5) in 4 of 8 renders. Cause (FACT, raw render buffers after every update and a diagnostic log of every successful film add at that pixel):
    the device adds a contribution to each film word with its own atomic compare-exchange loop, and two contributions to one pixel in one
    dispatch take an undefined order per word, so Combined and the matte could take the same two values in opposite orders and differ by an ulp,
    which the division by the small catcher value (0.012) turns into the few 1e-5. Two sources: (a) the samples of one update run side by side
    (the scheduler gives 1 sample, then 15, per update): render pairs differ in 2,883 to 6,883 film words; with one sample per update only 35 to
    86; (b) within one sample, the next-event shadow paths of bounces 1 and 2 of the same main path (regular shadow paths, not dedicated light
    ones) in one `shade_shadow` dispatch: in 6 of 8 logged renders with one sample per update the two orders differed at that pixel. The CPU
    (megakernel) adds a pixel's samples in order and each shadow path right after the shading that made it, the same order for every word. Not
    specific to shadow linking: every WebGPU film varies between renders (486 of the 504 WGSL films of the 20261107 reference are not
    repeat-identical; `shadow-catcher/catcher-approximate`, `catcher-point-light` and `curves/shadow-catcher` differ in 1,092 to 2,810 film words
    between renders, their Shadow Catcher pass by up to 1.1e-5); only an exact 0 of the CPU makes it visible. Fix (`wavefront_shadow_catcher.wgsl`,
    the SHADOW_CATCHER regions of the callers): a matte path writes the matte colour and the combined colour while it holds the matte pass's first
    word (exchanged for a lock pattern, the other five words added atomically, the first word's sum stored last), so both passes take every
    matte contribution in the same order; every write of the matte colour goes through it, and `sc_combined` now writes the combined colour
    itself. The accumulation order is still not the CPU's (sums differ in the last bits as before), but where the CPU's two sums are equal the
    device's are too. Only shadow catcher scenes' modules change (of the 107 fingerprinted scenes, the 12 with a shadow catcher; scene data and
    commands identical). Evidence: the scene rendered 16 times in a row with Combined and the matte bit-equal at every pixel where the CPU's are
    and its pixel exactly 0, then 8 runs of two repeats perfect; the shadow catcher gate (all cases, 18 replays) and shadow linking gate case 13
    with its replay passed; WGSL films of the other 22 shadow catcher scenes with a CPU reference perfect; compile envelope of the 32 changed
    module texts passed (164 entries, worst 51,382 instructions).
125. **`PATH_RAY_SINGLE_PASS_DONE` in volume scenes: RESOLVED.** FACT: in a scene with volumes Cycles adds
    data passes of its own (sample count, volume majorant), so the film's pass flag is not zero, and the pinned
    `film_write_data_passes` sets `PATH_RAY_SINGLE_PASS_DONE` at a path's first surface that is not volume-only (with the alpha
    threshold rule) even when it writes nothing; the device's surface stage runs that function only with a data pass it writes
    (`FILM_DATA_PASSES`) or the shadow catcher's, so `path.flag` differed from the CPU at every such hit with a transparent
    background (seen in the MNEE state gate's volume case; the films did not change, since only AOV outputs and data passes read
    the flag). `connect_surface_light` now calls the shadow catcher's `sc_data_passes` (the bookkeeping only) in volume scenes
    without a shadow catcher, data passes or AOV outputs (regions `VOLUME_SHADOW`, `!SHADOW_CATCHER`, `!FILM_DATA_PASSES`,
    `!SVM_NODE_AOV`; the function and its constants under `DATA_PASS_BOOKKEEPING`, the shadow catcher or `VOLUME_SHADOW`), not at
    a subsurface exit point, which writes no data pass. AOV outputs in a scene with no other data pass take the same bookkeeping
    from their own function (`aov_single_pass_done`), so each module runs it from one place. Only modules of volume scenes
    change; `mnee_gate` case 24 compares `path.flag` exactly.
126. **`mnee_solve` over the Intel compile envelope with caustics, thick curves and a moving receiver: RESOLVED.** FACT
    (`intel_compile_envelope.py`, Mesa 25.0.7): with these three features the MNEE module's `mnee_solve` inlined to 1,113,292 bytes
    and reached 62,184 backend instructions (limit 60,000); the size came from the walk's traversal with curve and motion leaves
    (`mn_trace`, 440,312 bytes inlined) and `mnee_setup_manifold_vertex` with motion (339,114) in one entry. Without curves the entry
    is 964,054 bytes and 55,186 instructions (moving receiver: `mnee/glass-sphere-object-motion`, `glass-sphere-moving-caster`), with
    thick curves and no motion 784,018 bytes and 38,353 (`mnee/huang-hair-receiver`). Fix (feature bit 66 `MNEE_WALK_STAGES`: caustics
    in a scene with motion and curves or points): the walk of `mnee_newton_solver` runs in two entries, `mnee_solve` (the constraints,
    the Newton step and the checks after an iteration's projection) and `mnee_project` (capture entry 68: every vertex's projection
    onto its caster, the walk's ray trace and the vertex set-up), dispatched as `mnee_solve`, then `mnee_project` and `mnee_solve` in
    turn once per iteration (64 times; a path whose walk ended returns at once). The walk's state (iteration, beta, tmin, flags, the
    Newton step) persists in the record, in the closure slots past `CAUSTICS_MAX_CLOSURE` that no MNEE shader evaluation reaches; the
    operations and their order are the one-entry walk's. Measured on `mnee/huang-hair-moving-receiver` (the committed scene with the
    three features): `mnee_solve` 290,005 bytes and 15,661 instructions, `mnee_project` 834,169 and 46,676, `mnee_setup` 355,339 and
    19,126; no size warning; the WGSL film is perfect against the CPU film. Modules of scenes without the bit compile byte-identical
    text (no committed MNEE scene has the combination before this one).

127. **`shade_surface_light` above the pipeline size guard in the MNEE image gate's accumulated features: RESOLVED.** FACT
    (`intel_compile_envelope.py`, Mesa 25.0.7): once the gate's area-light cases join the features of its earlier cases (curves,
    motion, volumes, the light tree and linking, Beckmann and Huang closures), the lamp light stage inlines to 1,012,776 bytes and
    59,772 backend instructions (under the 60,000 limit, above the 940,000-byte guard; with the spot cases only, 774,195 bytes and
    44,044). The entry is the ordinary lamp light stage of the surface module (not an MNEE entry); its call graph was not traced. The new MNEE entries
    stay under both limits in every module of the gate (`mnee_light_sample` at most 728,952 bytes and 45,047 instructions,
    `mnee_light_update` 678,775 and 31,675, `mnee_seed` 842,850 and 49,399).
    FACT (2026-11-12, an inlined-size breakdown of the gate's case-26 module): `light_sample_lamp` inlines the samplers of every lamp
    type (`light_cone` three times, 265,074 bytes; `area_evaluate` 238,482; `bgl_sample` 210,497). Fix: a background light beside area
    lights now takes the existing background sample entry (`shade_surface_light_background`, the module variant with
    `SF_BACKGROUND_SAMPLE_ENTRY`, as sun guiding and portals do; `WebGPUDevice::surface_background_stage`, used by `surface.cpp` and the
    capture). Measured in the gate's case-26 module: `shade_surface_light` 802,222 bytes and 46,139 instructions,
    `shade_surface_light_background` 242,509 and 14,234; the gate passed its 29 cases. The same change brings corpus scenes with a
    background light and area lights under the guard (`light-motion/linking-hdri` 953,844 bytes and 56,016 instructions to 743,290,
    `shadow-linking/hdri-world` 952,582 to 742,028; both WGSL films perfect); their module text changes.

130. **A bump-mapped Principled BSDF with subsurface and AOV outputs: `prepare_surface` over the 940,000 B size guard: RESOLVED (item 202).** FACT:
    with a Bump node feeding the Principled Normal and two AOV Output nodes on a random walk and a Christensen-Burley sphere,
    `prepare_surface` is built at 1,192,719 B inlined and measures 55,045 Intel instructions (under the 60,000 envelope); the device prints
    its size warning. The size comes from the Principled SVM with bump and the AOV nodes, not from the subsurface combinations; the
    committed AOV scenes use the Subsurface Scattering node (832,356 B largest entry). Not split; for the maintainer: whether
    `prepare_surface` needs a split for such materials. 2026-11-12: committed as `subsurface/aov-principled-bump`
    (WGSL film perfect against the CPU film); measured 1,192,719 B and 55,045 instructions (21.7 B per instruction), `shade_surface`
    932,275 B and 52,007. The size is the scene's own SVM program (the Principled closure with the bump-mapped normal), which
    `prepare_surface` evaluates in one pass: no entry boundary inside it. A warning row under the standing ruling.
    RESOLVED since: the entry's shader evaluation is built in three entries, each under the size guard (item 202).
135. **BVH time steps: refused by name; no consumer can reach them.** "WebGPU BVH time steps not implemented" (points) and
    "WebGPU curves with BVH time steps not implemented" (`closest.cpp`). FACT: `KernelBVH::use_bvh_steps` comes only from
    `SceneParams::num_bvh_time_steps` (`scene/geometry_bvh.cpp`), and the host creates every session with the default 0 and
    exposes no setting for it (`native/host/cycles_host.cpp`, the session's `SceneParams`); the managed API and the scene
    format reach only the host. The pinned kernels then test `prim_time` on motion curve and point leaves
    (`bvh/traversal.h`, `bvh/shadow_all.h`). Porting it needs that setting in the host API first (a decision for the
    maintainer).
136. **Object motion on light objects: RESOLVED in the same session.** "WebGPU animated emitters (object motion on lights)"
    is gone. FACT: `ObjectManager` decomposes a light object's motion and sets `SD_OBJECT_MOTION` on it, but `KernelLight`
    keeps one transform and lamps are not in the BVH, so the lamps light from their authored transforms on every pinned
    device; only `shader_setup_from_sample` reads the motion, for the object-space inputs of the lamp's emission shader.
    Bit 250 `LIGHT_MOTION` gives `lamp_shader_data` that motion transform. Scenes `light-motion/moving-lamps` and
    `moving-lamps-object-shader` (point, spot and area lamps with motion; the second with an emission shader of
    object-space coordinates): perfect.
137. **Film: what reaches the denoising pass and light group refusals: RESOLVED in the same session.** "WebGPU film denoising
    pass not implemented" could not be reached: `Film::device_update` sets `denoising_pass_flag` only from the seven pass
    types of the denoising category, all written, so the check is now an invalid-data check ("Invalid film denoising pass
    flags"). The host's "Light group passes are not supported together with denoising yet" is gone (see "Host pass modes"
    under "Denoising (Open Image Denoise on the CPU)"); every backend. The render time pass stays unwritten: only `PathTraceWorkCPU` measures it, the
    pinned GPU work (Metal's included) does not.
138. **A heterogeneous object inside a world volume: the CPU kernel faulted and the WebGPU device was lost: RESOLVED (host scene
    set-up).** Cause (FACT): pinned Cycles builds the world volume's majorant octree only from a background light object whose
    shaders include the world shader (`scene/volume.cpp`, `VolumeManager::initialize_octree`), and the world's volume stack entry
    names `background.object_index`, that light's object (`scene/object.cpp`; 0, another object, when there is none). A scene with
    a world volume and no background light (a constant world needs none) therefore has no octree root for the world shader, and
    once a path meets the world volume together with a heterogeneous medium, `volume_find_octree_root`
    (`kernel/integrator/shade_volume.h`) searches the root array backwards past its start: the CPU kernel faulted in
    `volume_octree_setup<true>` (from `volume_shadow_null_scattering`) and the WebGPU device was lost. The same scene with a
    background light object that uses the world shader renders on both backends; with one that does not, the CPU still faults.
    The faulting condition (FACT, pinned `volume_stack.h` and probes on the unchanged tree): a world volume whose world shader
    no background light object lists, and a path whose volume stack is not homogeneous (`volume_is_homogeneous`: an entry with
    `SD_HETEROGENEOUS_VOLUME`, or a shader and object that both need volume attributes), so `volume_octree_setup` visits the
    world entry: a heterogeneous object inside the world volume and a heterogeneous world volume alone both fault, with no
    background light or with one that lists no shader or another shader; with homogeneous media only the octree is never read.
    Cycles' own hosts give the background light the world shader (`hydra/session.cpp`, `app/cycles_xml.cpp`). Fix (host, every
    backend, renders and bakes): when the world shader has a volume and the scene has no background light object, the host adds
    one for the render (no MIS; `LightManager::test_enabled_lights` leaves it unsampled unless the scene has a portal) and
    removes it afterwards; a caller's background light that does not list the world shader gets it appended to its shaders for
    the render (its own shader, the first listed or the default light shader when it lists none, is unchanged) and its list
    back afterwards. Homogeneous world volumes with such a caller light keep bit-identical CPU films (probes with no shader
    listed and with an emission shader listed). Scene
    `volumes/heterogeneous-in-world-volume` (the reproducer): perfect on WebGPU, its CPU film bit-identical to the same scene with
    the caller's own background light. The four committed homogeneous world-volume scenes without a background light
    (`volumes/world-volume-point`, `catcher-world`, `catcher-tree`, `linux-gates/world-volume`) keep bit-identical CPU films;
    their scene data and the `shader_eval_volume_density` module change (the world octree is now built). Host ABI consumer:
    the scene renders on both backends, also with a caller background light that lists no shader, and the CPU film repeats
    bitwise and equals the one with the caller's light listing the world shader.
    Confirmed at Cycles v5.3.0 (FACT, 2026-11-13, lane run): with the host's background-light supply bypassed,
    `volumes/heterogeneous-in-world-volume` on the CPU backend failed in 3 of 3 runs (the runner alone exits 139; under a
    debugger a segmentation fault in `volume_octree_setup<true, IntegratorShadowStateCPU*>` called from
    `volume_shadow_null_scattering`); `scene/volume.cpp` and `volume_stack.h` did not change with the release. The host
    set-up above stays, and with it the scene renders.
139. **The Mesa cold-compile crash in volume replays ("the Vulkan driver terminated while creating WebGPU compute pipeline"):
    not reproduced on the current tree.** Recorded in four replays of volume scenes before 2026-11-12
    (`connect_surface_light`, `intersect_shadow`, `shade_shadow_transparent`; the class of `brw_opt_combine_constants`, see
    "Linux reference fixes on the updated Mesa"), each passing on another attempt. Measured on the current tree (with item
    52's split): the oracle-scene replays of the canary list's volume scenes (`volumes/absorption-point`,
    `volumes/heterogeneous-point`), each captured once and replayed 12 times with a fresh, empty Mesa shader cache (every
    pipeline compiled cold): 24 of 24 replays passed, none reported the driver crash (95% upper bound on the rate per replay
    about 12%). Nothing is worked around beyond what the device already does (the crash note names the pipeline).
140. **A heterogeneous world volume on the WebGPU device: RESOLVED (it renders; the remaining differences are item 47's
    class).** Briefly refused by name on 2026-11-12, after item 138 made such worlds render on the CPU. FACT: the
    device's world entry follows the pinned code. `volume_gate` cases 90 (the heterogeneous medium of case 33 as the world
    volume, its octree rooted at the background light object; a quarter of the paths miss every surface, `tmax` FLT_MAX, past
    the root's 10,000-unit box) and 91 (the heterogeneous box inside that world) pass field for field, integers exact; the
    world octree the device builds has the CPU device's structure (2,396,745 nodes), extrema within the practical criterion.
    The probe that failed (the world of `volumes/world-volume-point` with scatter density 0.06 times a Noise Texture: 9
    practical values at 3 pixels, worst 160 times the tolerance, the same in two renders) is item 47's class: each failing
    pixel is one whole path, and the same world with an exactly computed density (0.03 or 0.05 by the sign of the position's
    x) still differs at one pixel, so neither the noise's nor the octree's last bits are needed. Paths through a world medium
    meet hundreds of null collisions (rays that miss run through the unbounded medium), where item 47 finds 1-2 ulp
    differences of the C library's `logf`/`expf` selecting another candidate. Committed scenes `volumes/heterogeneous-world-volume`
    (density 0.03 times a Noise Texture around the homogeneous box) and `volumes/heterogeneous-in-heterogeneous-world` (the
    heterogeneous box inside it): perfect. The probes at twice that density are not committed, for item 47's reason.

148. **Area lights whose axis length underflows to zero: render as on the CPU (item 105); the cases below refused by name.** FACT: an
    area light whose size and object axes are not zero (`Light::has_contribution` keeps it) but whose squared axis length
    underflows (a size or object scale near 1e-23) reaches the kernels with `len_u` or `len_v` zero, an axis of infinities and
    NaNs (`normalize_len` of a zero vector) and an inverse area of 1 (the area is zero), and no `SHADER_USE_MIS`. What the
    pinned arithmetic then gives (`light/area.h`; float32 transcription and CPU probe films, 2026-11-12): with a spread above
    zero, `area_light_spread_clamp_light` rejects every shading point off the light's plane (`min_u = max(NaN, -0) = -0 >= max_u
    = min(NaN, 0) = 0`) except for an ellipse with both axes zero, whose NaN distance takes neither branch; such a disk's
    next-event direction is NaN and its spread attenuation `max(NaN, 0) = 0`, so no next-event sample is valid; a camera ray's
    quad test passes on a NaN coordinate, so the light is a strip (one axis) or a plane (both), hit as a lamp (a transparent
    bounce), emitting only where the clamp does not reject (the disk's plane: `eval_fac` with the ray's direction); the light
    tree's `area_light_tree_parameters` keeps `cos_theta_u = FLT_MAX` and returns false (zero importance) at an opaque point;
    MNEE never selects it; in a volume `area_light_sample<true>` still succeeds with a NaN point and
    `volume_valid_direct_ray_segment` uses only the light's geometry, so the segment keeps its direct sample method (MIS
    rescales `rscatter`) with a NaN equiangular point, and the direct light from the scatter point gives nothing (a CPU probe:
    with such a light alone the film equals the light switched off, bit for bit; beside a sphere lamp, a device that dropped
    the record differed in 2,227 practical values, noise-like, from the rescaled scatter distances). The
    device's copy of the record holds a zero axis of zero length (`device.cpp`), and bit 244 `LIGHT_AREA_DEGENERATE` gives those
    results explicitly (`area_evaluate`, `intersect_point_lights`, `dedicated_lamp_distance`, `lamp_normal_uv` with `clamp(NaN,
    -0.5, 0.5) = -0.5`, the light tree, `mn_area_sample`, the volume light record with a NaN point). A spread of zero renders
    too (item 239: the CPU's next-event sample is valid with a NaN direction, and its microfacet closures turn that into finite
    light through `min` and `fmaxf`, which drop a NaN: a probe's Glossy Direct pass reached 13,504). Refused by name, each with
    its reason: the spread of zero in the cases item 239 lists ("WebGPU degenerate area light with a spread of zero not
    implemented"); the three combinations of an axis whose length OVERFLOWS that item 233 lists (such an axis renders: item
    233); an axis of infinities without a NaN (a rotated object scaled below about 1e-23:
    its CPU comparisons depend on the signs of each ray's components; since the maintainer's ruling of 2026-11-15 the host
    refuses it on every backend, "Unsupported feature: area lights with an axis of infinities", before any device, so the
    device's own refusal is no longer reached; provisional);
    and the background light portals item 238 lists ("WebGPU degenerate background light portal not implemented"; a portal
    with an axis of zero length renders: item 238). Covered by `emitter_sample` (an area
    light of size 1e-23 in the fixture, its sample validity compared exactly; validation cases 0, 1 and 6) and the oracle scenes
    `lamps/area-degenerate-*` (rect, ellipse with a spread of 1, disk plane, lamp shader, light tree, world volume): all six
    perfect against the x64 CPU on Linux (2026-11-12; strict 4 to 526 values, max 6.68e-06). No longer refused: the light
    tree at a transmissive point (item 222), a spread below 1e-5 with volume direct light on the NaN axis (item 223), a
    background light portal with an axis of zero length (item 238) and a spread of zero (item 239).
149. **A bake texel on a zero-area triangle: RESOLVED (the device follows the pinned kernel's not-a-number normal).** FACT: the
    pinned kernel's geometric normal there is `normalize` of a cross product whose squared length is zero
    (`triangle_point_normal`, `triangle_normal`): `0/0`, a NaN, in each lane whose cross product is zero (every lane for a
    triangle with two corners at one point), and an infinity with the lane's sign where the cross product is not zero but
    its square underflows; the object's normal transform (a target whose transform is not applied) turns every lane into a
    NaN. The Normal type without bump writes it where the shading normal is the geometric one: the device stores a quiet
    NaN in each component, so the host fails the bake ("Nonfinite bake output") on every backend (`bake_gate.py`
    `zero_area_triangle_normal`). Position and Background read no normal. Every other type starts a path there, and the
    surface stage follows the normal inside the regions `BAKE_ZERO_AREA` (bit 86, set by `pipelines.cpp`
    `bake_zero_area` from the bake target's triangles with the bake entry's arithmetic), each site as the oracle's IEEE
    arithmetic and C++ comparisons give it, computed from the lanes' bits (`wavefront_common.wgsl` `zero_area_*`; WGSL
    defines neither on such values):
    - `shader_setup_from_ray`: `backfacing = (dot(sd->Ng, sd->wi) < 0.0f)` is false for a NaN dot product and true only for
      `-infinity`; `differential_dudv_compact` gives NaNs (`make_orthonormals` normalizes lanes of infinities and NaNs).
    - `maybe_ensure_valid_specular_reflection` (the Glossy, Glass, Translucent, Principled and subsurface normals, with the
      shader's bump map correction): `isequal(sd->Ng, N)` is false; `threshold = min(0.9f * Iz, 0.01f)` is 0.01 for a NaN
      or `+infinity`; `dot(Ng, R) >= threshold` is false for a NaN, and then `X`, the two `safe_sqrtf` (0, since
      `max(NaN, 0.0f)` is 0) and `Nx * X + Nz * Ng` give a NaN in every lane: that closure evaluates to NaN, which the film
      write clears, and a pass that multiplies the cleared value by a NaN weight is NaN (the Direct types).
    - The closures' sampling tests against `Ng` (`dot(Ng, *wo) > 0.0f` of the diffuse closures is false, so no bounce;
      `(cos_NgO < 0) != do_refract` lets a reflection through and stops a refraction), `emissive_pdf` (0 for a NaN dot
      product), the same-triangle test of `integrate_surface_direct_light`, `subsurface_bounce`.
    - `shadow_ray_offset`: `clamp(NaN, 0.0f, 1.0f)` is 0, so no terminator offset (1, the whole offset, for `-infinity`).
    - `integrate_surface_ray_offset`: `ray_triangle_intersect_self` decides between rounding residues there (U, V, W are
      zero or cancel), so the device computes it with the oracle's products and sums one by one (`exact_tri_cross`,
      `exact_tri_dot`; the plain products fused on the Intel driver and moved 66 values of `bake/zero-area-ao`); then
      `ray_offset`: `(int)(int_scale * Ng.x)` of a NaN or an infinity is `INT_MIN` on the x86-64 oracle, which flips the
      sign bit of a component at least 1/32 from zero (the ray starts at the mirrored coordinate), and a component nearer
      zero takes the normal's lane. On ARM64 the conversion gives 0 for a NaN (the component is left) and saturates for an
      infinity: the device takes the rule of the oracle's ISA (`NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`).
    - A ray whose origin holds a NaN or an infinity: `intersection_ray_valid` rejects a non-finite `P.x`; with a finite x
      and a NaN or infinite y or z no primitive is hit (`bvh_aligned_node_intersect`'s `max4`/`min4` and
      `ray_triangle_intersect`'s `!(minUVW >= -eps || maxUVW <= eps)`, comment in `wavefront_closest.wgsl`).
    The tests of a NaN closure normal or pdf on the bits (items 150 and 210) are compiled for these scenes too (region
    `NAN_CLOSURE`). Scenes: `bake/zero-area-<type>` (smooth) and `bake/zero-area-flat-<type>` (flat: the shading
    normal is the NaN one, so the bake ray, the closures and the light sampling read it); gates: `bake_gate.py`
    `zero_area_triangle`, `zero_area_smooth_matches_cpu_every_type`, `zero_area_flat_matches_cpu_every_type` (a point, a
    segment and two underflow triangles, every bake type against the CPU reference, the non-finite types failing alike)
    and the zero-area cases of `codebrix_cycles_bake_state_gate`. Error bit 65536 is no longer a refusal: it reports a
    zero-area texel in a module built without the regions, which the triangle scan rules out. NOT followed site by
    site: nodes that read `sd->Ng`, `sd->dP`-based differentials or `du`/`dv` at such a texel (Bump, the Geometry node's
    True Normal, Wireframe, Bevel and Ambient Occlusion nodes, the Normal Map tangent) and curve or point primitives
    met by a ray with a non-finite origin lane: the values are carried by the device's arithmetic there, and no scene
    covers them.
150. **The Tangent node's radial or UV tangent on a rotated instance: RESOLVED.** Found when the Geometry node's Tangent was made exact: the Tangent node failed with
    error 16 ("unsupported SVM parameter") where the CPU renders, at a degenerate frame (the tangent parallel to the normal on a
    rotated instance's side faces). The plain value now follows the pinned float3 order exactly, as the Geometry node's Tangent
    does (`svm_tangent`, inside `SVM_NODE_TANGENT`: `transform_direction_transposed`'s rounded dots, the native normalize, the
    SSE cross), so a frame that is degenerate on the CPU is exactly zero here too, and normalize's 0/0 follows it. The form with
    derivatives (inside bump) takes its value in the dual arithmetic's order (`util/math_dual.h`: `a * inversesqrt(dot(a, a))`,
    with `inversesqrtf` zero for a squared length that is not positive), so at a degenerate frame the whole dual is zero as on
    the CPU; its derivatives elsewhere keep the device's dual arithmetic. A NaN tangent used as a normal (directly, or as a
    Bump height: the bump copies of a Tangent node all hold the same value, since it ignores the bump offset, so a NaN height
    gives a NaN bumped normal on both sides) then reaches a closure's `safe_normalize_fallback(N, sd->N)`, whose `t != 0` is
    true for a NaN length on the CPU, which keeps the NaN normal (that closure then gives no light: `cosNO > 0` is false and the
    sampled direction is NaN). FACT: the device's float `!=` was false for NaN (the
    SPIR-V of the WebGPU runtime, not the driver: item 210), so it fell back to `sd->N` and
    shaded those points (`tangent-node-bump`: 87 practical values, up to 0.0886; a probe with the Tangent output as the
    diffuse normal and no Bump node: 69; dropping every nonfinite-normal closure on the device changed neither film, and an
    error raised on one never fired, so no NaN normal reached the device's closures). The closure normal tests
    (`svm_bsdf`, `svm_bssrdf`, `svm_family_normal`, the microfacet closures and `principled_normal`) now test the length's
    bits inside `SVM_NODE_TANGENT`, the only source of a NaN normal known; other NaN normals (none known in the node set)
    keep the old test. The normal gate's tenth malformed case (a zero UV
    tangent, refused with 16 before) now checks that the device gives the pinned NaN of `normalize(0)` in every component; the
    nine others stay rejections. Scenes `surface-nodes/tangent-node-radial`, `tangent-node-radial-y`, `tangent-node-bump`
    (radial about Z and Y as a colour, radial about X as a Bump height, on a transform-applied box, a smooth sphere and two
    rotated, scaled instances): all three perfect against the x64 CPU on Linux (2026-11-12; strict 242 to 248, max 1.91e-06),
    and so are `curves/anisotropic-tangent-thick` and `points/anisotropic-tangent`.
151. **Spot light attenuation in the oracle's float3 order: RESOLVED.** Found by strengthening the `emitter_sample` negative
    control (the probe passed with the other platform's arithmetic, so it could not tell the two apart): a spot
    light with a steep blend (smooth 0.001, `spot_smooth` about 1e4) and probe states in its blend band, where one last bit of
    the local direction moves the attenuation by about 1e-3. FACT: the x64 device then failed against the x64 CPU too (sample
    111, `eval_fac` 850,146.375 against 852,308.9375): `spot_attenuation` took the inverse transform with WGSL `dot` (the
    driver's order) and normalized by division, where `spot_light_to_local` uses the host's `transform_direction` order and
    `safe_normalize` (the reciprocal of the length), and `smoothstepf` rounds each product. `spot_attenuation` now follows them
    exactly (region `LIGHT_SPOT`, bit 246, set when a spot light is uploaded; scenes without one keep their text), and so does
    MNEE's `mn_spot_local` (`safe_normalize`, inside `MNEE_SPOT`). `emitter_sample` (2026-11-12): x64 passes (4,096 samples, 854
    valid, 9,394 numeric checks, 105 strict, 9 guard cases); with `CODEBRIX_CYCLES_WGSL_ARITHMETIC=arm64-scalar` it now fails
    (sample 247, `eval_fac` 796,495.5625 against 798,625.625), as its negative control must. Small-spread area lights have the
    same kind of amplifier (`area_evaluate`'s `tangent` in WGSL `length`, `cross` and `/`): not measured.
152. **Lamp samples in the oracle's float3 order outside volumes: RESOLVED.** Found by the lockstep trace of item 84. FACT
    (2026-11-12): in that pixel only sample 7 differs, and only in its Glossy Direct pass (103.049988 on the CPU against
    102.973915, 7.4e-4 relative; the same with the lamp's MIS off, so it is the next-event estimate at the camera hit on the
    rough glass sphere). Its inputs dumped from the device (shading point, incoming direction, closure normal, light random
    numbers, light sample) were followed through the pinned arithmetic: the first field that differs is the light sample's
    direction, `ls.D.z` 0xbef4728d on the device against 0xbef4728e, one last bit, from `light_cone`'s
    `xy.x*b.X+xy.y*b.Y+cosine*n` (`sample_uniform_cone` rounds each product before its sum; the driver's form did not:
    with only that expression in the old form the bit came back). The highlight is near its peak (`cos_NH` 0.9999142, so
    `1 - cos^2` = 1.7e-4 against `alpha^2` = 1e-4): that one bit moves `cos_NH` by one ulp (0x3f7ffa61 to 0x3f7ffa62) and
    `bsdf_D` from 431.7481 to 432.12738, +8.8e-4. The exact forms already existed for volume direct light (`VOLUME_LIGHT`:
    the cone, the reciprocal `lightN /= d`, `sin_sqr_to_one_minus_cos`, the law of cosines and the remap onto the sphere);
    the region `LAMP_SAMPLE_EXACT` (= `VOLUME_LIGHT` | bit 253 `LIGHT_LAMP_SAMPLE`, set for a point or spot light or a sun with
    an angle) now selects them, so scenes with volumes keep their text and every scene with such a light changes (263 of
    the 285 scenes of the measured regression set). With it `sampling/tabulated-sobol-room` is perfect (strict 6 of 12,288
    values, from 1,218). `emitter_sample` gained a check that fails before and passes after: a near-peak GGX highlight
    (alpha^2 1e-4, the normal 0.0131 rad from the direction) of each sphere light direction sampled from outside the sphere
    (the cone), computed on the host in `bsdf_D`'s order for both sides (36 checks; before: sample 214, 432.12738 against
    431.369293; after: passes, and the gate's strict differences fall from 105 to 32). Not covered: a shading point inside a
    sphere light, whose direction comes from the hemisphere or sphere samplers with the device's trigonometry (the gate's
    sample 189 differs there by 11 ulps in y; not judged by this check then: resolved in item 209).
168. **Camera border (a render region): RESOLVED (implemented, every backend).** Before, the `border` sockets were set and
    ignored. FACT: the host now renders only the region (`BufferParams::full_x/full_y` inside `full_width/full_height`, the
    camera keeping the whole film's raster, `cbc_host_render`) and `HostOutput` places Cycles' region tile into the full
    film, zero outside, every captured pass too. The WGSL device needed nothing: its camera stage takes the tile's `x, y` in
    film pixels and the pixel index from the tile's `offset` and `stride` (`wavefront_camera.wgsl`), as the pinned
    `path_state_init` does; the tile-less camera dispatch that recovers `x, y` from the pixel index with the camera width
    is the pinned restart after a texture cache miss (`kernel/integrator/init_from_camera.h`, `integrator_path_cache_miss`),
    which this host never reaches (`use_texture_cache = false`, `cbc_host_create`). Evidence: scenes `cameras/border-inner`
    (practical 0, strict 94) and `cameras/border-corner` (practical 0, strict 26); the ABI test's `border` film, WebGPU
    against the CPU (practical 0, strict 0); on the CPU the region is bit-identical to the same pixels of a whole-film render.
169. **Denoiser upscale factor other than 1: refused by name on every backend (the maintainer's ruling).** FACT from
    the pinned source: the factor is applied by `RenderScheduler` (`integrator/render_scheduler.cpp`, the render's
    resolution divider is multiplied by it when denoising) and undone by the GPU denoisers' shared postprocess
    (`integrator/denoiser_gpu.cpp`, `filter_color_postprocess` with `upscale_factor`, `kernel/device/gpu/kernel.h`); the
    denoisers that keep it are OptiX and GPU Open Image Denoise (`integrator/denoiser.cpp`, `get_effective_denoise_params`:
    every other combination falls back to Open Image Denoise on the CPU with `upscale_factor = 1`).
    `OIDNDenoiserGPU::is_device_supported` (`integrator/denoiser_oidn_gpu.cpp`) accepts `DEVICE_METAL`, so Cycles-with-Metal
    on Apple Silicon upscales; (a) does not hold. The WebGPU backend denoises through Cycles' CPU fallback because Open Image
    Denoise has no WebGPU device (FACT: `third_party/deps/oidn/include/OpenImageDenoise/oidn.h`, device types CPU, SYCL,
    CUDA, HIP, Metal), and the pinned CPU denoiser (`integrator/denoiser_oidn.cpp`) has no upscale path. What the CPU and
    WebGPU path would need: a render at the divided resolution and an upscaling step before Open Image Denoise on the CPU,
    which no pinned code provides (the GPU postprocess kernel is one of the denoise filter kernels, not ported), so the CPU
    reference would have no Cycles behaviour to be judged against. FACT at Cycles v5.3.0 on Apple Silicon
    (`native/evidence/macos-arm64-survey-20261113/`, row 9), contrary to the reading above: Cycles-with-Metal with GPU
    denoising accepted factors 2, 4 and 1.5 and returned the reduced-resolution image packed into the first pixels of the
    full-size film, zeros after it (INFERENCE of that report: the host's output driver read the reduced-size render, which
    nothing upscaled). Ruling: the host refuses the factor on every backend when denoising (`cbc_host_render`,
    `CBC_UNSUPPORTED`, "Unsupported feature: a denoiser upscale factor other than 1 (no backend of this library returns an
    upscaled film)"; AGENT-README.txt "RENDER-TIME REJECTIONS", every backend), and, by the ruling of 2026-11-15, at bake
    before anything bakes (`cbc_host_bake`; provisional), with the delivered-film check (native/host/ABI.md, Conventions)
    behind both.
170. **Linear subdivision surfaces: RESOLVED (implemented, every backend); Catmull-Clark stays refused under (b).** FACT
    (diagnosis): `Mesh::num_subd_faces` (`scene/mesh.h`) is a plain member that only `Mesh::resize_subd_faces` sets; the
    `subd_*` sockets the generic socket layer writes leave it at 0, so `Mesh::tessellate` returned at once
    (`scene/mesh_subdivision.cpp`, "nothing to subdivide"), and the cage positions it reads are the subdivision attribute
    `ATTR_STD_POSITION`, which nothing created. The fix is host side: `cbc_host_subd_mesh` (control cage, polygon faces)
    and, with subdivision faces in the scene, the dicing camera kept equal to the render camera (pixel-space dicing reads
    `Scene::dicing_camera`, which the pinned scene leaves at its defaults). The device needed nothing (the tessellation is
    host work; the device sees triangles). Evidence: scenes `subdivision/linear-pixel` and `subdivision/linear-object-attribute`
    (practical 0, strict 153 and 154); a quad cage renders within the practical criterion of the same quad as two
    triangles (`SceneSettingsTests`). Catmull-Clark: "Unsupported feature: Catmull-Clark subdivision needs OpenSubdiv"
    (FACT: without `WITH_OPENSUBDIV` the pinned `Mesh::tessellate` sets `subdivision_type = SUBDIVISION_LINEAR`,
    `scene/mesh_subdivision.cpp`), test (b).
    Bakes (provisional, 2026-11-14): a linear cage is baked through Cycles' own tessellation. The bake's device update dices
    it (`GeometryManager::device_update`, `Mesh::tessellate`); the host dices a copy of the cage with the same
    `Mesh::tessellate` and `SubdParams` before it maps the texels, through the diced UV attribute
    (`SubdAttributeInterpolation`), so the map's triangle indices are the device's. The pinned kernels have no subdivision
    code: every device, the WGSL device included, receives the diced triangles of a mesh kept in object space, which the
    WGSL bake places through the object transform (`wavefront_bake.wgsl`, the path of `bake/instanced`); no device work
    (on the WebGPU device the `bake/subdivision-*` scenes are perfect against the x64 CPU, no practical failure).
    Measured on the CPU reference: every bake type, also with
    true displacement, bit for bit the bake of an ordinary mesh built from the same tessellation and kept in object space;
    Metal within the practical criterion (`SubdivisionBakingTests`, `GpuRenderTests`, scenes `bake/subdivision-*`).
    Pixel-space dicing is refused by name on every backend at bake time (it measures in the dicing camera, which a bake
    does not set: "Unsupported feature: bakes of subdivision surfaces diced in pixel space"), for the bake target and, since
    2026-11-15 (provisional), for any other object's subdivision surface in the baked scene, which the bake's device update
    would dice in the camera of the last render. Two host fixes came with it
    (provisional): an edit of a subdivision attribute tags the cage's positions, since Cycles dices again only when the
    positions or the dicing settings change (`Mesh::need_tessellation`), and before the edit reached no later render; and
    `cbc_host_subd_mesh` resets the count of vertices the last dicing added (`Mesh::clear_non_sockets`), which before sized
    a new cage's attributes wrongly after a render (a later render could end the process).
171. **`film.use_sample_count`: RESOLVED.** A changing set is refused (`fixed_socket`, `cbc_host_set_ints`), as for the other
    sockets the session owns. The six committed scenes that set it true (`passes/sample-count`, `sampling/adaptive-auto`,
    `adaptive-blue-noise`, `adaptive-coarse`, `adaptive-sobol-burley`, `adaptive-threshold`) no longer set it; FACT: their
    fingerprints (WGSL text, scene data, commands) equal the validation record's and their CPU films are bit-identical to
    the 20261107 reference (only the scene documents' sha256 changed). The coverage scene
    `combinations/cov-adaptive-volumes-subsurface` (authored before the refusal) set it true as well and
    failed on both backends with the refusal; it now leaves it at false (`author_coverage.py`), and its Sample Count pass reads
    the count.
172. **Scene-level settings the API does not offer: FOR THE MAINTAINER (a ruling each).** Each is stated in AGENT-README.txt
    "WHAT THIS PACKAGE DOES NOT DO". FACTS from the pinned source:
    - Tiled rendering: RESOLVED on every backend (provisional; WebGPU: items 217 and 218). `cbc_host_tile_size` sets
      `SessionParams::use_auto_tile` and `tile_size` for later renders and bakes (0, 8 to 128, or a multiple of 128 up to
      8192, the sizes `TileManager::compute_render_tile_size` keeps). Cycles' tile manager writes each finished tile to a
      tile file through OpenImageIO (`session/tile.cpp`, an EXR writer, which several builds do not have) and reads it back
      for the full frame; the shared overlay of `integrator/path_trace.cpp` (`native/tools/cycles_overlay.py`; every
      platform's injection swaps that file in) replaces PathTrace's three calls into the file (`write_tile`,
      `finish_write_tiles`, `read_full_buffer_from_disk`) with an in-memory store holding what the file would (the full
      buffer's and the denoise parameters' sockets, the channels of the passes in use, zero where no tile was written), so no
      file is written and no OpenImageIO plugin or `declare_imageio_format` handler is involved. The session names the
      frame through `full_buffer_written_cb`; after `session.wait()` the host calls `Session::process_full_buffer_from_disk`
      on the calling thread (full-frame denoising, one `write_render_tile`), and drops the frame of a cancelled or failed
      render (`codebrix_memory_tiles`). Bakes tile too (each tile reads its region of the bake map). Measured: the CPU
      reference renders every film and pass bit for bit like the untiled render (plain, passes, light groups,
      Cryptomatte, camera border, adaptive sampling with its overscan, bakes; `TiledRenderingTests`,
      `render-settings/tiles-*`); with denoising, Cycles' sample count pass for tiles has Open Image Denoise read the
      per-pixel-normalised image (`integrator/denoiser_oidn.cpp`), bit for bit an untiled render with a `sample_count`
      pass, practical against one without (maximum 2.7e-5). Metal: practical against the untiled Metal film without
      adaptive sampling (`GpuRenderTests`, the host gate's `metal-tiles`). FINDING, for the maintainer: with adaptive
      sampling Cycles' Metal device stops pixels of small render buffers at other sample counts than the CPU device, which
      decides identically at every size: tiles of 16 on 64 x 48 stop 327 more pixels at the first check (16 of 32
      samples; 806 practical failures against the untiled Metal film, `render-settings/tiles-glass-passes`), a camera
      border in tiles stops every tile there, and small UNTILED films (20 x 20 to 40 x 30) never stop early on Metal
      where the CPU stops most pixels. Not caused by the tile store (it copies a tile after its last sample; depth and
      non-adaptive films are equal); INFERENCE: the Metal adaptive-sampling path for small buffers. The WGSL device renders
      tiles through the same `PathTraceWorkGPU` and does not show that difference: its sample count pass of
      `render-settings/tiles-glass-passes` equals the CPU's exactly (item 217).
    - UDIM tiles: RESOLVED on every backend (provisional; WebGPU: item 217). `cbc_host_image_bind_tiles` binds caller images
      with tile numbers to one Image Texture node and the host hands them to Cycles' multi-loader
      `ImageManager::add_image(vector<unique_ptr<ImageLoader>>, ...)` (`scene/image.cpp`); the host's memory loader reports
      its tile (`ImageLoader::get_tile_number`) and compares it in `equals`, since `add_image_texture` reuses an equal
      loader's image and reads the tile number from it. Tiles below 1001, repeated tiles, images of different formats and
      Environment Texture nodes are refused by name (`native/host/ABI.md` "Images"). The WGSL image lookup reads the UDIM
      table (`image_sample` in `wavefront_images.wgsl`, the mirror of `kernel_image_interp_with_udim`), and the WebGPU
      backend renders a tiles binding (item 217). Scenes `images/udim-*`.
    - BVH spatial splits: RESOLVED on every backend (provisional; WebGPU: item 219). `cbc_host_bvh_spatial_split` sets
      `SceneParams::use_bvh_spatial_split`, read by Cycles' BVH2 builder (`bvh/split.h`, `scene/geometry_bvh.cpp`; off for
      the top level, curves and motion blur, `bvh/build.cpp`) and Embree's build quality (`bvh/embree.cpp`); MetalRT does
      not read it (no use in `device/metal/bvh.mm`), Metal's BVH2 on GPUs without ray-tracing hardware does. A speed
      setting: measured, the CPU reference and the Embree backend render bit for bit the same film with and without it,
      Metal within its repeat noise (`BvhSpatialSplitTests`, `GpuRenderTests`). A BVH keeps the parameters it was built
      with, so a change sets `need_update_bvh_for_offset` and `need_update_rebuild` on every geometry (not `tag_modified`,
      which would run true displacement again on displaced positions, `GeometryManager::displace`) and tags the geometry
      manager `GEOMETRY_ADDED`, whose reallocation drops the scene BVH (`device_update_preprocess`). The WGSL device
      traverses Cycles' packed BVH2 and renders with a split one (item 219).
    - Texture limit: RESOLVED on every backend (provisional; WebGPU: item 217). `cbc_host_texture_limit` sets
      `SceneParams::texture_limit`, which `ImageManager::device_load_image` (`scene/image.cpp`) reads when it loads an
      image: a scale of limit / larger side, rounded down to a power of two and applied on the host by a box filter
      (`ImageCache::load_full`, `util_image_resize_pixels`), before any device, so every device including Metal; it brings
      an image within Metal's 16384-pixel texture limit. Cycles does not load an image again (`need_load`), so the host
      refuses a change once a render or bake has loaded images (`CBC_NOT_READY`). Exact on the CPU: an image of uniform
      2 x 2 blocks under half its side renders bit for bit like the image of the block colours (`TextureLimitTests`). The
      WebGPU device receives the reduced image like any other and renders with a limit (item 217). Scenes
      `images/texture-limit-*`.
    - Progressive results: RESOLVED on every backend (provisional; WebGPU: item 220). A host created with
      `CBC_HOST_PROGRESSIVE_RESULTS` (`CBCHostConfig.flags`) has a session that is not headless, so
      `RenderScheduler::work_need_update_display` schedules display updates, and `HostOutput::update_render_tile` reads the
      Combined film of each `PathTrace::update_display` (`integrator/path_trace.cpp`); the host sends it as `CBC_EVENT_FILM`
      after the progress event of its samples. On the CPU the final film equals a plain host's bit for bit (plain,
      adaptive, volume, denoised and camera-border scenes, `ProgressiveResultTests`). The WebGPU device delivers them too
      (item 220).
    - Texture cache (tiled, mip-mapped images): RESOLVED on the CPU and Metal backends (provisional). Cycles' cache
      (`scene/image_cache.cpp`) loads tiles (64 x 64 by default; provisional, the consumer's choice of a power of two from
      64 to 128 on Metal and to 1024 on the CPU, `CBCImageConfig::tile_size`) and mip levels on demand through the virtual
      `ImageLoader::load_pixels_tile` (`scene/image_loader.h`), which the host's `TiledImageLoader`
      (`native/host/host_scene_types.inc`) answers from the consumer's read callback (`cbc_host_image_create_tiled`); no file
      and no OIIO reader is involved, and the consumer decodes its own files (CodeBrix.Imaging). `use_texture_cache` is on
      for every host (the image manager copies it at construction); only a loader that reports tiles and mip levels takes
      the cached path, so every other image is unchanged (rule-9 corpus run). The loader fills each tile's 2-pixel padding
      pixel by pixel with the kernel's own wrap rules, the layout of `OIIOImageLoader::load_pixels_tile`
      (`scene/image_oiio.cpp`) without its two edge cases. The callbacks are serialized per host; a cancel stops further
      reads; a failed read fails the render by name instead of sampling the Missing colour (`KERNEL_TILE_LOAD_FAILED`) and
      the image is loaded anew at the next render. Measured on the CPU: Closest bit for bit like the same pixels bound
      plainly (every extension), Linear and Cubic within the practical criterion inside the image (`TiledImageTests`); on
      Metal (cache misses restart the path) within its repeat noise of the recorded reference. The WGSL device renders
      tiled images too (item 250), except through the sphere, tube and environment projections and in volume shaders
      (items 251 and 252).
173. **The Light Path node's depth outputs in shadow evaluations, and its Backfacing, Ray Length and depth outputs in volume
    evaluations: RESOLVED.** They reported error 2 ("unsupported SVM opcode or scene-specialized handler") where the CPU renders.
    Bit 77 `LIGHT_PATH_STATE` (a Light Path output that reads path state or the shading point, Backfacing included, in a scene
    with transparent shadows or volumes): as the pinned `svm_node_light_path` (`kernel/svm/light_path.h`) reads them, a shadow
    evaluation (the SHADOW visibility) reads the shadow path's bounce counters (`integrator_state_bounce` and its siblings on the
    shadow state; Ray Depth one more for the shadow visibility) at the path `shade_shadow_transparent` evaluates
    (`svm_shadow_path`, for its surfaces and its media alike), every other evaluation the main path's at its index; in a volume
    evaluation Backfacing and Ray Length read zero (`shader_setup_from_volume`), and the volume density prepass, whose node mask
    has no LIGHT_PATH feature, reads every depth as zero. The emission shader of a lamp or an emissive triangle that is not
    constant is evaluated, as the pinned code evaluates it, with the state of the path it is made for (`svm_emission_path`):
    `integrate_light_nee` (`shade_light_nee`) with the shadow state, so the depths are the shadow path's counters, and
    `light_sample_shader_eval_forward` (a lamp hit, a sun) with the main path's; `KERNEL_FEATURE_NODE_MASK_SURFACE_LIGHT`
    includes LIGHT_PATH, and Ray Depth is one more for the emission flag. The bit is also set for such an emitter shader with
    a path-state output when the scene has neither transparent shadows nor volumes; a background light's world shader counts
    as such an emitter. The background importance map's evaluation (`kernel_background_evaluate`, `bake/bake.h`: its node
    mask leaves LIGHT_PATH out) reads every depth as zero and Ray Depth as one (the emission flag) (`svm_lp_masked`, set by
    `shader_eval_background`); the background hits read the main path's counters and the background's light sampling the
    shadow path's, as for lamps. Every Light Path output now has the pinned value in every evaluation the device runs
    (the curve shadow transparency and true-displacement programs already read the masked values); nothing remains.
    The counters' offsets have their own names (`LP_shadow_*`), since only the shadow module defines the `S_shadow_path_*` set.
    Other scenes keep their text; the existing scenes that compile the region (a depth or ray-length output with transparent
    shadows or volumes): `curves-b/shadow-light-path`, `displacement/stateful-nodes`, `world/ray-portal-depth`. Gates:
    `codebrix_cycles_transparent_shadow_gate` (a second pass with fixture mode 5, a pane coloured by five depth outputs, the
    shadow counters varied per path), `codebrix_cycles_volume_gate` case 93 (density from Ray Depth, Transparent and Diffuse
    Depth, the Geometry node's Backfacing and Ray Length). Scenes `combinations/cov-shadow-light-path-depth` and
    `cov-volume-light-path-depth` (both failed with error 2 before; perfect). Lamp emission: `codebrix_cycles_light_state_gate`
    (and its broad variant) has a second pass whose lamps' strength is 0.4 + 0.1 * Ray Depth + 0.07 * Transparent + 0.03 *
    Diffuse + 0.05 * Glossy + 0.02 * Transmission Depth, the main path's counters varied (lamp hits and suns); scene
    `combinations/cov-lamp-light-path-depth` (a point lamp and a sun with that shader: light sampling and the hits; mask 2
    before, perfect). World: `codebrix_cycles_environment_gate` case `procedural-light-path-mis` (a noise world whose strength
    depends on five depth outputs, a background light with MIS: the importance map against `kernel_background_evaluate`,
    light samples and the image) and scene `combinations/cov-world-light-path-depth`.
174. **Winding of the corpus's sphere meshes: RECORDED (validation coverage).** `author_sampling.sphere` and the bake family's
    `author_bake.uv_sphere` wind their triangles so that the geometric normal points into the sphere, and the room's floor quad
    faces down; `author_starters.sphere` winds outwards. A render does not depend on it for opaque closures, but glass (the
    sides of the interface swap) and subsurface walks see the reversed orientation, and a bake views a surface from its normal's
    side: FACT, the combined bake of an opaque (diffuse or glossy) ball in the bake family's room is zero on the CPU and on the
    WebGPU device alike (only the textured target's refraction lobe lights its inside), and the same ball wound outwards bakes
    the lit outside. The coverage scenes `combinations/cov-bake-*` bake an outward-wound ball, and `combinations/cov-outward-*`
    put the subsurface methods, glass and caustics on outward-wound spheres; the committed families are unchanged.
175. **A shader link between sockets of different types: RESOLVED (host).** `cbc_host_connect` refused it ("Shader link
    type conversion is not implemented", CBC_UNSUPPORTED) except between two float3 types. FACT: the pinned
    `ShaderGraph::connect` inserts a `ConvertNode` (an Emission node into a closure input) for every such link, and the
    device implements `NODE_CONVERT`. The host now keeps such a link in the authoring graph as made, and building the render
    graph in `prepare_graphs` lets `ShaderGraph::connect` insert Cycles' own conversion node; a shader (closure) output into a
    value input stays CBC_UNSUPPORTED ("A shader output can link to a shader input only"). Managed test
    `Shader_link_between_different_value_types_renders_as_an_explicit_conversion` (bit-identical to an explicit conversion
    node), its GPU variant `implicit-conversion` and the host ABI consumer's `apiReach` cover it.
176. **Baking with an approximate shadow catcher and an opaque world: RESOLVED (the refusal is gone).** The host refused it.
    FACT: with the refusal removed the CPU bake completes, repeats bit for bit and is finite: the film gains a background pass,
    and the pinned `integrator_init_from_bake` takes any background pass as a request to bake the world, so the Combined bake is
    the world along the direction from the origin to each texel's point, with alpha 1 in every texel (the film's conversion of
    the approximate catcher), as Cycles writes it on every device; the WebGPU device writes the same (`bake.cpp`,
    `wavefront_bake.wgsl` already branch on the background pass). `bake_gate.py` case `approximate_shadow_catcher_bakes_the_world`
    (a world whose colour is its direction, on the CPU and the WebGPU backends) and scene `combinations/cov-bake-approximate-catcher-world`.
177. **A Principled Volume whose density, colour or temperature attribute names an attribute of the object: RESOLVED.** It
    reported error 16. FACT: the result is defined: the pinned `volume_attribute_float4` (`geom/volume.h`) returns an object- or
    mesh-element attribute's one value (a float as (f, f, f, 1)), zero for other elements, and samples a voxel grid only for a
    voxel attribute (OpenVDB data, outside the target); the volume sub-map holds no vertex attributes, so a vertex attribute of
    that name is not found at all. CPU films repeat bit for bit. Bit 78 `PRINCIPLED_VOLUME_ATTRIBUTE` (a Principled Volume node with
    an attribute name that is not a standard one; an unset colour attribute counts) reads it: density times the value's average,
    colour times its colour, temperature times the average, a voxel attribute still error 16. The existing scene that compiles the
    region: `volumes/principled-volume`. `codebrix_cycles_volume_gate` case 94 (mesh-element "mydens" and "mytint") and scene
    `combinations/cov-principled-volume-mesh-attribute`.
178. **The surface lamp sampler next to near-delta lobes: CHECKED, no failure, unchanged.** The volume direct light needed
    correctly rounded arithmetic in the lamp sampler for near-delta phase lobes (|g| = 0.999; "Exact arithmetic in the volume
    direct light" above); modules without `VOLUME_LIGHT` keep `delta/distance` and the plain cone arithmetic. Scenes
    `combinations/cov-surface-lamp-near-delta` (GGX roughness 0.03 and 0.05) and `-narrow` (0.006 and 0.01, the narrowest lobes
    the pinned GGX still evaluates: `alpha_x * alpha_y` above 2e-10) put a sphere lamp and a spherical spot lamp a quarter of a
    unit from near-mirror surfaces: both perfect against the CPU, largest ratio to the practical bound 0.037 and 0.029, so
    no surface counterpart of the volume class shows. INFERENCE: on a surface the shading position is the exact intersection,
    while the volume class came from the sampled scatter distance moving the light sample.
179. **True displacement of a mesh with deformation motion: RESOLVED.** `shader_eval_displace` stopped with invalid data
    (error 1) on an object with `SD_OBJECT_HAS_VERTEX_MOTION`, where the CPU displaces it: FACT, the pinned
    `shader_setup_from_displace` places the point by `triangle_point_normal`, the mesh's static (centre) positions, for every
    mesh, and `GeometryManager::displace` (`mesh_displace.cpp`) adds each vertex's offset to every motion step. Bit 76
    `DISPLACE_VERTEX_MOTION` (true displacement and an object with vertex motion) drops the stop; every other scene keeps the
    old text. `codebrix_cycles_displacement_gate` case 9 (`height-object-deforming`, three motion steps; it also checks that
    a motion step moved) and scene `combinations/cov-displacement-motion-tree` (it failed with error 1 before; perfect).
180. **Camera motion blur with a heterogeneous medium and two lamps: practical failures, RESOLVED (resolution at the end of this item).** Scene
    `combinations/cov-camera-motion-heterogeneous-linking-catcher` fails (3 practical, one pixel, the same in both WGSL
    repeats and in a second run); the smallest form found is camera motion (a dolly and pan, three steps), a noise-density
    medium box and two point lamps, null-scattering integration with MIS: 52 practical failures in 21 pixels on the sphere
    inside the medium, both signs, largest 0.067. FACT, each variant judged against the CPU: one lamp, a homogeneous medium,
    biased ray marching, equiangular sampling, object motion instead of camera motion, and camera motion of +-0.001 are all
    perfect; distance sampling gives 3 practical failures and a fill lamp dimmed to 0.001 gives 1; adding object motion to the
    failing scene leaves it unchanged; the shutter time (0.6 or 0.001) changes neither film, since the sampled time spans the
    motion array either way. The Embree CPU device agrees with the BVH2 CPU film within the practical bound (strict 28), so the
    WebGPU film is the outlier. It depends on the random sequence: the same scene with seed 7, or with the Sobol-Burley
    pattern, is perfect, and with 1, 2 or 4 samples it is perfect (8 samples: 3 practical in one pixel; 12: 36; 16: 52). The
    shutter-time interpolation was ruled out by experiment, and the motion interpolation and the camera ray read against the
    pinned code follow the same operations in the same order.
    **First diverging kernel (FACT, lockstep):** `codebrix_cycles_volume_gate` with `CODEBRIX_CYCLES_VOLUME_GATE_REAL=1`
    (case 92's scene: the box, the two lamps and the camera motion, 32x24, 16 samples, rendered by the native scheduler; every
    `SHADE_VOLUME` stage is compared with the pinned CPU kernel on the GPU's input states, the path fields, the film and each
    shadow path the stage queues). Samples 0-3 pass every field; the first difference is sample 4, bounce 0, kernel
    `shade_volume_heterogeneous`, pixel 440 (x 24, y 13: the pixel with the largest error in the oracle scene), field
    `path.bounce`: GPU 0 (transmitted: next kernel 11, throughput 3.86288667, 3.95224643, 4.02910328, ray origin unchanged at
    the camera, 0.161565527, -0.0323119164, -6.87074041), CPU 1 (scattered: next kernel 2, throughput 0.253089041,
    0.22436817, 0.194480032, at 2.39310122, 0.285504282, -0.441248417); input rng_pixel 2298585041, time 0.823124111. The
    pixel's guidance state from samples 0-3: majorant pass 0.00037306326 over 1 sample, denoised scatter and transmit 0, so
    `volume_scatter_probability_heterogeneous` gives a scatter probability of 0.5 and a majorant scale of about 1858 (INFERENCE:
    an earlier ray of the moving camera clipped a box corner). With the density 0 * noise + 0.5 (diagnostic
    `CODEBRIX_CYCLES_VOLUME_GATE_DENSITY=constant`) the same path still differs (both scatter; `path.mis_origin_n` 0.0573
    against 0.0537), so the density evaluation is not the cause. Ruled out by experiment (the GPU's values at the pixel stay
    bit-identical): correctly rounded `logf`, `expf` and quotients in the null-scattering advance and the majorant scale, and
    correctly rounded quotients in the reservoir's `add_sample`. Ruled out: the octree (the lockstep gives both kernels the
    same octree; with the CPU device's octree in the oracle, `CODEBRIX_CYCLES_VOLUME_GATE_CPU_OCTREE=1`, two of the nine
    nodes differ by one ulp and the synthetic case still passes) and the guidance state alone (the synthetic states with
    that film state, `CODEBRIX_CYCLES_VOLUME_GATE_MAJORANT=0.00037306326`, pass). The WebGPU film is repeatable (both repeats
    and separate processes bit-identical). NOT FIXED: which operation inside `shade_volume_heterogeneous` departs for this
    state is not found. Also found: `volume_gate` case 92 without diagnostics failed once in four runs (batch 21, path 1107,
    `path.throughput` component 0: 0.7563512325 against 0.186735481) and passed the other three: the same inputs do not
    always give the same result in that harness (which side varies is not known). Not diagnosed.
    **Resolution (cause FACT, by a step trace of that path).** The split record of the path (every step dispatch) against the
    pinned `volume_integrate_heterogeneous` run step by step on the CPU (the same pinned functions in the same order): the 718
    steps of pixel 440 at sample 4 differ from the first step in the last bits, first in `vstate.dt` (GPU 1.42304471e-05,
    CPU 1.4230448e-05: the driver's `log` and quotient in `sample_exponential_distribution`), then in the coefficients at the step
    position (sigma_t 0.359978229 against 0.359978408: `ray->P + ray->D * t` fused into one multiply-add). The majorant scale of
    about 1858 makes about 700 candidates; the reservoir's random number is divided by the candidate's share at every
    selection, so its error grew from 2e-8 at step 2 to 2.3e-5 at step 27 until the final pick between the scatter and the
    transmitted candidate flipped. Fix (`wavefront_volume_heterogeneous.wgsl`, VOLUME_HETEROGENEOUS region only): the
    null-scattering loop computes the pinned SSE4.2 operations: every scalar quotient correctly rounded (the exponential
    sample's, the reservoir's, the Russian roulette's, the guidance's), `float3 /= float` as the multiply by the rounded
    reciprocal the pinned operator does, `float3 / float` and `safe_divide` per ISA (`vr_div3`), the scatter probability's dot
    in the `dpps` order (`rounded_dot`), the channel pdf per ISA (`vr_channel_pdf`), the sums of products rounded apart, and the
    step position with the product rounded before the sum. `logf` and `expf` stay the driver's: with the correctly rounded
    double-float forms (the ray-marching ones) the 718 steps of that path were bit-identical too, but any use of them in the
    step entry made `volumes/heterogeneous-in-heterogeneous-world` fail 17 film components in 7 pixels, the same components
    whichever of the two was used (the scene is perfect without them; item 182, closed by item 197). With the driver's `logf` and `expf` the lockstep passes all 83 volume
    stages (3,080 paths, 2,230 shadow paths), and the scene is perfect in two WGSL renders (practical 0, strict 3, largest
    1.56e-05) with its CPU film unchanged. Gate: `codebrix_cycles_volume_gate`
    case 95 runs that lockstep (case 92's scene rendered by the native scheduler) in every full run.

181. **A volume scene after a light tree scene on the same device: no volume direct light, RESOLVED.** The device's
    features only grow (`enabled_features`, so a scene edit recompiles), so after a light tree scene the volume modules keep
    the VOLUME_LIGHT_TREE region. `shade_volume_segment`, `shade_volume_light`, `shade_volume_light_background` and
    `shade_volume_light_triangle` then read the light selection that `shade_volume_tree_select` writes, but the host
    dispatches that entry only when the scene uses the tree (`volume.cpp`), so the selection was stale: zero (no light
    sample, so no direct light) or error 2. FACT: `codebrix_cycles_volume_gate` case 92 failed in every full run at batch 0,
    path 39 (`shadow_path.render_pixel_index`: GPU 0, CPU 13; the input's record had direct sample method 0 where the CPU had
    MIS) and passed alone; cases 0-45 and then 92 passed, 46-68 and 69-90 each failed, and 66, 67, 68 then 92 stopped with
    error 2; the dumped surface module of case 92 had `light_selection_read` and the light tree functions there and not
    alone. Fix (`wavefront_volume_light.wgsl`): the four entries use the tree's selection only while
    `kernel_data.integrator.use_light_tree` is set, as the other light tree regions check it. Gate: cases 92 and 95 require
    the light tree regions in their modules in a full run (they follow cases 66-73) and a scene without the tree.

182. **Correctly rounded `logf` or `expf` in the heterogeneous step entry: a deterministic film difference. CLOSED: the cause
    was the phase pick's divisions, item 197 (c); with item 197 the double-float forms are in `vh_step` and every corpus
    scene with a heterogeneous medium is perfect. What is still not the CPU's bits is recorded in item 197.** With the
    ray-marching double-float `logf` (the exponential sample of `volume_indirect_scatter_advance`) or `expf` (the residual
    rescale after an octree advance) in `vh_step`, each alone, `volumes/heterogeneous-in-heterogeneous-world` fails the same 17
    film components (7 pixels, largest 0.00707) in both repeats, while the same WGSL with only those functions defined and not
    called is perfect (strict 21, as without the change), and the camera motion case's 718 traced steps are bit-identical with
    them. Which value departs is not found (no step trace of that scene was made); the item 180 fix leaves both as the driver's.
183. **Volume shaders on meshes that are not closed differed from the CPU: FIXED. The missing faces were not the cause.**
    As recorded before the cause was known: two open boxes with volume shaders (meshes that no back face closes; camera
    rays enter the first and then the second), lit by a sun; with the sun on the camera side 56 practical failures, worst
    177 times the tolerance, at pixel (12,17); with the sun behind the open backs 3 failures on that pixel, 2.37 times.
    The CPU film is bitwise repeatable and does not depend on the thread count, and the same two boxes with their back
    faces also failed (4 practical failures). Cause (FACT: the raw render buffers of both devices after every sample, the
    per-segment values of the first differing path on both devices, and both devices' octrees): the two boxes overlap and
    both are centred on x = 0, so both majorant octrees have that plane as a cell boundary. When a ray crosses a plane two
    octrees share, `volume_octree_setup` enters the other octree again at a point that lies on its own cell boundary;
    which cell it finds, and whether a sliver of a segment appears, is decided by the last bits of the ray. The first
    differing path (pixel (12,17), sample index 5, bounce 3) walked one segment with majorant 1.77607 on the CPU and two
    slivers and a segment with majorant 1.72410 on the device, from a scatter position six last bits apart one bounce
    earlier; the path then scattered elsewhere and lost its background contribution. The last bits came from the three
    places of item 197, which are now the pinned arithmetic. With them the scratch scenes are perfect (sun on the camera
    side: practical 0, strict 3; sun behind: 0 and 0; the closed boxes: 0), and so is the committed scene
    `volumes/heterogeneous-open-boxes` (`author_volumes_c.py`: the first of the scratch scenes). An open mesh as such
    needs nothing: a path that leaves through a missing face misses with the box still on its volume stack,
    `integrator_shade_volume_setup` cleans the stack and the device does the same (FACT, the per-kernel record of such a
    path on both devices). Not the cause, as recorded: the conversion of an unbounded step count (item 188).
184. **A strong noise Bump seen after a diffuse bounce differed from the CPU: FIXED.** FACT (2026-11-13): Lambert
    surfaces with a Noise texture (scale 9, detail 2) driving a Bump node, seen after a diffuse bounce, failed with
    Filter Glossy 0 (31 practical failures, worst 22 times the tolerance) and with Filter Glossy 2 (6, worst 8.3 times);
    the Filter Glossy 2 scene failed with the same 6 on the build of the previous pin, so the defect is older than the
    re-pin. Cause: sums of products written as plain WGSL, which the driver may contract, where the CPU kernel is built
    without contraction. Four sites now follow the pinned operation order with ordering barriers: the Bump node's
    non-curve branch (`svm_set_bump`), the first-order bump offset of a derivative output (`svmd_output`), the Attribute
    node's bump offset (`svm_attribute`) and the Wireframe node's bump offset; and the triangle surface differentials
    (`surface_differentials`), whose reciprocal of the determinant is one correctly rounded division as in the kernel.
    Both scratch scenes are perfect; `surface-nodes/bump-strong-noise` and `surface-nodes/bump-strong-noise-attribute`
    cover the first three sites (no film distinguishes the Wireframe reordering). The whole corpus and every gate ran with these
    changes in the first full pass on Cycles v5.3.0 (2026-11-13/14, the last section): no job failed for them.
185. **Boolean Math, Integer Math and Get Vector Component nodes: PORTED (new in Cycles v5.3.0; they were refused by name
    on the WebGPU device).** The three refusals, "WebGPU Boolean Math node not implemented", "WebGPU Integer Math node not
    implemented" and "WebGPU Get Vector Component node not implemented", are removed. The handlers are `svm_boolean_math`,
    `svm_integer_math` and `svm_get_vector_component` (`wavefront_svm_nodes.wgsl`; the last one serves both
    `NODE_GET_VECTOR_COMPONENT` and `NODE_GET_VECTOR_COMPONENT_DERIVATIVE`, which does nothing in a volume evaluation, as
    in `svm.h`), behind the feature bits 67 to 69 (`SF_NODE_BOOLEAN_MATH`, `SF_NODE_INTEGER_MATH`,
    `SF_NODE_GET_VECTOR_COMPONENT`): a scene without these nodes builds the modules it built before. The SVM compiler
    folds constant inputs, so only a node with a linked input reaches a device. An operation number the pinned `switch`
    does not know gives 0, as in the pinned code, not an error.
    Integer Math mirrors `svm/integer_math.h` operation by operation on 32-bit integers, and every case the pinned C++
    defines gives the C++ result exactly. Where the pinned C++ is undefined the device does not trap and does not leave
    the value to the shader compiler; it is fixed as follows, and a CPU render of the same case may differ or stop:
    a sum, difference, product or negation that overflows wraps to 32 bits (two's complement), in every operation and
    in the intermediate steps of Multiply Add, Power, Floored Modulo, LCM, Divide Ceil and Divide Round;
    `abs(INT_MIN)` is `INT_MIN` (Absolute, GCD, LCM, Divide Round); `INT_MIN / -1` is `INT_MIN` and `INT_MIN % -1` is 0
    (Divide, Divide Floor, Divide Ceil, Modulo, Floored Modulo); Divide Round by `INT_MIN` is 0 (its doubled divisor
    wraps to 0, and the device's quotient by 0 is 0). The device never hands the WGSL `/` or `%` operator a zero divisor
    or the pair `INT_MIN`, -1 (`im_div`, `im_mod`), so the result does not depend on how a WebGPU implementation or a
    driver treats those. The loops are bounded for the shader compiler (GCD at 64 steps, where Euclid's algorithm on
    32-bit operands needs fewer than 50; Power at the 31 bits of a non-negative exponent).
    Covered by `nodes_gate` (`integer_node_cases` in `svm_surface_gate.cpp`: every Integer Math operation at its edges
    with linked and with constant operands, each case checked against a 64-bit model that rejects an undefined step
    and against the pinned function before the device is compared with the CPU kernel, integers exact through base-256
    digits; every Boolean Math operation around the threshold 0; Get Vector Component and its derivative opcode with
    linked and constant vectors and indices inside and outside 0..2) and by the scenes `surface-nodes/integer-math`,
    `boolean-math`, `get-vector-component` and `get-vector-component-bump`.
186. **Gaussian splats: PORTED (item 273; new in Cycles v5.3.0, they were refused by name). Quaternion and spherical-harmonics
    attributes: PORTED (item 260).** Every backend renders a point cloud whose `render_as` is `gaussian_splats`, with the
    standard point attributes `radiance:base`, `scale` and `rotation` (and optionally `radiance:sh`;
    `native/host/ABI.md`). The host's and the device's refusal "WebGPU Gaussian splats not implemented" are removed
    (`KERNEL_FEATURE_GSPLATS` is bit 32 of the 64-bit feature word, so the device tests it in C++, not in WGSL, and
    turns it into a module feature). Quaternion and
    spherical-harmonics attributes are value kinds of the host (`CBC_VALUE_QUATERNION`,
    `CBC_VALUE_SPHERICAL_HARMONICS_REST`; custom attributes on meshes, point clouds and, for quaternions, curves, and
    the standard splat attributes `rotation` and `radiance:sh` of point clouds). The device refused a scene whose
    `attributes_quaternion` or `attributes_spherical_harmonics_rest` array held data ("WebGPU quaternion attributes not
    implemented", "WebGPU spherical harmonics attributes not implemented"); both refusals are removed (item 260).
187. **Dispersion: PORTED. The dlss denoiser: not available on any backend (by ruling).**
    Dispersion is the pinned kernel code under `__SPECTRAL__`, mirrored operation for operation in
    `wavefront_dispersion.wgsl` behind feature bit 97 (`DISPERSION`, pipelines.h `SF_DISPERSION`), set when a referenced
    shader carries `SD_REQUIRES_WAVELENGTH`; a scene without such a shader compiles the text it compiled before. The
    bit is not part of `SF_ALL`: the Off and superset modes add it for a scene that has such a shader and keep their
    text otherwise. What is mirrored, and where:
    (a) `shader_setup_wavelength` (geom/shader_data.h): the draw `path_rng_1D(rng_pixel, sample, PRNG_BOUNCE_NUM +
    PRNG_WAVELENGTH)`, one number per path whatever the bounce. The device does not store it in the shader data: the
    surface stage (`surface_prepare`, every stage of a staged evaluation) and the two shader evaluations of the MNEE
    entries (`mnee_eval`, `mnee_contribute`) compute it, and `sample_wavelength` of it, into a module variable before they
    evaluate a shader with the flag, which are the pinned call sites; that one sample serves (b), (c) and (d). The pinned transparent-shadow evaluations do not call it and allocate no
    closure, so nothing of theirs reads the number, on the CPU or here.
    (b) `bsdf_glass_ior` (closure/bsdf_microfacet.h) in the Principled BSDF's transmission lobe (svm/closure.h; the
    thin-wall branch has none): `saturatef` of the scale, `fmaxf` of the Abbe number, `safe_divide`, the Cauchy
    formula at `sample_wavelength` of the path's number, the back-face reciprocal before and after, and
    `SR_BSDF_HAS_DISPERSION`. The comparisons `inv_abbe == 0.0f` and `b != 0.0f` are made on the bits (a NaN is not
    zero, as in the pinned code).
    (c) `update_path_throughput_for_dispersion` (integrator/path_state.h) at its call site in `integrate_surface`:
    after the shader evaluation and before anything else of the stage, `surface_prepare` multiplies the path's
    throughput by `dispersion_throughput_weight` and sets `PATH_RAY_SPECTRAL`, once per path. `surface_prepare`
    therefore writes path state in a dispersive scene (two fields, guarded by the flag it sets).
    (d) the MNEE call site (integrator/mnee.h): `has_dispersion` is a word of the walk's record (`MM_DISPERSION`), set
    when a caster's evaluation made a dispersive closure, and `mn_contribution` multiplies the walk's throughput by
    the weight when the path is not monochromatic yet. As at the pin, the test reads the path's flag before the
    receiver's own surface stage has run.
    (e) the arithmetic: every sum, difference and division and the three dot products of `xyz_to_rgb` go through the
    correctly rounded adapters in the pinned order; `fast_logf` is the pinned polynomial; the float3 division of the
    weight follows the oracle's rule (`NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`). A product that feeds another product
    leaves through an ordering barrier (`disp_fence`, an OR with push word 31, which is 0): FACT, measured in the state
    gate, Intel Mesa 25.0.7 reassociates such a chain when its uses allow (the probability, the Cauchy coefficient,
    the colour times the illuminant times the normalization before the dot products); without the barriers the gate
    still passed, with 16,919 float values past the strict bound and a largest tolerance ratio of 0.0165, against
    11,223 and 0.0066 with them. Repeated sums run through one adapter body in a loop, and one wavelength sample
    serves an evaluation (compiler pressure: dispersion adds about 61,000 inlined bytes to `prepare_surface`). The
    constants are written by `svm_layout.cpp` from compiled symbols or from the pinned expressions evaluated in
    binary32, each as a literal checked to read back to the same bits.
    Proofs: the state gate `codebrix_cycles_dispersion_bounce_gate` (`native/tools/dispersion_gate.py`,
    `dispersion_fixture.h`: twenty dispersive Principled graphs through the surface stage against the original CPU
    surface integrator, part of the input paths monochromatic already), the oracle scene `bsdf/principled-dispersion`
    and the managed render test `dispersion_renders_on_the_gpu_backend`. The dlss denoiser:
    its code is compiled out (`WITH_DLSS` is never defined; it needs a vendor SDK that is not part of this repository),
    and the host refuses `denoiser_type` dlss at a denoising render ("Unsupported feature: the dlss denoiser is not
    available in this library (use openimagedenoise)"). It is on the render-time rejection list of AGENT-README.txt.
188. **Recorded while re-porting to Cycles v5.3.0; each is older than the re-pin. (a), (g) and the density factor of (d)
    are FIXED (2026-11-13; the whole corpus and every gate ran with the fixes in the first full pass on Cycles v5.3.0,
    the last section, and (g)'s helper call is what item 52's last point measures); (c) is resolved in item 207, the rest
    of (d) in item 208, (e) is RESOLVED by item 202, (f) is resolved in item 211; (b) is resolved in item 250.**
    FACT unless marked. Fixed: the Attribute node gives a lamp's uv in a lamp's shader (`lamps/lamp-area-uv`); an Emission
    closure of a volume shader is multiplied by the object's volume density (proven only with a temporary density on both
    devices, since no scene can set one); an unbounded expected step count gives one sample on x86-64 as in the kernel
    (`volumes/heterogeneous-world-sun-tail`; the scalar path keeps saturation, unverified). As recorded:
    (a) An Attribute node reading UV in a lamp's shader: the pinned `svm_node_attr` gives the lamp's uv
    (`sd->type == PRIMITIVE_LAMP && attr == ATTR_STD_UV`); `svm_attribute` has no such branch and gives the node's
    Missing value (zero before the re-pin). (b) A tiled image whose tile is not loaded: the pinned sampler returns the
    Missing colour or the image's average colour; the device reported error 256 for any tiled image (item 250 has the
    port; error 256 is now a module built without the tile cache regions reading a tiled image, which no scene reaches). (c) The
    Glass BSDF node with the multiscatter GGX distribution has no handler on the device (the census counts a stopped
    path); what error such a scene reports was not checked. (d) An Emission closure in a volume shader evaluation is
    not multiplied by the object's volume density and is not skipped for shadow and extinction evaluations
    (`svm/closure.h`); the density is 1 unless the object is a Volume geometry in object space, which the host does not
    create (INFERENCE: no effect today). (e) AO, Bevel, a Raycast node, subsurface scattering and a volume in one scene:
    `prepare_surface_raytrace` is 1,256,653 inlined bytes, over the 940,000 byte size guard, and took 72 s to compile
    on the Linux reference machine (1,256,442 bytes before the lane's change); no committed scene had that combination.
    RESOLVED (item 202): the combination is committed as `surface-nodes/raycast-ao-bevel-subsurface-volume`
    (`native/oracle/scenes/author_mnee_size.py`), its `prepare_surface_raytrace` is built in three entries (294,793,
    785,571 and 310,542 bytes; 8,768, 36,096 and 15,290 instructions; the largest compiles in 16.0 s), and its WGSL
    film is perfect against the CPU film.
    (f) Emission read from a Bump node's output: defined on the CPU (a light evaluation has no Bump node feature and
    the node stores zero), and the device now does the same (item 211; the inference recorded here, an unwritten stack
    slot, was wrong). (g) `volume_transmittance` converts an unbounded expected step count to an
    integer: INT_MIN on x86-64 (one sample), saturation on ARM64 and in WGSL (1,024 samples); by reading only, and a
    trial of the x86-64 form changed no film bit of the item 183 scene.
189. **`hair/chiang-absorption-thick`: one pixel past the practical criterion; ACCEPTED deviation (the maintainer's
    ruling, 2026-11-13).** FACT: deterministic at Cycles v5.3.0: 1 practical failure, pixel (41,14), red, CPU
    0.0457193255, WebGPU 0.0456106, 1.84 times the tolerance (9 or 10 strict differences, largest 1.09e-4). The films
    agree through sample index 4; at sample index 5 the first hair hit is bit-identical on both devices (position,
    normal, incoming direction, t, u, v, differentials, closure normal, throughput), and inside the Chiang sample every
    value agrees except the azimuth: CPU 1.95364308, WebGPU 1.9536432, one unit in the last place. It comes from the
    logarithm of `sample_trimmed_logistic`, whose argument is 186.6949 (0x433ab1e5) on both: the oracle's glibc 2.41
    `logf` returns 5.22947598 (0x40a757de), the device's `hair_logf` 5.2294755 (0x40a757dd). The exact value is
    5.2294757364, just below the midpoint, so the device's result is the correctly rounded one and glibc's is its
    neighbour (checked by calling the machine's libm). Three hair-to-hair bounces on thick curves then amplify it: the
    hit position differs by 3.6e-7 at bounce 1, 4e-5 at bounce 2 and 1e-3 at bounce 3, the sample's radiance by 9.3%.
    At the previous pinned revision the same pixel and the same sample already diverged (2.5% in that sample), below
    the criterion (worst pixel of the scene, 0.384 times the tolerance); the Chiang closure and the device's hair code
    did not change with the release. Matching the oracle here would take glibc's own `logf`, which cannot be copied into
    this repository (item 52: glibc's `logf` and `expf` are not correctly rounded, and their algorithms' licence is not
    compatible with this repository's; "Hair closures": the adapters are within one unit in the last place of glibc).
    This scene is where that one unit is amplified past the criterion. Same family as items 77 and 78. The scene, the
    comparator and the criterion are unchanged; the corpus reports the scene as failing by this one pixel.
190. **`combinations/cov-camera-motion-heterogeneous-linking-catcher`: one pixel of the Shadow Catcher Matte pass past the
    practical criterion; was an ACCEPTED deviation (the maintainer's ruling, 2026-11-13). NO LONGER OBSERVED: with the
    fixes of item 197 the scene is perfect** (FACT: three runs, both repeats of each: practical 0, strict 0, largest
    difference 1.19e-07; the CPU film is bitwise what it was. INFERENCE: item 197's last-bit fixes of the heterogeneous
    medium's arithmetic removed the flip described below; which of the three did was not isolated). The scene is judged
    like any other again. The record of the deviation follows. FACT: deterministic at Cycles
    v5.3.0, not the driver fault of item 52: 3 practical failures (5 strict differences, largest 0.0629), all at pixel
    (24,13), in the Shadow Catcher Matte pass (blue: CPU 0.335366279, WebGPU 0.27242589). The two films agree to the last
    bits through sample index 9; at sample index 10, and again at index 14, the CPU's primary ray is transmitted through
    the heterogeneous medium and the device's scatters. The pixel's guidance state is the one item 180 describes: a
    single majorant sample of 0.00042057 from a clipped corner, so the null-scattering loop runs through hundreds of
    candidates. The CPU value is itself unstable in the last bit of the scene: moving the medium box by one to six
    units in the last place (2.4e-7 each) in y or z moves the pixel's 16-sample sum of red on the CPU between 3.14 and
    4.14 (3.94 with the box unmoved); the device's sum is 3.14, one of the values the CPU produces. Nothing is missing
    from the port: the release's volume changes (the octree set-up, the phase MIS, the differential widening) are
    ported, the null-scattering step and the reservoir did not change, and `volume_gate` case 95, the lockstep of item
    180, passes. The majorant pass at that pixel is one unit in the last place apart between the devices at both pinned
    revisions; forcing the CPU's value on the device does not undo the flip. At the previous revision the scene was
    perfect (the same pixel its worst, 0.135 times the tolerance); INFERENCE on why it shows now: the scene's CPU film
    changed in 892 values with the release's closures, so the chain at that sample is another one. Same class as items
    47, 180 and 182. The scene, the comparator and the criterion are unchanged; the corpus reports the scene as failing
    by this one pixel.
191. **Displaced meshes edited after a render: two inputs the host does not track, KNOWN LIMITATION (deferred by the
    maintainer's ruling, 2026-11-15; every device).** The host keeps a displaced mesh's authored attributes from a render to
    the next edit and restores them before Cycles displaces the mesh again (native/host/ABI.md, "Edits after a render";
    provisional). Not covered: (a) a displacement shader that reads a scene value the host does not watch, such as the
    Scene Time node (`scene_attributes` `time` and `frame`): Cycles does not displace the mesh again when only that value
    changes, so the mesh keeps the earlier displacement until the mesh, its shaders or its object are edited; (b) on the
    Metal backend with MetalRT, when the scene grows beyond MetalRT's default limits (16,777,216 instances or 268,435,456
    primitives), `MetalDevice::set_bvh_limits` (`device/metal/device_impl.mm`, called by `Scene::update_kernel_features`,
    `scene/scene.cpp`) switches to its extended limits and tags every geometry modified inside the render's scene update,
    without the host restoring the authored positions first, so a displaced mesh could be displaced twice. (b) is known
    from reading the source only; no film shows it.
197. **Three places where a heterogeneous medium's arithmetic was a last bit off the CPU's: FIXED (the cause of items 182
    and 183).** Each is in the `VOLUME_HETEROGENEOUS` regions only (other scenes keep their text). (a) The extinction
    of a volume closure: `volume_extinction_setup(sd, weight)` adds a rounded product to the sum
    (`closure/volume.h`); the device's `transparency += weight` after `weight *= density` was open to a contracted
    multiply-add (`svm_volume`, `svm_volume_coefficients`, the Principled Volume: `wavefront_svm_closures.wgsl`). FACT: the
    majorant octree of the scratch scene of item 183 had 50 of 82 nodes with other extrema bits than the CPU device's
    (largest relative difference 1.17e-7); with `rounded_add3` none. (b) The null-scattering distance:
    `sample_exponential_distribution` (`-logf(1 - rand) / lambda`) and the rescale of the random number by `expf` of the
    residual optical depth (`volume_integrate_advance`) used the driver's `log` and `exp`; they now use the double-float
    forms of the ray-marching path (`vr_log_parts`, `vr_exp_parts`; `logf(0)` is `-inf`), with the product and the
    difference of the rescale rounded apart. (c) `volume_shader_phase_pick` (more than one phase closure): its three
    quotients were plain divisions and the rescaled random number, which is the phase sample's, came out one last bit off
    (0.496550053 against 0.496550024); they are `rounded_divide` now (`shade_volume` and `shade_volume_phase`,
    `wavefront_volume.wgsl`). The failure of `volumes/heterogeneous-in-heterogeneous-world` with (b) that item 182 records (11 practical failures
    here with (a) and (b), the largest 0.00707 as there) was (c):
    FACT, the first differing path (pixel (16,4), sample index 4) passed through the sphere lamp, its direction after the
    scatter before was three last bits off, and the next segment, which starts on the lamp's surface, sampled the lamp
    from the other side of `d_sq > r_sq`; with (a), (b) and (c) the scene is perfect (practical 0, strict 12).
    **Still not the CPU's bits (OPEN, no film shows it):** the host C library's `logf` is not correctly rounded (it
    differs from the correctly rounded value for 2,877 of 400,000 random arguments in (0, 1], `expf` for 264 of
    400,000 in [0, 20)), so a distance can still be one last bit from the oracle's where the library rounds the other
    way; the phase pick of the volume light stage (`vl_phase_scatter`, used without the phase stage, so never with a
    heterogeneous medium) keeps its plain divisions; the transmittance estimators' step (`length / (N * k)`) and
    `floor(log(rand) / log(q))` are as they were. Gate: `codebrix_cycles_volume_gate` case 36 compares the box medium's
    octree with the CPU device's, prints how many nodes have its extrema bit for bit and requires every node of the box
    medium to (a full gate run showed all 2,396,745 nodes identical; the world volume's octree is printed and held to
    the practical criterion, and its 417 nodes were identical too).
202. **The surface stage's shader evaluation in three entries for the largest `prepare_surface` and
    `prepare_surface_raytrace`: RESOLVED for the three largest rows of the size guard table (the maintainer's ruling:
    those three are restructured, the other warning rows stand).** FACT (`intel_compile_envelope.py`, Mesa
    25.0.7, a fresh shader cache): `prepare_surface` of `subsurface/aov-principled-bump` was 1,236,844 inlined bytes and
    56,527 backend instructions (27 s to compile), of `displacement/stateful-nodes` 1,323,265 and 49,124 (23 s), and
    `prepare_surface_raytrace` of `curves-b/raycast-beside` 1,280,079 and 50,805 (52 s). The size is the SVM interpreter
    with every handler of the scene's programs inlined into one entry; what dominates differs by scene: the closure
    handler with the Principled BSDF (784,467 bytes of the first), the bump and displacement handlers (540,968 of the
    second), the Raycast node's traversal with curve leaves and its hit set-up (828,521 of the third).
    Fix (feature bits 71 `SVM_STAGE_NO_HEAVY` and 72 `SVM_STAGE_NO_NODES`, module variants that are not in `SF_ALL`): a
    prepare entry that inlines to 1,110,000 bytes or more as one entry (`svm_stage_threshold_bytes`, measured on the
    scene's module text in scene specialization; the size guard's threshold and its override play no part) is built as
    three entries from three module variants, each holding a part of the node handlers: the nodes stage (bit 71:
    `prepare_surface` or `prepare_surface_raytrace`, every handler but the two sets that follow, the start of the
    evaluation and everything after it), the heavy stage (bit 72: `prepare_surface_heavy`,
    `prepare_surface_raytrace_heavy`; the Ambient Occlusion, Bevel and Raycast nodes, the three displacement nodes, Set
    Bump and the bump evaluation state) and the closure stage (both bits: `prepare_surface_closure`,
    `prepare_surface_raytrace_closure`; `NODE_CLOSURE_BSDF`). The interpreter runs the program node by node in the pinned
    order. At a node another stage owns, it stops, writes its state to the path's stage record and names the owner in the
    record's ready word (16 plus the stage); jumps, the two value nodes and the closure weight nodes run in every
    stage. The state is the result words in their usual place, then the program counter, the closure weight and the
    three ShaderData members a node can change (P, N and dP: Set Normal, the displacement nodes and the bump evaluation
    state) in eleven of the words the light sample takes after the evaluation; the value stack and the closures are in
    the arena already, and the ShaderData itself stays in the record. The host dispatches the nodes stage once, then
    rounds of heavy, closure and nodes (push word 3: the round, bit 31 in the last), and an entry returns at once for a
    record that does not wait for it. A waiting record passes at least one heavy or closure node in a round, so the
    largest number of such node records in one shader's programs bounds the rounds (`SvmCensus::stage_service_nodes`,
    one census per shader; jumps only skip nodes); a record still waiting in the last round is an error, never a
    silent stop. No operation, order or value changes: each handler is the same text, run once, in program order.
    Measured (bytes, instructions, compile time; `prepare_surface` or `prepare_surface_raytrace`, heavy, closure):
    `subsurface/aov-principled-bump` 320,429 / 10,681 / 2.3 s, 201,679 / 7,390 / 0.5 s, 846,313 / 42,619 / 13.1 s;
    `displacement/stateful-nodes` 423,759 / 16,560 / 4.8 s, 768,568 / 24,342 / 7.3 s, 263,853 / 12,451 / 1.6 s;
    `curves-b/raycast-beside` 257,943 / 9,345 / 2.3 s, 890,137 / 33,179 / 15.8 s, 263,105 / 12,400 / 1.5 s; the scene of
    item 188 (e), `surface-nodes/raycast-ao-bevel-subsurface-volume`, 294,793 / 8,768 / 2.1 s, 785,571 / 36,096 / 16.0 s,
    310,542 / 15,290 / 2.2 s. Every stage entry of these scenes is under the 940,000-byte guard; the least room is
    49,863 bytes (`prepare_surface_raytrace_heavy` of `curves-b/raycast-beside`), then 93,687 (`prepare_surface_closure`
    of `subsurface/aov-principled-bump`). The four WGSL films are perfect against their CPU films, and the CPU films of
    the three older scenes are bitwise the reference's.
    What does not change: a module without the two bits compiles the text it compiled before (the three shader files,
    with the stage regions resolved as off, are byte for byte the earlier files, so this holds for every feature set),
    and a scene whose prepare entries are under 1,110,000 bytes builds and dispatches what it did. The other
    `prepare_surface` warning rows are therefore untouched (`bench_01` 1,070,938, `displacement/both` 1,031,824,
    `hair/huang-mix-principled` 957,292): lowering the constant to the guard would stage them too and is the
    maintainer's decision. The superset and unspecialized modes keep the one-entry evaluation. Gate fixtures are
    staged by the same rule: with curves added (`curve_mixed_gate.py`), the MNEE state gate built `prepare_surface` at
    1,233,922 and 1,348,458 bytes as one entry, and the raytrace nodes state gate built `prepare_surface_raytrace` at
    1,467,045 bytes and 60,910 instructions and at 1,669,297 bytes and 83,190 instructions as one entry: both above the
    60,000 envelope, the second above the driver's 65,535, in a gate that passed (gate modules are not part of the
    corpus envelope measurement, so this was not known). Staged, that gate passes and its heavy stages are 1,047,752
    bytes and 41,901 instructions and 1,275,302 bytes and 64,836 instructions: the second is still above the envelope
    (the Raycast and Bevel traversal over every curve shape of the gate's fixture is one handler, which no stage
    boundary divides). OPEN for that gate fixture; no committed scene builds it.
    On Intel through Metal the stage entries take the one invocation per workgroup that `prepare_surface` takes
    there. The stage dispatches are recorder entries 69 to 73 (the recorder bound is 74), with a module file per
    stage in a capture. Still open: a module whose heavy or closure handlers alone exceed the guard keeps a
    warning row for that stage (the gate fixture above).
207. **The Glass BSDF node with the multiscatter GGX distribution (item 188 c): RESOLVED (implemented).** FACT: the node's
    closure type `CLOSURE_BSDF_MICROFACET_MULTI_GGX_GLASS_ID` had no entry in `bsdf_info` (`pipelines.cpp`), so the census
    counted a stopped path and `svm_bsdf` reported error 16 ("unsupported SVM parameter"). In the pinned kernel the node
    differs from the GGX Glass BSDF in one argument: `bsdf_microfacet_setup_fresnel_generalized_schlick(kg, bsdf, sd->wi,
    fresnel, is_multiggx)` (`kernel/svm/closure.h`), whose `preserve_energy` branch takes the average Fresnel `Fss` (the
    transmission tint, or, when that is zero, the reflection tint times `mix(f0, f90, s)` with `s =
    saturatef(inverse_lerp(F0, 1, fresnel_dielectric_Fss(bsdf->ior)))`) into `microfacet_ggx_preserve_energy`
    (`kernel/closure/bsdf_microfacet.h`: the glass energy tables of the IOR or of its inverse, `energy_scale`, and the
    darkening of the weight and of the sample weight). The closure's type stays `CLOSURE_BSDF_MICROFACET_GGX_GLASS_ID`
    (`bsdf_microfacet_ggx_glass_setup`). Device: bit 73 `BSDF_GLASS_MULTISCATTER`, set by the census with `BSDF_GLASS`;
    `svm_glass` (`wavefront_svm_microfacet.wgsl`) allocates the GGX glass closure and, after the albedo estimate, calls the
    Principled BSDF's `principled_preserve` with that `Fss` (the differences and the one sum of a product rounded on their
    own). The three helpers it shares (`principled_average`, `principled_fss`, `principled_preserve`) and the four glass
    energy table constants moved into regions of their own (`SVM_BSDF_AVERAGE`, `SVM_BSDF_DIELECTRIC_FSS`,
    `SVM_BSDF_PRESERVE_ENERGY`) that hold the families that had them and bit 73; a module without the bit keeps its text.
    The eval, sample, MNEE and pass code needed nothing: they read `energy_scale` and the weight of a GGX glass closure, as
    for the Principled BSDF's multiscatter transmission lobe. Evidence, against the x64 CPU:
    `glass_svm` (240 typed programs: roughness and IOR extremes on both table sets, every caustics setting on diffuse,
    glossy and transmission paths with tinted, black and white glass, the anisotropic alphas with a rotated tangent; an
    energy table out of bounds is error 512) and `bsdf_svm` (beside the Metallic and Beckmann families); scenes
    `bsdf/glass-multiscatter`, `bsdf/glass-multiscatter-extremes` (roughness 0, a white glass at roughness 1, an IOR below
    1 with a negative anisotropy), `bsdf/glass-multiscatter-caustics-off` (the reflective branch, a black glass) and
    `mnee/glass-multiscatter-caustic` (a caster). Not covered: a thin film on a Glass BSDF node, which the device
    reports as error 16 for either distribution (`svm_glass`: no scene, no named refusal; open).
208. **The Emission closure of a volume shader in a shadow ray's extrema estimate (the rest of item 188 d): RESOLVED.** FACT:
    the early return of `svm_node_closure_emission` (`kernel/svm/closure.h`: "Don't need emission for shadows and
    extinction") and its density factor stand under `sd->runtime_flag & SR_IS_VOLUME_SHADER_EVAL`. `volume_shader_eval`
    sets that flag and the shader data keeps it (`integrator/volume_shader.h`); `shader_setup_from_volume` clears it. The
    emission of such an evaluation has one reader: `volume_estimate_extrema` (`integrator/shade_volume.h`), the extrema of
    a Light Path volume for a ray that is not a camera ray, which calls `volume_shader_eval_entry` directly and takes
    `max(extinction, emission)`. So a shadow ray's estimates read the emission until the ray's first transmittance
    evaluation (`volume_transmittance`) and nothing after it, and the extrema set the segments (`volume_octree_advance_shadow`:
    until the range times the length reaches 1) and the number of density evaluations of the transmittance. Item 188 (d)
    inferred that nothing reads it; the CPU shows otherwise: with the medium seen by shadow rays only and direct light only,
    the film changes in 481 of 3,072 values past the practical criterion when the medium's emission goes from 8 times the
    noise to nothing. The device recorded the emission in every such estimate (413 practical values in that set-up). Now
    (inside `VOLUME_LIGHT_PATH`, so only Light Path volumes change their text): the closure tests the flag
    (`wavefront_svm.wgsl`), and the shadow walk gives an estimate before the segment's first transmittance evaluation no
    flag (`wavefront_shadow.wgsl`, `VhShadow.shaded`). The same set-up is then bit for bit the CPU's, and scene
    `volumes/light-path-heterogeneous-emission` (the emission follows the noise, so the octree is deep; a constant emission
    above the extinction bakes one leaf and shows nothing) is perfect. On a camera path every evaluation carries the flag
    after the first, the estimate is not a shadow evaluation, and the density of every object the host creates is 1: no
    change there. The Volume Coefficients and Principled Volume nodes return early without the flag in the pinned source,
    as the device already did.
209. **A surface point inside a sphere light (the remainder of item 152): RESOLVED.** FACT (the pinned source,
    `kernel/light/point.h` `point_light_sample` and `light/spot.h`, "Inside sphere"): with `d_sq <= r_sq` the direction is
    `sample_uniform_sphere(rand)` at a point whose shader has transmission (`z = 1 - 2 * rand.x`, `r = sin_from_cos(z)`,
    `polar_to_cartesian(r, M_2PI_F * rand.y)`, pdf `M_1_2PI_F * 0.5f`) and `sample_cos_hemisphere(N, rand)` otherwise,
    then `cos_theta = -dot(ls->D, lightN)` and the law of cosines of the outside case. Both are plain functions of the
    random numbers, repeatable on the CPU. The device took the driver's `sin` and `cos` for the sphere sample and an
    unordered dot for the cosine: `emitter_sample`'s sample 189 was 11 units in the last place off in y, which a near-peak
    GGX highlight turns into 429.106781 against 431.748108 (6.1e-3 relative). Now the sphere sample is in the oracle's
    order with the scalar `sinf` and `cosf` adapter, as the volume segment's sample already was
    (`wavefront_volume_light.wgsl`), and the cosine is a rounded dot. Bit 74 `LIGHT_SPHERE_INSIDE` selects it, so scenes
    whose sphere lights are clear of the geometry keep their text: it is set when the ball of a point or spot light with
    `is_sphere` (its radius widened by a thousandth) reaches a box of the top level of the uploaded BVH
    (`WebGPUDevice::sphere_light_reaches_geometry`, `pipelines.cpp`: the walk stops at the first leaf, instance or
    unaligned node within the radius and answers yes). Evidence: `emitter_sample`'s highlight check now covers the inside
    samples (it fails at sample 189 with `CODEBRIX_EMITTER_GATE_SPHERE_INSIDE=0`, which leaves the region out, and passes
    with it); scene `lamps/sphere-light-inside` (a lamp of radius 2.2 around the glass sphere, hidden from camera rays)
    is bit for bit the CPU film (2 strict differences before). No film of that scene fails without the change: a uniform
    sphere sample meets a sharp lobe's peak too rarely for the last bits to show, so the gate is the proof. Not changed:
    the forward pdf of a lamp hit from inside (`wavefront_light_eval.wgsl` `point_forward_pdf`: the driver's dot in
    `pdf_cos_hemisphere`), which no check amplifies.
210. **Float `!=` tests and a NaN operand: the Tangent node's NaN followed further; the general case OPEN.** FACT (item 150):
    on Vulkan a WGSL `a != b` is false when an operand is NaN, where the pinned C++ is true. Cause, FACT (by reading): not a
    driver. naga 29.0.3, the runtime's shader compiler, writes the ordered `OpFOrdNotEqual` for it in SPIR-V
    (`back/spv/block.rs`), which is false for a NaN on every conforming driver; its MSL and HLSL output is `!=`. CodeBrix.WebGpu
    has the unordered instruction since its patch 0014; the runtime package this device pins does not have it yet, so the
    tests on the bits below stay. So a device
    test written `x != 0.0` takes the other branch on a NaN whether the pinned test is `x != 0.0f` or `x == 0.0f` with
    its branches the other way round. The pinned kernel does not stop at a NaN: it carries it to the sample's
    contribution, which the film write clears, so a NaN on the CPU is a sample without light, and a device that skips the
    NaN branch shades the point. Changed, inside `SVM_NODE_TANGENT` (the one NaN source known in the node set, item 150),
    each to a test on the bits: the normal of the Glossy BSDF and Glass BSDF nodes (`svm/closure.h`: `N =
    safe_normalize_fallback(N, sd->N)`, `util/math_float3.h`: `(t != 0.0f) ? a * (1.0f / t) : fallback`), which item 150 had
    changed for the other closures; `if (rotation != 0.0f)` of the Glossy, Glass, Principled and Metallic BSDFs; `if
    (!is_zero(emission))` of the Principled BSDF's emission; and `if (bsdf_pdf != 0.0f)` of the closure loops of
    `_surface_shader_bsdf_eval_mis` (`integrator/surface_shader.h`; `wavefront_surface.wgsl` `surf_sample`,
    `surf_sample_mis`, `wavefront_lighting.wgsl` `light_bsdf`). Evidence: scene
    `surface-nodes/tangent-node-glossy-glass-normal` (the radial tangent as the Normal of both nodes) had 89 practical
    values past the criterion and is perfect; `surface-nodes/tangent-node-emission` (a NaN Emission Strength) is perfect
    before and after, since the NaN emission is cleared on both sides. NOT resolved: a NaN Rotation of an anisotropic
    Glossy BSDF (the closure's tangent is then NaN): 96 practical values before, 3 after (one pixel, the device darker:
    0.1140 against 0.1171 in red), cause not established; that scene is not committed. Not changed: every other float
    `!=` of the shaders (the node handlers, the guards of divisions and normalisations, the light and volume code),
    because no input that reaches them with a NaN is known beyond the Tangent node's and an arithmetic node's own
    overflow, and each changed test alters the text of every scene that compiles it; and the device's own NaN checks
    written `x != x` (`wavefront_mnee.wgsl` `mn_atan_tan`, `wavefront_trig.wgsl` `trig_atan2`), which by the fact above
    cannot fire with that SPIR-V (INFERENCE: not measured).
211. **An emission that reads a Bump node's output (item 188 f): RESOLVED (the device follows the pinned kernel).** FACT
    (the pinned source): the kernel evaluates a shader with a node feature mask (`kernel/features.h`), and only the
    surface, shadow and displacement masks hold the BUMP and BUMP_STATE node features. The evaluations without them are
    the light evaluation (`KERNEL_FEATURE_NODE_MASK_SURFACE_LIGHT`: `integrate_light_nee` of
    `integrator/shade_light.h`, the next-event emission of a lamp, of the background light and of an emissive triangle
    and the dedicated light of shadow linking; `light_sample_shader_eval_forward` of `light/sample.h`, a lamp or a sun
    that a path hits; the importance map of `bake/bake.h`), the background evaluation
    (`KERNEL_FEATURE_NODE_MASK_SURFACE_BACKGROUND`, `integrator/shade_background.h`) and the volume evaluations
    (`KERNEL_FEATURE_NODE_MASK_VOLUME`, `integrator/volume_shader.h` and `bake/bake.h`). The light and background
    evaluations are the ones made with `PATH_RAY_EMISSION`; the emission of a surface that a path hits belongs to the
    surface evaluation and has the features. Without the features `svm_node_set_bump`, `svm_node_displacement` and
    `svm_node_vector_displacement` store zero in their output (`else { stack_store_float3(stack, node.out_offset,
    zero_float3()); }`, `kernel/svm/displace.h`), `svm_node_set_displacement` leaves the position, and
    `svm_node_set_normal`, `svm_node_enter_bump_eval` and `svm_node_leave_bump_eval` are not called
    (`kernel/svm/svm.h`). No stack slot is read unwritten by this, as item 188 (f) inferred, and the CPU film is
    repeatable. Root cause on the device: a surface module ran those handlers in every evaluation, so a next-event or
    lamp emission saw the bumped normal (and, with the bump from displacement, the bumped shading normal and the
    undisplaced position), and so did a volume shader; only the background module stored zero. Fixed: the region
    `SVM_NODE_MASK_BUMP` (`SF_NODE_MASK_BUMP`, `pipelines.h`; `wavefront_svm.wgsl`, `wavefront_svm_derivatives.wgsl`)
    gives the kernel's result in an evaluation made with `PATH_RAY_EMISSION` and in a volume evaluation. The device
    selects it only when the program of an emitter's shader (a lamp's, a sampled emissive triangle's, any emissive
    shader with shadow linking) or a volume program holds one of those nodes, so every other scene keeps its shader
    text, the scenes with a Bump node on an unsampled surface included. Proof: the state gate's cases "Bump node mask"
    (`svm_surface_gate.cpp` in the nodes fixture: a Bump node, and the bump from displacement's program, evaluated as a
    light evaluation against the kernel's light node mask; with the region left out the first case fails, the device
    giving 0.274 where the kernel gives 0.1), and the scenes of `author_surface_nodes.py`, practical failures before
    and after the fix: `surface-nodes/bump-emission` (a sampled emissive panel whose colour is a Bump node's Normal)
    1,213 and 0, `surface-nodes/bump-emission-displacement` (the bump from displacement, the colour from the shading
    normal) 1,224 and 0, `surface-nodes/bump-emission-lamp` (a lamp's shader) 1,221 and 0,
    `surface-nodes/bump-emission-world` (the world with a background light) 1,194 and 0, `surface-nodes/bump-volume`
    (an absorbing medium) 474 and 0; `surface-nodes/bump-emission-unsampled` (the first panel with emission sampling
    off: surface evaluations only) is perfect before and after with an unchanged shader text. The other nodes that a
    node feature gates were read against the device: the ray-tracing nodes outside the ray-tracing surface kernel, the
    AOV nodes outside the surface and background evaluations and the Light Path node already follow their masks; the
    closures of a light evaluation other than the Principled BSDF's emission are set up by the device and skipped by
    the kernel, with no closure kept on either side.
212. **More plain sums of products that mirror pinned arithmetic (the class of item 184): FENCED.** FACT: the CPU
    kernel is built without contraction, and each of these was a sum or difference of products in plain WGSL, which the
    driver may contract into a fused multiply-add. Each now follows the pinned operation order with the repository's
    barriers (the order word, or `rounded_add`).
    (a) The Attribute node's Generated fallback (`svm_attribute`; `svm/attribute.h` `svm_node_attr_surface_eval`,
    `shading_position<dual3>`): when the geometry has no Generated attribute the node gives the shading position with
    `dPdx` and `dPdy` (`svm/util.h`), each a sum of two products. Triangle meshes get the attribute from Cycles; curves do
    not, and on a curve both products are non-zero. `curves/bump-strong-noise-generated` (a strong noise Bump of the
    Generated coordinates on ribbons and thick curves) fails without the barriers and is perfect with them. The new text
    is inside the Attribute node's region (`SVM_NODE_ATTR`), the only modules that run the node; other modules keep
    theirs.
    (b) The dual-number operators of `wavefront_svm_derivatives.wgsl` (`util/math_dual.h`: the product, quotient and
    chain rules in `svmd_mul`, `svmd_scale`, `svmd_mul1`, `svmd_div1`, `svmd_sqrt1`, and the Vector Math node's
    derivative forms of divide, cross product, reflect, snap and power) and `svmd_incoming`
    (`shading_incoming<dual3>`). The only path a film reaches them by is the Texture Coordinate node's Normal output
    inside a Bump (`svm_texco_smooth_normal`, then `safe_normalize` of the dual), and that path had three more
    differences from the kernel, corrected with them: the interpolation of the smooth normal a differential apart
    (`geom/triangle.h` `triangle_interpolate`) was a plain sum of products; the dual `inversesqrt` was a plain
    `1.0 / sqrt(x)`, which a driver may replace by its reciprocal square root (now `rounded_sqrt` and
    `rounded_divide`, as `tn_dual_normalize`); and the inverse normal transform normalized by division, where
    `object_inverse_normal_transform` (`geom/object.h`) uses `safe_normalize`, a product with the reciprocal length
    (`svmd_inverse_normal`; the shared `surface_object_normal` follows it too since item 234).
    `surface-nodes/bump-strong-noise-normal` (a strong noise Bump of that output on a smooth sphere, a tilted panel, a
    wall and a floor) fails without these and is perfect with them. The Vector Math, Value and Mapping derivative
    forms are reached by no scene on this device: Cycles keeps derivatives on the stack only for an image with tiles
    and mipmaps under the texture cache, which the device refuses (error 256); the surface SVM gate covers them.
    (c) The Wireframe node's pixel size (`svm_wireframe`; `svm/wireframe.h`,
    `len(dP.dx - dot(dP.dx, sd->wi) * sd->wi)`): the dot in the kernel's order, the product rounded before the
    difference, and a correctly rounded square root. No film distinguishes it: the node's output is 0 or 1 from a
    comparison, so a last-bit move of the width matters only for a sample exactly on the threshold.
    (d) `optical_depth += sigma * length` when a heterogeneous segment enters the next octree leaf
    (`wavefront_volume_heterogeneous.wgsl`; `integrator/shade_volume.h`): the product rounded before the sum. No film
    distinguishes it: the sum feeds the majorant pass that scales the scatter probability of later samples, which
    nothing amplifies.
    Recorded and not changed here: the inverse direction of `surface_object_normal` (corrected by item 234); the
    homogeneous segment's `optical_depth` sum (`wavefront_volume.wgsl`) is a plain sum of a
    product; the divisions and the square root of `svmd_div1`, `svmd_sqrt1` and the Vector Math derivative divide are
    plain WGSL, which need not be correctly rounded; a colour or vector converted to an integer in a derivative graph
    goes through a plain dot product.
217. **UDIM tiles, the texture limit, tiled rendering and a narrow-spread degenerate area light at surfaces render on the
    WebGPU backend: RESOLVED (item 172, item 148).** The host refused the first three on the WebGPU backend because no
    WebGPU run had validated them; nothing was missing in the device. FACTS, each judged against the x64 CPU film on Linux
    (Intel UHD 770): `images/udim-checker-linear`, `udim-missing-tile` and `udim-three-tiles` perfect, no strict difference
    (maximum 3.0e-08): `image_sample` (`wavefront_images.wgsl`) reads Cycles' UDIM table, the missing tile included.
    `images/texture-limit-blocks` and `texture-limit-checker` perfect, no strict difference; the WGSL film of
    `texture-limit-blocks` is within 3.0e-08 of the CPU film of its twin `texture-limit-blocks-halved` (Cycles reduces the
    image before any device). `render-settings/tiles-border-denoise` (18 tiles of 8 in a camera border, denoised once)
    perfect, 597 strict differences, maximum 5.5e-05; `render-settings/tiles-glass-passes` (12 tiles of 16, adaptive
    sampling with its overscan, seven passes) perfect, 901 strict differences, maximum 9.5e-06, every pass within the
    practical criterion and the sample count pass equal to the CPU's in every pixel, so the WGSL device stops each pixel of a
    small tile where the CPU does (the difference item 172 records for Cycles' Metal device does not come from the shared
    `PathTraceWorkGPU`). A tiled bake renders too (a probe: the Combined bake of `bake/combined` in tiles of 16, perfect,
    and within 2.4e-07 of the untiled WebGPU bake). `lamps/area-degenerate-spread-tiny` (a spread of 1e-6 on a light whose
    axis underflows, no volume) perfect, 25 strict differences, maximum 5.7e-06: `area_light_valid_ray_segment`'s
    `angle_almost_zero` branch is the pinned kernel's only use of the 1e-5 threshold and is reached only from
    `integrate_volume_sample_direct_light` (`kernel/integrator/shade_volume.h`), which returns first without direct
    light, so the device now refuses such a light only when the scene has volumes and direct light (`validate_lighting`,
    `lighting.cpp`); at surfaces it takes item 148's path unchanged. The same light in a volume
    (`lamps/area-degenerate-spread-tiny-volume`), the light tree at a transmissive point, a spread of zero, portals of
    zero extent and an axis whose length overflows render since (items 223, 222, 239, 238 and 233); the narrower cases
    still refused by name are listed in items 148, 233, 238 and 239.
218. **The adaptive sampling kernels refused a region away from the buffer's left edge: RESOLVED.** FACT:
    `PathTraceWorkGPU` passes the effective buffer's `full_x`, `full_y`, `width`, `height`, `offset` and `stride` to the
    convergence check and to the two filters, and `BufferParams::update_offset_stride` (`session/buffers.cpp`) sets
    `offset = -(full_x + full_y * width)` and `stride = width`, so for a tile or a camera border that does not start at
    the film's left edge `full_x + width` exceeds the stride while every pixel index `offset + x + y * stride` lies in the
    buffer. `enqueue_adaptive_sampling` (`film_passes.cpp`) required `stride >= sx + sw` and so failed such a render with
    "Invalid adaptive sampling region": every tiled render with adaptive sampling beyond its first column of tiles, and
    (before tiles existed) an untiled render with adaptive sampling and a camera border whose left edge is not 0, which no
    committed scene has. The guard is now `stride >= sw` (a row of the region fits a row of the buffer); the bounds of the
    first and last pixel were and are checked against the allocation. The WGSL (`wavefront_film_adaptive.wgsl`) already
    indexed with the signed offset and is unchanged. Covered by `render-settings/tiles-glass-passes` and by
    `cameras/border-adaptive` (untiled: a border from 0.25 of the width with adaptive sampling; the device failed it by that
    message before the correction and renders it within the practical criterion of the CPU film now).
219. **BVH spatial splits render on the WebGPU backend: RESOLVED (item 172).** FACT: the WGSL device traverses Cycles'
    own packed BVH2 (`get_bvh_layout_mask` is `BVH_LAYOUT_BVH2`; the tables `bvh_nodes`, `bvh_leaf_nodes`, `prim_index`,
    `prim_object` are uploaded as Cycles packs them), so a split BVH needs no table of its own: a primitive referenced from
    several leaves is several entries of `prim_index`. The pinned builder never splits the top level, curves or geometry
    with motion blur (`bvh/build.cpp`), so the device's reading of the top-level primitives (`SF_LOCAL_INSTANCE_SKIP`,
    `mnee_unused_svm_features` in `pipelines.cpp`) sees the same entries with and without splits. The two places where the
    pinned kernel must not count a primitive twice were already mirrored: a transparent shadow hit already recorded
    (`intersection_skip_shadow_already_recoded`, `kernel/bvh/intersect_filter.h`; `wavefront_shadow_traversal.wgsl` compares
    object and primitive with the recorded hits) and a local hit at an equal distance (`local_intersect_get_record_index`;
    `raytrace_traverse` in `wavefront_ao.wgsl`, which the ambient occlusion, bevel and subsurface traversals share). A closest
    hit found twice is the same hit. Covered by the managed test `bvh_spatial_splits_render_on_the_gpu_backend`
    (`GpuRenderTests`: instanced half-transparent slivers under a point light, a displaced mesh, curves and points; the
    WebGPU film is judged against the CPU film, against the WebGPU film without splits and after switching splits on).
220. **Progressive results are delivered on the WebGPU backend: RESOLVED (item 172).** FACT: a display update reads the
    device's render buffers through `PathTrace::copy_render_tile_from_device` (`PathTraceTile::get_pass_pixels`), the call
    the final read makes, between batches of samples; the session of a progressive host stays a background session (no resolution divider, no display
    driver), and only `RenderScheduler`'s batch sizes change, which the device takes per work tile as in any render. Covered
    by the managed test `progressive_results_render_on_the_gpu_backend` (`GpuRenderTests`: the final film against the CPU
    film and against a plain WebGPU render, the intermediate films in ascending sample order, the last one equal to the
    returned film).
222. **A degenerate area light with the light tree at a transmissive point: RESOLVED (item 148).** FACT (pinned source,
    `kernel/light/area.h` `area_light_tree_parameters`, `kernel/light/tree.h`): the corners of a light whose axis holds a NaN are
    NaN, so `cos_theta_u = fminf(cos_theta_u, dot(point_to_centroid, point_to_corner))` keeps `FLT_MAX` and
    `distance.x = fmaxf(distance.x, distance_point_to_corner)` keeps the centre's distance (the libm functions return the
    other operand for a NaN; the pinned `_WIN32` definitions `(a < b) ? a : b` would not), and `shape_above_surface` is
    false; `is_visible |= has_transmission` then takes a transmissive point (and every volume segment) into
    `light_tree_importance` with `cos_theta_u = FLT_MAX`. There `sin_from_cos(FLT_MAX)` is `safe_sqrtf(1 - inf) = 0`, the
    incidence cosines are `cos_theta_i * FLT_MAX` (infinite only for a cosine above 1), `cos_theta_minus_theta_u =
    cos_theta * FLT_MAX` passes `>= cos_theta_o` for every point in front of the light and fails both tests behind it (zero
    importance), the maximum importance is a huge finite number or an infinity and the minimum, the product of two such
    cosines, is an infinity (or a NaN when a zero meets an infinity). In `sample_reservoir` an infinite weight over an infinite
    total is a NaN threshold: `rand <= thresh` is false, `rand` becomes NaN and `saturatef` (`min(max(a, 0), 1)` with
    `(a > b) ? a : b`) makes it 0; `get_left_probability` and the leaf's `0.5f * (selected / total + ...)` then give 0 or NaN,
    so the selection pdf of the degenerate light, and of a light chosen beside it, is a NaN or 0. `light_sample` ends with
    `ls->pdf *= ls->pdf_selection; return in_volume_segment || (ls->pdf > 0.0f)`: no sample at such a surface point. A NaN
    `light_tree_pdf` makes the forward MIS weight of a lamp hit NaN, and `film_clamp_light`'s `ensure_finite` drops that
    contribution. On a volume segment the incidence term is omitted, so the importance is finite. The device follows this
    inside `LIGHT_AREA_DEGENERATE` (`wavefront_light_tree.wgsl`): WGSL defines neither arithmetic nor comparisons on
    infinities and NaNs, so every operation of `lt_importance`, `lt_reservoir` and the walk that can see one is decided on the
    bits (`ltx_*`: sums, products and quotients with the IEEE result, comparisons false for a NaN, `fmaxf`, `saturatef`), and
    a NaN is a runtime bit pattern, never a constant expression; `light_selection_compute` (`wavefront_surface.wgsl`) makes a
    selection with a NaN pdf an invalid one for the samplers and keeps the emitter and the NaN in the record. The refusal
    (error bit 131072) is gone. The module text of every scene with a degenerate area light changes (the tree source is
    part of the lighting modules); other scenes keep theirs. Covered by `light_tree` case 8 (case 7's glass receiver with a
    rectangle of u size 1e-23 and a point lamp at its centre, which shares its leaf; two of three probe states
    transmissive; a pdf that is not finite is compared by class, there only) and `lamps/area-degenerate-tree-transmissive`.
223. **A degenerate area light with a spread below 1e-5 in a volume: RESOLVED for the NaN axis (item 148).** FACT (pinned
    source, `kernel/light/area.h` `area_light_valid_ray_segment`, `util/math_intersect.h`, `util/math_float4.h`): with
    `tan_half_spread < 1e-5f` the ray is mapped by `make_transform(light->axis_u, light->axis_v, axis)`, so P and D hold a NaN
    in the lane of a NaN axis (x for u, y for v). An ellipse: `ray_infinite_cylinder_intersect` has `a`, `b` and `c` NaN and
    `solve_quadratic` returns false (`valid_linear = (a == 0.0f) && (b != 0.0f)` and `valid_quadratic = (a != 0.0f) &&
    (discriminant > -1e-5f)` are both false): no segment. A rectangle: `ray_aabb_intersect` takes `tmin =
    reduce_max(make_float4(min(t_lower, t_upper), t_range->min))` and `tmax = reduce_min(...)` with a NaN in that lane. The
    SSE oracle computes `h = max(shuffle<1, 0, 3, 2>(a), a)`, then `max(shuffle<2, 3, 0, 1>(h), h)`, and `_mm_max_ps` and
    `_mm_min_ps` return their second operand when either is a NaN: a NaN in lane x is the result, so `t_range->is_empty()`
    (`!(min < max)`) holds and there is no segment; a NaN in lane y is dropped and the slabs of x and z remain. The scalar
    oracle computes `max(max(a.x, a.y), max(a.z, a.w))` with `(a > b) ? a : b`: a NaN in lane x alone is dropped (the slabs
    of y and z), a NaN in lane y drops x and y (the z slab). `ray_plane_intersect` then has `DN = dot(ray_D, N)` NaN, takes
    the `else` branch and `fminf(t_range->max, t)` keeps the maximum, so it changes nothing. No segment means
    `VOLUME_SAMPLE_NONE` for that path (`volume_direct_sample_method`); for this light only the existence of a segment
    reaches the path state (its sample point is NaN, so the direct light at the scatter point gives nothing: the segment
    decides the sample method). `vl_area_segment` (`wavefront_volume_light.wgsl`,
    inside `LIGHT_AREA_DEGENERATE`) returns exactly those segments from the device's zero axis, by the oracle's ISA
    (`TRIANGLE_LIGHT_NATIVE_SSE`); the scalar rules are read from the source and have had no ARM64 run. The refusal is
    narrowed to an axis whose length OVERFLOWS (item 148; `light_axis_overflow`, `device.cpp`, `lighting.cpp`). Covered by
    `emitter_sample` (validation cases 8 and 9: accepted for the NaN axis, refused by name for the overflowed one),
    `volume` cases 96 and 97 (case 44's rectangle with a spread of 1e-6 and a u, then a v size of 1e-23, placed so that
    the other oracle's rule gives another answer: both fail with `CODEBRIX_CYCLES_WGSL_ARITHMETIC=arm64-scalar` against the
    x64 CPU, as a negative control must) and `lamps/area-degenerate-spread-tiny-volume`.
232. **A thin film on a Glass BSDF node: PORTED.** FACT (the pinned source): the Glass BSDF node (`svm/closure.h`, the
    GGX, multiscatter GGX and Beckmann glass closures) gives its generalized Schlick Fresnel a thin film:
    `fresnel->thin_film.thickness = thinfilm_thickness` and `fresnel->thin_film.ior = (sd->runtime_flag & SR_BACKFACING)
    ? thinfilm_ior / ior : thinfilm_ior`, with `thinfilm_ior = fmaxf(..., 1e-5f)` and the node's own IOR, not the
    flipped one; the film is active above `THINFILM_THICKNESS_CUTOFF` (0.1). `generalized_schlick_fresnel`
    (`closure/bsdf_microfacet.h`) then takes its iridescence branch, and `bsdf_microfacet_estimate_albedo` reads no table
    for an active film (the sample weight is the Fresnel of the incoming direction). The device had no handler and
    stopped such a shader with error 16 (item 207). Now: bit 112 `BSDF_GLASS_THIN_FILM`, set by the SVM census for a
    glass record whose Thin Film Thickness is above the cutoff or linked, together with `BSDF_THIN_FILM`; `svm_glass`
    (`wavefront_svm_microfacet.wgsl`, the `SVM_BSDF_GLASS_THIN_FILM` regions) writes the record as the Principled BSDF's
    transmission lobe does (the generalized Schlick model with the film in `a` and `b`), so evaluation, sampling and
    the film passes go through the thin-film Fresnel the Principled and Metallic BSDFs already use
    (`principled_fresnel`); a linked thickness at or below the cutoff takes the plain glass arithmetic at run time. A
    scene without such a node keeps its text. Gate: `glass_svm` (typed programs on both sides of the cutoff, film IORs
    from the floor up, GGX and multiscatter GGX, sharp and rough, both sides of the surface, anisotropic, caustics
    off; its former rejection case now puts the thin-film table out of bounds, error 512) and `bsdf_svm` (the Beckmann
    glass); two graphs of the glass fixture (GGX, multiscatter GGX) in the svm, bounce and render kinds of `glass_gate.py`. Scenes `bsdf/glass-thin-film` and `bsdf/glass-thin-film-linked`.
233. **An area light whose axis length OVERFLOWS: RESOLVED (the pinned arithmetic with the zero axis of infinite length);
    three combinations refused by name.** FACT (pinned source, `scene/light.cpp` `AreaLight::copy_to_kernel`,
    `kernel/light/area.h`, `util/math_intersect.h`; CPU films of 32 probe scenes with a size of 1e30, rendered twice: no
    NaN, no infinity, repeats equal bit for bit): `normalize_len` of a vector whose squared length overflows is a zero
    axis of infinite length; the area is infinite, so a normalized light has an inverse area of 0 and a light that is
    not normalized keeps 1. Normalized: `eval_fac = M_1_PI_F * invarea * attenuation` is 0, so no light sample is valid
    at a surface, and `area_light_intersect` returns false for `invarea == 0.0f`: the light only takes its share of the
    light selection. Not normalized: `inv_extent_u = axis_u / len_u` is the zero vector, the hit coordinate is 0 and the
    light is a strip (or a plane) for every ray that may hit it (it has `SHADER_USE_MIS`: its area is not zero), with
    `area_light_uv`'s coordinate `clamp(0, -0.5, 0.5) = 0`. `area_light_spread_clamp_light` there has `spread_u = 0` and
    `len_u` infinite: a rectangle is clamped to the spread circle's range, `[-r_spread, r_spread]` along that axis, or to
    an infinite range with the centre `0.5f * (-inf + inf)` = NaN when `r_spread = t * tan_half_spread` overflows (the
    default spread, `tan_half_spread = FLT_MAX`, more than one unit from the light's plane). `area_light_rect_sample`
    in the frame of the zero axis has `z = cross(x, y)` and `z0` zero, so each `nz` lane is a sign, the solid angle is the
    float 2 pi or 0, `reduce_min(sqr(nz)) > 0.99999f` holds and the planar fallback `safe_divide(-t * t * t, z0 * len_u *
    len_v)` is 0: a hit's pdf is 0 and a light sample is never valid (`ls->pdf > 0.0f`); with the NaN centre the pdf is
    `1.0f / S` and the sample's attenuation `max(NaN, 0) = 0`. An ellipse is not round (`len_u == len_v` is false) and
    takes the same rectangle while `rect_area < fminf(ellipse_area, spread_area)`, otherwise the spread circle, whose
    samples `ellipse_sample(axis_u * r_spread, axis_v * r_spread, rand)` lie on the line of the other axis: real light
    samples with the pdf `1 / (pi r_spread^2)` times the area-to-solid-angle factor; with both axes overflowed it is
    round, and every sample is the centre. The light tree sees the NaN extent `axis_u * len_u` exactly as for the
    underflowed axis (item 222). In a volume the segment sample's point is NaN (`rectangle_sample` of that extent), and
    `area_light_valid_ray_segment` gives, for a spread below 1e-5, the slabs of the other lanes (`ray_aabb_intersect`:
    `(-inf - 0) * inv` and `(inf - 0) * inv` are infinities of opposite signs) or the other axis's quadratic alone
    (`ray_infinite_cylinder_intersect` with `inv_len` 0; no segment with both axes), and for a wider one the cone of an
    infinite `area_light_max_extent`: `apex_to_point` holds NaNs and infinities, `ray_cone_intersect`'s `c` is NaN and
    no root is valid (no segment) unless `cos_angle_sq < 1e-4f`, where the plane through that apex leaves the range as
    it is. The device: its copy of the record keeps the zero axis with a length of -0 (`device.cpp`), which the existing
    zero-length regions take as before (the strip, the light tree, the NaN segment point) and bit 82
    `LIGHT_AREA_OVERFLOW` tells apart: `area_evaluate_overflow` and `ovf_rectangle` (`wavefront_emitters.wgsl`) follow
    `area_light_eval` and `area_light_rect_sample` with every operation that can see an infinity or a NaN decided on the
    bits (`ovf_*`), `lamp_normal_uv` takes the coordinate 0, and `vl_area_segment` (`wavefront_volume_light.wgsl`) the
    segments above. A scene without such a light keeps its module text. The refusal "WebGPU degenerate area light with a
    spread below 1e-5 not implemented" is gone. Refused by name, permanent refusals (the end of this item): an overflowed axis beside an underflowed one on
    the same light ("WebGPU degenerate area light with an overflowed and an underflowed axis not implemented": the two
    sets of rules were not combined), and such a light as a caustic light with manifold next-event estimation ("WebGPU
    degenerate area light with an overflowed axis and shadow caustics not implemented": the MNEE sampler was not
    followed), and such a light, not normalized, in a scene with the light tree ("WebGPU degenerate area light with an
    overflowed axis, not normalized, under a light tree not implemented": its emitter's energy is the strength times
    `lamp->area()`, an infinity, and the tree's importance arithmetic with it was not followed; the normalized light's
    energy is finite). Not followed, measure zero: a direction exactly in the light's plane whose cosine is a negative zero (an
    infinite attenuation on the CPU), and a lane of `nz` that is infinite beside one that is NaN. FACT (the pinned
    `area_light_eval_from_intersection` and `area_light_sample` compiled alone with the kernel's flags, and probe films):
    with the default spread `tan_half_spread` is FLT_MAX and `normalize_spread = 1 / (FLT_MAX - pi / 2)` is the subnormal
    0x00200000, above zero on the CPU, so the clamp runs with `r_spread = t * FLT_MAX` for a ray origin at the distance
    t from the light's plane. Above t = 1 it is infinite: a NaN centre, the rectangle's pdf `1 / (2 pi)`, no next-event
    sample. For 0.5 < t <= 1 only `2 r_spread` is: two NaN lanes, `reduce_min` 1, the planar fallback's denominator
    `0 * inf`, a NaN pdf, so the MIS weight of a BSDF-sampled hit is NaN and `film_clamp_light` drops its emission unless
    the path skips MIS. Below, the squares of the bounds overflow: zero lanes, S = 0, a pdf of 0 and a weight of 1. The
    device reads that subnormal as not above zero (item 240), so `area_evaluate_overflow` decides `normalize_spread > 0`
    on the stored bits and multiplies by its integer mantissa between two powers of two read at run time (a compiler
    folds constant ones into a subnormal constant); `shade_light_forward` and the shadow-linking lamp entry drop an
    emission whose pdf is NaN (bit 82 only). In `ovf_rectangle` the sampled `xu` is a zero whatever `cu` is, because z0
    is zero, so no sine or cosine is taken there, and the ellipse's disk sample shares one call site with the ordinary
    light. Covered by `emitter_sample` validation cases 8 and 9 and the scenes `lamps/area-overflow-*`, each perfect
    against the x64 CPU film on the Intel device. Measured on `lamps/area-overflow-spread-tiny-volume`:
    `shade_volume_light` 1,146,241 inlined bytes and 58,680 Intel instructions, `shade_surface_light` 912,084 and 52,644;
    the volume light entry has little room left under the compile envelope with such a light.
    PERMANENT REFUSALS. On 2026-11-21 the maintainer identified that the refusals named in this item will not be
    fixed, because they are for inherently invalid scenes. The criterion: the light's or the portal's own geometry
    makes the pinned kernel compute a NaN or an infinity, so the result is an accident of how a NaN propagates
    through the arithmetic and not something Cycles was written to produce. They are permanent refusals, not gaps.
234. **The object normal transforms follow `geom/object.h`: RESOLVED.** FACT (by reading): `object_inverse_normal_transform`
    ends in `safe_normalize`, `(t != 0.0f) ? a * (1.0f / t) : a` (`util/math_float3.h`), in the static and in the motion
    branch; `object_normal_transform` ends in `normalize` (a division per component on SSE hosts, a product with the
    reciprocal on scalar float3 hosts: `surface_native_normalize`). The device's shared `surface_object_normal`
    (`wavefront_shader_data.wgsl`, in the default and in the host-exact motion text) divided in both directions; its
    inverse direction now ends in `rounded_safe_normalize` (a zero vector stays zero), its forward direction in
    `surface_native_normalize`, one call site each. The callers of the inverse direction that this corrects: the Texture
    Coordinate node's Normal (`svm/tex_coord.h`), the Image Texture node's box projection (`svm/image.h`), the Bump node in
    object space (`svm/displace.h`, the pass into object space), the Displacement node in object space and the Vector
    Displacement node in tangent space, and the Vector Transform node's Normal into object space
    (`svm/vector_transform.h`). The smooth normal with derivatives (`svmd_inverse_normal`, item 212) already followed it.
    The Normal Map node (`wavefront_normals.wgsl`) took its object-to-world normal (object space, and tangent space after
    the tangent frame) through the reciprocal form where `object_normal_transform` divides; it now normalizes with
    `surface_native_normalize`. Its static transposed transform (`normal_transpose`, also the inverse direction of its
    flat tangent-space normal and of the smooth normal of an object with an applied transform, which already ended in the
    reciprocal form) was a plain sum of products that a driver may contract; the products are now rounded before the sums,
    as in `surface_transform_normal`. Every other device caller already followed the kernel: the forward direction in
    ShaderData setup (triangles, curves, points, samples, displacement), the Bump node's pass back to world space, MNEE,
    the Bevel node, subsurface exits, the volume stack and bake (`normalize`).
    Gate: the shader-data gate applies `surface_object_normal` in both directions to the CPU ShaderData's own N and P, and
    the inverse direction to a zero vector, at every camera hit and controlled direction of its fixture (static, object
    motion, deformation, both), in the host-exact motion text and, in the static run, in the default text, and compares
    every word with the unmodified kernel functions exactly (`original_object_normals`, `shader_data_reference.cpp`). It
    also counts the result components where `normalize` would round differently from `safe_normalize`, and requires some:
    with the inverse direction dividing again, the case fails at the first camera hits (a zero vector gives a NaN; a
    nonzero one differs in the last bit).
    FACT (by film, Linux x64, Intel): every scene with one of these callers (the Normal Map in object and tangent
    space, object-space displacement and Bump, Vector Displacement in tangent space, box projection, the Texture
    Coordinate Normal, the Geometry node's Tangent) and the regression set render within the practical
    criterion of the x64 CPU film before and after, none worse in the practical count; the four scenes whose displaced
    mesh the device evaluates in object space (the displaced subdivision bakes and the displacement motion tree) change
    their scene data, as the displaced positions now follow the kernel.
    The function is compiled into every scene's shader data: every module text of the corpus changes. Not changed here:
    the dual forms of the Geometry node's Tangent with derivatives (`normal_dual_normalize` and plain cross products,
    `util/math_dual.h`) and of the Tangent node's text outside its region, which no path reaches.
235. **The homogeneous volume segment's optical depth was a plain sum of a product: RESOLVED.** FACT (by reading):
    `wavefront_volume.wgsl` added `max(sigma) * distance` to the path's optical depth in one plain WGSL expression, which
    a driver may contract; the pinned kernel rounds the product before the sum (`kernel/integrator/shade_volume.h`:
    `vstate.optical_depth = reduce_max(coeff.sigma_t) * ray_length`, then at bounce 0 `INTEGRATOR_STATE_WRITE(state,
    path, optical_depth) += vstate.optical_depth`). The sum is now `rounded_add` of the stored depth and the product, as
    the heterogeneous counterpart is (item 212). It is common text of the volume module, which holds the homogeneous
    and the heterogeneous entries: every scene with a volume changes that module's text (the same size, one expression),
    and no other module changes. No film is known to show it.
236. **The curve-mixed raytrace nodes fixture built an entry over the compile envelope: RESOLVED by dividing the
    fixture.** FACT: the raytrace nodes state gate with curves added to its fixture (`curve_mixed_gate.py`) built
    `prepare_surface_raytrace` for its object-motion scene at 1,275,302 B and 64,836 Intel instructions, staged (item
    202), over the 60,000 envelope that by the maintainer's ruling binds a gate fixture as it binds a scene. FACT (by
    measurement): that entry is the Bevel node's local traversal with object motion and the curve regions; the Raycast
    node adds little to it, and the fixture's curve shapes hardly change it (a scene with any two of the three shapes
    builds 1,252,050 to 1,276,531 B), so neither a division by shape nor a stage boundary helps. Now, in the
    curve-mixed run only (`ao_state_gate.cpp` built with `CBC_RAYTRACE_NODES_FIXTURE`, `raytrace_nodes_fixture.h`): the
    static scene runs whole, as before; each motion mode runs twice, once with the Raycast nodes of every graph and once
    with the Bevel nodes, each node with its own inputs and links; and the object-motion scene with the Bevel nodes is
    built without the curve tufts, on a device of its own. FACT (the pinned source): a Bevel node traces only the
    object it shades (`svm/bevel.h`, `scene_intersect_local`), so no ray of it can meet a tuft; the gate proves it for
    every path on the CPU side (the unmodified kernels give the same path state and film, bit for bit, with and without
    the tufts: 576 path states per run). What no longer runs: a graph with both nodes in one scene with curves under
    motion, and the Bevel traversal compiled with the curve regions under object motion, which is the entry that
    cannot be built; both nodes in one graph still run in the static scene with curves and in every mode of the gate's
    plain run. Measured entries of the curve-mixed run (Intel instructions): static 41,901 and 41,237; object motion
    57,267 (the Raycast nodes with curves, 1,143,574 B) and 46,181 (the Bevel nodes without curves); deformation motion
    at most 40,692. The Raycast entry stands at 95 per cent of the envelope. The gate passes in
    its three modes. No committed scene builds these entries. FOUND on the way: a device that has loaded a scene with
    curves keeps its curve tables, and with them the curve regions, for a later scene without curves (item 266).
237. **A linked Rotation of an anisotropic Glossy or Glass BSDF: the tangent was rotated with the driver's sine and
    cosine; RESOLVED for the rotation, a residual at a degenerate tangent frame OPEN.** FACT (item 210): with a value of
    the Tangent node as the Rotation of an anisotropic Glossy BSDF the device kept 3 practical values (one pixel) after
    the bit tests of item 210. FACT (by render): the pixel is not a NaN effect. The value is NaN only at the Tangent
    node's degenerate frames and a varying finite angle elsewhere, and the same scene with a finite Rotation taken from
    the position fails the same way; the differing sample is a third bounce through the lobe. Cause, FACT (by reading):
    a GGX Glossy or Glass BSDF node in a scene without a Beckmann, Ashikhmin-Shirley, Metallic or Principled closure
    rotated its tangent with `microfacet_rotate` (`wavefront_svm_microfacet.wgsl`): the driver's `sin` and `cos`
    (accurate to about 2^-11) and plain sums of products, where the pinned `rotate_around_axis` (`util/math_float3.h`,
    called from `svm/closure.h` with `rotation * M_2PI_F`) uses binary32 `sinf` and `cosf`. A constant rotation turns
    the whole lobe by the same small angle; a linked one differs from point to point. Now: bit 113
    `BSDF_TANGENT_ROTATION`, set by the SVM census for a GGX or multiscatter GGX Glossy or Glass record with a Tangent
    on the stack, an Anisotropy that is linked or not within 1e-4 of zero, and a Rotation that is linked or not zero;
    it switches on the `SVM_BSDF_ROTATION` and `SVM_BSDF_ROTATE` regions, so the rotation is `principled_rotate` (the
    exact quadrant reduction, the precise sine and cosine and the fenced sums the other families use). A scene
    without such a node keeps its text. Scenes `surface-nodes/tangent-node-rotation` (the Tangent node's value, NaN at
    the degenerate frames, as the Rotation: 3 practical values before, perfect after) and
    `surface-nodes/tangent-rotation-linked` (a finite Rotation from the position on a Glossy and a Glass BSDF: 6
    practical values before, perfect after). OPEN, FACT (by render, scratch scenes at 96 x 72 and 32 samples): with
    the Tangent node's radial tangent as the lobe's frame a few values in tens of thousands stay past the criterion,
    with or without a rotation, in both directions, while the same lobe with a constant tangent and a linked Rotation
    is perfect, and so is the isotropic lobe. INFERENCE, not established: where the radial tangent is nearly parallel
    to the normal the frame `normalize(cross(N, T))` amplifies a last-bit difference of the tangent. FACT (AMD FirePro D500,
    RADV, Mesa 25.0.7): four scratch scenes of the same kind (Glossy and Glass with the radial tangent, a constant tangent,
    the isotropic lobe; 96 x 72, 32 samples) pass there, the worst value at 0.007 of the limit, so what is left on the Intel
    GPU is not in the shader's arithmetic alone.
238. **A background light portal with an axis of zero length: RESOLVED for the NaN axis (item 148); the cases below
    refused by name.** FACT (pinned source, `scene/light.cpp` `AreaLight::copy_to_kernel` and `Light::has_contribution`,
    `kernel/light/background.h`, `kernel/light/area.h` `area_light_rect_sample`, `util/math_intersect.h`
    `ray_quad_intersect`): a portal is never disabled by its size, so a size of zero, or one whose squared length
    underflows, reaches the kernels as `normalize_len` of a zero-length vector, an axis with a NaN in it and a length of
    zero. `background_portal_pdf` of a finite direction: `ray_quad_intersect`'s coordinate along that axis is NaN, and `u <
    -0.5f || u > 0.5f` and the ellipse's `u * u + v * v > 0.25f` are false, so the portal is a strip (one axis) or its whole
    plane (both). The ellipse's pdf is the usual one from its centre. The rectangle's is `area_light_rect_sample` with `z0 =
    dot(dir, cross(x, y))` NaN: `nz` is NaN in every lane, each `safe_asinf(NaN)` is `asinf(clamp(NaN, -1, 1)) = asinf(-1)`
    (`max` and `min` are `(a > b) ? a : b` and `(a < b) ? a : b`), `S` is the float 2 pi, both tests of `S < 1e-5f ||
    reduce_min(sqr(nz)) > 0.99999f` are false and the pdf is `1.0f / S`. `background_portal_sample` on such a portal: the
    ellipse's pdf is NaN (`light_pdf_area_to_solid_angle`'s `cos_pi <= 0.0f` is false for the NaN cosine); the rectangle's
    point and direction are NaN with that finite pdf, the other portals add nothing (their `ray_quad_intersect` has a NaN
    `t`), and with the importance map `background_map_pdf` of the NaN direction is NaN (`sin_theta == 0.0f` and `denom ==
    0.0f` are false), so `light_sample`'s `ls->pdf > 0.0f` rejects the sample: with the map such a portal only changes the
    pdf of the other strategies' directions and of the paths that reach the background (the CPU films of a size of 0 and
    of 1e-23 are equal bit for bit). Without the map (`if (portal_method_pdf == 1.0f) return D;`, or the sun strategy
    alone beside it, whose `pdf_uniform_cone` of the NaN angle is 0) the rectangle's sample is valid with a NaN direction,
    which the closures evaluate as item 239 describes. The device never reads the NaN axis: bit 80
    `BACKGROUND_PORTAL_DEGENERATE` (`wavefront_background_light.wgsl` `bgl_portal_pdf`, `bgl_portal_sample`,
    `bgl_portal_light_sample`) gives those results explicitly, and a scene without such a portal keeps its module text.
    Refused by name ("WebGPU degenerate background light portal not implemented"), each a permanent refusal (the end of this item): an axis of
    zero length that holds infinities without a NaN (a rotated portal whose squared length underflows: the pinned
    comparisons depend on the signs of each ray's components, the case the host refuses for lamps on every backend); an
    axis whose length overflows; the rectangle's NaN direction without the map when the world's emission is not constant
    (the world shader would be evaluated at the NaN direction), in a scene with volumes or with manifold next-event
    estimation; and, at render time, that direction at a closure whose value is NaN for it with a light pass (the pinned
    film itself then holds a NaN: item 239; error bit 262144). Covered by environment gate cases 20 to 23,
    `emitter_sample` validation cases 6 and 10 and the scenes `world/portal-zero`, `world/portal-zero-u` and
    `world/portal-underflow`: perfect against the x64 CPU on Linux (strict 19 to 24 values, max 3.81e-06).
    PERMANENT REFUSALS. On 2026-11-21 the maintainer identified that the refusals named in this item will not be
    fixed, because they are for inherently invalid scenes. The criterion: the light's or the portal's own geometry
    makes the pinned kernel compute a NaN or an infinity, so the result is an accident of how a NaN propagates
    through the arithmetic and not something Cycles was written to produce. They are permanent refusals, not gaps.
    On 2026-12-21 the maintainer confirmed that the determination on the light passes of a NaN light direction, made for
    the lamp (error bit 131072, item 239), covers the portal (error bit 262144) as the same mechanism.
239. **An area light with an axis of zero length and a spread of zero: the NaN direction through the closures; RESOLVED
    (item 148) except for the cases below, refused by name.** FACT (pinned source, `kernel/light/area.h`,
    `kernel/closure/*.h`, `kernel/integrator/shade_surface.h`, `kernel/bvh/util.h`, `kernel/film/light_passes.h`; the
    class of every closure also by CPU films of that light alone over one closure, and over that closure mixed with a GGX
    Glossy BSDF): with `tan_half_spread == 0` `area_light_spread_clamp_light` samples the spread circle (`r_spread == 0`),
    whose centre `*lightP + *axis_u * spread_u + *axis_v * spread_v` is NaN; `ls->pdf` is 1, `ls->D` and `ls->t` are NaN,
    and `area_light_spread_attenuation` returns `(tan_a > 1e-5f) ? 0.0f : M_PI_F`, pi for the NaN tangent, so `eval_fac`
    is positive and no coordinate test rejects the sample: valid, with a NaN point, direction and distance, whatever the
    shape and whichever axis is zero (three CPU films equal bit for bit). `bsdf_eval` of that direction, per closure:
    a ZERO pdf (the closure is skipped) for diffuse and translucent (`fmaxf(NaN, 0)`), Oren-Nayar and its rough
    translucent form, toon, velvet, the hair reflection and transmission closures (`fast_acosf(NaN)` is 0), microfacet
    refraction (`cos_NO < 0` is false, and there is no reflection lobe), an F82 tint metal and a conductor or F82 metal
    under a thin film (`saturate` of a NaN is 0), transparent and ray portal; a FINITE value for an isotropic GGX or
    Beckmann reflection or glass closure whose Fresnel term survives (`bsdf_D`'s `min(sqr(cos_NH), 1.0f)` is 1 and
    `bsdf_lambda`'s `fmaxf(1.0f / sqr(cos_N) - 1.0f, 0.0f)` is 0, the values at a cosine of one: no Fresnel, the
    generalized Schlick model of the Glass and Principled BSDF, where `saturatef(inverse_lerp(F0_real, 1.0f, F_real))`
    is 0 and F is `f0`, and a dielectric under a thin film, whose bottom interface at a cosine of zero reflects
    everything) and for an Ashikhmin-Shirley closure with equal exponents (`fmaxf` makes `NdotO`, `HdotI` and `HdotN`
    1e-6); NaN for an anisotropic microfacet or Ashikhmin-Shirley closure, a physical conductor, a dielectric Fresnel
    term (the Principled coat), sheen and the principled hair closures. `_surface_shader_bsdf_eval_mis` adds a NaN value
    (`bsdf_pdf != 0.0f` is true for a NaN), so one NaN closure makes the whole sum NaN, and `film_clamp_light`'s
    `ensure_finite` drops that contribution; a glass closure counts as transmission (`dot(sc->N, wo) > 0.0f` is false).
    The Huang hair closure's evaluation has a side effect that the bounce sees: `bsdf_hair_huang_eval` steps
    `sd->lcg_state` in its residual lobes before any test of `wo` (a NaN passes `tan_tilt * tan_theta(local_O) < -1.0f`),
    so `shade_surface_huang_eval` evaluates with the closure's own N in place of the NaN direction and `surf_evaluate_nan`
    takes the position the state reached (FACT by film: without it a room with such a sphere differed by path noise).
    The shadow ray keeps the NaN direction and `intersection_ray_valid` is false for it: nothing shadows the light. In a
    volume: `volume_shadow_null_scattering` multiplies the throughput of a homogeneous stack by
    `volume_color_transmittance(extinction, NaN)` when the extinction is not zero, NaN in every channel, so a surface
    inside such a volume and every scatter point get nothing from this light. The device: bit 81 `LIGHT_NAN_DIRECTION`
    (`wavefront_emitters.wgsl` `area_evaluate`, `wavefront_lighting.wgsl` `surf_evaluate_nan`, `microfacet_nan`,
    `ggx_fresnel_nan`, `as_evaluate_nan`, `light_bsdf_nan` and `surface_direct_light`, `wavefront_shadow.wgsl`
    `vl_shadow_step`, `wavefront_volume_light.wgsl` `vl_direct_light`): the NaN direction is a case, never an operand,
    and each function returns what the pinned closure computes for it; a hit of such a light by a camera ray takes the
    attenuation of pi where the ray's tangent to the light's normal is at most 1e-5. A scene without such a light keeps
    its module text. Refused by name ("WebGPU degenerate area light with a spread of zero not implemented"), permanent refusals (the end of this item): with a heterogeneous volume or volume ray marching (the pinned transmittance over the NaN segment was not
    followed there); with an emission shader that is not constant (evaluated at the NaN point); as a caustic light with
    manifold next-event estimation; on an axis whose length overflowed (item 233); and, at render time (error bit
    131072), at a surface whose closure sum is NaN for that direction when the path writes a diffuse, glossy or
    transmission light pass there: the pinned shadow path then carries NaN pass weights
    (`bsdf_eval_pass_glossy_weight`: NaN / NaN), `film_write_direct_light` multiplies them with the dropped
    contribution, and the pinned film itself holds a NaN in that pass (27 CPU pass films of the closure probes), which
    no backend can be judged against; for the maintainer. Covered by `broad_lighting` case 12, `emitter_sample`
    validation case 1 and the scenes `lamps/area-degenerate-spread-zero` and `lamps/area-degenerate-ellipse-spread-zero`:
    perfect against the x64 CPU on Linux (strict 196 and 198 values, max 1.83e-04 on values up to 973, at most 0.0032 of
    the practical bound).
    PERMANENT REFUSALS. On 2026-11-21 the maintainer identified that the refusals named in this item will not be
    fixed, because they are for inherently invalid scenes. The criterion: the light's or the portal's own geometry
    makes the pinned kernel compute a NaN or an infinity, so the result is an accident of how a NaN propagates
    through the arithmetic and not something Cycles was written to produce. They are permanent refusals, not gaps.
    The render-time refusal of the light pass that is not finite on the CPU (the pinned film itself holds a NaN
    there) stays as well, by the maintainer's ruling of 2026-11-20: the device does not write a NaN into a film.
240. **The spread normalization of the default spread is a subnormal number; RESOLVED (decided on the stored bits).**
    FACT (pinned source): `AreaLight::copy_to_kernel` stores `tan_half_spread = spread == M_PI_F ? FLT_MAX :
    tanf(half_spread)` and `normalize_spread = 1.0f / (tan_half_spread - half_spread)`: for the default spread (pi) the
    subnormal 0x00200000 (2^-128), and for no other spread (a spread below pi gives a normal number, a spread of zero
    FLT_MAX). `area_light_eval` and `area_light_sample` (`kernel/light/area.h`) test `klight->area.normalize_spread > 0`,
    true on the x64 CPU (the oracle's render threads keep subnormal numbers; only Embree's BVH builder sets
    flush-to-zero, and the oracle traverses BVH2). The CPU then runs `area_light_spread_clamp_light`, which for the
    default spread keeps the light as it is (`r_spread = t * FLT_MAX` is above every bound, the centre offset is zero)
    except for a ray origin exactly in the light's plane (`r_spread == 0`: the spread circle); multiplies `eval_fac` by
    `area_light_spread_attenuation`, `max((tan_half_spread - tan_a) * normalize_spread, 0.0f)` = FLT_MAX * 2^-128 =
    0.99999994 for every tangent below 2^103 (0 for a direction in the light's plane); and runs the coordinate test of
    `area_light_sample`. FACT (`emitter_sample` on the Intel device before the change): the device's
    `normalize_spread > 0.0` read that value as not above zero, so all 657 valid samples of the gate's default-spread
    light had an `eval_fac` one bit above the CPU's. The device now decides the test on the bits (`area_spread_on`:
    positive, not zero, not a NaN) and multiplies a subnormal factor as its integer mantissa between the powers of two
    2^-64 and 2^-85 read at run time (`area_spread_product`, the form of item 233), in `area_region`, `area_evaluate`
    (the ordinary light and the hit of a light with an axis of zero length) and the caustic light's copy
    (`mn_area_region`, `mn_area_eval`, `mn_area_sample`). Region LIGHT_AREA: a scene without an area light keeps its
    text. The ordinary light's coordinate test keeps the device's arithmetic, as for every other spread (the
    oracle-rounded form of `mn_area_sample` cost about 800 Intel instructions in each light entry). INFERENCE: a
    contracted or approximate step there moves the bound by about one rounding, and the test decides only for a point
    1e-6 plus 1e-7 of the length outside the light, which neither sampler produces. Covered by
    `emitter_sample` (broad lighting build): every valid sample of the default-spread light has the CPU's `eval_fac`
    bit for bit, and the CPU's own values follow the pinned attenuation for that light and for a spread of 0.8.
    Films on the Intel device against the x64 CPU film: practical 0 before and after in every scene rendered; strict
    values fall where the light's own emission and direct light dominate (`starter/glass-and-area-light` 517 and 619 to
    173 and 215, `lamps/area-degenerate-disk-plane` 285 and 288 to 55 and 56, `mnee/area-caustic` 17 and 17 to 13 and 12)
    and RISE by 4 to 8 in the two scenes whose lamp emission is a texture (`lamps/lamp-area-uv` 27, 28, 29, 26 to 33, 31,
    33, 32 over two renders each; `lamps/lamp-area-parametric` 28, 28, 24, 25 to 32, 33, 32, 32), the added ones device
    values below the CPU's: INFERENCE, a small low error of the device's lamp-shader emission that the missing
    attenuation used to offset. INFERENCE: on Apple GPUs every binary32 operation reads a subnormal operand as zero (item 29), so the
    pinned Metal kernels take the other branch there; the judge is the x64 CPU film.
245. **Nodes that read the geometric normal at a zero-area bake texel: measured node by node; the Raycast and Bevel
    nodes' rays RESOLVED; the others agree with the CPU by measurement.** FACT (item 149): the surface stage follows the
    kernel's NaN or infinite geometric normal at every site of `shade_surface` and of the closures. FACT (pinned source),
    the nodes that read `sd->Ng`, the differential built from it, `du`/`dv` or the triangle there (on a smooth texel
    `sd->N` and `sd->wi` are finite; on a flat one they are the geometric normal's lanes):
    - Bump (`svm_node_set_bump`: `differential_from_compact(sd->Ng, sd->dP)`), the Geometry node's True Normal, and on a
      flat texel the Geometry Normal, Incoming and Tangent, the Texture Coordinate Normal and Reflection, Bevel, Normal
      Map, Tangent and Layer Weight Facing outputs: a NaN or an infinity reaches the value, so a bake that reads it out
      fails with "Nonfinite bake output" on every backend (no defined value to follow); lit, the film write clears it.
    - Wireframe: the corners of the degenerate triangle (1 at such a texel); with pixel size the width is a NaN and
      `dot(crs, crs) < dot(edge, edge) * pixelwidth` is false (0).
    - Ambient Occlusion: `sd->N`, `sd->P` and the self primitive only; flat, every direction is a NaN and
      `intersection_ray_valid` leaves each sample unoccluded (1).
    - Fresnel: flat, `fresnel_dielectric_cos(NaN)` is 1 (`g > 0` false).
    - Raycast (default direction `sd->N`) and Bevel (`disk_N = sd->Ng`): `scene_intersect` and `scene_intersect_local`
      (`bvh/bvh.h`) return no hit when `!intersection_ray_valid(ray)` (`bvh/util.h`). The device's traversal of these
      two nodes (`raytrace_traverse`, `wavefront_ao.wgsl`) had no such test: on a flat texel the Raycast node reported
      hits where the CPU has none (`bake/zero-area-flat-raycast`: 62 texels of the pole sphere's Hit Distance; 38 texels
      of the gate mesh's four triangles placed in the same room; the gate case's own scene ended in the scheduler's
      invalid-data error). Inside `BAKE_ZERO_AREA` the traversal now starts with the test in the form of
      `wavefront_closest.wgsl` (and no hit for a NaN or an infinite origin y or z, item 149). Item 291 applies
      the test in every scene with these nodes.
    FACT (films of the Intel GPU against the x64 CPU, the CPU films finite and repeat-identical; the pole sphere smooth
    and flat, and the four triangles of `bake_gate.py`'s zero-area mesh): Wireframe with and without pixel size, Bevel
    (read out, on a diffuse normal, lit), Ambient Occlusion (global; local and inside), Normal Map (tangent and object
    space; lit), Tangent radial, Raycast smooth, Fresnel, Layer Weight Facing, the Geometry node's Backfacing and lit
    Bump agree within the practical criterion before the change; the flat Raycast texels did not (above) and agree
    after it. Not measured on the device: the Geometry node's other finite outputs, the Texture Coordinate outputs, the
    UV Map node, and lit anisotropic Glossy and Burley subsurface (their CPU films are finite). Gate: `bake_gate.py`
    `zero_area_raytrace_nodes_match_cpu`; scene `bake/zero-area-flat-raycast`.
    PERMANENT: 21 bakes of nodes at such a texel whose CPU film is itself not finite (Bump when not lit, the True Normal,
    Incoming and flat Normal outputs, Tangent, the Texture Coordinate Normal and Reflection among them) fail with "Nonfinite bake
    output" on every backend; on 2026-12-21 the maintainer determined that this will not be fixed, because Cycles itself has no defined
    result there.
246. **A bake texel on a zero-area triangle on ARM64 oracles: by reading and by the x64 device only; TO CONFIRM.** FACT:
    two rules of item 149 depend on the oracle's ISA and are selected with `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`: the sign
    of the NaN (set on x86-64, clear on ARM64) and `ray_offset`'s float-to-int conversion of a NaN or an infinity
    (`INT_MIN` on x86-64; 0, `INT_MAX` or `INT_MIN` on ARM64). The x86-64 rule is validated against the x64 CPU films.
    The ARM64 rule is written from the instruction's definition. Evidence short of a device run: the ARM64 CPU film of
    `bake/zero-area-ao` from the Mac (`native/evidence/cycles-oracles-macos-20261115/`) differs from the x64 CPU film at
    the pole texels, and the device's ARM64 arithmetic (`CODEBRIX_CYCLES_WGSL_ARITHMETIC=arm64-scalar`, a diagnostic
    render on the Linux software adapter) gives that ARM64 film exactly (0 values past the practical criterion, maximum
    difference 0). No ARM64 device and no Metal comparison has rendered these scenes with the port.
    PERMANENT: on 2026-11-21 the maintainer identified that this will not be fixed, because it is due to inherent
    x64/ARM64 differences: the pinned kernel gives a different film on an ARM64 CPU than on an x64 CPU at these texels
    (the sign of a generated NaN, and the conversion of a NaN or an infinity to an integer), and the device follows
    the processor it runs on.
250. **Tiled images (Cycles' texture cache) on the WGSL device: RESOLVED for every projection in surface, shadow, light
    and background evaluations (the sphere, tube and environment projections: item 251; volume shaders: item 252).** FACT (pinned source): an image whose loader reports tiles and mip levels
    is loaded in tiles (`ImageManager::device_load_image`, `scene/image.cpp`), its Image Texture node asks for
    derivatives (`ImageTextureNode::update_images`), and the lookup maps the uv and its derivatives to a mip level and a
    tile (`kernel_image_tile_map`, `kernel/util/image_2d.h`). The CPU kernel loads a tile that is not loaded inside the
    lookup; the GPU kernels write a request, return the image's average colour and leave the path queued, and the host
    loads the requested tiles before the kernel runs again (`integrator_path_cache_miss`, `PathTraceWorkGPU::
    update_queue_counter_and_cache`, `ImageManager::device_gpu_load_requested`). That path-level restart is not free of
    side effects: `integrate_surface` (`kernel/integrator/shade_surface.h`) can learn of a miss from the manifold walk
    of its direct light (`kernel_path_mnee_sample`) after it wrote the emission, divided the throughput by the
    continuation probability and wrote the data passes, and an AOV node writes its pass unless the miss came before it
    (`svm/aov.h`); the second run repeats those writes, which the CPU, the judge of this device, never does.
    The device therefore mirrors the lookup and restarts the KERNEL, not the path. Bit 90 `TILED_IMAGES` (the scene holds
    tile descriptors): `image_tile_map` (`wavefront_images.wgsl`) is `kernel_image_tile_wrap` and
    `kernel_image_tile_map` with the CPU's `fast_log2f` (each sum and each multiply-add rounded on its own, one
    `rounded_add` body), the stochastic level from the shader data's lcg state, the oracle's float-to-int conversion, the
    tile descriptor and access state tables (appended to the scene's table descriptors after the particle table, with the
    device's miss word; `closest.cpp scene_tables`), and the pool image's texels through the existing interpolation. A
    lookup of a tile that is not loaded writes `KERNEL_TILE_LOAD_REQUEST` and `KERNEL_TILE_ACCESS_REQUESTED` as the
    pinned GPU kernels do and sets the miss word. `WebGPUDevice::tile_transaction` (`image.cpp`) runs every kernel that
    can evaluate a shader as a transaction: it copies aside every allocation a kernel may write (all but scene tables,
    read-only inputs and image pixels), runs the kernel, and on a miss calls the pinned loader
    (`Device::image_load_requested_gpu`: it reads the access state, loads the tiles through the host's reader, uploads
    pool images, descriptors and image info), copies the allocations back (the access state too, so that it ends as the
    CPU's: `KERNEL_TILE_ACCESS_USED` for the tiles read) and runs the kernel again, until no lookup misses. The run that
    counts reads loaded tiles only, as the CPU does. Under a command capture the copy is taken to host memory and put
    back through uploads, so the stream replays. Every evaluation takes the lcg state the pinned `surface_shader_eval`
    gives it (`integrator_state_lcg_init`): the main path's in surface, background and lamp-hit evaluations, the shadow
    path's in transparent shadow evaluations and in `shade_light_nee` (`svm_lcg_shadow`), zero in the evaluations of the
    bake state (displacement, background importance, curve shadow transparency). Scenes without a tiled image keep
    their module text and table descriptors. The camera kernel's restart branch (`tile == nullptr` in
    `integrator_init_from_camera`) is reached only when the camera ray itself misses, which only an OSL camera can do
    (`camera_sample_custom`, `#ifdef WITH_OSL`): this library has none, on any backend, so the branch of
    `wavefront_camera.wgsl` that rebuilds the pixel from the camera width stays unreached and unchanged.
    A tile that failed to load samples the node's Missing colour and one that is requested the image's average colour,
    as in `kernel_image_interp`; no film shows either: the host fails a render whose reader failed by name, and a
    requested tile is loaded before the run that counts (the gate's two cases cover the values and the request).
    Evidence: the gate `image_tile_gate` (`native/cycles/image_tile_gate.cpp`, `native/tools/image_tile_gate.py`) compares
    lookups of twelve tiled images (eight formats; Closest, Linear and Cubic; four extensions; nine derivative footprints
    from none to beyond the anisotropy limit; lcg state zero and two seeds) in one dispatch run as a transaction against
    the pinned CPU kernel: values within the practical criterion with no strict difference, the lcg state after each
    lookup and the tile access state exact, the CPU reference failing if it needs a tile the device did not request, and
    the failed and the requested tile as two cases. Scenes `images/tiled-*` (`author_images.py`), each perfect against the
    x64 CPU film: `tiled-mip-planes` (levels 0 to 2, two levels mixed, a tile corner with each filter; strict 133),
    `tiled-ground-extensions` (an image whose sides are no multiples of the tile, in perspective, and the Extend, Clip
    and Mirror extensions; strict 20), `tiled-box-projection` (strict 21), and three whose image is first read in a
    kernel other than the camera path's surface kernel, which is then the kernel run again: `tiled-emission-nee`
    (`shade_light_nee`; strict 0), `tiled-alpha-shadow` (`shade_shadow`; strict 0) and `tiled-lamp-shader`
    (`shade_light_nee`; strict 237); `tiled-texture-limit` (the skipped levels of a texture limit) and
    `tiled-displacement` (true displacement: the kernel run again is `shader_eval_displace`, during scene preparation).
    The managed tests of tiled images pass on the WebGPU backend (a reader that fails fails the render by name; tile
    sizes 64 and 128). Not covered by a scene or a gate case: a tiled image in a bake, as UDIM tiles, and in the
    manifold walk of caustics.
    The oracle's own film of such a scene is repeatable from one process to the next only on one render thread: a
    Linear or Cubic lookup adds the tile's pool slot to its pixel coordinate, the slot follows the load order, and render
    threads race for it (measured on the CPU: two films in six runs on four threads, differing by at most 1.5e-7; one
    film in six runs on one thread). The tiled scenes pin one thread (`render.threads`, `native/oracle/README.md`).
251. **A tiled image through the sphere, tube or an environment projection: RESOLVED.** FACT (pinned source): the
    compiler emits the derivative form of the Image and Environment Texture nodes for a tiled image only
    (`set_need_derivatives`, `scene/shader_nodes.cpp`), and that form maps the coordinate with dual numbers
    (`kernel/svm/image.h` `svm_node_tex_image_mapping<dual3>` and `svm_node_tex_environment_projection<dual3>`:
    `util/math_dual.h` `map_to_sphere`, `map_to_tube`, `safe_normalize`; `kernel/camera/projection.h`
    `direction_to_equirectangular_range` and `direction_to_mirrorball` of a `dual3`), whose values differ from the plain
    forms (`co.z() * inversesqrt(l)` against `co.z / sqrtf(l)`, the tube's arctangent without the division by the
    length, a dual divided by a float multiplied by the float's reciprocal, the mirror ball without the test of its
    divisor). Bit 91 `TILED_IMAGE_PROJECTIONS` (a scene with tiled images whose referenced shaders hold such a lookup:
    `SvmCensus::derivative_image_projection`): the device's `svm_image` takes `image_tile_projection`
    (`wavefront_images.wgsl`) for a lookup with derivatives through those four projections: the dual operators,
    `inversesqrt`, `sqrt`, `atan2`, `acos` and `safe_acos` in the pinned order, every product a sum takes and every dual
    a helper returns through the order word (no contraction, no reassociation), the divisions and square roots through
    `rounded_divide` and `rounded_sqrt`, `atan2f` through `trig_atan2_guarded` (the region `TRIG_ATAN2_GUARD` is on with
    bit 91) with C's `atan2f(+-0, +-0)`, and `acosf` through `trig_acos`; it returns the uv and sets the derivatives the
    tile map reads. Scenes without that lookup keep their module text (the scenes of item 250 too). Evidence: the gate
    `image_tile_gate` runs 54,880 projected lookups (the four projections; a grid of coordinates with the zero vector,
    the axes and planes and values an ulp off them; five coordinate derivatives; two lcg states; four images) in the
    same transaction as its other lookups, its probe module specialized with bit 91 (the fixture's images use the flat
    projection): the projected uv and its four derivatives equal the pinned CPU kernel's bit for bit (but for the sign
    of a zero, which WGSL does not keep), the lcg state exact, the colours with no strict difference. Scenes, each
    perfect against the x64 CPU film: `images/tiled-environment` (a world's Environment Texture through the
    equirectangular projection behind a diffuse and a glossy sphere, also sampled as a background light),
    `images/tiled-environment-mirror-ball` and `images/tiled-sphere-tube-projection` (strict 11,503, 8,173 and 48: the
    environment scenes' strict differences, at most 6.2e-6, are the texture cache's own: a Linear lookup adds the tile's
    pool slot to its pixel coordinate, the slot follows the order of the loads, and the CPU's own film of
    `tiled-environment` on four render threads differs from its one-thread film by as much, at most 3.8e-6 in 6,234
    values; the same scenes with the image bound whole have 56 and 1,600).
252. **A tiled image in a volume shader: RESOLVED.** FACT (pinned source): a volume evaluation reads the lcg state of
    the volume's own sampling: `volume_integrate` and `volume_integrate_ray_marching` set `sd.lcg_state =
    lcg_state_init(rng_pixel, rng_offset, sample, 0x15b4f88d)` for the path, `volume_shadow_null_scattering` (after its
    homogeneous branch) and `volume_shadow_ray_marching` `0xd9111870` for the shadow path (`integrator/shade_volume.h`),
    `kernel_volume_density_evaluate` `lcg_state_init(offset, 0, 0, 0x15b4f88d)` (`bake/bake.h`), every
    `volume_shader_sample` of one integration continuing it in turn, and the null-scattering reservoir keeps each
    candidate's state from before its evaluation and puts it back before the evaluation at the chosen candidate
    (`VolumeSampleCandidate::lcg_state`, `volume_distance_sampling_finalize`). Bit 92 `TILED_VOLUMES` (a scene with
    tiled images and volumes) carries it so: `svm_evaluate_seeded` takes a volume evaluation's state from its caller;
    `shade_volume` (homogeneous), `shade_volume_ray_marching`, `shader_eval_volume_density` and `vh_eval` thread it
    through every evaluation and stack entry; the split null-scattering integration keeps it, the candidate's and the
    one before the last evaluation in its record (words 144 to 152) and the reservoir takes the candidate's; a shadow
    segment (`VlShadow::lcg`) initializes and continues its own. A transparent surface in a shadow with volumes takes
    the shadow path's state (`svm_lcg_shadow`), which it had only without volumes. FACT, and why no film shows the
    state: a volume's shader data has no differentials (`shader_setup_from_volume`: `dP`, `dI`, `du`, `dv`, `dPdu`,
    `dPdv` zero), so every tiled lookup in a volume has zero derivatives and its level is `int(0.5 * fast_log2f(FLT_MIN)
    + 0.5 + (r - 0.5) * 0.5 + mip_bias)`, level 0 for any lcg draw while `mip_bias` is 0 (it is
    `-log2f(texture_resolution)`, and the host leaves `texture_resolution` at 1); the lcg state feeds nothing else in a
    volume evaluation that this library reaches (the other readers are the Huang hair closure and stochastic 3D image
    sampling of sparse images). The homogeneous shadow branch evaluates with a shader data whose lcg state it never
    initializes (`ShaderDataTinyStorage`); by the same FACT no value depends on it. No gate follows the state along an
    integration (no film shows it); the threading is read against the pinned order, evaluation by evaluation. Evidence:
    the gate `image_tile_gate` checks the device's `lcg_state_init` for the three scrambles against the pinned function
    (15,360 values, exact); scenes `images/tiled-volume` (a heterogeneous medium whose density and absorption colour are
    a tiled image, null scattering with MIS, a tiled cutout casting a shadow through the volume scene; the tiles are
    first requested by the density evaluation) and `images/tiled-volume-ray-marching`, perfect against the x64 CPU film
    (strict 0 and 67).
253. **The cost of a kernel transaction with tiled images; OPEN (speed, not correctness).** Before every kernel that can
    evaluate a shader the device copies every allocation a kernel may write, the render buffer among them, to a second
    buffer on the GPU, and after it reads one word back. The copy grows with the film (passes times pixels), where the
    kernel's own work grows with the path count. A copy of the integrator state alone, with the render buffer's pixels
    of the queued paths saved and restored by a small entry, would bound it by the path count. Measured on the Linux reference machine, the second render of a process at 16 samples: `tiled-mip-planes`
    (96x64) 0.57 s against 0.31 s for the same scene with the image bound whole, `tiled-alpha-shadow` (64x48) 0.74 s
    against 0.44 s, `tiled-lamp-shader` (64x48) 0.49 s against 0.28 s. The tiled regions add about 18,000 to 20,000
    inlined bytes to an entry that evaluates an image node (`prepare_surface` 426,012 against 407,770 bytes,
    `shade_shadow_transparent` 422,657 against 402,759, `shade_background` 359,085 against 340,843, in those scenes).
260. **Quaternion and spherical-harmonics attributes: PORTED (new in Cycles v5.3.0; they were refused by name on the
    WebGPU device, item 186).** The two refusals, "WebGPU quaternion attributes not implemented" and "WebGPU spherical
    harmonics attributes not implemented", are removed. The two arrays `attributes_quaternion` and
    `attributes_spherical_harmonics_rest` (`kernel/data_arrays.h`) are scene tables (`CBC_ATTRIBUTE_KIND_TABLES`,
    `wavefront.h`); their descriptors follow the particle table, only in a scene whose arrays hold data
    (`scene_tables()`), so every other scene uploads the descriptors it uploaded before. Feature bits 103
    `ATTRIBUTE_QUATERNION` and 104 `ATTRIBUTE_SPHERICAL_HARMONICS` are set from the uploaded arrays at every
    `shader_features()` call; a scene without such an attribute builds the modules it built before.
    A quaternion is fetched as `attribute_data_fetch<Quaternion>` fetches it (`kernel/geom/attribute.h`): the element is
    the four floats w, x, y, z, read as the float4 that `make_float4` makes of it (`util/math_quaternion.h`), and
    interpolated by the generic code of each primitive, one component at a time and never normalized: over a triangle
    (`triangle_attribute`, vertex and corner domains), along a curve segment (`curve_attribute`, `mix` as
    `a + t * (b - a)`), one value per face, curve, point, mesh or object. The Attribute node converts it as the float4
    (`svm_node_attr_surface_eval`, `kernel/svm/attribute.h`): Color and Vector are w, x, y, Fac their average, Alpha
    z, with their derivatives. In a volume shader the Attribute node and the Principled Volume's named attributes read
    it as `volume_attribute_float4` does (`kernel/geom/volume.h`).
    A spherical-harmonics attribute that is found reads 0 with Alpha 1 and zero derivatives, ahead of every other case
    of the Attribute node, as pinned ("Spherical harmonics attribute can not be currently accessed"); in a volume
    shader it is (0, 0, 0, 1). The pinned kernels fetch its array only for Gaussian splats (`kernel/geom/gsplat.h`,
    item 186), so the device uploads the array and its descriptor and no shader here reads it.
    Covered by the attribute gate (`codebrix_cycles_attribute_gate`: quaternions on the vertex, face, corner and mesh
    domains and spherical harmonics on the vertex and mesh domains, each through every output and derivative form of
    the node against the CPU kernel, and all of them in one graph the pinned compiler compiled) and by the six scenes
    `attributes/*` (meshes, point clouds and curves), each perfect against the CPU film.
265. **A Sky Texture with a sun disc in a world that no background light samples: the surface module did not compile;
    RESOLVED.** FACT: the SVM census sets `BACKGROUND_SUN` for a scattering Sky Texture with a sun disc, and
    `surface_background_stage` (`device.h`) then builds the surface light entries from the module variant with
    `shade_surface_light_background`, whose sampler `bgl_sample` is a `LIGHT_BACKGROUND` region
    (`wavefront_background_light.wgsl`). A scene whose world has such a sky and NO background light (the sky is only
    reached by paths; a Sky Texture with every input at its default is one) has `BACKGROUND_SUN` without
    `LIGHT_BACKGROUND`, so the entry named a function that was compiled out: "no definition in scope for identifier:
    `bgl_sample`", where the CPU renders. Every committed sky scene had a background light. FACT (the pinned source):
    sun guiding is a strategy of the background light's sample; `LightManager` sets `sun_weight` only where it prepares
    a background light (`scene/light.cpp`), and every `BACKGROUND_SUN` region is in the background light's source. Now
    the device clears `BACKGROUND_SUN` when the scene has no `LIGHT_BACKGROUND` (`pipelines.cpp`): such a scene builds
    the modules of a scene without sun guiding, and every scene that compiled before keeps its text. Gate:
    `codebrix_cycles_environment_gate` case `sky-sun-forward-point`. Scenes `sky/sun-disc-unsampled` and
    `sky/sun-disc-unsampled-defaults`.
266. **A device keeps the curve features of an earlier scene: RESOLVED for the curve and point tables.** Found by the
    raytrace nodes gate. Cause (FACT): the device's copy of the curve records IS emptied when Cycles frees the curve
    table (`mem_free`); what stayed is the specialization: `enabled_features` only grows during a device's life
    (device.h), and `pipeline_current` keeps any pipeline whose features cover the scene's. A consumer reaches it with
    a scene edit: a host that renders a scene with curves, deletes the hair (`cbc_host_delete_node`) and renders again
    kept `CURVE_THICK`, `CURVE_SHADOW` and `LIGHT_SPHERE_INSIDE` (set by the curves' unaligned BVH nodes) and rendered
    with the larger modules and with `intersect_shadow_all` where a new host takes `intersect_shadow`; the film was
    right (practical, no strict difference against the CPU). Fix (pipelines.cpp `SF_SCENE_TABLE_EXACT`): the curve
    features (shapes, motion, shadow, raytrace, raycast, shadow catcher) go when the device has no curve table, the
    point features (points and their motion) when it has no point table, the MNEE walk stages when it has neither,
    and `LIGHT_SPHERE_INSIDE` is taken again from the BVH once there are no curves; `pipeline_current` rebuilds a
    pipeline that has any of these features the scene no longer has. While the tables are there the features grow as
    before, so a scene rendered alone builds the modules it built before (the pinned scene update passes through
    intermediate states: `ShaderManager::device_update` sets `transparent_shadows` from every shader, and
    `Integrator::device_update` then from the referenced ones). Gate: `codebrix_cycles_curve_render_gate OUTPUT curve-free` (run by `curve_gate.py`): the thick
    curves case, then the same scene without curves on that device, then on a new device; the scene's features and
    those of every pipeline the new device builds must be equal, and both films meet the practical criterion.
    Still growing on a device, outside this item: the SVM census (a shader that only the removed curves used, such as
    the default surface's Principled BSDF, stays in the modules), the features read from KernelData (measured: every
    module of a host scene with transparent curves and a tabulated Sobol pattern holds the `SAMPLING_PATTERN` regions,
    from the first one built, the curve transparency evaluation of scene preparation, on; not investigated), the
    tiled-image features, and the quaternion, spherical-harmonics and Gaussian splat features (taken per call, but a
    pipeline that covers the scene stays). The gate of item 236 keeps its device of its own: the census features of the
    earlier scenes on that device (the Raycast node's) stay, so its Bevel entry would not be a new device's.
267. **Motion blur switched on for a geometry that does not move: the device refused the scene; RESOLVED.** FACT (pinned
    `scene/object.cpp`, `device_update_object_transform`): "if (geom->get_use_motion_blur()) { state->have_motion = true; }",
    for a mesh, a curve or point geometry or a light whether or not it has motion steps, so KernelData `bvh.have_motion` is
    set in a scene where nothing moves. The device required the flag to equal "an object or a primitive moves"
    (`validate_geometry_motion`, "Native object motion flag/table mismatch"), where the CPU renders. FACT (pinned
    `bvh/bvh.h`, `bvh/traversal.h`, `geom/object.h`): `bvh.have_motion` selects the motion traversal, whose only
    differences are the motion primitive cases and `bvh_instance_motion_push`, which takes
    `object_fetch_transform_motion_test`; without `SD_OBJECT_MOTION` that is `object_fetch_transform`'s inverse transform,
    as `bvh_instance_push`. Now `bvh_motion()` (`closest.cpp`) is the flag when an object has `SD_OBJECT_MOTION` or a
    primitive type carries `PRIMITIVE_MOTION`, and false otherwise; the check and the four motion features read it
    (`pipelines.cpp`), so such a scene builds the modules of the same scene without motion blur. A moving object without the
    flag is still refused. Gate: `codebrix_cycles_closest_gate` mode `--motion-flag` (every mesh of the static scene with
    motion blur switched on, against the unmodified CPU kernels, which take the motion traversal), and the rejection cases
    closest 0 and shadow 1, which now give the moving object and clear the flag. Scene `light-motion/motion-blur-static`.
268. **Displacement method True or Both with nothing linked to the Displacement output: the surface module did not compile;
    RESOLVED.** FACT (pinned `scene/shader.cpp`): "if (shader->get_displacement_method() != DISPLACE_BUMP) { flag |=
    SD_HAS_DISPLACEMENT; }", with or without a link; `OutputNode::compile` adds `NODE_SET_DISPLACEMENT` only "if
    (displacement_in->link)", and `mesh_displace.cpp` displaces no vertex of such a shader ("if (!shader->has_displacement ||
    ...) continue;"). The census took every `SD_HAS_DISPLACEMENT` shader for a displacement program and switched
    `SHADER_EVAL_DISPLACE` on without `SVM_NODE_DISPLACEMENT`, so `shader_eval_displace` named `svm_displaced_P`, which is
    compiled out ("no definition in scope for identifier: `svm_displaced_P`"). Now the displacement features are taken only
    when a displacement program of the scene sets a displacement (`SF_NODE_DISPLACEMENT` in its census); such a scene builds
    the modules of the same scene with the Bump method. Scene `displacement/unlinked`.
269. **A Principled BSDF with a linked Thin Wall and subsurface: the subsurface walk's module did not compile; RESOLVED.**
    FACT: such a record sets both `SF_BSDF_THIN_SUBSURFACE` (the thin-walled lobe) and `SF_SUBSURFACE` (the BSSRDF), and the
    entries `intersect_subsurface` and `intersect_subsurface_disk` leave the SVM handlers out of their module
    (`subsurface.cpp`), the Principled region among them but not the thin-subsurface one, so `principled_thin_subsurface`
    named the Principled record's layout ("no definition in scope for identifier: `N_PrincipledBsdfData_diffuse_roughness`").
    The function is called from `svm_principled` only: its region is now inside the Principled region
    (`wavefront_svm_microfacet.wgsl`). Every module that compiled before keeps its text. Scene
    `subsurface/principled-thin-wall-linked`; its largest entry, `shade_surface`, inlines to 1,019,072 bytes (above the
    size guard) and measures 57,376 Intel instructions, within the envelope.
270. **A Set Normal node whose Direction input is not linked: refused by name.** FACT (pinned `scene/shader_nodes.cpp`,
    `SetNormalNode::compile`, and `svm/closure.h`, `svm_node_set_normal`): the record's direction offset is
    `compiler.input_link("Direction")`, `SVM_STACK_INVALID` for an input with no link (`scene/svm.cpp`), and the node reads
    `stack_load_float3(stack, node.direction_offset)` without a default: elements 255 to 257 of the 255-element stack, so
    Cycles' own kernels have no defined result there on any device. The device stopped with "invalid/uninitialized SVM
    stack" (error 8); the census now refuses it before any pipeline: "WebGPU Set Normal node with an unlinked Direction not
    implemented (Cycles reads its shader stack out of bounds there, so the scene has no defined result; link the Direction
    input)". Refusal test: (a), a Metal render reads the same out-of-bounds elements. The host refuses it too, on every
    backend and before any device sees the scene, as item 87 (`validate_unavailable` in `native/host/host_scene.inc`: a node
    the output of a used shader reaches); the device's own refusal stays as the second line.
    PERMANENT: on 2026-11-21 the maintainer made a final determination that this will be permanently refused, because
    all tested platforms produce an undefined result.
271. **The Radial Tiling node at the origin (an unlinked Vector input): the device differed from the CPU everywhere;
    RESOLVED.** FACT (pinned `scene/shader_nodes.cpp`): "SOCKET_IN_POINT(vector, "Vector", zero_float3())", with no default
    link, so an unlinked Vector is the origin, where `radial_tiling_shared.h` takes `atan2f(coord.y, coord.x)` of two zeros:
    +0 for x = +0 and pi for x = -0, with y's sign (the CPU's atan2f follows C99 Annex F). WGSL leaves atan2(0, 0)
    undefined and the driver's value went into every output. `rt_atan2_precise` (`wavefront_svm_nodes.wgsl`) now returns
    the Annex F value for two zeros. The text of the Radial Tiling region changes (the two committed Radial Tiling scenes).
272. **The Sheen BSDF node with the microfiber distribution: PORTED.** It reported error 16 ("unsupported SVM parameter"),
    where Metal and the CPU render it. FACT (pinned `svm/closure.h`, `CLOSURE_BSDF_SHEEN_ID`, and `closure/bsdf_sheen.h`):
    N is `safe_normalize_fallback` of the Normal input, the roughness `saturatef(param1)` clamped to [1e-3, 1] by
    `bsdf_sheen_setup`, T and B from `make_orthonormals_safe_tangent(N, wi)`, the LTC transform and albedo from the sheen
    table at dot(N, wi); an invalid LTC leaves a closure of type `CLOSURE_NONE_ID` with sample weight 0, otherwise weight and
    sample weight take the albedo. That is the Principled BSDF's sheen lobe, which the device had: `svm_sheen`
    (`wavefront_svm_microfacet.wgsl`) behind bit 114 `BSDF_SHEEN`, and the lobe's evaluation, sample, frame, LTC table and
    closure classification move from the Principled region to `SVM_BSDF_SHEEN_CLOSURE` (Principled or the node), the family
    helpers to `SVM_BSDF_FAMILY_HELPERS`. A scene without the node keeps its text. `bsdf_alloc_maybe_emission`'s local
    closure (an emissive shader with no closure left) only computes the albedo the node discards, so that case allocates
    nothing. Gate: `codebrix_cycles_bsdf3_svm_gate`, eight typed Sheen records (roughness -1 to 2, the normal on the stack or
    not). Scene `bsdf/sheen-microfiber`.
273. **Gaussian splats: PORTED (new in Cycles v5.3.0; they were refused by name, item 186).** A splat is a point of a
    point cloud rendered as splats (`PRIMITIVE_GSPLAT`, `PRIMITIVE_MOTION_GSPLAT`); the pinned kernel treats it as a
    point everywhere (`PRIMITIVE_ANY_POINT`) but in two places: the intersection test (`point_or_gsplat_intersect`,
    `kernel/geom/gsplat_intersect.h`) and the normal (`point_shader_setup`, `kernel/geom/point_intersect.h`). The device
    follows that shape. Feature bits 105 `GSPLATS` (from `KERNEL_FEATURE_GSPLATS`, bit 32 of the 64-bit kernel feature
    word, tested in C++) and 121 `GSPLATS_MOTION` (an object of `PRIMITIVE_MOTION_GSPLAT`), both taken from the scene
    at every `shader_features()` call. In a module with `GSPLATS` the layout's `PRIMITIVE_POINT` is
    `PRIMITIVE_ANY_POINT`, so every traversal and every shader-data, attribute, pass and shader lookup that treats a
    point treats a splat with the same text, and `GS_PRIMITIVE_POINT` / `GS_PRIMITIVE_GSPLAT` tell the two apart where
    the kernel does (`point_intersect` and `point_setup_hit`, `wavefront_point.wgsl` and
    `wavefront_point_shader_data.wgsl`). A scene without splats builds the modules it built before, byte for byte.
    The splat code is `wavefront_gsplat.wgsl`. `gsplat_intersect` is `gsplat_intersect_test`: the bounding sphere
    (`point_intersect_test<false>`, no back-face culling), then `S_inv * transposed(R)` from `1.0f / scale` and
    `quaternion_to_rotation` (the two quaternion functions of `util/math_float3x3.h` that are marked as adopted from
    Ceres Solver; the WGSL keeps that marker and names the notice file), the distance `-dot(o_g, d_g) / dot(d_g, d_g)`
    with the pinned NaN-rejecting interval test, the response `opacity * fast_expf(-1/2 * e)` and the stochastic test
    `hash_float3_to_float(x) > particle_opacity`. The hash takes the bits of the hit position, so one last-bit
    difference in it changes the outcome of the test: every sum, product and quotient is the oracle's operation in the
    oracle's order (the order word of `wavefront_point.wgsl`, `rounded_divide`, the correctly rounded square root, the
    x64 float3 dot with its masked fourth lane, the unfused `madd` of the SSE4.2 kernel, the zeros of the scale matrix
    multiplied in), and the device's splat decisions equal the CPU kernel's on identical rays. The static transform
    is never applied to a splat cloud (`scene/object.cpp`), so splats are always reached through an instance.
    `KernelObject.gsplat` holds the attribute offsets with a motion flag in the lowest bit; with `PRIMITIVE_MOTION` the
    scale and the opacity are `mix(a, b, t)` of the two steps and the rotation is `lerp(normalized(r1),
    normalized(r2), t)` (`kernel/geom/motion_gsplat.h`; the host exposes position motion only, the state gate covers
    attribute motion). `gsplat_normal` is the rotated axis of the smallest scale through `object_normal_transform`.
    The radiance (`gsplat_radiance`, `kernel/geom/gsplat.h`; `wavefront_attributes.wgsl`) is what the Attribute node
    reads on a splat for the standard attribute `radiance` when the cloud has no such attribute (Alpha is 1): band 0
    from `radiance:base`, bands 1 to 3 from `radiance:sh` when the object has them (the first shader read of
    `attributes_spherical_harmonics_rest`, item 260), in the direction `-wi` taken into object space, then
    `color_srgb_to_linear_v3(color + 0.5)` and `rec709_to_rgb`. Cycles' default splat shader (`default_gsplat`, an
    Attribute node into an Emission) is compiled into every scene and counts for the Attribute node's feature only
    when a cloud references it, as before. `KernelObject.mesh_volume` shares its storage with `KernelObject.gsplat`:
    the device's object validation no longer reads `num_prims` of a splat cloud.
    Covered by the point gate's nine splat rows (`codebrix_cycles_point_gate`: static, dense, object motion,
    deformation with three and five steps of every splat attribute, beside plain points, beside curves, transparent
    and transparent with motion; closest and shadow decisions, the transparent record and the ShaderData against the
    CPU kernel) and by the scenes `gsplat/*`: the clouds alone, with motion, beside meshes, a volume and plain points,
    and beside the light tree, light and shadow linking, the shadow catcher, bakes, the data, motion and denoising
    passes, a denoised render, the Ambient Occlusion and Raycast nodes and caustics. Sizes on Intel: the traversal
    entries with splats and motion are 15,490 to 32,245 instructions; the largest built entry measured is
    `prepare_surface_raytrace` of `gsplat/beside-raycast`, 1,094,832 inlined bytes (over the size guard, a warning)
    and 41,066 instructions.
274. **A splat decision follows the last bit of the ray: splats beside subsurface scattering differed in a few pixels;
    RESOLVED.** FACT: the stochastic test hashes the bits of the hit position (item 273), so a ray that differs from the
    CPU's in one last bit can take the other outcome at a splat, where every other primitive gives the same hit. The rays
    that leave the subsurface walk and the disk differed in that way, because their step lengths and the disk's angle used
    correctly rounded `logf`, `expf`, `sinf` and `cosf`, and the reference's C library (glibc) returns another last bit for
    0.73 percent of the inputs of `logf` in (0, 1], 0.06 percent of those of `expf` and 1.3 percent of those of `sinf` and
    `cosf` in [0, 2 pi]: in `subsurface_gate` 2,050 of 389,120 values had other bits (all within the practical criterion).
    `ss_host_log` and `ss_host_exp` (`wavefront_subsurface.wgsl`) now follow glibc's algorithm, which is that of the Arm
    Optimized Routines (`third_party/arm-math-import.json`, MIT), with its binary64 steps in two binary32 parts: against
    glibc on 100 million inputs `logf` differs for 10 and `expf` for 6, where the correctly rounded values differ for
    729,520 and 63,271. The disk's angle uses `native_phase_sincos`. In the gate 20 values are left, all denormal
    throughputs (at most 6.8e-39), and no strict difference. `gsplat/beside-subsurface-walk` and `-burley` (250 splats around
    the subsurface spheres, 96 x 72, 64 samples; AMD FirePro D500) failed in 73 and 139 pixels before (largest difference
    0.0149 and 0.0414) and pass now, the worst value at 0.013 of the practical limit; the same scene with diffuse spheres
    passed before and after. No slowdown was measured. The volume stages keep their correctly rounded functions (items 53
    and 182: a decision that hangs on a last bit there needs a lamp's surface inside a medium).
281. **Dispersion (item 187): the gates beyond the first, the scenes and the sizes.** FACT, measured on Linux x64
    (Intel UHD 770, Mesa 25.0.7). No device code changed for this item; the WGSL of item 187 is as it was.
    (a) Gates, all run by `native/tools/dispersion_gate.py` (`--kind` runs one program):
    `codebrix_cycles_dispersion_svm_gate` (the closure probe on `dispersion_fixture.h`, with `shader_setup_wavelength`
    before each evaluation on both sides): the closure records of the twenty graphs and of 129 typed Principled records
    hold the index of refraction of each path's wavelength, with the scale and the Abbe number over and beyond their
    ranges as constants and as stack slots, a NaN scale, a NaN Abbe number and both infinities (`saturatef`, `fmaxf` and
    `safe_divide` of svm/closure.h: none of those disperses, and an infinite scale is 1), the index of refraction at
    the d line below, at, near and above one, thin film, anisotropy, the other layers, a thin wall, the closure
    capacity, and records on shaders without `SD_REQUIRES_WAVELENGTH` (`bsdf_glass_ior` returns its input);
    `SR_BSDF_HAS_DISPERSION` is compared as part of the runtime flag. `codebrix_cycles_dispersion_bounce_gate` has six
    more surface cases: glossy filtering, the wavelength draw (`path_rng_1D`) under the Sobol-Burley, pure blue-noise
    and first-sample blue-noise patterns of the kernel data (the other branch of `disp_path_rand`), every path
    monochromatic already, and none. `codebrix_cycles_dispersion_bounce2_gate` runs the same cases on a second set of
    twenty graphs (`CBC_PRINCIPLED_FIXTURE` 3): the scale, the Abbe number, the IOR, the roughness, the transmission
    weight and alpha linked to a Checker Texture through Math nodes (two values per graph at run time, among them a
    scale of 0, a negative scale, a saturated one, a negative Abbe number and a `safe_divide` by zero), a linked scale
    that is 0 on every path, two dispersive Principled nodes mixed and added (one wavelength for both), and the
    dispersive glass beside transparent, holdout and emission closures. `codebrix_cycles_dispersion_mnee_gate`
    (`mnee_gate.cpp` with `CBC_MNEE_DISPERSION`): cases 0, 1 and 2 of the caustic fixture with dispersive Principled
    casters, in lockstep with the original CPU `integrator_intersect_mnee` and surface stage over whole paths, so the
    receivers are reached both by polychromatic paths and by paths that became monochromatic in the caster; walk
    outcomes and iteration counts are exact. The gate's own replay of the walk (`mnee_reference.cpp`
    `original_mnee_trace`) now makes the pinned `shader_setup_wavelength` call of `mnee_path_trace`; without it the
    replay refracted at an index of refraction of no wavelength and disagreed with the kernel it replays.
    `codebrix_cycles_dispersion_render_gate` (`render_gate.cpp`): the image gate, an independent CPU image and lockstep
    checks of every stage, with the two transmissive looks dispersive.
    (b) Scenes, each perfect against CPU films rendered twice: `bsdf/principled-dispersion-rough`,
    `bsdf/principled-dispersion-linked`, `bsdf/principled-dispersion-zero-link` (the linked scale is 0 on every path:
    the CPU film is bit for bit the film of the same scene with an unlinked scale of 0), `mnee/dispersion-caustic`,
    `mnee/dispersion-rough-caustic`, `volumes/dispersion-in-medium`, `shadow-catcher/catcher-dispersion` and
    `denoise/principled-dispersion-on` and `-off` (native/oracle/README.md, "Dispersion scenes").
    A scene whose shader evaluation is staged (item 202) renders dispersion too: `subsurface/aov-principled-bump` with
    half of its subsurface weight as a dispersive transmission is perfect (not committed).
    (c) Sizes (`intel_compile_envelope.py`; inlined bytes, backend instructions). Every built entry of the ten
    dispersive scenes that reaches the dispersion regions: `prepare_surface` 651,458 / 32,477 to 763,700 / 36,980;
    `mnee_eval` 893,195 / 39,154 and `mnee_contribute` 1,051,699 / 52,171 (both caustic scenes); `shade_shadow_transparent`
    724,567 / 23,054 (the volume scene). Gate modules: `prepare_surface` 962,777 / 49,953 (the bounce gate under another
    sampling pattern), `mnee_contribute` 1,128,690 / 56,161 (the caustic gate's rough multiscatter slab under a
    spherical lamp): the largest built entry, under the 60,000 envelope. OPEN, and older than dispersion:
    `mnee_contribute` and `mnee_eval` hold the casters' whole shader evaluation in one entry and are not staged. A
    caster with every Principled layer but subsurface (multiscatter, anisotropy, thin film, coat, sheen, emission,
    metallic) builds `mnee_contribute` at 56,017 instructions without dispersion and 59,724 with it; with subsurface,
    alpha and a diffuse roughness added it is 66,847 without dispersion and 70,554 with it, past the envelope either
    way, and the device only warns (the size guard). PERMANENT: on 2026-11-21 the
    maintainer made a final determination that these items will be permanently refused, because they would violate
    the cap of 60,000 instructions on the GPU: a shader evaluation that builds an entry over the compile envelope is
    not restructured to fit. Dispersion costs `mnee_contribute` about 3,700 instructions.
    (d) The multiscatter GGX energy compensation was 2 to 4 units in the last place away from the CPU in about 0.3 % of
    evaluations: RESOLVED (bit 123 `BSDF_MULTISCATTER_EXACT`). FACT, from replays of the closure gate's capture with one
    expression changed at a time and a binary32 evaluation of a listed path: the driver contracts the table
    interpolation of util/lookup_table.h (`return (1.0f - t) * data0 + t * data1;`) into one fused step (on that path the
    pinned form gives E = 0x3f76a832 and the CPU's energy scale 0x3f84d934, the roughness step fused E = 0x3f76a834 and
    the device's 0x3f84d932); the quotients of the darkening (`Fss * E_avg / (one_spectrum() - Fss * (1.0f - E_avg))`,
    `/ bsdf->energy_scale`: SSE divisions, correctly rounded) and of the table coordinates (`ior_to_z_index`,
    `alpha_to_roughness_index`, with their `sqrtf`) are not correctly rounded on the device, and `dot(wi, bsdf->N)` takes
    the dpps order. A scene with a multiscatter GGX closure of a Glass, Metallic or Principled BSDF in a shader it
    references (the SVM census of the referenced shaders, as for the Principled handlers: Cycles' default surface shader
    is a multiscatter Principled BSDF) now evaluates the table reads, `microfacet_ggx_preserve_energy` (a Glossy BSDF
    node's too) and `bsdf_microfacet_estimate_albedo`'s coordinates and `mix` in the pinned steps: an ordering barrier
    before each sum of products, `rounded_divide`, `rounded_sqrt` and `rounded_dot` (wavefront_svm_microfacet.wgsl, the
    SVM_BSDF_MULTISCATTER_EXACT regions); every other scene keeps its text. `codebrix_cycles_dispersion_svm_gate`: 76
    strict differences, 154 before, and none left in an energy scale; of its 21 listed evaluations in the compiled
    graphs 12 are now bit-exact, and the others are the sheen and coat layering, the coat-attenuated emission and one
    albedo estimate of a back-facing glass (OPEN, outside the energy compensation, as is the F82 tint term of the
    metallic layer, 60 of the 76). OPEN: the Glossy BSDF node alone does not set the bit. Its default distribution is
    multiscatter GGX and nearly every scene has one (with it, the module text of all 865 corpus scenes changes), so its
    energy compensation keeps the driver's rounding where no other multiscatter closure is referenced.
    OPEN, and not the energy compensation: the volume scene with the multiscatter distribution at roughness 0.05 (the
    scene of `volumes/dispersion-in-medium` with `multi_ggx`) has one path in 12,288 whose contribution differs by
    6.7e-4 (one value 1.5 times the practical tolerance; 331,776 samples of the same scene have no other); it is
    perfect with the GGX distribution, without the medium, smooth, at roughness 0.3 and without dispersion. FACT: with
    the energy compensation exact the failing value is bit for bit what it was (0.370749444 against the CPU's
    0.370563626) while 77 other values of the film change in their last bits. The committed scene uses the GGX distribution.
    Taken on 2026-12-22 with the maintainer's ruling of 2026-12-21. FACT (AMD Tahiti, RADV): the closure gate's strict lines went
    from 50 to 22, none of them new; the 40 scenes whose modules change pass, twice each, and none has a larger worst value.
    In the scenes whose count of strict values rises by a few (as in five scenes on the Intel GPU) the sum of the errors falls:
    values one or two units away cross the strict line while the whole film comes closer. The volume scene with `multi_ggx`
    is perfect there before and after (worst 0.002 of the bound), so its failing value belongs to the Intel driver. To be
    measured on the Intel reference device at its next full pass: the size of `mnee_contribute` (53,784 instructions for
    `mnee/dispersion-rough-caustic` when the change was made).
286. **Cryptomatte settings without a cryptomatte pass: Cycles writes the slots over the combined pass; not
    followed.** FACT (pinned `film/data_passes.h`): "if (kernel_data.film.cryptomatte_passes)" writes
    `film_write_cryptomatte_pass(buffer + kernel_data.film.pass_cryptomatte, kernel_data.film.cryptomatte_depth, ...)`, and
    `Film::device_update` (`scene/film.cpp`) sets `pass_cryptomatte` only for a `PASS_CRYPTOMATTE` pass in the film. With
    the film's Cryptomatte Passes set, a depth above 0 and no cryptomatte pass, the CPU writes ids and weights at an offset no
    pass owns: its combined film of such a scene differs from the same scene with Cryptomatte Passes none in 2,441 pixels
    (with depth 0 it is identical). The WebGPU device writes cryptomatte slots only with cryptomatte passes in the film, so
    its combined film is the scene's. No device change: the pinned result follows an offset the scene does not define.
    PERMANENT: on 2026-12-21 the maintainer determined that this will not be fixed, because Cycles itself has no defined
    result there: the device keeps the picture without the stray slots.
287. **The Principled Hair BSDF (Huang) with an index of refraction below 1: the pinned kernels read an uninitialized value;
    not followed.** FACT (pinned `closure/bsdf_util.h`, `fresnel_dielectric_polarized`): on total
    internal reflection `*r_cos_theta_t` is not written, and `bsdf_hair_huang_eval_residual` and the sample
    (`closure/bsdf_principled_hair_huang.h`) pass their uninitialized `cos_theta_t1` to `refract_angle` and go on to the
    visibility tests and the random numbers of the next lobes. With eta above 1 total internal reflection cannot occur at
    the first interface (cos_hi1 > 0); below 1 it does, and the CPU's result depends on that uninitialized value: the
    state gate with eta 0.93 differs in the random number position of 2,856 to 2,930 evaluations per curve shape, the
    image by up to 0.15. With eta from 1 to 2.1 the same scene is perfect.
    PERMANENT: on 2026-12-21 the maintainer determined that this will not be fixed, because Cycles itself has no defined
    result there (the value it reads was never set). The scene renders; only such a hair differs.
288. **A transparent shadow hit limit above 4095: RESOLVED up to 65534; above it refused by name.** FACT (pinned
    source): the limit is a plain int socket (`scene/integrator.cpp` `transparent_max_bounce`, copied unclamped into the
    kernel data). `intersect_shadow.h` `integrate_shadow_max_transparent_hits` returns `max(transparent_max_bounce -
    transparent_bounce, 0)` with the shadow path's 16-bit `transparent_bounce` (`shadow_state_template.h`);
    `bvh/intersect_filter.h` (`BVHShadowAllPayload`) holds that limit and the traversal's hit counts in `uint16_t` (`uint` on
    HIP RT only) and blocks the ray when `num_transparent_hits > max_transparent_hits`; `integrate_intersect_shadow_transparent`
    writes the whole recorded count to the 16-bit `packed_num_hits`, and on the CPU `shade_shadow.h` reads all 16 bits
    (`shadow_num_hits_get`; the 12-bit count of `__KERNEL_GPU__` leaves room for the cache-miss resume state of the GPU
    kernels, which the device does not port). The device refused a limit above 4095, and its shade entries
    (`prepare_shadow_shader_data`, `shade_shadow_transparent`) failed on a count above 4095. Bit 115 `SHADOW_WIDE_LIMIT`
    (transparent shadows with a limit above 4095, from the kernel data in every specialization mode, not in `SF_ALL`) takes
    every 16-bit count in those entries, and the intersect entries fail on a count past 65535 (there Cycles' own 16-bit count
    has wrapped, and its kernels with 1024 and with 4 recorded hits part ways). Every other scene keeps its module text. From
    65535 on, `num_transparent_hits` would have to reach 65536 to pass the limit and wraps instead (and on HIP RT it does
    not): no defined result, refused as "WebGPU transparent shadows with a transparent max bounce above 65534 or below
    -2147418113: Cycles' transparent shadow hit counters overflow" (`shadow.cpp`; RENDER-TIME REJECTIONS in AGENT-README.txt).
    Cycles' Metal device takes those values, with the same 16-bit counters as the CPU. Gates: `transparent_shadow_gate`
    variants 12 to 15 against the original CPU shadow kernels (limits 4100 and 65534 with each path's `transparent_bounce`
    just below them, so the counter passes 4095 and reaches 65534; hit counts from 4096 to 65535 in `packed_num_hits` before
    the shade stage; a limit of -3, item 289); `shadow_gate` refuses 65535 and -2147418114. Scene:
    `curves-b/shadow-limit-wide` (a limit of 5000 through curves and a transparent sphere).
    PERMANENT: on 2026-12-21 the maintainer determined that this will not be fixed, because Cycles itself has no defined
    result there: its own counters overflow at those limits.
289. **A negative transparent shadow hit limit: RESOLVED; below -2147418113 refused by name.** FACT (pinned source): every
    kernel read of the limit compares a count of at least 1 against it (`path_state.h` `path_state_next`, `shade_light.h`,
    `intersect_dedicated_light.h`) or takes `max(transparent_max_bounce - transparent_bounce, 0)` (`intersect_shadow.h`), so a
    negative limit reads as 0 everywhere. The WGSL compares unsigned (`surf_next` in `wavefront_surface.wgsl`,
    `wavefront_light_eval.wgsl`, `wavefront_shadow_link_intersect.wgsl` and the shadow entries), so the device's copy of the
    kernel data holds 0 for a negative limit (`WebGPUDevice::const_copy_to`); its own copy keeps the value for the checks.
    Without transparent shadows a negative limit was not refused and the main path compared it unsigned (it never ended a
    path on it); the same copy corrects that. Below INT_MIN + 65535 the subtraction overflows an int for a 16-bit
    `transparent_bounce` (undefined in C++): refused with item 288's words. Scene: `curves-b/shadow-limit-negative`.
291. **The Raycast and Bevel nodes' traversal did not test `intersection_ray_valid` outside a zero-area bake; RESOLVED.**
    FACT (pinned source): `scene_intersect` and `scene_intersect_local` (`bvh/bvh.h`) return no hit when
    `!intersection_ray_valid(ray)` (`bvh/util.h`: a non-finite origin or direction x, a direction of squared length 0,
    `tmin >= FLT_MAX`); `raytrace_traverse` (`wavefront_ao.wgsl`) tested it only inside `BAKE_ZERO_AREA` (item 245). A
    Raycast node whose Direction is a zero vector or holds a NaN from another node is such a ray in any scene. The test now
    applies to every scene with these nodes. FACT (AMD GPU, RADV): the scene `surface-nodes/raycast-invalid-ray` has 466
    values outside the practical bound without the test and none with it.
293. **A volume scatter closure whose weight has a negative component: the device differed from the CPU; RESOLVED.** FACT
    (pinned `kernel/closure/alloc.h` `closure_sample_weight`, called by `bsdf_alloc`): "/* No negative weights allowed. */
    weight = max(weight, zero_float3());", and the closure keeps the clamped weight, while `svm_node_volume_coefficients`
    (`svm/closure.h`) hands `weight * (scatter_coeffs + absorption_coeffs)` to `volume_extinction_setup` unclamped (and
    `svm_node_closure_volume` its signed `weight`). The device's volume allocations (`svm_volume`, `vp_allocate` and
    `svm_principled_volume`, `wavefront_svm_closures.wgsl`) kept the signed weight: a Volume Coefficients node whose Scatter
    Coefficients come from object coordinates differed in about half of its values, and a negative constant coefficient
    with a positive extinction was reported as invalid data. Bit 118 `VOLUME_WEIGHT_CLAMP` (the SVM census: a Scatter Volume with a scatter phase, a
    Volume Coefficients or a Principled Volume node whose weight is loaded from the stack, set to a constant with a
    negative component, or multiplied by a Principled Volume colour attribute) clamps the closure weight there; other
    scenes keep their text. Gate: `codebrix_cycles_volume_gate` cases 98 (Volume Coefficients) and 99 (Scatter Volume),
    the heterogeneous box with a signed weight from object coordinates. Scene `volumes/volume-coefficients-signed`.
294. **The Math node's Multiply Add: the device's sum could be contracted with the product; RESOLVED.** FACT (pinned
    `svm/math_util.h` `svm_math`): "case NODE_MATH_MULTIPLY_ADD: return a * b + c;", two roundings in the CPU kernels,
    which are built with `-ffp-contract=off` (`native/tools/build_cycles.py`). The translated case `((v_a * v_b) + v_c)`
    left the driver free to fuse it; a White Noise Texture whose W came from such a node (its hash of W's bits) differed
    in 857 of 12,288 values of a 64 by 64 scene, while the same W from a Multiply node and an Add node was exact. Bit 119
    `SVM_MATH_MULTIPLY_ADD` (a reachable Math node with that operation) takes `rounded_add(v_a * v_b, v_c)` in the
    translated `svm_math` (`build_cycles.py`, an anchored replacement); other scenes keep the translated text. Gate:
    `codebrix_cycles_nodes_svm_gate`, graph 20 (1D White Noise) now takes W from a Multiply Add. Scene
    `surface-nodes/white-noise-multiply-add`.
298. **`emitter_sample`'s probe lost the inside-sphere region (item 209): RESOLVED in the gate.** FACT: once
    `WebGPUDevice::shader_features` takes `LIGHT_SPHERE_INSIDE` again from the BVH in a scene without curves (it clears the
    bit before `sphere_light_reaches_geometry`; item 266's rebuild of the curve features), the bit that the gate set in the
    device's features was cleared when the probe module was specialized: the module took the driver's `sin` and `cos` for
    the uniform sphere sample, and the highlight check failed at sample 189 (light 0, a state inside the ball, with
    transmission) exactly as item 209 recorded it with the region left out (429.106781 against 431.748108). The device and
    its WGSL did not change, and a render selects the region from the BVH as before. The gate now adds the region to the
    probe module's features alone (`specialize_wgsl` with `shader_features()` and `LIGHT_SPHERE_INSIDE`, as
    `environment_gate.cpp` adds its regions): the probe compiles what a render whose sphere light reaches the geometry
    compiles, the check and its criteria are unchanged, and `CODEBRIX_EMITTER_GATE_SPHERE_INSIDE=0` still leaves the region
    out and fails at sample 189.
299. **A float that is not finite, or outside the range of an int, converted to an int: refused at render time.** FACT (pinned
    `util/math_base.h`, `float_to_int`): the conversion is a C cast, which has no defined result for such a value (x86 gives
    INT_MIN, ARM64 another value). Reached by linking a float output that becomes a NaN, infinite or huge into an int socket.
    The device (`svm_int`, `wavefront_svm.wgsl`) stops the render with error bit 16, whose message now says so.
    PERMANENT: on 2026-12-21 the maintainer determined that this will not be fixed, because Cycles itself has no defined
    result there.
300. **Two internal limits of the device that no known scene reaches.** (a) A kernel that asks for image tiles is restarted
    after they are loaded, at most 256 times ("a kernel kept requesting tiles after 256 loads", `native/cycles/image.cpp`): a
    guard against an endless loop, since every restart has loaded every tile asked for. (b) One evaluation of a shader graph
    runs at most 65,536 SVM instructions (error bit 32, "SVM instruction limit"); Cycles has no such limit. INFERENCE for both:
    no practical scene comes near them. Documented as internal limits on the maintainer's word of 2026-12-21.
301. **A homogeneous volume without lights took the driver's `exp` and `log`; RESOLVED.** FACT: the branch of `shade_volume`
    without `VOLUME_LIGHT` computed the transmittance, the sampled scatter distance, the scatter probability and the volume
    emission from the driver's functions; the branch with lights already used the correctly rounded ones. `1 - exp(-x)` over
    a thin medium turns a last-bit difference of `exp` into a large part of the value, and WGSL lets drivers differ there.
    FACT (AMD Tahiti, RADV): `linux-gates/world-volume` had one value per film at 1.24 times the practical bound; with
    `vl_expf`, `vl_expf3`, `vl_logf` and rounded quotients in these places the worst is 0.03 of it. The same scene with a
    medium 4 to 256 times thinner went from at most 0.11 to at most 0.003 of the bound. The exponentials that only scale a
    throughput (`vl_exponential_pdf`, `exp(-sigma*dt)`) stay the driver's. `VP_MATH` includes `VOLUME_SHADOW`, whose
    modules now reach these functions.
302. **The choice between overlapping scatter closures divided with the driver's `/`; RESOLVED.** FACT: the phase pick
    (`volume_shader_phase_pick`: a quotient for the threshold, one to rescale the random number that then samples the
    phase function) was correctly rounded only with `VOLUME_HETEROGENEOUS`. In a homogeneous medium inside a homogeneous
    world volume a last bit of the rescaled number turned the scattered ray, two more bounces amplified it, and the volume
    guiding buffers spread it to the neighbouring pixels. FACT (AMD Tahiti, RADV): `volumes/world-volume-point`,
    `volumes/tree-world` and `volumes/catcher-world` had 3 pixels outside the practical bound, the worst at 37.9 times it;
    with `rounded_divide` in every copy of the pick (`shade_volume`, `shade_volume_phase`, `shade_volume_light`) the first
    two have a worst value of 0.001 of it. The Intel driver divides exactly enough there, so its films did not show it.
303. **On AMD's first GCN cards a render sometimes fails while anything else uses the same card; MITIGATED, cause not
    known.** FACT (measured 2026-12-21 on a FirePro D500, Tahiti, Mesa RADV 25.0.7, Linux 6.12): "scheduler kernel reported
    invalid data" (mask 1), and once a film with a wrong block and no error. Alone on the card none of 876 corpus renders
    failed; six renders at a time failed 12 of 217; one render beside another program that kept the card's memory busy
    failed 1 of 141. The kernel log shows nothing. Ruled out by measurement: a loaded CPU (0 of 30), a full window of
    CPU-visible video memory (12 of 217 failed with at most 105 of 256 MB of it in use) and uploads through it (the runtime
    changed to keep them in system memory: 7 of 210 with the change, 14 of 215 without). Read again without a finding: the
    device's uploads, submissions and read-backs. INFERENCE: the driver, the kernel or the hardware mixes up work of several
    programs. Since then the host lets one Cycles render use such a card at a time (`cbc_host_gpu_lock`,
    `native/src/gpu_lock.h`; ABI.md, "One render on a GPU at a time"). What stays: other programs on the card, a desktop
    among them, can still cause it, so render on a card that drives no display. A repeat of the render after such an error
    is no substitute, because of the film that was wrong without one. Newer cards have not shown it. FACT (2026-12-22, same
    card): with the lock, six renders at a time for seven minutes: 0 of 97 failed; at the rate without it about 5 would have.
304. **The sample weight of a volume scatter closure could be contracted with the products that make its weight; RESOLVED.**
    FACT (AMD Tahiti, RADV): `volume_gate` case 13 (two overlapping Henyey-Greenstein closures, g = -0.001 and -0.999) gave one
    scattered ray 1.4e-4 off, 1.6 times the practical bound; the other cases passed. The sum of the weight's channels
    (`closure_sample_weight`) directly followed `weight *= density`, WGSL lets a driver contract such a product and sum, and
    a last bit of the sample weight moves the rescaled random number that the near-delta lobe then magnifies. With the sum
    taken over `max(weight, 0)` (`svm_volume`, `vp_allocate`; the weight is not negative there, `VOLUME_WEIGHT_CLAMP` covers the
    others and always had the maximum) all 123 cases pass, the worst at 0.24 of the bound. Correctly rounded additions gave
    the same result and were not kept, because they make the entry larger.

Resolved, or closed under the device reference policy:
- [34 and 18 of this list] **AO, Bevel and Raycast `only_local` from a transform-applied object beside instances: RESOLVED.**
  Bit 247 `LOCAL_INSTANCE_SKIP`: the local traversals (`ao_trace` and `raytrace_traverse`, `wavefront_ao.wgsl`) pass an
  instance leaf over (pop it, as the pinned loop pops it) instead of reporting error 16: another object is never a local
  hit, MetalRT and Embree give the same answer (every geometry its own BVH, or filtered by object). The bit is set when a
  shader of a transform-applied object's top-level primitives traces locally (a Bevel node, an AO or Raycast node with
  only_local; `SvmCensus::local_traversal`) and the top-level BVH holds an instance leaf; other scenes keep the old text.
  **Judged against the same scene without the instances** (the one named exception to the BVH2 oracle): the scenes
  `surface-nodes/local-beside-instances-{ao,bevel,raycast}` carry `oracleReference` (native/oracle/README.md, "Scene
  files"), their instances are visible to volume scatter rays only (no volume in the scene), so the two scenes differ only
  in what the local traversals pass over; the CPU films come from the `-reference` scenes. All three are perfect; before
  the change the device failed them (mask 16, or 24 with the stack check).
- [39 of this list] **Stereo cameras, the panoramic Window coordinate and the motion pass with any camera: RESOLVED.**
  Bit 248 `CAMERA_STEREO` (a non-zero interocular offset; with `CAMERA_PROJECTIONS`): `projection.h`
  `spherical_stereo_transform` (pole merge with `safe_asinf` and `cosf`, the convergence distance, FLT_MAX parallel) in
  `camera_sample_perspective` (world space, differentials from scratch) and `camera_sample_to_ray` (camera space, dP from
  the transformed origins), every step correctly rounded in the pinned order; the four (P, D) pairs of a sample, every
  normalization and the camera transform go through one inlined body, which keeps `init_camera` at 924,665 bytes (the
  projection gate's largest is 788,534). Gate `codebrix_cycles_camera_gate --stereo` (24 cases: perspective and
  panoramic, left and right eyes, pole merge, depth of field, an orthographic camera that ignores the eye; 22,972
  paths, 65 retries): every ray component bit-identical to the pinned CPU camera kernel (0 differing bits); the stereo
  rejection case now checks non-finite stereo parameters. Bit 249 `CAMERA_PANORAMA_INVERSE`: `direction_to_panorama`
  for every panorama type (one arctangent loop, one arccosine, the lens polynomial's Newton iteration) for
  `camera_world_to_ndc` (the Window output) and `camera_motion_vector` and its direction form (the motion pass, the
  denoising motion features, the background; for a panoramic camera the backward and specular motion features share one
  call site, which keeps `shade_surface_passes` at 755,338 bytes); the orthographic camera's motion pass is the
  perspective camera's arithmetic. Scenes `cameras/stereo-*` (4), `cameras/window-*` (7), `passes/motion-*` (8) and
  `passes/denoising-motion-{orthographic,equirectangular}`: perfect.
  [At Cycles v5.3.0: the background writes no Motion pass any more, and the direction form serves the background's
  denoising backward motion only, with its own orthographic branch; see "Re-pin to Cycles v5.3.0", "Film".]
- [6 of this list] **The Geometry node's Tangent output and motion-triangle smooth-normal derivatives: RESOLVED.** Bit 251
  `SVM_GEOMETRY_TANGENT` (census: a Geometry record with `NODE_GEOM_T`): `primitive_tangent`, the radial tangent of the
  generated coordinates through `object_normal_transform`, plain and with derivatives inside bump (as the Tangent node's
  arithmetic); points keep reporting 16 [at Cycles v5.3.0 a point has a tangent frame and the output on a point is
  `normalize(dPdu)`; see "Re-pin to Cycles v5.3.0", "Surface integrator"]. The value follows the pinned float3 order exactly (`transform_direction_transposed`'s
  dots, `normalize`, the SSE cross): with the host's generated coordinates (object-space positions here), a box's side
  faces give t parallel to N, exactly zero on the CPU (normalize's 0/0), and only the exact order reproduces that under a
  rotated instance. The Tangent node's radial tangent, which uses driver arithmetic and reports a degenerate frame as 16,
  fails on such a scene (found; not changed). Bit 252 `SVM_MOTION_NORMAL_DERIVATIVE` (a derivative texture coordinate and a
  motion-triangle object): `motion_triangle_smooth_normal` with the du/dv offsets (the two steps' normals mixed by t, as
  the shader data computes them). Scenes `surface-nodes/geometry-tangent`, `geometry-tangent-bump`,
  `light-motion/deforming-smooth-normal-bump`.
- [70 of this list] **The WebGPU device bakes: RESOLVED.** `DEVICE_KERNEL_INTEGRATOR_INIT_FROM_BAKE` is ported (`native/cycles/bake.cpp`,
  `native/shaders/wavefront_bake.wgsl`, its own `bake` module, so no other module changes): pinned `init_from_bake.h` with the vertex nudge,
  the jitter and its retries (`hash_float2_to_float2`), the convention change, `triangle_point_normal`, smooth normals, the object
  transforms, environment baking, the position and normal fast paths, the view direction towards the camera, the differentials, the sorted
  surface, raytrace and MNEE queues and the shadow catcher split; the three bake passes are read where the kernel reads them
  (`PASS_BAKE_PRIMITIVE` with the triangle as an int's bits, `PASS_BAKE_DIFFERENTIAL`, `PASS_BAKE_SEED` when present). They exist only while
  baking (`Film::update_passes`), so a render's film layout is unchanged. State gate `codebrix_cycles_bake_state_gate` against the pinned CPU
  kernel: every integer, seed, sort key, queue counter and film float exact, the ray and barycentrics bit-identical (13 cases; the
  last has a Ray Portal BSDF on the baked object, whose `path.portal_bounce` the bake init clears in a `RAY_PORTAL` region as the
  camera does; only path guiding stays refused there, "WebGPU bake optional path features not implemented"). `bake_gate.py`
  bakes every type on both devices from one scene (`webgpu_matches_cpu_every_type`) and runs its known-result cases on the WebGPU device
  (`--backend webgpu`); `scenes/bake/` are the oracle scenes. `cbc_host_bake` no longer refuses the device. Adaptive sampling and denoising
  run as in a render; the pinned session gives a bake no adaptive-sampling overscan (`session/tile.cpp`, "Not adaptive sampling overscan yet
  for baking"), on every device.
- [54 of this list] **Volume phase sampling's normalize on scalar ARM64 (`volumes/scatter-mesh-light`): RESOLVED.** In the
  product default (`wgslArithmetic` `arm64-scalar`), one pixel of this scene, (13,6), was 17.2x the practical tolerance from
  the Linux ARM64 CPU oracle (3 practical failures; the reference was an ARM64 film rendered under `qemu-aarch64`, because the
  committed ARM64 oracle has no film for this scene). It failed on the Samsung SM-X700. Linux with the `arm64-scalar` test
  hook gave the same value at that pixel. In x64 arithmetic the scene was perfect against the x64 CPU.
  The phase sampling normalizes twice: in `phase_sample_direction`'s `make_orthonormals`, and the scattered ray's
  `normalize(phase_wo)`. Both used the SSE form on every host: each component divided by the length. The pinned scalar
  `normalize(float3)` is `a / len(a)`, and the scalar `float3 / float` multiplies by the reciprocal.
  Both normalizes now go through `surface_native_normalize`, the adapter selected by `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`.
  This covers `vp_phase_sample`, `volume_phase`, `vl_phase_sample`, `vl_phase_sample_lobe` and both phase scatters. SSE hosts
  compute the same quotients as before.
  The random walk of subsurface scattering samples `vl_phase_sample`, so the six subsurface scenes use the change too. The
  Linux x64 dumps of the corpus show these lines in the compiled modules of exactly 60 scenes: 54 with volumes and the 6
  subsurface scenes.
  In shared WGSL: every device compiles it.
  - **Done.**
    - On the tablet, the scene on the changed tree is perfect: strict differences 76 before the change, 11 after.
    - On Linux in `arm64-scalar`, 59 of the 60 scenes are perfect against the ARM64 films. The exception is
      `linux-gates/world-volume`: 87 practical, as before the change. That is the test hook's known difference, and the
      tablet renders that scene perfectly.
    - On Linux in x64, 60 of 60 are perfect against the x64 CPU. Their compiled modules differ from the unchanged tree's
      only in the renamed call. Where their films differ from the unchanged tree's, a repeat run differs just as much.
    - Either normalize alone clears the failing pixel.
    - On Linux, `volume_boundary_gate`, `shadow_linking_gate` (with replays) and `subsurface_gate` pass, and so does the size
      guard. `volume_gate` failed once with item 52's signature (case 35, a NaN in `shadow_path.throughput`) and passed on
      its rerun.
    - The Android ARM64 and x64 builds compile.
    - On the tablet, the other 59 of the 60 scenes are perfect (0 practical, worst 0.267x, `volumes/phase-fournier-forand`),
      against the ARM64 films; the scenes the Mac has not rendered, and the 2 with stale films, against ARM64 films
      rendered under `qemu-aarch64`, which are not committed.
    - On the HP, the 60 scenes are perfect against the Linux x64 CPU films (0 practical, worst 0.293x,
      `volumes/ray-marching-heterogeneous-point`).
- [49 of this list] **A volume scene and then a scene without volumes on one device: RESOLVED.** The device's specialization only grows (`enabled_features`), so the volume regions stayed in the next scene's modules, and `vl_copy_volume_stack` wrote `0 + shadow*4` with no stack allocated, into the error word, the stack header and the SVM stack region at the bottom of the heap. `volume_enabled()` now guards `vl_copy_volume_stack`, the shadow stage's medium test and `sc_background_continue`. Reproduced by `shadow_catcher_gate` cases 11 and 12 after case 10 (mask 1, then mask 0x80000000; alone they passed); the gate now runs case 10 before cases 7-9, so transparent shadows run on those modules too, and all 23 cases pass. Non-volume modules are unchanged. Superset mode was not run for this. Separately, the split module was never re-specialized on a device (`shadow_catcher_pipelines` tested only that it existed); also fixed.
- [50 of this list] **`volumes/scatter-world` and `volumes/world-volume-point` had no box medium: RESOLVED.** `author_volumes.py scene()` reused the name `graph` for the world's graph, so the medium shader was written with `"nodes": "nodes", "connect": "connect"` and `scatter-world` built no volume kernel. The world's graph is now `world_graph`. Both scene documents changed, and their CPU films with them.
- [43 of this list] **A Principled superset group's `shade_surface` above the compile envelope: RESOLVED.** Superset
  group 0 of the Principled render gate compiled `shade_surface` to 61,059 Intel instructions (997,567 inlined bytes,
  16.3 bytes per instruction, denser than the 16.9 the size guard's comment stated at that time). The two `surf_bump` copies are
  38,914 of those bytes; `surf_sample` held three copies of the disk sample `ggx_disk_sample` (150,336 bytes), in the
  GGX, sheen and diffuse branches, although one sampled closure uses one, on the same `rand.xy`. `surf_sample` now
  computes the disk once and hands it to every sampler (the form the BSDF families already had). The arithmetic is
  unchanged, so no feature bit or module variant is needed. Group 0 `shade_surface`: 54,325 instructions, 897,335
  bytes. Every entry of every group of the glass, Principled and node render superset checks, each group dumped on its
  own, is within the envelope (worst 55,850, `shade_surface_light`, unchanged), every group's films bit-identical to
  the specialized run. The worst committed scene entry, `shade_surface` of `subsurface/principled-marble`, goes from
  58,730 to 51,996 instructions (1,031,634 to 931,610 bytes). In shared WGSL: every device compiles it.
- [15 and 48 of this list] **Motion arithmetic last bits and the moving and deforming emissive quad: RESOLVED.** A next-event ray ends on its sampled triangle, so near a quad's diagonal it also meets the other triangle at its very end, with one edge function of `ray_triangle_intersect` at zero. Which side wins follows the last bit of the object-space ray, so of the motion transform. The ray of item 48 gave U = 0 on the CPU (a hit, blocked) and 1.19e-6 on the device (outside the fold): tmax and t agree, the ray's object-space P is 2 ULP off. Three things were different from the pinned kernel, and all three are now what it computes:
  - `motion_normalize4` divided each lane on SSE hosts. `float4 / float` has no SIMD form in `math_float4.h`: it multiplies by the reciprocal on every host. (`float3 / float` does differ per host, which is where the old rule came from.)
  - The host-exact transforms (the `MNEE_MOTION` regions) ran only with caustics or colour passes. They now run in every scene with object, deformation or camera motion (`FILM_MOTION_EXACT`), for every WGSL RID.
  - `quat_interpolate`'s `sinf` and `cosf` were correctly rounded. glibc 2.41's are not: it evaluates one polynomial pair in binary64 and rounds once, which misrounds about 1% of sinf and 0.02% of cosf arguments. `motion_exact_sincos` now evaluates the same polynomials on the same reduction in double-float and rounds once.
  With those, the moving objects' transforms and inverses of the gate scene are bit-equal to the CPU kernels' (case 12 of `shadow_linking_gate`, 4,096 times per object, 196,608 words, 0 different; the Linux driver requires 0). Over 16 million arguments the new sine and cosine differ from glibc's on 3 (sin 2, cos 1), each within a few 1e-9 ULP of a rounding tie of the binary64 value, where double-float cannot decide. With camera motion the rays are now exact (strict differences 1,616 -> 0). `motion_acos` remains for one node (`wavefront_svm_nodes.wgsl`); the default lines of the regions now compile only into modules of scenes without motion, which never reach them. Motion films change in their last bits: the 41 existing motion scenes stay perfect, and against the previous films of the 39 that have one the largest change of a component is 3.9e-6. Gate: `shadow_linking_gate` case 12 (one emitter both moving and deforming). Oracle: `light-motion/moving-deforming-emitter`, whose only light is that emitter (18 practical failures, largest 8.55e-3, with the previous arithmetic; perfect now, strict 45, largest 1.43e-6).
- **Plain triangles on a deforming mesh without valid motion steps: the check was missing with `FILM_MOTION_DEFORM`.** The motion pass without motion blur keeps a deforming mesh as plain triangles, so that region relaxed the type-against-flag check in `native_triangle_vertices`, and with it `shader_data_gate`'s invalid case 4 (the vertex-motion flag with one geometry step on a plain triangle) went unreported on every Linux run; this also stopped `transparent_shadow_gate.py` at that step. The region now requires at least two steps on a flagged object, as the host's `validate_geometry_motion` does (12 of 12 rejections in all four modes of the gate). Valid scenes do not reach the new check.
- [42 of this list] **The bench HDRI scene's `prepare_surface` above the size guard: RESOLVED.** With a world
  Environment Texture, `prepare_surface` carried the environment projections (the equirectangular arctangent and
  arccosine adapters) although it evaluates only the hit triangles' shaders: 1,113,668 inlined bytes on the device's
  own build of `bench_01-hdri`, above the size guard's threshold of that time, 1,110,000 bytes (53,555 Intel instructions). `prepare_surface` now
  leaves out the SVM node regions no triangle shader reaches (`surface_unused_svm_features`, scene specialization only,
  as `prepare_surface_raytrace` does for the raytrace queue) and is built on its own pipeline when there are any;
  scenes without such regions keep it in the shared surface build. `bench_01-hdri`'s `prepare_surface` is now
  1,026,252 bytes, every other surface entry unchanged, and its film is within the practical criterion of the CPU film
  (strict differences inside the run-to-run spread).
- [28 and 35 of this list] **The remaining driver-arithmetic sites: `surf_bump`, `c_acos`/`c_asin` and `trig_acos`
  near 0: RESOLVED (Linux x64).** `surf_bump` (`wavefront_surface.wgsl`) is pinned `bump_shadowing_term`: the three SSE
  dot products (`rounded_dot`), `tan2_d = 1/sqr(cos_d) - 1`, `alpha2 = saturate(0.125*tan2_d)` and
  `bsdf_G<GGX>(alpha2, cos_i) = 1/(1 + 0.5*(sqrt(1 + alpha2*max(1/sqr(cos_i) - 1, 0)) - 1))`, every quotient, sum and
  square root correctly rounded (it was the driver's `dot`, `/` and `sqrt` and the algebraically equal
  `2/(1 + sqrt(...))`). The arccosine and arcsine are one adapter, `trig_arc` (`wavefront_trig.wgsl`; `trig_acos` and
  the new `trig_asin` call it): one double-float series evaluation per call, `asin(|x|) = |x|*series(x^2)` up to
  |x| = 0.5 (`acos(x) = pi/2 - asin(x)` there, with the subtraction residual kept before the final rounding; below
  2^-12 `asinf(x)` returns the argument) and the previous half-angle form above 0.5 with the same operations as
  before, so `trig_acos` changes only for |x| <= 0.5, where the half-angle form was one ULP off near 0. Its ten
  correctly rounded sums outside the series run as steps of one loop through one `rounded_add` body (compiler
  pressure: 15,567 inlined bytes per call against 26,550 for the previous `trig_acos`). The translator's float series
  `c_asin`/`c_acos` (the Math node and the image sphere projection) now return `trig_asin`/`trig_acos`
  (`native/tools/build_cycles.py`), and the Math node's arcsine and arccosine share one `trig_arc` call that is
  compiled only when a reachable Math node uses one of them (bit 160 `SVM_MATH_ARC`, census of the node type, as the
  image projections of bits 149 and 150; otherwise the case reports error bit 2). GPU probe on Linux (Intel UHD,
  Mesa 25.0.7; 300,000 inputs in [-1, 1] against this host's glibc 2.41 asinf and acosf, which are correctly rounded):
  before, `trig_acos` 5 differences (all |x| < 0.05) and the series `c_asin`/`c_acos` 100,056 and 117,000; after, 0
  and 0, and 0 and 0 on 1,005,034 further inputs (every binary32 value within 100,000 steps of 0.5 and 1, within 50,000
  of 2^-12, subnormals and special values). Evidence: `native/work/e3/gpu/`. Compiler pressure on the gate dumps after
  the change: every entry of the distinct modules the 30 Linux gates dumped (Intel Mesa 25.0.7) stays below 60,000
  backend instructions (worst `mnee_solve` 55,505, 57,173 before; the shadow catcher's `shade_surface` at most 53,304,
  51,626 before: the 59,267 of item 35 predates the single `surf_sample` body, so no entry split was needed), and the
  raytrace-node `prepare_surface_raytrace` is 1,100,976 inlined bytes (1,113,806 before, over the size guard). The
  node-world gate's `shade_background` entries were above the size guard before and still are (1,335,455 to 1,465,410
  bytes, at most 45,436 instructions).
- **Volume closure merge on the Adreno 730.** Creating `shade_volume`, `shade_volume_heterogeneous` and
  `shade_volume_ray_marching` for a volume shader with the noise texture failed in the driver (`AdrenoVK-0: Failed to
  link shaders`, then `Parent device is lost`, at about 195-250 MB process peak, with no GPU fault): every
  `volumes/heterogeneous-*` and `volumes/ray-marching-{heterogeneous-*,max-steps}` scene. Compile-only probes on the
  tablet: `shade_volume` links without the noise handler, without the `NODE_CLOSURE_BSDF` handler or without the closure
  merge of overlapping volumes, and still fails without Perlin, the fractal loop, the equiangular sampling, or with
  workgroup size 1 or the x64 arithmetic; removing the merge is what links the other two entries. The merge held whole `SvmClosure` records (112 bytes) as function-scope
  values. It now works on the closures' storage (`volume_closure_add`, `volume_closure_copy`, `vp_equal` on addresses;
  the same comparisons and additions in the same order), and all three entries link (cold about 29, 64 and 65 s; the
  tablet's 60 s budget warns, nothing else). The cause inside the driver is inferred, the class of "Samsung reference
  fixes" item 8 (per-invocation memory), not observed. The margin is not known for larger volume shaders. Pinned
  `svm_node_closure_bsdf` skips the node for non-surface shader types, while the WGSL volume evaluation keeps the
  surface handler; without that handler in the volume module the same entries compile in about 5, 19 and 7 s.
- **Ray marching's channel pick on scalar ARM64 (`volumes/ray-marching-heterogeneous-point`).** In the product default
  (`wgslArithmetic` `arm64-scalar`) one pixel of this scene, (13,16), was 17.4x the practical tolerance from the Linux
  ARM64 CPU oracle, on the tablet and on Linux with the `arm64-scalar` test hook, while every WGSL film agreed with the
  x64 CPU there. Agreeing with x64 was a coincidence of which side of one threshold the pick fell on, not x64 arithmetic: a
  trace of the pixel's sample 13 (ARM64 CPU under qemu, film bit-identical to the oracle; x64 CPU; WGSL through an
  override) shows `volume_sample_channel` rescaling `rchannel` by 1/pdf at every step, so the difference grows about
  threefold per step (1 ulp at bounce 0 step 3, 38,490 ulps at bounce 1 step 9) until the pick at bounce 1 step 10 flips
  to another channel. The first differing value against the ARM64 CPU was the driver's `exp` in the step's transmittance
  (1 ulp, sigma bit-identical). On this path the WGSL now computes the oracle's values when
  `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE` is set: `vr_exp3` and `vr_logf` are correctly rounded (the kernels call the C
  library's `expf` and `logf`, the driver's are not), `vr_div3` multiplies by the reciprocal (scalar `float3 / float`) in
  the channel pdf and in the throughput updates, and `shade_volume_phase` writes `ray->P + indirect_t * ray->D`
  uncontracted (`rounded_add3`). Every step of sample 13's bounces 0 and 1 and their indirect throughput are then
  bit-identical to the ARM64 CPU (the direct throughput ends bounce 1 one ulp off). Leave-one-out on Linux:
  without `vr_exp3` or `vr_div3` the failure returns; without `vr_logf` or the position line alone it does not, and they
  stay because they are also oracle values on this path. On SSE hosts every helper runs the earlier code, so x64
  arithmetic is unchanged. The C library is not exactly correctly rounded (a sample of 20,000,000 inputs on x64 and on
  ARM64 under qemu: `expf` differs from the correctly rounded value on 0.065%, `logf` on 0.73%), so a path can
  still differ by a last bit here, far less often than with the driver's functions. The shadow marching's `exp` and the
  emission integral's stay the driver's: they scale film values and pick nothing. The null-scattering entry
  (`shade_volume_heterogeneous`) is unchanged, see open item 47.
- **MNEE entries on the Adreno 730: per-invocation private memory and accumulated SVM handlers.** With motion blur
  on a caustic receiver (`mnee_render`/`mnee` case 6) creating `mnee_solve` failed in the driver
  (`AdrenoVK-0: Failed to link shaders`, then `Parent device is lost`), and the AO combination of `ao_render`
  (case 26) lost the device after a 266 s `mnee_eval` compile. A compile-only probe on the tablet
  (`native/tools/compile_probe.cpp` built for android-arm64, the dumped module with the device's arithmetic
  constants) reproduces the link failure; it links when the per-invocation private memory is reduced, the class of
  "Samsung reference fixes" item 8. Fixes, each with the same operations in the same order: `motion_compose`
  (`wavefront_motion.wgsl`, MNEE-with-motion region) computes its nine rotation sums and nine products in
  straight-line code instead of a loop over function-scope arrays; the MNEE copy of the closest traversal keeps its
  192-entry stack in the MNEE walk record (`MR_STACK`, `mnee.cpp`; the copy is made by `native/tools/build_cycles.py`)
  instead of a private array; and the INTERSECT_MNEE module leaves out the SVM handler regions no caustic caster
  shader reaches (`mnee_unused_svm_features`, `pipelines.cpp`; casters found through the top-level BVH primitives of
  transform-applied caster objects, none removed for an instanced caster). Either of the first two alone still
  fails to link; together every MNEE entry links (`mnee_solve` 38 s). A loop over registers stored by `select`
  (vector or scalar masks) links too, but on the Adreno 730 it left the rotation rows at zero: the moving
  receiver's interpolated transform fell into the inverse's degenerate fallback (`x.x` of the inverse 1e8) and every
  ray missed it (open item 41; found with an instrumented closest module through `CODEBRIX_CYCLES_WGSL_LOAD`). The
  scalar ARM64 forms of two motion helpers complete it: `motion_inverse` multiplies the adjugate rows by `1 / det`
  on scalar float3 hosts (pinned `transform_inverse_impl`, `float3 / float`), and `motion_normalize4` multiplies by
  the reciprocal length there (pinned `float4 / float`), both keyed on the generated
  `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`, so SSE hosts keep the previous text; without them one MNEE walk of case 6
  ended differently from the device's CPU (outcome 5 after 40 iterations against 4 after 38). On the tablet in the
  product-default arithmetic `mnee_render` and the `mnee` state gate pass all nine cases. `mnee_gate.cpp` reads the walk records with
  the record stride from `mnee.cpp` (`mnee_record_stride()`), and `CODEBRIX_MNEE_GATE_DIAGNOSE` also reports the
  closest stage's differing fields (and keeps going; the gate still fails).
- **Unspecialized shader-data probe.** `codebrix_cycles_shader_data_gate` compiled the raw shader-data module, which
  holds both alternatives of the MNEE-with-motion regions (`rx`, `ry`, `rz` declared twice in `motion_compose`); it
  now compiles the module specialized to every feature, so it runs the host-exact lines a scene with motion compiles.
- **Android ARM64 product arithmetic: light sampling's float3 division and normalize.** In the product default
  (`wgslArithmetic` `arm64-scalar`) six oracle scenes were beyond the practical criterion of the Linux ARM64 CPU oracle
  (`combinations/enclosure-emissive-panel`, `-mix` and `-oren-nayar` 18 components each,
  `combinations/tree-triangle-lighting-2` 3, `combinations/tree-glass-render` 3, `light-motion/motion-hdri-emitter` 5).
  Cause: the pinned kernel's `safe_normalize_len` (`a / len`) and `normalize` (`a / len(a)`) and `float3 / float`
  divide each lane on SSE hosts and multiply by the reciprocal on scalar float3 hosts (ARM64), and several light-sampling
  sites of the WGSL used the per-lane division unconditionally: the NEE shadow-ray direction and the triangle-light
  normal (`light_normalize_len`, `wavefront_lighting.wgsl`), the area-light sample direction and rectangle axis
  (`emitter_normalize_len`, `emitter_native_normalize`, `wavefront_emitters.wgsl`), the light tree's
  `safe_normalize_len`, local-space normal and triangle centroid (`wavefront_light_tree.wgsl`), the point-light normal of
  the forward pdf (`wavefront_light_eval.wgsl`) and the area-light extents and point-light disk normal of the light
  intersection (`wavefront_closest.wgsl`). They now follow the generated `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`, as
  `surface_native_normalize` and `surf_native_div3` already did; on SSE hosts the generated text is the previous code
  and nothing changes. Found with `CODEBRIX_CYCLES_WGSL_ARITHMETIC=arm64-scalar`, which makes any host generate the
  scalar ARM64 adapters (test hook; unset, nothing changes): the Linux Intel GPU then reproduced the tablet's films of
  the three enclosure scenes (within 2.3e-6), so the gap was in the WGSL, not the Adreno compiler. After the change the
  tablet's product-default films of all six scenes are within the practical criterion of `cpu-arm64-linux` (strict
  differences 0 to 1,015, maximum 5.7e-6).
- Remaining WGSL-vs-host arithmetic in surface shading: RESOLVED (2026-10-30, lane item27b, found while fixing
  item 27). On identical inputs (surface_gate state tally) the WGSL now reproduces the pinned SSE4.2 kernel in every
  state component (28,283 mismatching components before, 0 after). Fixed with the existing correctly rounded adapters:
  the closure normal renormalization (`safe_normalize_fallback`); the multi-closure pick and MIS pdf/roughness sums in
  `surf_sample` and `light_bsdf` (correctly rounded quotients, unfused products); Oren-Nayar intensity, G and
  parameters (the `dot` and divisions, and glibc's correctly rounded `acosf` through `trig_acos` instead of the series
  `c_acos`); the Lambert/translucent eval `dot`; the diffuse/glossy pass weights (`safe_divide` per lane: 1.0 had come
  out as 0x1.fffffep-1); the dD widening `sqrtf` [at Cycles v5.3.0 multiplied by
  `integrator.differential_widen_scale`, which is 0 with Filter Glossy off; see "Re-pin to Cycles v5.3.0"]; `sd.dP` (a contracted multiply-add in
  `wavefront_shader_data.wgsl`). Each site attributed by leave-one-out. Gates: the oracle scenes
  `combinations/enclosure-emissive-panel-{oren-nayar,translucent,mix}` (pass before and after; no configuration was
  found that these sites push past the practical bound). Modules changed: surface, background, shadow, volume (device
  runs owed). Remaining sites: item 28.
- [27 of this list] Emissive triangle edge-on from diffuse walls: RESOLVED (2026-10-30). Not a last-bit libm effect.
  The WGSL bounce in `shade_surface` wrote `D = wo*(1/len)` (Cycles' `safe_normalize` form) and
  `throughput*(eval/pdf)` with the WGSL division (not correctly rounded on Intel/Mesa). On SSE hosts the pinned
  `integrate_surface_bsdf_bssrdf_bounce` uses `normalize(bsdf_wo)` (per-lane `_mm_div_ps`) and a per-lane
  `bsdf_eval/bsdf_pdf`; the two direction forms differ in 26% of cosine-hemisphere samples. The 1-ulp direction moved
  the bounce-1 shading point, and a nearly edge-on spherical-triangle sample flipped between valid and invalid. Both
  now use the host-selected adapters (`surface_native_normalize`, `surf_native_div3`, keyed on
  `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`), so builds judged against a scalar oracle keep the reciprocal form. Gate: the
  oracle scene `combinations/enclosure-emissive-panel` (3 practical failures before, 0 after; CPU films unchanged);
  cov-a's 33 diagnostic scenes go from 25 failing to 0. Only `surface` modules change (device runs owed).
- [26 of this list] Compiler warning sites: RESOLVED (2026-10-30). Every `-Wmisleading-indentation` site in the overlay
  (the eight listed in item 26, plus `render_capture.h`, `device.cpp`, `pipelines.cpp`, `emitter_sample_gate.cpp`,
  `image_gate.cpp`, `light_state_gate.cpp`, `shadow_gate.cpp`, `svm_surface_gate.cpp`, `transparent_shadow_gate.cpp`,
  the new combination fixture of `shadow_catcher_gate.cpp`, and six sites of the WebGPU backend `native/src/webgpu_device.cpp`)
  now puts the statement after the guarded one on its own line; `lighting_gate.cpp`'s `center_object` (used only by the
  motion variants) is `[[maybe_unused]]`. No statement changed. A build of every overlay source on Linux x64 reports no
  `-Wmisleading-indentation` or `-Wunused-variable` warning; the remaining `-Wclass-memaccess` warnings are deliberate
  byte copies into GPU-layout Cycles structs (`device.cpp`, `surface_svm_test.h`).
- Build tree compiled stale shader text: RESOLVED (2026-10-30). The WGSL overlay (`native/work/cycles-overlay`, the
  shader text compiled into `cycles_device`) was regenerated only by `build_cycles.py`, so a plain
  `cmake --build native/work/cycles-build` compiled every target with the overlay of the last `build_cycles.py` run,
  and `build_cycles.py`'s default target list relinks only the host and the core gates. Found when the
  shadow_catcher_gate binary of the final Linux run carried pre-merge shader text (case 17 failed with the value of
  the unfixed `sc_triangle_excluded`). `build_cycles.py` now configures the tree with `CODEBRIX_CYCLES_OVERLAY_COMMAND`,
  and `native/tools/inject_cycles.cmake` adds the `codebrix_cycles_overlay` target, which regenerates the overlay
  before `cycles_device`, `cycles_integrator` and `cycles_util` on every build (unchanged files keep their times, so
  nothing recompiles needlessly). Checked by a shader edit that a bare `cmake --build` compiled into the gate binary.
- [23 of this list] Shadow catcher with ambient occlusion: RESOLVED (on the maintainer's go-ahead, 2026-10-29). Two
  differences from the pinned kernel, both inside the shadow catcher specialization region: the AO branch of
  `shadow_write_film` (`wavefront_shadow.wgsl`) now routes fast GI's additive term through the shadow catcher split
  first (`sc_combined`, as `film_write_combined_pass`: matte for matte paths, the catcher pass instead of Combined and
  the adaptive buffer for catcher paths), and `surface_ao` (`wavefront_ao.wgsl`) creates no AO ray for paths split off
  for the catcher (`PATH_RAY_SHADOW_CATCHER_PASS`), as `integrate_surface_ao` does; before, those paths were AO-traced
  and wrote the AO pass and the additive term a second time. Gates: `ao_state` adds three shadow catcher variants
  (matte, catcher-hit and catcher-pass input paths; AO ray count, every AO shadow field and the shadow-stage film with
  the three catcher passes against the CPU) and `shadow_catcher_gate` three images (the AO pass, fast GI with additive
  AO, both; Combined, the AO pass and the three catcher passes against an independent CPU render) with replays. Before
  the fix both failed on Linux (`ao_state`: 952 AO rays against the CPU's 713; image case 11: the AO pass doubled);
  with it they pass (images max 1.88e-5, 9 replays). Modules of scenes without a shadow catcher, or without AO, are
  byte-identical. Devices (glibc device-scene flow, 2026-10-30): tablet `ao_state` pass, shadow catcher practical 0
  (strict 4,312, max 1.74e-5, 9 replays), `ao_render` practical 0 (strict 2,556, 12 replays); HP `ao_state` pass,
  shadow catcher practical 0 (strict 7,145, max 2.67e-5, 9 replays), `ao_render` practical 0 (strict 6,571, 12
  replays). The S20 refuses AO before compiling (not run).
- [17 of this list] Replays with shadow-path compaction: RESOLVED (on the maintainer's go-ahead, 2026-10-29). Every
  surface dispatch of a scene with direct light (or ambient occlusion) now reserves one fixed shadow slot per input
  (control op 5, `surface.cpp`; two per input with AO, as before), and every path-array build of such a scene uses the
  stable serial scan (`queue.cpp`, `controls.wgsl` op 2 and 3). Both halves are needed: with the reservation alone the
  slot follows the order of the atomic work arrays (cases 1, 2, 5 and 6 then fail to replay), with the stable scans
  alone the atomic slot allocation in `surface_direct_light` remains (case 2 fails). Every reserved slot is one the
  pinned atomic allocator could hand out; unused reservations stay terminated, and the unmodified `PathTraceWorkGPU`
  makes every scheduling decision (it budgets one shadow path per input before the kernel, so the reservation never
  overflows). No WGSL changes: the modules of the light-tree, shadow catcher and AO image gates are byte-identical to
  before, and so are the size guard and the compile envelope. Lit scenes record different command streams (the same
  shading dispatches; more control dispatches and shadow compactions, e.g. the light-tree case-2 capture 279 -> 323
  control dispatches), and on Linux two captures of the same light-tree case are byte-identical. Results: all seven light-tree captures
  replay exactly on Linux, the Samsung SM-X700 and the HP (case 2: 540 scheduling readbacks on each); the light-tree,
  shadow catcher, AO state and image, transparent shadow and lighting, broad lighting, lighting MIS, feature
  combination, triangle lighting and glass gates, the host gate and the bench, HDRI bench, control, light-tree,
  shadow catcher and AO oracle scenes pass on Linux with the previous numbers apart from strict counts of the
  run-to-run atomic film family; films bit-identical except films of that family (light-tree cases 2 and 5, AO image
  cases 3, 4, 6 and 7, broad lighting 3/7/8/9, feature combination 5, lighting MIS 5, transparent lighting 2/4/5 and
  the Session WGSL films, all of which already differ between two runs of the previous build). The Samsung and the HP
  pass the light-tree, shadow catcher, AO and transparent corpora with all their replays against the glibc
  device-scene references. Cost: path-array builds of lit scenes become single-thread scans over the path capacity
  (at most 4,096 states); on Linux (Intel, Mesa 25.0.7) warm walls of small renders rise by about 15-25 % (light-tree
  gate 10.6-11.3 s -> 12.2-13.7 s; bench 64x48, 16 samples 1.07 -> 1.35 s; HDRI bench 1.46 -> 1.66 s); cold first
  renders are compile-dominated and unchanged. The warm cost on the Android devices was not measured. A parallel stable
  scan (`controls.wgsl`) would remove most of it.
- [24 of this list] Light-tree gate driver stops at the known replay: RESOLVED (same change). `light_tree_gate.py`
  replays every capture, records a failed replay in `results.json` and fails after the last one, naming the failed
  cases; with item 17 resolved it exits 0 with all seven replays.
- [19 of this list] MNEE on the Adreno 730: FIXED (equivalent WGSL in the MNEE region; "Manifold next-event estimation
  (caustics)", "Adreno 730 fix"). `mnee` and `mnee_render` (with the five replays) pass on the Samsung SM-X700; caustic
  scenes are refused on the Adreno 650.
- [21 of this list] Volume gate rejection text: RESOLVED (merge wave 8 part 1c, on the maintainer's go-ahead).
  `volume_gate.cpp` rejection case 9 now expects the shadow catcher's own refusal ("shadow catcher with volumes");
  the volume gate (every case, including those after case 9) and `volume_boundary_gate` pass on Linux, films
  identical to merge wave 7.
- [22 of this list] Host gate managed reload on Linux: RESOLVED (merge wave 8 part 1c, on the maintainer's
  go-ahead). `tools/hosttests/ImageModes` accepts `imageInput.fileReading` as a Boolean or as the host's
  "development-only" string (files are read); any other value fails the tool. `host_gate.py` passes on Linux with
  every phase, 3,146 comparisons, 0 practical failures.
- [12 of this list] Size-guard warnings on the bench graph: RESOLVED for the bench and the HDRI bench (lane m2-shrink;
  single-body loops in the shared rounded-arithmetic helpers: HDRI bench `prepare_surface` 51,287 instructions, every
  bench-family entry below 60,000, every bench and HDRI bench entry below the size guard; see "Surface entries under
  the Intel compile envelope"). The textured-plane control's `prepare_surface` still warns (item 12).
- [9 of this list] Milestone 1 bench against the CPU oracle: RESOLVED (lane m1-oracle). The Linux x64 CPU oracle is
  built at a fixed baseline (SSE4.2 kernels, no contraction, no reciprocal math) and camera rays, the
  scrambling-distance jitter and triangle attributes are bit-exact in the WGSL: the bench and the HDRI bench pass the
  practical criterion on Linux WGSL, the Samsung and the HP, and compare.py reports "perfect" (see "Fixed-baseline
  CPU oracle, camera-ray and attribute parity, the bench passes"; merge wave 7 reruns the bundles on the merged tree).
- [10 of this list] Camera-ray last-bit parity: RESOLVED (lane m1-oracle; 0 differing bits in every ray field over
  the camera gate's 24 cases). Pixel (45,22) of the factor-only bench was the oracle's FMA build; it passes on the
  fixed baseline without a WGSL change.
- [11 of this list] HDRI bench on WGSL: RESOLVED (lane m1-lighting; environment importance sampling and MIS, see
  "Environment lighting and non-constant emitters").
- [1 of this list] Samsung triangle sampler sample 3133: FIXED (lane S3; ordering barrier on the triangle-light
  quaternion normalization; see "Samsung render images and sampler on the glibc flow").
- [4 of this list] Samsung node and Principled render images: FIXED (lane S3; render_gate lockstep stages judged on
  the glibc flow through the stage-state exchange, the GPU on the reference oracle's adapters; both renders pass).
- [2 of this list] Samsung principled_render stage 40 `mis_ray_pdf`: FIXED (lane S2; Principled tangent rotation: two-part
  angle reduction and contraction-proof rotation).
- [3 of this list] Samsung node SVM probe: (a) graph 44 with the Gabor handler FIXED (Fresnel reciprocal by `select`);
  (b) the driver crash on the mapping-derivative probe module FIXED (`svmn_dual_direction`); `nodes_svm` passes.
- [4] Intel Mesa 25.0.7 cold-compile crash: FIXED (lane L; 16-bit IP/VGRF fields in `brw_opt_combine_constants`,
  light stage split, Horner loops; every compiled entry below 60,000 backend instructions, re-measured in merge 4:
  worst 52,509).
- [11] Specialization on/off identity on Linux: FIXED (lane L; superset groups, every group bit-identical).
- [12] Gabor: shipped on the scene-specialized path (lane L); its Adreno 730 interaction was fixed by lane S2.
- [13] Node render scene limit: FIXED (68 triangles; root cause recorded as an inference).
- [8] Principled device loss on the Adreno 730: FIXED (lane S; SVM stack in a per-invocation arena slot);
  principled_svm and principled_bounce pass. The remaining render failure (open item 4) was fixed by
  lane S3.
- [9] Typed 2D noise program on the Adreno 730: FIXED (lane S; fade product ordering barrier).
- [3] Long submissions: measured on the Adreno 730, longest 29 ms, no reset (lane S); the Adreno 640 part is closed
  under the policy.
- [2], [6], [7], [10] Adreno 640 items: closed under the device reference policy (not supported on the Adreno 640;
  "Pixel 4 XL triage under the device reference policy"). The materials verdicts were settled in merge wave 4:
  Principled not supported (3x), surface nodes not supported (fails).
- Earlier: the Samsung triangle mode-2 decision (exact traversal); the HP compile memory (emissive-triangle compile
  load); the specialization-off crashes on Android (refused by design); the Pixel feature-combination, motion and
  volume-stack failures (function-scope array fix); the Android oracle libm differences (validation reference policy);
  the Pixel triangle sampler's error mask (Phase E5); static instanced triangle emitters (mode 4, Phase E4); the
  deforming-emitter sampler on the Pixel 4 XL (Phase E4).


## Step zero: feature mask widened, pipeline size guard (lane z0, 2026-10-22)

Feature mask. `native/cycles/pipelines.h` replaces the 64-bit `ShaderFeatureBit` enum with `ShaderFeatures`, a fixed
array of `shader_feature_words` (4) 64-bit words: bit n is word n/64, bit n%64. Every assigned bit keeps its number
(0-61, Gabor 63); `SF_ALL` is bits 0-61 plus 63; `SF_SUPERSET_SCENE_ONLY` is unchanged; superset groups still add the
candidate regions in ascending bit order, now across every word. The scene census, the Principled census, the
WGSL region markers (by name, unchanged), the probe specialization (`surface_svm_test.h`), the per-entry pipeline
features and the superset bookkeeping use the new type. No persisted format carried the numeric mask: the
pipeline log, the device and process reports, the superset records and the device record name features, so no
format version changed. Compile-time checks pin bits 0, 61 and 63, the unassigned bit 62 and the word layout.

Bit identity (Linux x64, Intel UHD ADL-S GT1, Mesa 25.0.7-2+deb13u1). "Before" ran the seeded merge wave 4
binaries; "after" ran the rebuilt Step zero binaries.

| Check | Before | After |
| --- | --- | --- |
| glass_render GPU film | `db8e84f9...` | `db8e84f9...`; all films, 4 superset groups identical |
| principled_render GPU film | `fd3a7f2b...` | `fd3a7f2b...`; all films, 10 superset groups identical |
| nodes_render GPU film | `b9d1da3f...` | `b9d1da3f...`; all films, 1 superset group identical |
| compiled WGSL modules (specialized and every superset group, 48 dumps) | | byte-identical |
| host gate, 3,146 film comparisons | merge wave 4 run | 3,128 identical; the 18 GPU films (`gpu`, `gpu-exit`, `abi-gpu`) differ between two runs of the same Step zero binary in exactly the same 18, so they vary run to run (atomic film accumulation order); practical criterion met |

HP (Android x64, Intel Xe, Mesa 24.0.8). Android x64 rebuilt with the change. glass, Principled and node render
judged runs (merge wave 4 commands, merge wave 4's device-scene glibc reference images, scene verification against
merge wave 4's dumped scenes, which my dumps equal): GPU films `7d484ace...`, `e9f7279d...`, `96d86223...`, identical to
merge wave 4's HP films, all PASS. Android host gate (48 exports, 1,579 film comparisons): PASS, 1,568 identical to
merge wave 4; the 11 GPU films (`gpu`, `gpu-exit`) differ between two runs of the same binary. A second run of the
same binary failed on one strict-required GPU film value (`gpu-exit/run.3`, 1 value, 1.49e-7, practical 0): the
same run-to-run variation crossing the strict bound once (INFERENCE: not caused by Step zero, whose compiled WGSL
and material films are identical). Merge wave 5 (2026-10-23): the HP Android host gate ran twice on the merged tree and
`gpu-exit/run.3` had 0 strict differences in both runs (`native/evidence/merge-20261023/merge5/device/hp-hostgate-run1-vs-run2.txt`).

Pipeline-build size guard (lane L decision 4). Each pipeline build measures the inlined WGSL size of every entry it
compiles (`wgsl_inlined_bytes`, the measure the superset grouping uses) and warns at 940,000 bytes: 65,535 backend
instructions at the densest measured density of 14.404 bytes per instruction (65,535 x 14.404 = 943,987, rounded
down), about 47,000 at the central density of 20. The measurement joins the inlined size with the Intel instruction
count of every entry of the oracle corpus and the superset groups (684 distinct entries, Mesa 25.0.7): densest
`intersect_subsurface` of the subsurface scenes, 799,982 bytes and 55,539 instructions; 14.4 to 24.8 (median 19.0)
among the entries above 40,000 instructions; median 20.3 at or above 500,000 bytes. Entries below 100,000 bytes (film
filters and small helpers, densest 9.0) are not extrapolated. Repeat the measurement when entries are added. A false
warning is accepted, a missed one would be a driver crash, and the message says the results are unchanged.

Accepted false warnings at this threshold (by the maintainer, like the node-world gate's `shade_background` entries): 8
entries in 19 corpus rows, all under 60,000 Intel instructions. Sizes as measured on the current tree:

| Bytes | Instructions | Entry | Corpus rows |
| --- | --- | --- | --- |
| 1,081,057 | 43,545 | `shade_light_nee` | bundle `bench_01-hdri` |
| 1,026,252 | 47,687 | `prepare_surface` | bundle `bench_01-hdri` |
| 1,013,680 | 47,309 | `prepare_surface` | bundle `bench_01` |
| 1,012,483 | 51,482 | `shade_volume_heterogeneous` | `volumes/heterogeneous-point`, `-point-distance`, `-point-equiangular`, `-sun` |
| 1,006,721 | 42,348 | `prepare_surface` | `displacement/both`, `passes/with-displacement-both` |
| 1,003,332 | 47,942 | `shade_volume_ray_marching` | `volumes/ray-marching-heterogeneous-distance`, `-equiangular`, `-point`, `-sun`, `volumes/ray-marching-max-steps` |
| 964,054 | 55,186 | `mnee_solve` | `mnee/glass-sphere-object-motion`, `passes/with-mnee-glass-sphere-object-motion` |
| 953,844 | 56,016 | `shade_surface_light` | `light-motion/linking-hdri`, `passes/with-light-motion-linking-hdri`, `sampling/blue-noise-pure-light-motion-linking-hdri` |

`shade_volume_ray_marching` measured 942,614 bytes when accepted and 988,599 bytes with the correctly rounded helpers of "Ray
marching's channel pick on scalar ARM64"; with the volume light shapes on top it is the size above.

Also accepted as false warnings (by the maintainer, 2026-11-06): 12 entries in 27 corpus rows, all under 60,000 Intel
instructions. None reaches 1,110,000 bytes. The densest ratio at or above 100,000 bytes is still 14.404. Sizes as measured on the current tree:

| Bytes | Instructions | Entry | Corpus rows |
| --- | --- | --- | --- |
| 1,031,471 | 52,056 | `shade_volume_heterogeneous` | `volumes/catcher-heterogeneous` |
| 1,022,320 | 48,510 | `shade_volume_ray_marching` | `volumes/ray-marching-tree-catcher` |
| 1,021,470 | 51,382 | `shade_volume_light` | `volumes/catcher-tree` |
| 1,020,657 | 51,337 | `shade_volume_light` | `volumes/passes-tree`, `-tree-lamps`, `-tree-lamps-equiangular`, `-tree-mesh` |
| 1,017,270 | 51,257 | `shade_volume_light` | `volumes/scatter-area`, `-scatter-area-ellipse` |
| 1,012,483 | 51,482 | `shade_volume_heterogeneous` | `volumes/heterogeneous-spot`, `-passes-emission-heterogeneous`, `-passes-heterogeneous`, `-tree-heterogeneous` |
| 989,429 | 49,137 | `shade_volume_light` | `shadow-linking/volume` |
| 986,388 | 55,481 | `shade_volume` | `volumes/phase-mie`, `-phase-mie-small` |
| 976,170 | 52,501 | `shade_volume` | `volumes/principled-volume` |
| 963,960 | 50,178 | `shade_volume` | `volumes/catcher-heterogeneous` |
| 952,582 | 56,189 | `shade_surface_light` | `shadow-linking/hdri-world` |
| 944,967 | 49,604 | `shade_volume` | `volumes/heterogeneous-point`, `-heterogeneous-point-distance`, `-heterogeneous-point-equiangular`, `-heterogeneous-spot`, `-heterogeneous-sun`, `-passes-emission-heterogeneous`, `-passes-heterogeneous`, `-tree-heterogeneous` |

At Cycles v5.3.0 the two tables above are stale (measured in single runs by the re-pin lanes, not re-measured over the
corpus): the mixed-phase combination adds 16,246 bytes to `shade_volume_light` and 16,270 bytes to `shade_volume` or
`shade_volume_phase`, and the light-tree `shade_volume_light` rows were already larger than the table says before that
(`volumes/linking-tree-lamps`, which is not in the table, 1,044,853 bytes before and 1,061,099 after, 53,367 Intel
instructions; `shadow-linking/volume` 989,727 and 1,005,973; the new scene `volumes/mixed-phase-world` 989,447 and 1,005,693,
50,174 instructions; `volumes/catcher-tree` 1,056,954 after). Every entry probed stays under 60,000 instructions. The
size guard and the compile envelope over the corpus dump of the first full pass on Cycles v5.3.0 are recorded in
"First full pass on Cycles v5.3.0" (the last section), which replaces these two tables for this pin; whether
`volumes/mixed-phase-world` joins the accepted false warnings is the maintainer's decision.

Nine of these rows grew 10,242 bytes with the normalize of item 54: the eight `shade_volume_light` rows and
`volumes/principled-volume`. On the HP (Mesa 24.0.8, before that normalize), 20 of the 27 rows compiled and rendered perfect,
each with one size-guard warning for its entry and no compile-budget warning. The other 7, all `shade_volume`
(`volumes/phase-mie`, `-phase-mie-small`, `-principled-volume`, `-heterogeneous-point`, `-heterogeneous-point-distance`,
`-heterogeneous-point-equiangular`, `-heterogeneous-sun`), rendered perfect there with that normalize, as did the rest of the 60
scenes it reaches. Instruction counts were not measured on the HP.

The same ruling accepts the `shadow_linking` gate's own `shade_volume` entry (case 9): 993,770 bytes when accepted and
1,004,012 bytes with the normalize of item 54. It compiles and passes on Linux and, before that normalize, on the HP.
No Intel instruction count was measured for it.

That normalize also takes these 7 corpus rows over the threshold. The gate entry at its larger size is accepted under the same
ruling; the 7 rows were accepted as warnings by the maintainer at device checkpoint 1. They render perfect on Linux, the tablet and the HP; both entries measure under 60,000
instructions: `shade_volume` at 943,393 bytes, 50,410 instructions (`volumes/catcher-tree`), and at 941,788 bytes, 50,384
instructions (`volumes/catcher-background`, `-catcher-emission`, `-catcher-floor`, `-catcher-passes`, `-catcher-sphere`,
`-catcher-world`). Before it they measured 933,151 and 931,546 bytes.

The superset grouping's `superset_default_budget_bytes` stays 1,000,000, above this threshold, so superset diagnostic groups can warn
(`prepare_surface` up to 999,992 bytes, `shade_surface_light` 950,736 measured); Android refuses superset.
The warning goes to stderr before the compile, into the device
report's `warnings` and `sizeGuard` (host ABI, managed `ICapabilityReport.Warnings`) and the process report; it
never changes the variant, the tier or `degraded`. `CODEBRIX_CYCLES_PIPELINE_SIZE_WARN_BYTES` overrides (0
disables). Gate check `native/tools/pipeline_size_guard_check.py`: glass_render at the default and at 200,000 bytes
(8 warnings), films bit-identical (since 2026-11-12: the same pipelines from byte-identical modules, CPU films
bit-identical, WebGPU films within practical of their CPU films; their bit identity reported).

## Pixel 4 XL triage under the device reference policy (lane P, 2026-10-22)

Under the device reference policy (2026-10-22), the Pixel 4 XL (Adreno 640, API 33) is not a reference device.
The ARM64 reference is the Samsung SM-X700 (Adreno 730). A job that fails on the Pixel 4 XL, or takes more than
three times its Samsung wall time, is not supported on the Adreno 640. There is no Pixel-only investigation or fix.
The consumer-facing list is the AGENT-README section "NOT SUPPORTED ON ADRENO 640 (PIXEL 4 XL CLASS DEVICES)".
The merged Pixel-specific fixes stay in place: the SVM stack outside `SvmState` (since lane S in a per-invocation
arena slot), the volume-stack scalar arrays and the sliced sampler dispatch. The known-adapter table and the device-tier code are unchanged.

Method. The tree is 3392df3d. The Android arm64 gates, render_replay and the validation APK were built from that
tree, with the runtime unchanged (`libcodebrix_wgpu.so` hash-verified before every job). Each job ran alone on the
device, with the same flags as the merge-wave-3 Pixel chain:
- image and sampler gates: the device-scene glibc reference flow;
- materials: the exported Linux references;
- every gate: `CODEBRIX_CYCLES_PIPELINE_BUDGET_MS=20000`, compile-budget overruns as warnings only;
- the full tier, chosen by the table.

The per-job hard timeout is the cutoff, 3 x the Samsung wall. The 3x rule carries a 5-second floor on cutoffs
(adb launch latency): cutoff = max(5 s, 3 x the Samsung wall). Samsung walls
come from:
- `native/work/merge3`, else `merge2`, else `merge1` device runs (in main);
- for four jobs with no Samsung record, one lane-P timing session on the Samsung: object and deforming stationary
  images, and lighting_mis replays 0 and 1.

A job still running at its cutoff was stopped and recorded as `FAIL (3x cutoff at N s)`. The gate process ended
with its adb session, and the post-cutoff process lists show no codebrix process. Replays of a device capture run
only when their source job passed. The Linux triangle and terminator captures were regenerated in the lane-P tree,
because merge 3 had deleted their arenas. The Pixel walls are single runs. Evidence: lane P handoff `device/`
(per-job `runs/pixel/<corpus>-p-<step>-<n>/`, the logs, and `triage-table.{json,md}`).

| Corpus | Job | Samsung wall (s) | Pixel wall (s) | Cutoff (s) | Pixel result | Verdict |
| --- | --- | --- | --- | --- | --- | --- |
| triangle | triangle_sample | 25.8 (fails) | 77.3 | 77.0 | FAIL (3x cutoff at 77 s) | NOT SUPPORTED (3x) |
| triangle | surface | 97.4 | 199.7 | 292.0 | PASS | SUPPORTED |
| triangle | triangle_lighting | 159.0 | 477.2 | 477.0 | FAIL (3x cutoff at 477 s) | NOT SUPPORTED (3x) |
| triangle | replay-0 | 21.4 | - | 64.0 | not run (source job failed) | NOT RUN (source job not supported) |
| triangle | replay-1 | 39.1 | - | 117.0 | not run (source job failed) | NOT RUN (source job not supported) |
| triangle | replay-2 | 39.2 | - | 118.0 | not run (source job failed) | NOT RUN (source job not supported) |
| triangle | replay-3 | 39.4 | - | 118.0 | not run (source job failed) | NOT RUN (source job not supported) |
| triangle | replay-4 | 39.0 | - | 117.0 | not run (source job failed) | NOT RUN (source job not supported) |
| triangle | replay-5 | 87.0 | - | 261.0 | not run (source job failed) | NOT RUN (source job not supported) |
| emitter | emitter_sample | 11.3 | 21.4 | 34.0 | PASS | SUPPORTED |
| hostcap-linux-triangle | tri0 | 21.7 | 61.4 | 65.0 | PASS | SUPPORTED |
| hostcap-linux-triangle | tri1 | 40.0 | 120.0 | 120.0 | FAIL (3x cutoff at 120 s) | NOT SUPPORTED (3x) |
| hostcap-linux-triangle | tri2 | 40.0 | 120.1 | 120.0 | FAIL (3x cutoff at 120 s) | NOT SUPPORTED (3x) |
| hostcap-linux-triangle | tri3 | 40.0 | 120.0 | 120.0 | FAIL (3x cutoff at 120 s) | NOT SUPPORTED (3x) |
| hostcap-linux-triangle | tri4 | 39.1 | 117.1 | 117.0 | FAIL (3x cutoff at 117 s) | NOT SUPPORTED (3x) |
| hostcap-linux-triangle | tri5 | 87.9 | 264.1 | 264.0 | FAIL (3x cutoff at 264 s) | NOT SUPPORTED (3x) |
| hostcap-linux-terminator | term0 | 17.2 | 39.2 | 52.0 | PASS | SUPPORTED |
| hostcap-linux-terminator | term1 | 19.6 | 51.5 | 59.0 | PASS | SUPPORTED |
| hostcap-linux-terminator | term2 | 19.5 | 51.2 | 58.0 | PASS | SUPPORTED |
| hostcap-linux-terminator | term3 | 19.4 | 50.6 | 58.0 | PASS | SUPPORTED |
| hostcap-linux-terminator | term4 | 33.7 | 101.1 | 101.0 | FAIL (3x cutoff at 101 s) | NOT SUPPORTED (3x) |
| hostcap-linux-terminator | term5 | 33.7 | 101.1 | 101.0 | FAIL (3x cutoff at 101 s) | NOT SUPPORTED (3x) |
| hostcap-linux-terminator | term6 | 33.5 | 100.1 | 100.0 | FAIL (3x cutoff at 100 s) | NOT SUPPORTED (3x) |
| hostcap-linux-terminator | term7 | 33.7 | 101.1 | 101.0 | FAIL (3x cutoff at 101 s) | NOT SUPPORTED (3x) |
| hostcap-linux-terminator | term8 | 33.7 | 101.1 | 101.0 | FAIL (3x cutoff at 101 s) | NOT SUPPORTED (3x) |
| hostcap-linux-terminator | term9 | 72.8 | 218.0 | 218.0 | FAIL (3x cutoff at 218 s) | NOT SUPPORTED (3x) |
| materials | nodes_svm | 879.2 (fails) | 158.3 | 2638.0 | FAIL: device lost | PROVISIONAL (NOT SUPPORTED (fails)) |
| materials | nodes_world | 509.8 | 6.8 | 1529.0 | FAIL: SVM error 8 | NOT SUPPORTED (fails) |
| materials | nodes_render | 153.2 (fails) | 143.1 | 460.0 | FAIL: SVM error 24 (8+16) | PROVISIONAL (NOT SUPPORTED (fails)) |
| materials | nodes-replay | - (fails) | - | - | not run (no Samsung baseline, deferred to merge) | NO BASELINE |
| materials | principled_svm | 71.2 (fails) | 115.0 | 214.0 | FAIL: SVM error 8 (probe) | PROVISIONAL (NOT SUPPORTED (fails)) |
| materials | principled_bounce | 26.3 (fails) | 79.2 | 79.0 | FAIL (3x cutoff at 79 s) | PROVISIONAL (NOT SUPPORTED (3x)) |
| materials | principled_render | 28.7 (fails) | 86.2 | 86.0 | FAIL (3x cutoff at 86 s) | PROVISIONAL (NOT SUPPORTED (3x)) |
| materials | principled-replay | - (fails) | - | - | not run (no Samsung baseline, deferred to merge) | NO BASELINE |
| lighting | broad_lighting | 68.3 | 203.7 | 205.0 | PASS | SUPPORTED |
| lighting | broad_lighting-replay-0 | 20.3 | 61.1 | 61.0 | FAIL (3x cutoff at 61 s) | NOT SUPPORTED (3x) |
| lighting | broad_lighting-replay-1 | 20.4 | 61.1 | 61.0 | FAIL (3x cutoff at 61 s) | NOT SUPPORTED (3x) |
| lighting | feature_combination | 42.8 | 128.2 | 128.0 | FAIL (3x cutoff at 128 s) | NOT SUPPORTED (3x) |
| lighting | feature_combination-replay-0 | 27.6 | - | 83.0 | not run (source job failed) | NOT RUN (source job not supported) |
| lighting | feature_combination-replay-1 | 27.9 | - | 84.0 | not run (source job failed) | NOT RUN (source job not supported) |
| lighting | lighting_mis | 33.4 | 96.4 | 100.0 | PASS | SUPPORTED |
| lighting | lighting_mis-replay-0 | 15.6 | 47.2 | 47.0 | FAIL (3x cutoff at 47 s) | NOT SUPPORTED (3x) |
| lighting | lighting_mis-replay-1 | 16.0 | 48.2 | 48.0 | FAIL (3x cutoff at 48 s) | NOT SUPPORTED (3x) |
| regression | glass_render | 79.9 | 121.4 | 240.0 | PASS | SUPPORTED |
| regression | lighting_mis | 33.4 | 96.4 | 100.0 | PASS | SUPPORTED |
| regression | transparent_lighting | 107.5 | 64.7 | 322.0 | FAIL: device lost | NOT SUPPORTED (fails) |
| transparent | transparent_shadow | 16.1 | 13.9 | 48.0 | FAIL: invalid state/data (mask 1) | NOT SUPPORTED (fails) |
| transparent | transparent_lighting | 106.9 | 64.7 | 321.0 | FAIL: device lost | NOT SUPPORTED (fails) |
| transparent | transparent_lighting-replay-0 | 23.7 | - | 71.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent_lighting-replay-1 | 23.7 | - | 71.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent_lighting-replay-2 | 30.5 | - | 92.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent_lighting-replay-3 | 30.9 | - | 93.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent_lighting-replay-4 | 31.4 | - | 94.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent_lighting-replay-5 | 31.9 | - | 96.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent_lighting-replay-6 | 30.2 | - | 91.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent_lighting-replay-7 | 30.8 | - | 92.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent-shadow-replay-direct | 3.9 | - | 12.0 | not run (source job failed) | NOT RUN (source job not supported) |
| transparent | transparent-shadow-replay-indexed | 4.0 | - | 12.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | shadow_terminator | 147.4 | 442.3 | 442.0 | FAIL (3x cutoff at 442 s) | NOT SUPPORTED (3x) |
| terminator | terminator-replay-0 | 15.3 | - | 46.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-1 | 17.5 | - | 52.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-2 | 17.6 | - | 53.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-3 | 17.6 | - | 53.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-4 | 29.8 | - | 89.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-5 | 29.8 | - | 89.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-6 | 29.8 | - | 89.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-7 | 29.6 | - | 89.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-8 | 29.9 | - | 90.0 | not run (source job failed) | NOT RUN (source job not supported) |
| terminator | terminator-replay-9 | 67.7 | - | 203.0 | not run (source job failed) | NOT RUN (source job not supported) |
| spec-refusal | glass_render-spec | 76.8 | 121.4 | 230.0 | PASS | SUPPORTED |
| spec-refusal | glass_render-nospec-refused | 0.3 | 0.9 | 5.0 | PASS | SUPPORTED |
| motion | object-moving-images | 84.9 | 252.9 | 255.0 | FAIL: SVM error 8 | NOT SUPPORTED (fails) |
| motion | object-replay-motion-0 | 66.8 | - | 200.0 | not run (source job failed) | NOT RUN (source job not supported) |
| motion | object-stationary-images | 36.2 | 109.2 | 109.0 | FAIL (3x cutoff at 109 s) | NOT SUPPORTED (3x) |
| motion | deforming-moving-images | 110.8 | 116.0 | 332.0 | FAIL: SVM error 8 | NOT SUPPORTED (fails) |
| motion | deforming-replay-motion-0 | 29.6 | - | 89.0 | not run (source job failed) | NOT RUN (source job not supported) |
| motion | deforming-stationary-images | 36.3 | 109.2 | 109.0 | FAIL (3x cutoff at 109 s) | NOT SUPPORTED (3x) |
| motion | camera-static | 7.9 | 10.0 | 24.0 | PASS | SUPPORTED |
| motion | camera-motion | 14.2 | 37.3 | 43.0 | PASS | SUPPORTED |
| precision | closest | 21.4 | 40.4 | 64.0 | PASS | SUPPORTED |
| precision | shadow | 16.2 | 16.7 | 49.0 | PASS | SUPPORTED |
| precision | shadow-replay-direct | 1.5 | 2.0 | 5.0 | PASS | SUPPORTED |
| precision | shadow-replay-indexed | 1.5 | 2.0 | 5.0 | PASS | SUPPORTED |
| volume | volume-state | 13.2 | 24.9 | 40.0 | PASS | SUPPORTED |
| volume | volume-absorption | 120.8 | 140.1 | 362.0 | PASS | SUPPORTED |
| volume | volume-isotropic | 172.0 | 179.2 | 516.0 | PASS | SUPPORTED |
| volume | volume-forward | 170.8 | 180.4 | 512.0 | PASS | SUPPORTED |
| volume | volume-backward | 171.7 | 182.8 | 515.0 | PASS | SUPPORTED |
| volume | boundary-state | 32.4 | 81.0 | 97.0 | PASS | SUPPORTED |
| volume | boundary-compaction-guard | 6.4 | 19.2 | 19.0 | FAIL (3x cutoff at 19 s) | NOT SUPPORTED (3x) |
| volume | closed-single | 214.4 | 219.4 | 643.0 | PASS | SUPPORTED |
| volume | closed-overlap | 319.9 | 345.9 | 960.0 | PASS | SUPPORTED |
| volume | closed-inside | 302.9 | 337.5 | 909.0 | PASS | SUPPORTED |
| volume | volume-replay-absorption | 19.5 | 50.1 | 58.0 | PASS | SUPPORTED |
| volume | volume-replay-isotropic | 20.6 | 50.5 | 62.0 | PASS | SUPPORTED |
| volume | volume-replay-forward | 20.5 | 50.3 | 62.0 | PASS | SUPPORTED |
| volume | volume-replay-backward | 20.7 | 54.8 | 62.0 | PASS | SUPPORTED |
| volume | closed-replay-single | 21.5 | 54.1 | 64.0 | PASS | SUPPORTED |
| volume | closed-replay-overlap | 33.9 | 102.1 | 102.0 | FAIL (3x cutoff at 102 s) | NOT SUPPORTED (3x) |
| volume | closed-replay-inside | 34.1 | 102.2 | 102.0 | FAIL (3x cutoff at 102 s) | NOT SUPPORTED (3x) |
| app | managed-app-3-scenes | 134.4 | >403 (result timeout) | 403.0 | FAIL (3x cutoff at 403 s) | NOT SUPPORTED (3x) |
| motion (item 2) | object-moving-images, device oracle, no reference import | 84.9 | 255.3 | 255.0 | FAIL (3x cutoff at 255 s) | NOT SUPPORTED (3x) |
| motion (item 2) | object-moving-images, CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2, no reference import | 84.9 | 251.8 | 255.0 | FAIL: SVM error 8 | NOT SUPPORTED (fails) |

Summary:
- Supported (within 3x): the point-lamp emitter probe; surface state; perspective camera, static and with motion;
  the closest and shadow precision fixtures and their replays; lighting_mis and broad lighting; the specialized
  glass render; the specialization-off refusal; every homogeneous and closed volume render (including camera
  inside) with most volume replays; Linux capture replays tri0 and term0-3.
- Fails on the Adreno 640:
  - SVM error 8: object motion (with the x64 reference oracle's arithmetic), deformation motion and node worlds;
  - mask 1 (invalid state): transparent shadow;
  - device lost at queue submit: transparent lighting.
  The two transparent gates passed on this device in earlier sessions; they fail in this single run, and under the
  policy they were not investigated.
- More than 3x:
  - the emissive-triangle sampler and images;
  - feature_combination and shadow_terminator;
  - stationary motion-capable scenes;
  - the managed validation app (result not delivered within 403 s);
  - device replays of lighting captures, overlapping closed volumes and most Linux triangle and terminator captures;
  - the volume compaction guard case.
- Materials, settled at merge wave 4 (2026-10-22) after lane S, one run each with cutoff max(5 s, 3 x that merge's
  Samsung wall): principled_svm (cutoff 335 s), principled_bounce (915 s), principled_render (148 s) and nodes_svm
  (461 s) were stopped at their cutoffs; nodes_render failed with SVM error 24 (8 + 16) at 217 s (cutoff 386 s). The
  materials and node replays did not run (their source jobs did not pass). Principled BSDF materials are therefore not
  supported on the Adreno 640 (3x) and texture/colour/utility nodes in surface shaders are not supported (fails). The
  Samsung walls of principled_render, nodes_svm and nodes_render are times to their (open) Samsung failures. Evidence:
  `native/work/merge4/runs/pixel/materials-p-*` and `native/work/merge4/device/pixel-cutoffs.json`.

Dispositions DECIDED by the maintainer (2026-10-22): the following are definitively not supported on Pixel 4 level hardware
(Adreno 640) and will NOT be rerun: object and deformation motion blur, node-based world shaders, transparent shadows
and transparent lighting, emissive triangle lights, feature combination, shadow terminator, stationary renders of
motion-capable scenes, the managed validation app, and most on-device replays. A full functionality test on a Pixel 5
(Adreno 620) later is the one exception the policy allows.

Diagnostic-only results (maintainer material; not in the consumer AGENT-README):
- **The x64 reference-oracle import is not supported on Adreno 640.** This is
  `CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2`, which the image gates select when they import a glibc
  reference. Object motion fails with SVM error 8 under it (item 2).
- **On-device replays of captured command streams exceed 3x** for these captures: lighting (lighting_mis,
  broad_lighting), overlapping and camera-inside closed volumes, Linux triangle captures tri1-5 and Linux terminator
  captures term4-9. These pass on the Pixel: the precision shadow replays, the volume replays (absorption, isotropic,
  forward, backward, closed-single), tri0 and term0-3.
- **The volume-boundary malformed-input (compaction) guard case exceeds 3x:** 19.2 s against a 19 s cutoff
  (`CODEBRIX_VOLUME_COMPACTION_CASE=1`). The volume-boundary state checks pass.

Compile times on the Pixel (recorded jobs; item 7). Every job stayed on the full tier, and the slow entries were
warnings only:
- node-render `prepare_surface`: 119.7 s;
- object motion: `intersect_closest` 85 s, `prepare_shader_data` 58 s, `prepare_surface` 56 s;
- deformation motion: `prepare_surface` 54 s;
- lighting: `shade_surface` 27-32 s;
- closed volumes: `shade_volume` 29-30 s;
- glass: `shade_surface` 24 s;
- camera motion: `init_camera` 27 s.
Jobs stopped at the cutoff left no pulled pipeline log. Under the 3x rule, the compile time is part of each job's
wall time.


## Samsung Galaxy S20 FE 5G (Adreno 650) sweep (lane Q, 2026-10-22)

A sweep only: every completed device functionality was run once on a new device, with no product, gate,
tolerance or tier-table change and no diagnosis. Tree 3392df3d; runtime unchanged
(CodeBrix.WebGpu.Native.MitLicenseForever 1.0.290.1433; staged `libcodebrix_wgpu.so` arm64 `8113cbfa...`
hash-verified before every corpus). The runner is the merge-wave-3 tool set retargeted to this device
(`native/work/q/tools`, remote prefix `codebrix-q-`). Image and sampler gates were judged against the glibc reference
computed on Linux x64 from the S20's own dumped scene. Their replays were judged against the same reference. The
S20's bionic CPU result was recorded as the diagnostic column. The state, SVM and world gates compare against the
S20's own CPU. `principled_render` and `nodes_render` used the Linux-prepared export. All of this matches the
tablet runs.

**Device identity.**
- Device: SM-G781U1, serial RFCRB0MPHYH, Android 13 / API 33, board `kona` (Snapdragon 865), arm64-v8a,
  5.7 GB RAM.
- Build: `samsung/r8quex/r8q:13/TP1A.220624.014/G781U1UESNGYI1`.
- WebGPU adapter:
  - device `Adreno (TM) 650`, vendor `Qualcomm Technologies Inc. Adreno Vulkan Driver`, vendor id 20803,
    device id 100990978;
  - driver description `Driver Build: db7e7066a2, I1fad33e957, 1746950372 Date: 05/11/25 Compiler Version:
    EV031.32.02.10`.
- Tier: the adapter is not in the known-adapter table (`knownAdapter` null).
  - Every pipeline of every run used the full tier, reason `default` ("first run on this device: full fidelity"),
    with the unknown-mobile 20 s compile budget (`budgetSource` `unknown-mobile`).
  - Slow compiles only warned. No run changed tier or fell back to conservative.
- Init canary (opt-in, `glass_render`): passed in 1,586 ms.
- Device record: written in the documented format (status `valid`; 9 full-tier stages; no failure or breadcrumb).
  The persisted copy is under `native/work/q/runs/s20/canary-q/output/canary-glass_render/record/`.

**Sweep table.** Walls are the gate run itself, excluding the scene-dump and reference steps. Tablet walls and
results are the SM-X700's latest runs (merge waves 1-3). The host-gate and app rows count the whole tool. The
Evidence column is relative to `native/work/q/`. No job reached its timeout, which was max(600 s, 3 x the tablet
wall).

| Corpus | Job | S20 wall s | Tablet wall s | Tablet | S20 | Class | practical / strict / max (vs glibc unless "local") | Compile > 20 s | Evidence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| canary-q | canary-glass_render | 97.9 | 79.9 | PASS (glass_render, no canary run) | PASS | - | local 33 / 9.54e-07 | - | runs/s20/canary-q |
| emitter-q | emitter_sample | 22.4 | 11.3 | PASS | PASS | - | 0 / 125 / 9.06e-06 | - | runs/s20/emitter-q |
| hostcap-linux-terminator-q2 | term replays (10) | 42-368 | 17-73 | PASS | PASS 10/10 | - | readbacks 428/418/418/428/455/446/446/455/407/443; strict 0/0/0/0/27/19/19/27/8/21; max 6.2e-05 | - | runs/s20/hostcap-linux-terminator-q2 |
| hostcap-linux-triangle-q2 | tri replays (6) | 44-367 | 22-88 | PASS | PASS 6/6 | - | readbacks 289/417/415/473/415/464; strict 12/0/12/233/5/237; max 1.79e-06 | - | runs/s20/hostcap-linux-triangle-q2 |
| lighting-fc | feature_combination | 91.3 | 42.8 | PASS | PASS | - | 0 / 1179 / 6.02e-06 | init_camera 22 | runs/s20/lighting-fc |
| lighting-fc | feature_combination replays (2) | 72-72 | 28-28 | PASS | PASS 2/2 | - | readbacks 408/461; strict 12/9; max 2.41e-06 | - | runs/s20/lighting-fc |
| lighting-q | lighting_mis | 87.4 | 33.4 | PASS | PASS | - | 0 / 1057 / 6.08e-06 | shade_surface 27 | runs/s20/lighting-q |
| lighting-q | broad_lighting | 174.9 | 68.3 | PASS | PASS | - | 0 / 951 / 3.81e-05 | shade_surface 27, shade_surface 27 | runs/s20/lighting-q |
| lighting-q | lighting_mis replays (2) | 46-49 | - | not run on tablet | PASS 2/2 | - | readbacks 414/450; strict 0/0; max 1.19e-07 | - | runs/s20/lighting-q |
| lighting-q | broad_lighting replays (2) | 45-46 | 20-20 | PASS | PASS 2/2 | - | readbacks 414/450; strict 0/13; max 4.17e-07 | - | runs/s20/lighting-q |
| materials-nr | nodes_render | 14.0 | 153.2 | FAIL pixel 6720 (item 9) | FAIL | device lost | - | - | runs/s20/materials-nr |
| materials-nr | nodes-replay | - | - | not run (source failed) | FAIL | not run: source job failed | - | - | runs/s20/materials-nr |
| materials-nsvm | nodes_svm | 19.2 | 879.2 | FAIL typed 2D noise (item 9) | FAIL | device lost | - | - | runs/s20/materials-nsvm |
| materials-nw | nodes_world | 6.1 | 509.8 | PASS | FAIL | numerical practical (GPU kernel reported invalid data) | - | - | runs/s20/materials-nw |
| materials-nwiso | nodes_world | 6.1 | 509.8 | PASS | FAIL | numerical practical (GPU kernel reported invalid data) | - | - | runs/s20/materials-nwiso |
| materials-pr | principled_svm | 152.0 | 71.2 | FAIL device lost (item 8) | FAIL | numerical practical | - | - | runs/s20/materials-pr |
| materials-pr | principled_bounce | 251.6 | 26.3 | FAIL device lost (item 8) | FAIL | numerical practical (GPU kernel reported invalid data) | - | prepare_surface 152, shade_surface 68 | runs/s20/materials-pr |
| materials-pr | principled_render | 255.9 | 28.7 | FAIL device lost (item 8) | FAIL | numerical practical (GPU kernel reported invalid data) | - | prepare_surface 151, shade_surface 68 | runs/s20/materials-pr |
| materials-pr | principled-replay | - | - | not run (source failed) | FAIL | not run: source job failed | - | - | runs/s20/materials-pr |
| motion-q | object-moving-images | 194.1 | 84.9 | PASS | FAIL | numerical practical (GPU kernel reported invalid data) | - | intersect_closest 74, prepare_shader_data 43 | runs/s20/motion-q |
| motion-q | deforming-moving-images | 84.0 | 110.8 | PASS | FAIL | numerical practical (GPU kernel reported invalid data) | - | prepare_surface 43 | runs/s20/motion-q |
| motion-q | camera-static | 9.1 | 7.9 | PASS | PASS | - | local 0 / 0 | - | runs/s20/motion-q |
| motion-q | camera-motion | 29.3 | 14.2 | PASS | PASS | - | local 2818 / 0 | init_camera 20 | runs/s20/motion-q |
| motion-q | object replays (1) | - | 67-67 | PASS | not run 1/1 (source failed) | not run: source job failed | - | - | runs/s20/motion-q |
| motion-q | deforming replays (1) | - | 30-30 | PASS | not run 1/1 (source failed) | not run: source job failed | - | - | runs/s20/motion-q |
| precision-q | closest | 33.1 | 21.4 | PASS | PASS | - | local 0 / 0 | - | runs/s20/precision-q |
| precision-q | shadow | 12.8 | 16.2 | PASS | PASS | - | local 0 / 5.96e-08 | - | runs/s20/precision-q |
| precision-q | shadow replays (2) | 2-2 | 2-2 | PASS | PASS 2/2 | - | readbacks 4/4; strict 0/0; max 5.96e-08 | - | runs/s20/precision-q |
| regression-q | glass_render | 95.7 | 79.9 | PASS | PASS | - | 0 / 100 / 1.91e-06 | - | runs/s20/regression-q |
| regression-q | lighting_mis | 63.4 | 33.4 | PASS | PASS | - | 0 / 1057 / 6.08e-06 | - | runs/s20/regression-q |
| regression-q | transparent_lighting | 46.9 | 106.9 | PASS | FAIL | device lost | - | - | runs/s20/regression-q |
| spec-refusal-q | glass_render-spec | 101.0 | 76.8 | PASS | PASS | - | local 33 / 9.54e-07 | - | runs/s20/spec-refusal-q |
| spec-refusal-q | glass_render-nospec-refused | 0.3 | 0.3 | PASS (refused) | PASS | - | - | - | runs/s20/spec-refusal-q |
| terminator-q | shadow_terminator | 421.2 | 147.4 | PASS | PASS | - | 0 / 120 / 6.2e-05 | intersect_closest 75, intersect_shadow 56 | runs/s20/terminator-q |
| terminator-q | terminator replays (10) | 28-376 | 15-68 | PASS | PASS 10/10 | - | readbacks 428/418/418/428/455/446/446/455/407/443; strict 0/0/0/0/27/19/19/27/8/20; max 6.2e-05 | - | runs/s20/terminator-q |
| transparent-iso | transparent_shadow | 10.2 | 16.1 | PASS | FAIL | numerical practical (GPU kernel reported invalid data) | - | - | runs/s20/transparent-iso |
| transparent-iso | transparent-shadow replays (2) | - | 4-4 | PASS | not run 2/2 (source failed) | not run: source job failed | - | - | runs/s20/transparent-iso |
| transparent-q | transparent_shadow | 10.4 | 16.1 | PASS | FAIL | numerical practical (GPU kernel reported invalid data) | - | - | runs/s20/transparent-q |
| transparent-q | transparent_lighting | 46.8 | 106.9 | PASS | FAIL | device lost | - | - | runs/s20/transparent-q |
| transparent-q | transparent_lighting replays (8) | - | 24-32 | PASS | not run 8/8 (source failed) | not run: source job failed | - | - | runs/s20/transparent-q |
| transparent-q | transparent-shadow replays (2) | - | 4-4 | PASS | not run 2/2 (source failed) | not run: source job failed | - | - | runs/s20/transparent-q |
| triangle-q | triangle_sample | 80.1 | 25.8 | FAIL 2 practical (sample 3133) | PASS | - | 0 / 865 / 0.000488 | - | runs/s20/triangle-q |
| triangle-q | surface | 141.3 | 97.4 | PASS | PASS | - | local 1244 / 3.81e-06 | - | runs/s20/triangle-q |
| triangle-q | triangle_lighting | 472.9 | 159.0 | PASS | PASS | - | 0 / 490 / 1.79e-06 | shade_surface_light 107, intersect_closest 75 | runs/s20/triangle-q |
| triangle-q | triangle_lighting replays (6) | 43-356 | 21-87 | PASS | PASS 6/6 | - | readbacks 289/417/415/473/415/464; strict 12/0/6/233/8/231; max 1.79e-06 | - | runs/s20/triangle-q |
| volume-ci | closed-inside | 281.5 | 302.9 | PASS | PASS | - | local 1788 / 1.53e-05 | shade_volume 21 | runs/s20/volume-ci |
| volume-ci | closed replays (1) | 72-72 | 34-34 | PASS | PASS 1/1 | - | readbacks 1116; strict 1788; max 1.53e-05 | - | runs/s20/volume-ci |
| volume-co | closed-overlap | 293.9 | 319.9 | PASS | PASS | - | local 857 / 3.05e-05 | shade_volume 20 | runs/s20/volume-co |
| volume-co | closed replays (1) | 71-71 | 34-34 | PASS | PASS 1/1 | - | readbacks 1192; strict 857; max 3.05e-05 | - | runs/s20/volume-co |
| volume-cs | closed-single | 196.5 | 214.4 | PASS | PASS | - | local 608 / 3.05e-05 | - | runs/s20/volume-cs |
| volume-cs | closed replays (1) | 40-40 | 22-22 | PASS | PASS 1/1 | - | readbacks 838; strict 608; max 3.05e-05 | - | runs/s20/volume-cs |
| volume-q | volume-state | 19.4 | 13.2 | PASS | PASS | - | local 8551 / 0.00013 | - | runs/s20/volume-q |
| volume-q | volume-absorption | 124.4 | 120.8 | PASS | PASS | - | local 552 / 2.29e-05 | - | runs/s20/volume-q |
| volume-q | volume-isotropic | 179.0 | 172.0 | PASS | PASS | - | local 1439 / 2.29e-05 | - | runs/s20/volume-q |
| volume-q | volume-forward | 220.6 | 170.8 | PASS | PASS | - | local 1472 / 3.62e-05 | - | runs/s20/volume-q |
| volume-q | volume-backward | 219.1 | 171.7 | PASS | PASS | - | local 1382 / 2.29e-05 | - | runs/s20/volume-q |
| volume-q | boundary-state | 83.2 | 32.4 | PASS | PASS | - | local 6492 / 0.000244 | shade_surface 24 | runs/s20/volume-q |
| volume-q | boundary-compaction-guard | 21.6 | 6.4 | PASS | PASS | - | local 0 / 0 | - | runs/s20/volume-q |
| volume-q | volume replays (4) | 55-56 | 20-21 | PASS | PASS 4/4 | - | readbacks 464/672/664/664; strict 552/1439/1472/1382; max 3.62e-05 | - | runs/s20/volume-q |
| host-gate | android-host-gate | 136 | 62.0 | PASS 48 exports (wall from file times) | PASS | - | 48 exports, 1579 films, 0 practical, 0 required strict, max 1.43e-05 (cpu/cpu-exit/reload/stress/gpu/gpu-exit all rc 0) | - | device/codebrix-q-host-gate (log device/android-host-gate.log) |
| app | app-webgpu | 379 | 173.0 | PASS 0 practical | PASS | - | 3 scenes vs Linux glibc films: 0 practical, 921 strict, max 1.38e-05; tier full; cancellation ok=True; capability warning: pipeline 'shade_surface_light' took 53882 ms, over the 20000 ms compile budget (full tier); first-use latency is degraded on this driver | shade_surface_light 54 | android-app/webgpu-s20 (log device/app-s20.log) |

The merge-wave-3 Linux captures could not be replayed as they were. merge3's scratch cleanup had deleted their
`run.arena.bin` inputs, so the first hostcap attempt stopped at the first push. That was a harness input problem, not
a device result. The captures were re-recorded on Linux in this worktree (`triangle_lighting_gate.py` and
`shadow_terminator_gate.py`, both pass) and replayed as `hostcap-*-q2`. `transparent_shadow` and `nodes_world` each ran
directly after a device-lost process, so each was repeated once in isolation (`transparent-iso`, `materials-nwiso`;
fresh stage, 60 s idle). Both reproduce.

**Differs from the tablet (SM-X700, Adreno 730).**
- These pass on the tablet and fail on the S20:
  - `transparent_lighting` (regression and transparent corpora): the device is lost in mode 0
    (`wgpuQueueSubmit: Parent device is lost`, exit 134). Its 8 replays did not run.
  - `transparent_shadow`: the kernel reports invalid data, mask 1. Its 2 replays did not run.
  - The object- and deforming-motion images: SVM error 8 (`invalid/uninitialized SVM stack`). Their replays did not
    run. Camera static and motion pass.
  - `nodes_world`: SVM error 8 at world 0.
- `triangle_sample` passes on the S20 (0 practical, 865 strict) and fails on the tablet (open item 1). The S20's own
  bionic CPU differs from glibc there by 72 practical values.
- These fail on both devices, in different ways:
  - Principled SVM, bounce and render: SVM error 8 on the S20; on the tablet the device is lost (open item 8).
  - `nodes_svm`: the S20 loses the device creating `surface_svm_probe`; on the tablet the typed 2D noise program
    fails (item 9).
  - `nodes_render`: the S20 loses the device creating `prepare_surface`; on the tablet image component 6720 fails
    (item 9).
- Speed: the volume renders take 0.9-1.3 x the tablet's wall. Triangle, lighting, terminator, boundary-state and
  replay jobs take 2-6 x.
- Compile times: compiles over the 20 s unknown-mobile budget (warnings only) reached:
  - Principled `prepare_surface` 152 s;
  - emissive-triangle `shade_surface_light` 107 s;
  - motion and terminator `intersect_closest` 75 s;
  - `shade_surface_light` 54 s in the managed app (reported as its capability warning).
- The SVM error 8 failures (motion images, node world, Principled) have the same signature as the Adreno 640 items 2
  and 10. This is an observation, not a diagnosis.

The S20 was left with no `codebrix-q-*` folders, no lane Q app and no codebrix process. Folders and packages that were
on the device before this sweep (`codebrix-ncdbg`, four `com.codebrix.*` test apps) were not touched.

### S20 rerun on the merged tree (merge wave 4, 2026-10-22)

Lane Q's failing jobs, rerun once each on the merge-wave-4 tree (lanes L, S, P), one job per run, timeout max(600 s,
3 x the merge-wave-4 Samsung wall), same reference flow as the tablet (device-scene glibc). Adapter "Adreno (TM) 650",
unknown to the tier table (full tier by default, 20 s unknown-mobile compile budget); the table was not changed.
Record only; nothing was fixed. Evidence: `native/work/merge4/runs/s20/`.

| Job | Timeout s | S20 wall s | Result (first error line) |
| --- | --- | --- | --- |
| transparent_lighting | 600 | 47.5 | FAIL: `Parent device is lost` (8 replays not run) |
| transparent_shadow | 600 | 11.0 | FAIL: invalid data (mask 1): invalid state/data |
| object-moving-images | 600 | 110.9 | FAIL: lighting stage, mask 8 (invalid/uninitialized SVM stack) |
| deforming-moving-images | 600 | 82.7 | FAIL: lighting stage, mask 8 (invalid/uninitialized SVM stack) |
| nodes_world | 1452 | 6.2 | FAIL: compiled world 0, mask 8 (invalid/uninitialized SVM stack) |
| principled_svm | 600 | 401.1 | PASS |
| principled_bounce | 915 | 915.3 | TIMEOUT at the cutoff |
| principled_render | 600 | 233.1 | FAIL: stage 40 `path.mis_ray_pdf` 1751.469 against 1747.274 (as the Samsung) |
| nodes_svm | 600 | - | FAIL: the scene-dump pass lost the device (`wgpuDeviceCreateComputePipeline: Parent device is lost`) |
| nodes_render | 600 | 17.2 | FAIL: `wgpuDeviceCreateComputePipeline: Parent device is lost` |

principled_svm now passes on the S20 (it failed in lane Q's sweep on 3392df3d; the merged tree adds lane S's arena
stack). The SVM-stack (mask 8) failures of motion and node worlds remain on the merged tree.

## Pipeline cache

The device keeps the driver's compiled pipelines on disk through the runtime's cache exports, on adapters the runtime
offers them on (Vulkan: Linux and Android; macOS on Intel and Windows on Direct3D 12 report `not-offered`). Consumer
contract: `native/host/ABI.md` "Pipeline cache". Code: `native/cycles/pipeline_cache.{h,cpp}`. Gate:
`native/tools/pipeline_cache_gate.py`.

Fingerprint mode (`CODEBRIX_CYCLES_FINGERPRINT`) uses no cache, whatever is configured: its stub pipelines are nothing to keep and a fingerprint must not depend on a cache's contents. It reports `fingerprint-mode`, in the device report and in the fingerprint file's `pipelineCache`.

**One file per pipeline.** `<directory>/<adapter key>/<first 32 hex digits of the SHA-256 of WGSL + NUL + entry>.bin`. The
adapter key is `wgpuCodebrixAdapterGetPipelineCacheKey`'s, so adapters never share a folder. The runtime's cache object
is created from the file just before that pipeline, chained into its creation and released after it. A single file for an
adapter was built first and dropped: at 0.8-1.3 MB per pipeline on Intel, a whole corpus over 1 GB, every process would
read and hash all of it, every miss would rewrite all of it and processes sharing a directory would lose each other's work.

**File.** `CBCPLC01`, key bytes, runtime bytes, data bytes (native order), SHA-256 of the data in hex, the key, the
runtime (`webgpu_runtime_version`), the runtime's data. wgpu-core's own header checks adapter, driver and sizes but not
the driver's bytes, which go to `vkCreatePipelineCache`, so the hash is what protects the driver from a damaged file.

| File state | Result (never an error to the consumer) | `ignored` counter |
| --- | --- | --- |
| absent | compile, save | none |
| short, extended, bad magic, bad hash | ignored, compile, replace | `damaged` |
| another key or runtime in our header | ignored, compile, replace | `otherAdapter`, `otherRuntime` |
| another adapter in wgpu-core's header (a validation error even with `fallback`) | the error is caught in a scope, compile, replace | `rejected` |
| another driver, wgpu-core truncated or corrupt | `fallback` gives an empty cache, compile, replace | `outdated` |

A directory that cannot be used leaves the device uncached (`directory-unavailable`). A pipeline creation that fails
through a cache is repeated without one and the device stops caching (`faulted`). A process that dies while creating a
pipeline removes that pipeline's file, in the crash handler, so a driver that fails on its own cached data cannot fail again
on every run. The gate proves each case on each device with one process per scenario; the test hooks are
`CODEBRIX_CYCLES_TEST_PIPELINE_CACHE=invalid` and the existing `CODEBRIX_CYCLES_TEST_CRASH_PIPELINE`.

**When data is saved, and what it costs.** At once after a pipeline the driver added data for: the temporary file
`<file>.<pid>.<n>.tmp`, then a rename, so another process sees the old file or the whole new one. No `fsync`: after power
loss a short file fails the hash and is rebuilt. A hit writes nothing but the file's time (for the size limit). A
temporary left by a dead process is removed by the next device once it is an hour old. Two processes compiling the same
pipeline both write it and the last rename wins; they hold the same pipeline, so nothing is lost.

**What counts as a hit.** The runtime does not say whether the driver took a pipeline from the cache, so the size of the
cache's data decides: a compiled pipeline adds its key, header and code. The size is compared with a slack of 64 bytes
(`order_slack_bytes`), because Mesa's RADV writes a pipeline's two entries in either order, each padded to 8 bytes: after a
load the size moves by 4 or 8 bytes with every entry bit for bit the same (97 files compared on an AMD FirePro D500, 39 in the
other order, none with another entry). With an exact comparison such hits were reported as misses and `outdated`, and their
files were rewritten; nothing was compiled again. The gate also puts another pipeline's data in a pipeline's file: a miss.

**Size.** `maxBytes`, 1 GiB per adapter folder: when a save takes the folder over it, the least recently used pipelines
go first. One pipeline over the limit is not kept. `CODEBRIX_CYCLES_PIPELINE_CACHE_MAX_BYTES` overrides it (the gate;
validation runners, whose corpus is larger on Intel).

**Environment (gates and runners; the host sets neither).** `CODEBRIX_CYCLES_PIPELINE_CACHE=off`;
`CODEBRIX_CYCLES_PIPELINE_CACHE_DIR=<dir>`, which beats the API switch. The pipeline log adds `cacheHit`.

**Known state in tests.** See MAINTAINER-README "PIPELINE CACHE": gate programs have no cache unless a run asks, and the
oracle runner, the GPU C consumers and the managed tests turn it off.

**Linux measurements** (Intel UHD ADL-S, Mesa 25.0.7, a shared machine, so walls are indicative; a fresh Mesa cache for
every run, so only this cache can make a warm run warm). Cold = an empty cache, warm = the cache the cold run filled:

| Scene | Pipelines | Wall cold / warm s | Compile cold / warm s | Cache files / MB |
| --- | --- | --- | --- | --- |
| starter/diffuse-triangle | 8 | 17.2 / 0.5 | 16.68 / 0.06 | 9 / 8.2 |
| linux-gates/broad-lighting-0 | 10 | 25.7 / 2.8 | 23.75 / 0.08 | 11 / 10.6 |
| sampling/adaptive-auto | 14 | 33.9 / 2.2 | 30.61 / 0.09 | 15 / 11.9 |
| shadow-catcher/catcher-point-light | 15 | 31.0 / 2.2 | 28.64 / 0.10 | 16 / 12.7 |
| combinations/camera-motion-ao-node | 12 | 33.4 / 1.0 | 32.35 / 0.09 | 13 / 13.0 |
| volumes/absorption-point | 18 | 70.2 / 4.8 | 61.35 / 0.16 | 19 / 23.7 |

A full save of volumes/absorption-point cost 75 ms over its 51 s of compiling (19 files, 23.7 MB), a full load 101 ms.

The same on an AMD FirePro D500 (Tahiti, RADV, Mesa 25.0.7), whose cached pipelines are much smaller:

| Scene | Pipelines | Wall cold / warm s | Compile cold / warm s | Cache files / MB |
| --- | --- | --- | --- | --- |
| starter/diffuse-triangle | 9 | 14.9 / 1.3 | 13.63 / 0.12 | 10 / 0.8 |
| linux-gates/broad-lighting-0 | 11 | 23.8 / 1.6 | 22.09 / 0.13 | 12 / 1.0 |
| sampling/adaptive-auto | 15 | 23.9 / 5.3 | 19.10 / 0.17 | 16 / 1.1 |
| shadow-catcher/catcher-point-light | 15 | 24.6 / 4.0 | 20.59 / 0.17 | 16 / 1.0 |
| combinations/camera-motion-ao-node | 13 | 29.5 / 2.0 | 27.31 / 0.15 | 14 / 1.2 |
| volumes/absorption-point | 19 | 48.2 / 7.6 | 40.25 / 0.17 | 20 / 1.8 |

**A hit gives what a cold compile gives.** `shader_data` gate: cold and warm stdout identical (integers, float errors).
`glass_render` gate: the GPU film repeats and warm has the same bits as cold. Oracle films are not bit-repeatable, even
between the repeats of one process, so they are judged against a control of the same binary, with the compiled text
identical byte for byte. Same film of two cold runs, as strict differences and largest difference, film-0 then film-1
(no practical failure anywhere):

| Scene | Warm against cold | Cold against cold | First against second film of cold runs |
| --- | --- | --- | --- |
| starter/diffuse-triangle | 0, 3.0e-8; 0, 3.0e-8 | 0, 3.0e-8; 0, 3.0e-8 | 0, up to 3.0e-8 |
| linux-gates/broad-lighting-0 | 0, 7.5e-9; 0, 1.5e-8 | 0, 1.5e-8; 0, 7.5e-9 | 0, up to 1.5e-8 |
| sampling/adaptive-auto | 73, 1.1e-5; 4, 1.8e-7 | 0, 1.0e-7; 2, 1.8e-7 | 101-106, 4.6e-5 |
| shadow-catcher/catcher-point-light | 9, 7.2e-7; 1, 4.8e-7 | 1, 2.4e-7; 0, 2.4e-7 | 6-9, 7.2e-7 |
| combinations/camera-motion-ao-node | 0, 3.0e-8; 0, 6.0e-8 | 0, 6.0e-8; 0, 6.0e-8 | 0, 6.0e-8 |
| volumes/absorption-point | 0, 1.5e-8; 0, 1.5e-8 | 0, 1.5e-8; 0, 1.5e-8 | 0, up to 1.5e-8 |

The first film of a warm process in sampling/adaptive-auto and shadow-catcher/catcher-point-light differs from a cold
first film by more than two cold first films differ from each other. The cache is not the cause: with no pipeline cache at
all, the same scenes rendered with a warm Mesa cache differ from a cold Mesa cache by as much (adaptive-auto 112 strict,
1.9e-5; catcher 6 strict, 4.8e-7) and from a warm run with this cache by the ordinary amount (catcher 0 and 1 strict;
adaptive-auto 1 strict against one warm-Mesa run, 96 against another, whose first films also differ from each other by 91).
So it comes with a first render that compiles nothing. INFERENCE: the render scheduler sizes its work from measured
times (`integrator/render_scheduler.cpp`), so compile time changes the work chunks of the first render, and the second
render of any process, which compiles nothing either, is the same kind of render (the last column). The gate's pool for
"no larger than the control" therefore holds both columns; the same-film verdict is recorded beside it in `status.json`.
A film whose differences all meet the strict criterion counts as within the control: below it the largest difference is
rounding noise (`linux-gates/broad-lighting-0` read 1.49e-8 against a pool of 1.12e-8 once, and the pool itself reaches
1.49e-8 in other runs of the same binary). The comparison applies from the strict criterion up, to the largest difference only:
the number of values past strict moves between runs of one binary (5 to 8 on `shadow-catcher/catcher-point-light`) and is not
compared. The practical check is unchanged.

**Device measurements.** Tablet (Adreno 730) and HP (Intel Xe, Mesa 24.0.8). Each cell: wall cold / warm s; compile cold / warm s;
cache MB. Both devices keep this cache, including the HP, whose driver has no disk cache of its own. Warm compiled nothing:
every pipeline of every scene was a hit. All safety scenarios pass on both, and without a directory both render uncached
(`no-directory`). `shader_data` stdout is identical cold and warm; `glass_render`'s film repeats and warm has the same bits.
The oracle films meet the same rule as on Linux: 0 practical, within the control.

| Scene | Tablet | HP |
| --- | --- | --- |
| starter/diffuse-triangle | 11.2 / 0.7; 10.46 / 0.07; 1.0 | 25.7 / 0.6; 24.98 / 0.07; 7.3 |
| linux-gates/broad-lighting-0 | 20.0 / 1.3; 18.79 / 0.08; 1.3 | 42.7 / 1.1; 41.48 / 0.09; 9.5 |
| sampling/adaptive-auto | 29.6 / 6.6; 22.67 / 0.1; 1.5 | 63.1 / 4.3; 58.6 / 0.1; 10.6 |
| shadow-catcher/catcher-point-light | 27.9 / 4.8; 22.82 / 0.11; 1.6 | 51.6 / 3.3; 48.08 / 0.11; 11.3 |
| combinations/camera-motion-ao-node | 28.4 / 2.0; 26.28 / 0.12; 1.7 | 60.1 / 1.6; 58.44 / 0.11; 11.6 |
| volumes/absorption-point | 71.3 / 17.9; 54.0 / 0.16; 2.9 | 119.4 / 10.7; 107.1 / 0.19; 21.2 |
| volumes/ray-marching-heterogeneous-equiangular | 211.4 / 20.1; 189.3 / 0.18; 3.4 | not run |

The tablet's marching entry `shade_volume_ray_marching` (`volumes/ray-marching-heterogeneous-equiangular`): 101.8 s cold in
this run (77-83 s in earlier runs), 0.02 s warm. Costs on volumes/absorption-point: saving 19 files 23 ms
on the tablet (2.9 MB, 54 s compile), 110 ms on the HP (21.2 MB, 107 s compile); loading them 37 ms and 133 ms.

### Driver caches below it (measured before the cache existed)

Each driver's own cache, measured with the runtime and binaries of that time, when the host had no cache. Evidence: `native/work/zc-pipeline-cache/` (`runs/linux-seeded/results.json`,
`audit/probe-*.txt`, `audit/driver-cache-strings.txt`).

Linux, Intel UHD ADL-S, Mesa 25.0.7: Mesa's on-disk cache serves every pipeline. Cold = fresh
`MESA_SHADER_CACHE_DIR`, warm = the same directory again, disabled = `MESA_SHADER_CACHE_DISABLE=true`. The GPU film
is bit-identical in all three runs and equal to the reference film.

| Gate | Cold wall / compile s | Warm wall / compile s | Disabled wall / compile s | Cache size | GPU film |
| --- | --- | --- | --- | --- | --- |
| glass_render | 44.4 / 22.6 | 27.7 / 0.022 | 43.9 / 21.7 | 4.25 MB | `db8e84f9…` all three |
| principled_render | 65.0 / 47.7 | 16.5 / 0.025 | 61.4 / 44.8 | 5.67 MB | `fd3a7f2b…` all three |
| nodes_render | 53.8 / 39.6 | 16.4 / 0.027 | 52.5 / 38.4 | 5.21 MB | `b9d1da3f…` all three |
| host ABI consumer test (gpu, 59 pipelines) | 51.5 / 49.7 | 1.8 / 0.127 | - | - | not reproducible run to run (atomic accumulation; differs between the two warm runs too) |

The largest single pipeline (Principled `prepare_surface`) drops from 18.9 s to 4 ms. Every merge-report wall on
Linux is cold, because the runners give each run a fresh scratch cache.

HP, Intel Xe TGL GT2, Mesa 24.0.8 (Bliss OS): no driver cache. With `MESA_SHADER_CACHE_DIR` or `XDG_CACHE_HOME`
pointing at a writable directory the driver writes nothing and a repeated compile costs the same (probe: 4.6 ms
each time; the Linux control drops 5.4 ms to 0.2 ms and writes the database). The driver binary lacks the
`MESA_SHADER_CACHE_DISABLE` check, so the runners' `MESA_SHADER_CACHE_DISABLE=true` changes nothing there. Merge-4
cold walls are therefore also every-run walls: glass_render 70.7 s (35.7 s compile), principled_render 152.7 s
(118.7 s), nodes_render 111.8 s (77.4 s), principled_bounce 930.7 s (916.5 s, of which 800 s re-compile the same 5
pipelines on 8 fresh devices).

Samsung SM-X700, Adreno 730: no effective implicit cache seen. principled_bounce repeats identical pipelines at
full cost (252 of 290 compile seconds are repeats; `prepare_surface` 14.8-16.8 s each time), and the same
transparent_lighting `shade_surface_light` cost 8.5 s and 8.2 s in two separate processes.

## Adreno 650 lane (Samsung Galaxy S20 FE 5G, 2026-10-22)

The S20 is not a reference device. Its standard is: fix, or degrade gracefully (an explicit refusal that names the GPU
class and the feature; never a silent wrong image, a lost device or a hang). Tolerances, the runtime
(CodeBrix.WebGpu.Native.MitLicenseForever 1.0.290.1433) and the other table entries are unchanged.

**Device and adapter (as the host reports it).** SM-G781U1, Android 13 / API 33, Snapdragon 865. WebGPU adapter:
vendor `Qualcomm Technologies Inc. Adreno Vulkan Driver` (vendor id 20803 = 0x5143), device `Adreno (TM) 650` (device
id 100990978 = 0x6050002), description `Driver Build: db7e7066a2, I1fad33e957, 1746950372 Date: 05/11/25 Compiler
Version: EV031.32.02.10`. Tier report now: reason `table`, entry "Samsung Galaxy S20 FE Adreno 650", full tier,
20 s compile budget (`budgetSource` `table`, warnings only), `refusedRegion` `SVM_NODES_ANY`. Before this lane the
adapter was unknown to the table (full tier, unknown-mobile 20 s budget), so compile behaviour is unchanged.

**Root causes.** Each was localised on the S20 with instrumented builds of the failing gate; the Adreno 730 compiler
(EV031.36) compiles the same WGSL correctly. All four are miscompiles of the EV031.32 shader compiler in large entry
points; the first three have fixes with unchanged arithmetic, the fourth is refused.
1. **Dynamic vector component (error 8 in node worlds).** In `NODE_SEPARATE_VECTOR`, `v[component]` (component read
   from the bytecode) made the store to the node's output slot disappear: the decoded output offset (3) and component
   (2) were right, the slot stayed unwritten, and the next node read an uninitialized stack slot. Fix: a select chain
   (`svm_component`, `wavefront_svm.wgsl`; also the derivative variant).
2. **Second traversal stack (transparent shadows: mask 1; transparent lighting: lost device).** `intersect_shadow`
   inlines the opaque and the shadow-all traversal, each with a 192-entry private stack. The shadow-all traversal lost
   the pushed instance sentinel: with distinct failure codes per check, the failing check was `object!=NONE` on an
   instance leaf. With 63 or more transparent layers the stage reported invalid state; in the lit transparent renders
   the GPU faulted (`IOCTL_KGSL_GPU_COMMAND ... errno 35`, device lost). Fix: the shadow-all stack lives in the
   invocation's SVM arena slot (words 0-191; `intersect_shadow` evaluates no SVM program), pushes, pops and bounds
   unchanged (`wavefront_shadow_traversal.wgsl`).
3. **Per-component normalize (error 8 in motion images, x64 oracle arithmetic).** Android images judged against the
   imported glibc reference compile the x64 oracle's arithmetic (`CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2`).
   With it, object and deformation motion images lost an SVM store in the light stage. Overriding the five oracle
   constants one at a time showed that only `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE=0` (per-component division) triggers
   it: every normalize then inlines the integer `rounded_divide` three times. Fix: `surface_native_normalize` runs the
   three divisions through one `rounded_divide` body, in a loop whose bound the compiler cannot see (header word 3 after
   the error word, always 0); same quotients (`wavefront_shader_data.wgsl`).
4. **Texture, colour and utility node interpreters (refused).** At these module sizes the compiler fails in more than
   one way. (a) `Failed to link shaders ... Assertion failed: false && "PSEUDOIMUL32 must not be seen here"` (device
   lost) for the node render `prepare_surface` and the node SVM probe. Reproduced with `native/tools/compile_probe.cpp`
   on the Linux-dumped module in 11 s; a case-by-case bisection kept 12 handlers that are all needed together (a size
   or register-pressure threshold, not one construct); workgroup sizes 1 and 32 fail alike. (b) Silent wrong code in
   the world interpreter: after fix 1 and an fBM loop restructure, worlds 0-4 passed, but world 5's ramp took the error
   branch of `size<2||size>0x0fffffff` with size 256 (the same condition evaluated inside the branch is false); the
   conservative tier fails the same way. A compiler that takes false branches cannot be patched site by site, so these
   scenes are refused on this GPU class.

**Degradation.** The known-adapter table entry for `Adreno (TM) 650` names the feature region `SVM_NODES_ANY`
(noise, white noise, wave, magic, brick, Voronoi and Gabor textures; mapping, map range, mix, HSV, colour
separate/combine, ramps and curves, Fresnel/layer weight, vector rotate, blackbody, normal, object info/camera/scene
time/vector transform, light path, wavelength, wireframe, mapping derivatives). `shader_features()` refuses a scene
whose referenced shaders reach it before any pipeline compiles (as for unimplemented Principled features), with:
"WebGPU: texture, colour and utility shader nodes are not supported on Adreno (TM) 650 GPUs (this scene uses ...):
the shader compiler of this GPU class miscompiles or fails to link their shader programs; render the scene on another
GPU or on the CPU device". The WebGPU capability scope lists "texture, colour and utility shader nodes on Adreno 650
GPUs" under `renderTimeRejections`. On Linux the refusal is exercised with `CODEBRIX_CYCLES_TEST_ADAPTER` (simulated
Adreno 650: node world refused, glass render unaffected); the real Linux adapter is unaffected.

**Per-job results on the S20.** Device-scene flow (glibc x64 reference from the S20's own dumped scene), practical
`5e-5 + 2e-4*abs(ref)`, strict `1e-7 + 1e-7*abs(ref)` counted. Before = the merge-wave-4 rerun above; after = this
lane's final tree. Walls are the gate run itself.

| Job | Before | After |
| --- | --- | --- |
| transparent_shadow | FAIL, invalid data (mask 1), 11.0 s | PASS, 21.9 s (state gate: strict 0, max 1.19e-07) |
| transparent_lighting | FAIL, device lost, 47.5 s (8 replays not run) | PASS, 274 s: 0 practical, 683 strict, max 6.02e-06; 8/8 replays PASS |
| transparent-shadow replays (2) | not run | PASS 2/2 |
| object-moving-images | FAIL, mask 8, 110.9 s | PASS, 141 s: 0 practical, 1,276 strict, max 6.08e-06; 8/8 replays PASS |
| deforming-moving-images | FAIL, mask 8, 82.7 s | PASS, 222 s (final tree; 318 s in the separate replay run): 0 practical, 1,213 strict, max 6.08e-06; 8/8 replays PASS |
| nodes_world | FAIL, mask 8 at world 0, 6.2 s | refused (exit 1, message, no pipeline compiled), 0 s |
| nodes_svm | FAIL, device lost creating the probe | refused (exit 1, message, no pipeline compiled), 1 s |
| nodes_render | FAIL, device lost creating `prepare_surface`, 17.2 s | refused (exit 1, message, no pipeline compiled), 1 s |
| principled_bounce | stopped at 915 s | PASS, 1,631 s against the device CPU, as on the Samsung (strict 3,259; max 0.125 on `path.mis_ray_pdf` 840718.4, practical ratio 0.126); slow (5.3 x the Samsung's 305 s; compiles up to 125 s), not a failure under the S20 standard |
| principled_render | FAIL, stage 40 `path.mis_ray_pdf` | unchanged: FAIL, stage 40 `path.mis_ray_pdf` 1751.469 against 1747.274, 174 s (the Samsung's open item 2). Merge wave 5 (2026-10-23): stage 40 passes after lane S2's principled_rotate fix; the job now fails later, `Independent CPU image 9114 actual=1.546950 expected=1.545995`, the same failure as the Samsung (device-CPU image flow; open on both). Adreno 650 lane 2 (2026-10-23): unchanged, 301 s, 2 practical, 262 strict, max 9.54e-04 (recorded only) |
| principled_svm | PASS, 401 s | not rerun in the lane. Merge wave 5 (2026-10-23): FAIL, `Native compiled graphs SVM error mask=8 first incomplete path=119 shader=12`, 85 s. Fixed in "Adreno 650 lane 2" (the trigger was the merge-5 `principled_rotate`, not fixes 1 or 3): PASS, 413 s, strict 557, max 3.59e-06 |

Targeted regression set on the final tree: triangle_sample PASS 115 s (0 practical, 865 strict, max 4.88e-04),
surface PASS 213 s (state gate, strict 1,244, max 3.81e-06), glass_render PASS 133 s (0 practical, 100 strict, max
1.91e-06), lighting_mis PASS 87 s (0 practical, 1,057 strict, max 6.08e-06).

**Linux (reference) on the final tree.** Fresh Linux build; all-lanes PASS (1,274 s), host gate PASS, device-tier
gate PASS (31 scenarios), transparent-shadow gate PASS, node gate PASS (1,797 s; all 176 films bit-identical to merge
wave 4, node render `b9d1da3f...`), Principled gate PASS (802 s; all 44 films bit-identical, `fd3a7f2b...`); glass film `db8e84f9...` unchanged; in all-lanes 263 films are
bit-identical to merge wave 4 and 17 differ, all in atomic-accumulation cases whose own repeat differs within a run.
Intel compile envelope on the transparent-lighting and node-render modules: worst 46,790 (`prepare_surface`, node
render; it was 48,438 before fix 3), every entry below 60,000.

Evidence (lane worktree `native/work/a650-s20/`): `runs/s20/*-v3*` and `runs/s20/pixel-motion-v4def` (final S20
runs), `runs/s20/*-v1*` (first fix set), `diag/quick/` (instrumented runs, `index.txt`), `diag/probe-results.jsonl`
and `diag/bisect-nr/` (compile bisection), `validation/v2-*` (Linux).

### Adreno 650 lane 2 (2026-10-23)

**Principled SVM regression (error 8), fixed.** At merge wave 5 the S20's `principled_svm` failed with
`Native compiled graphs SVM error mask=8 first incomplete path=119 shader=12` (it passed at merge wave 4). The probe
module the S20 compiled at merge wave 5 differs from merge wave 4's only in four places: `precise_disk_sincos_pair`
and the non-contractible `principled_rotate` (lane S2), the per-component normalize of fix 3 (dead under the device's
own arithmetic, which this gate uses) and the unused `svm_component` of fix 1. The feature-mask widening and the
shared-device change of merge wave 5 left the module text unchanged. Arena replays of the failing capture on the
S20 (the captured buffers, with only the module text changed) located the trigger:

| Module variant | S20 replay |
| --- | --- |
| merge wave 5 as shipped | error 8, paths 119-135 and later groups wrong |
| merge wave 4 | error word 0, 0 practical |
| merge wave 5 without fix 3's loop | error 8 |
| merge wave 5 with S2's reduction kept and the old contractible rotation | error word 0, 0 practical |
| merge wave 5 with the old reduction and S2's rotation | error 8 |

The rotation computes each output row as `rounded_add(rounded_add(e0*x,e1*y),e2*z)` with nine entries
`e=rounded_add(u,v)`: fifteen inlined copies of the integer `rounded_add` body, and with them the Adreno 650 compiler
(EV031.32.02.10) dropped an SVM store in the probe. This is the same class of failure as fix 3. **Fix:**
`principled_rotate` (`wavefront_svm_microfacet.wgsl`) evaluates the three rows through one body in a loop. The loop
bound is opaque to the compiler (header word 3 after the error word, always 0; a larger value would only add
iterations that write nothing). The sums and their order are unchanged. A first variant, all fifteen sums through a
single `rounded_add` in one 15-step loop, fixed the probe but made the S20's `transparent_shadow` fail with mask 8
(the shadow module contains the same function). It was not kept. The three-row form passes both.

**S20, final tree** (device-scene flow, glibc x64 reference from the S20's own scene; practical
`5e-5 + 2e-4*abs(ref)`, strict counted): principled_svm PASS 413 s (20 graphs, strict 557, max 3.59e-06);
principled_bounce PASS 486 s (device CPU, strict 2,796, max 0.125, compiles up to 133 s);
transparent_lighting PASS 194 s (0 / 683 / 6.02e-06), replays 8/8; transparent_shadow PASS 18 s, replays 2/2;
object-moving-images PASS 199 s (0 / 1,276 / 6.08e-06), replays 8/8; deforming-moving-images PASS 320 s
(0 / 1,213 / 6.08e-06), replays 8/8; triangle_sample PASS 80 s (0 / 865 / 4.88e-04); surface PASS 45 s (strict
1,244); glass_render PASS 97 s (0 / 100 / 1.91e-06); lighting_mis PASS 64 s (0 / 1,057 / 6.08e-06). The node
refusals are still exact: nodes_world, nodes_svm and nodes_render exit 1 with the message, and no pipeline is
compiled. principled_render still fails at image component 9114 (1.546950 against 1.545995; 2 practical, 262
strict), the tablet's open item. The numbers equal merge wave 5's.

**Linux (reference).** All-lanes PASS: 259 of 280 films equal merge wave 5. The 21 that differ are in the 11
run-to-run atomic cases already listed at merge wave 5. Host gate PASS (the 12 differing files are input EXRs that
differ only in their capture-date header). Principled gate PASS: 48 of 48 films equal, GPU film `e81feb12...`. Node
gate PASS, 176 of 176 equal. Glass `db8e84f9...` and node render `b9d1da3f...` superset identity PASS. Device-tier
gate PASS (31 scenarios). Simulated Adreno 650: node world refused, glass render film unchanged. The size-guard
check passes. Intel compile envelope worst 52,047 (unchanged). The smaller module lets `SVM_NODE_WIREFRAME` fit into
a Principled superset group, so that check now runs 11 groups instead of 12, all identical. The change is in shared
WGSL: the Adreno 730 and the HP compile it too.

## Merge wave 5: device tables

Generated by `native/work/merge5/tools/device_tables.py` from each run's `results.json` (merge wave 5, part 2; the runs are frozen in `native/evidence/merge-20261023/merge5/runs/<device>/`). Wall times are device seconds per job; "Judged against" names the reference the result was judged against (glibc device-scene flow, the device's own CPU, or the source capture's CPU film).

### samsung

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-m5 | principled_svm | 119.0 | PASS | glibc, device-scene | strictFloatFailures=634, maximumAbsoluteError=3.61e-06 |
| materials-m5 | principled_bounce | 85.0 | PASS | device's own CPU / gate | strictFloatFailures=3466, maximumAbsoluteError=0.125 |
| materials-m5 | principled_render | 81.4 | FAIL (merge wave 5; PASS since lane S3, see "Samsung render images and sampler on the glibc flow"): Rendered repeat=0 sample=6 stages=127 Rendered repeat=0 sample=7 stages=145 Independent CPU image 9114 actual=1.546950 expected=1.545995 | glibc, device-scene | ; host re-judged vs glibc FAIL: practical=2 strict=267 max=0.000954 |
| materials-m5 | nodes_svm | 1500.5 | PASS | glibc, device-scene | strictFloatFailures=18450, maximumAbsoluteError=0.00195 |
| materials-m5 | nodes_world | 495.3 | PASS | device's own CPU / gate | strictFloatFailures=16242, maximumAbsoluteError=6.1e-05 |
| materials-m5 | nodes_render | 133.2 | FAIL (merge wave 5; PASS since lane S3): Rendered repeat=0 sample=6 stages=127 Rendered repeat=0 sample=7 stages=144 Independent CPU image 6720 actual=0.928481 expected=0.928078 | glibc, device-scene | ; host re-judged vs glibc FAIL: practical=1 strict=3998 max=0.000403 |
| materials-m5 | principled-replay | - | not run (source job failed; PASS since lane S3) | device's own CPU / gate |  |
| materials-m5 | nodes-replay | - | not run (source job failed; PASS since lane S3) | device's own CPU / gate |  |
| triangle-m5 | triangle_sample | 20.9 | FAIL (merge wave 5; PASS since lane S3): lorIO Info]: Color management disabled. (Specify the $OCIO environment variable to enable.) Emitter sample=3133 field=2 got=0.382186 expected=0.379992 | glibc, device-scene | ; host re-judged vs glibc FAIL: practical=2 strict=1069 max=0.00219 |
| triangle-m5 | surface | 24.1 | PASS | device's own CPU / gate | strictFloatFailures=1246, maximumAbsoluteError=3.81e-06 |
| triangle-m5 | triangle_lighting | 78.6 | PASS | glibc, device-scene | maximumAbsoluteError=1.79e-06; host re-judged vs glibc PASS: practical=0 strict=519 max=1.79e-06 |
| triangle-m5 | replay-0 | 15.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| triangle-m5 | replay-1 | 20.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=5 |
| triangle-m5 | replay-2 | 21.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.41e-07, strictImageFailures=8 |
| triangle-m5 | replay-3 | 22.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-06, strictImageFailures=235 |
| triangle-m5 | replay-4 | 21.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.73e-07, strictImageFailures=11 |
| triangle-m5 | replay-5 | 35.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-06, strictImageFailures=248 |
| emitter-m5 | emitter_sample | 7.7 | PASS | glibc, device-scene | maximumAbsoluteError=9.06e-06; host re-judged vs glibc PASS: practical=0 strict=135 max=9.06e-06 |
| lighting-m5 | lighting_mis | 29.4 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1070 max=6.08e-06 |
| lighting-m5 | broad_lighting | 56.5 | PASS | glibc, device-scene | maximumAbsoluteError=3.81e-05; host re-judged vs glibc PASS: practical=0 strict=993 max=3.81e-05 |
| lighting-m5 | lighting_mis-replay-0 | 16.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m5 | lighting_mis-replay-1 | 17.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m5 | broad_lighting-replay-0 | 16.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m5 | broad_lighting-replay-1 | 17.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.17e-07, strictImageFailures=15 |
| regression-m5 | glass_render | 63.1 | PASS | glibc, device-scene | strictImageFailures=97, strictStageFailures=1087; host re-judged vs glibc PASS: practical=0 strict=97 max=1.91e-06 |
| regression-m5 | lighting_mis | 29.9 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1070 max=6.08e-06 |
| regression-m5 | transparent_lighting | 90.8 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=693 max=6.02e-06 |
| transparent-m5 | transparent_shadow | 18.1 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-m5 | transparent_lighting | 89.6 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=693 max=6.02e-06 |
| transparent-m5 | transparent_lighting-replay-0 | 19.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m5 | transparent_lighting-replay-1 | 19.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m5 | transparent_lighting-replay-2 | 25.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=77 |
| transparent-m5 | transparent_lighting-replay-3 | 25.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.29e-06, strictImageFailures=134 |
| transparent-m5 | transparent_lighting-replay-4 | 25.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=168 |
| transparent-m5 | transparent_lighting-replay-5 | 26.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.9e-07, strictImageFailures=3 |
| transparent-m5 | transparent_lighting-replay-6 | 24.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=103 |
| transparent-m5 | transparent_lighting-replay-7 | 25.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=208 |
| transparent-m5 | transparent-shadow-replay-direct | 6.3 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m5 | transparent-shadow-replay-indexed | 6.4 | PASS | source capture CPU film | maximumAbsoluteImageError=0, strictImageFailures=0 |
| terminator-m5 | shadow_terminator | 96.0 | PASS | glibc, device-scene | maximumAbsoluteError=6.2e-05; host re-judged vs glibc PASS: practical=0 strict=124 max=6.2e-05 |
| terminator-m5 | terminator-replay-0 | 12.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-1 | 14.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-2 | 14.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-3 | 14.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-4 | 24.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| terminator-m5 | terminator-replay-5 | 24.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| terminator-m5 | terminator-replay-6 | 24.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| terminator-m5 | terminator-replay-7 | 24.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| terminator-m5 | terminator-replay-8 | 24.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.93e-05, strictImageFailures=8 |
| terminator-m5 | terminator-replay-9 | 33.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.91e-05, strictImageFailures=24 |
| spec-refusal-m5 | glass_render-spec | 62.8 | PASS | glibc, device-scene | strictImageFailures=97, strictStageFailures=1087; host re-judged vs glibc PASS: practical=0 strict=97 max=1.91e-06 |
| spec-refusal-m5 | glass_render-nospec-refused | 0.4 | PASS | expected refusal |  |
| spec-refusal-m5 | glass_render-superset-refused | 0.2 | PASS | expected refusal |  |
| hostcap-linux-triangle | tri0 | 15.4 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| hostcap-linux-triangle | tri1 | 20.6 | PASS | source capture CPU film | maximumAbsoluteImageError=1.49e-07, strictImageFailures=1 |
| hostcap-linux-triangle | tri2 | 21.1 | PASS | source capture CPU film | maximumAbsoluteImageError=6.41e-07, strictImageFailures=14 |
| hostcap-linux-triangle | tri3 | 21.7 | PASS | source capture CPU film | maximumAbsoluteImageError=1.76e-06, strictImageFailures=236 |
| hostcap-linux-triangle | tri4 | 21.4 | PASS | source capture CPU film | maximumAbsoluteImageError=3.73e-07, strictImageFailures=8 |
| hostcap-linux-triangle | tri5 | 34.7 | PASS | source capture CPU film | maximumAbsoluteImageError=2.38e-06, strictImageFailures=258 |
| hostcap-linux-terminator | term0 | 12.2 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term1 | 14.4 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term2 | 14.7 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term3 | 14.8 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term4 | 24.7 | PASS | source capture CPU film | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| hostcap-linux-terminator | term5 | 24.9 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| hostcap-linux-terminator | term6 | 25.0 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| hostcap-linux-terminator | term7 | 25.1 | PASS | source capture CPU film | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| hostcap-linux-terminator | term8 | 25.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.93e-05, strictImageFailures=8 |
| hostcap-linux-terminator | term9 | 33.6 | PASS | source capture CPU film | maximumAbsoluteImageError=2.93e-05, strictImageFailures=22 |
| pixel-motion-own | object-moving-images | 45.2 | PASS | device's own CPU / gate | maximumAbsoluteError=6.08e-06 |
| pixel-motion-own | object-stationary-images | 36.0 | PASS | device's own CPU / gate | maximumAbsoluteError=6.08e-06 |
| pixel-motion-own | object-replay-motion-0 | 30.0 | PASS | source capture CPU film | maximumAbsoluteImageError=3.58e-07, strictImageFailures=10 |
| pixel-motion-own | object-replay-motion-1 | 31.4 | PASS | source capture CPU film | maximumAbsoluteImageError=2.86e-06, strictImageFailures=26 |
| pixel-motion-own | object-replay-motion-2 | 31.4 | PASS | source capture CPU film | maximumAbsoluteImageError=2.4e-06, strictImageFailures=290 |
| pixel-motion-own | object-replay-motion-3 | 32.7 | PASS | source capture CPU film | maximumAbsoluteImageError=1.02e-07, strictImageFailures=1 |
| pixel-motion-own | object-replay-motion-4 | 31.9 | PASS | source capture CPU film | maximumAbsoluteImageError=6.08e-06, strictImageFailures=295 |
| pixel-motion-own | object-replay-motion-5 | 31.5 | PASS | source capture CPU film | maximumAbsoluteImageError=4.53e-06, strictImageFailures=59 |
| pixel-motion-own | object-replay-motion-6 | 31.9 | PASS | source capture CPU film | maximumAbsoluteImageError=6.08e-06, strictImageFailures=342 |
| pixel-motion-own | object-replay-motion-7 | 31.6 | PASS | source capture CPU film | maximumAbsoluteImageError=6.02e-06, strictImageFailures=246 |
| pixel-motion-x64 | object-moving-images | 45.8 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1306 max=6.08e-06 |
| pixel-motion-x64 | object-stationary-images | 36.9 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1157 max=6.08e-06 |
| pixel-motion-x64 | object-replay-motion-0 | 30.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.68e-06, strictImageFailures=18 |
| pixel-motion-x64 | object-replay-motion-1 | 32.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=16 |
| pixel-motion-x64 | object-replay-motion-2 | 32.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.52e-06, strictImageFailures=303 |
| pixel-motion-x64 | object-replay-motion-3 | 32.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.08e-09, strictImageFailures=0 |
| pixel-motion-x64 | object-replay-motion-4 | 32.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=302 |
| pixel-motion-x64 | object-replay-motion-5 | 32.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.29e-06, strictImageFailures=72 |
| pixel-motion-x64 | object-replay-motion-6 | 32.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=344 |
| pixel-motion-x64 | object-replay-motion-7 | 32.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=251 |

### hp

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-m5 | principled_svm | 168.7 | PASS | glibc, device-scene | strictFloatFailures=946, maximumAbsoluteError=9.54e-07 |
| materials-m5 | principled_bounce | 236.3 | PASS | device's own CPU / gate | strictFloatFailures=5234, maximumAbsoluteError=0.125 |
| materials-m5 | principled_render | 152.1 | PASS | glibc, device-scene | strictImageFailures=92, strictStageFailures=926; host re-judged vs glibc PASS: practical=0 strict=92 max=6.44e-06 |
| materials-m5 | nodes_svm | 812.7 | PASS | glibc, device-scene | strictFloatFailures=10978, maximumAbsoluteError=0.0107 |
| materials-m5 | nodes_world | 258.0 | PASS | device's own CPU / gate | strictFloatFailures=9125, maximumAbsoluteError=6.1e-05 |
| materials-m5 | nodes_render | 105.9 | PASS | glibc, device-scene | strictImageFailures=1843, strictStageFailures=3987; host re-judged vs glibc PASS: practical=0 strict=1843 max=0.000103 |
| materials-m5 | principled-replay | 120.7 | PASS | source capture CPU film | maximumAbsoluteImageError=6.44e-06, strictImageFailures=94 |
| materials-m5 | nodes-replay | 73.6 | PASS | source capture CPU film | maximumAbsoluteImageError=0.000103, strictImageFailures=1849 |
| triangle-m5 | triangle_sample | 22.9 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| triangle-m5 | surface | 39.3 | PASS | device's own CPU / gate | strictFloatFailures=1810, maximumAbsoluteError=3.81e-06 |
| triangle-m5 | triangle_lighting | 88.3 | PASS | glibc, device-scene | maximumAbsoluteError=2.32e-06; host re-judged vs glibc PASS: practical=0 strict=887 max=2.32e-06 |
| triangle-m5 | replay-0 | 37.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=9 |
| triangle-m5 | replay-1 | 45.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| triangle-m5 | replay-2 | 45.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.41e-07, strictImageFailures=14 |
| triangle-m5 | replay-3 | 46.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-06, strictImageFailures=427 |
| triangle-m5 | replay-4 | 45.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.73e-07, strictImageFailures=10 |
| triangle-m5 | replay-5 | 64.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.26e-06, strictImageFailures=427 |
| emitter-m5 | emitter_sample | 19.8 | PASS | glibc, device-scene | maximumAbsoluteError=0.00513; host re-judged vs glibc PASS: practical=0 strict=235 max=0.00513 |
| lighting-m5 | lighting_mis | 47.7 | PASS | glibc, device-scene | maximumAbsoluteError=8.34e-06; host re-judged vs glibc PASS: practical=0 strict=2681 max=8.34e-06 |
| lighting-m5 | broad_lighting | 69.4 | PASS | glibc, device-scene | maximumAbsoluteError=5.34e-05; host re-judged vs glibc PASS: practical=0 strict=1740 max=5.34e-05 |
| lighting-m5 | lighting_mis-replay-0 | 37.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=3 |
| lighting-m5 | lighting_mis-replay-1 | 38.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=11 |
| lighting-m5 | broad_lighting-replay-0 | 39.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=1 |
| lighting-m5 | broad_lighting-replay-1 | 38.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.07e-07, strictImageFailures=26 |
| regression-m5 | glass_render | 70.1 | PASS | glibc, device-scene | strictImageFailures=104, strictStageFailures=1155; host re-judged vs glibc PASS: practical=0 strict=104 max=9.54e-07 |
| regression-m5 | lighting_mis | 49.9 | PASS | glibc, device-scene | maximumAbsoluteError=8.34e-06; host re-judged vs glibc PASS: practical=0 strict=2681 max=8.34e-06 |
| regression-m5 | transparent_lighting | 77.6 | PASS | glibc, device-scene | maximumAbsoluteError=7.75e-06; host re-judged vs glibc PASS: practical=0 strict=1682 max=7.75e-06 |
| transparent-m5 | transparent_shadow | 12.7 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-m5 | transparent_lighting | 78.8 | PASS | glibc, device-scene | maximumAbsoluteError=7.75e-06; host re-judged vs glibc PASS: practical=0 strict=1682 max=7.75e-06 |
| transparent-m5 | transparent_lighting-replay-0 | 42.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.49e-07, strictImageFailures=1 |
| transparent-m5 | transparent_lighting-replay-1 | 42.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=8 |
| transparent-m5 | transparent_lighting-replay-2 | 48.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=93 |
| transparent-m5 | transparent_lighting-replay-3 | 48.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.01e-06, strictImageFailures=323 |
| transparent-m5 | transparent_lighting-replay-4 | 49.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.75e-06, strictImageFailures=435 |
| transparent-m5 | transparent_lighting-replay-5 | 49.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.75e-07, strictImageFailures=4 |
| transparent-m5 | transparent_lighting-replay-6 | 48.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.56e-06, strictImageFailures=299 |
| transparent-m5 | transparent_lighting-replay-7 | 49.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.79e-06, strictImageFailures=519 |
| transparent-m5 | transparent-shadow-replay-direct | 5.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m5 | transparent-shadow-replay-indexed | 5.9 | PASS | source capture CPU film | maximumAbsoluteImageError=7.45e-09, strictImageFailures=0 |
| terminator-m5 | shadow_terminator | 151.5 | PASS | glibc, device-scene | maximumAbsoluteError=1.53e-05; host re-judged vs glibc PASS: practical=0 strict=97 max=1.53e-05 |
| terminator-m5 | terminator-replay-0 | 31.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-1 | 40.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-2 | 40.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-3 | 40.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m5 | terminator-replay-4 | 67.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| terminator-m5 | terminator-replay-5 | 67.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| terminator-m5 | terminator-replay-6 | 67.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| terminator-m5 | terminator-replay-7 | 67.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| terminator-m5 | terminator-replay-8 | 67.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.38e-07, strictImageFailures=5 |
| terminator-m5 | terminator-replay-9 | 80.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.1e-06, strictImageFailures=12 |
| spec-refusal-m5 | glass_render-spec | 70.2 | PASS | glibc, device-scene | strictImageFailures=104, strictStageFailures=1155; host re-judged vs glibc PASS: practical=0 strict=104 max=9.54e-07 |
| spec-refusal-m5 | glass_render-nospec-refused | 0.3 | PASS | expected refusal |  |
| spec-refusal-m5 | glass_render-superset-refused | 0.2 | PASS | expected refusal |  |
| hostcap-linux-triangle | tri0 | 38.6 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=9 |
| hostcap-linux-triangle | tri1 | 47.7 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| hostcap-linux-triangle | tri2 | 48.0 | PASS | source capture CPU film | maximumAbsoluteImageError=6.41e-07, strictImageFailures=14 |
| hostcap-linux-triangle | tri3 | 47.8 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-06, strictImageFailures=430 |
| hostcap-linux-triangle | tri4 | 48.3 | PASS | source capture CPU film | maximumAbsoluteImageError=3.73e-07, strictImageFailures=10 |
| hostcap-linux-triangle | tri5 | 66.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.26e-06, strictImageFailures=425 |
| hostcap-linux-terminator | term0 | 33.1 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term1 | 41.3 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term2 | 40.8 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term3 | 41.0 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term4 | 68.7 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| hostcap-linux-terminator | term5 | 68.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| hostcap-linux-terminator | term6 | 68.5 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| hostcap-linux-terminator | term7 | 69.5 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| hostcap-linux-terminator | term8 | 70.0 | PASS | source capture CPU film | maximumAbsoluteImageError=2.38e-07, strictImageFailures=5 |
| hostcap-linux-terminator | term9 | 83.1 | PASS | source capture CPU film | maximumAbsoluteImageError=1.07e-06, strictImageFailures=17 |

### s20

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| a650-refusals-m5 | nodes_world-refused | 0.7 | PASS | expected refusal |  |
| a650-refusals-m5 | nodes_svm-refused | 0.4 | PASS | expected refusal |  |
| a650-refusals-m5 | nodes_render-refused | 0.6 | PASS | expected refusal |  |
| triangle-s20-triangle_sample | triangle_sample | 78.5 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| regression-s20-glass_render | glass_render | 95.8 | PASS | glibc, device-scene | strictImageFailures=100, strictStageFailures=1079; host re-judged vs glibc PASS: practical=0 strict=100 max=1.91e-06 |
| regression-s20-lighting_mis | lighting_mis | 63.2 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1057 max=6.08e-06 |
| triangle-s20-surface | surface | 45.2 | PASS | device's own CPU / gate | strictFloatFailures=1244, maximumAbsoluteError=3.81e-06 |
| transparent-s20-transparent_lighting | transparent_lighting | 193.7 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=683 max=6.02e-06 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-0 | 50.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-1 | 50.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-2 | 60.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=72 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-3 | 61.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.55e-06, strictImageFailures=133 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-4 | 62.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=167 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-5 | 62.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.9e-07, strictImageFailures=3 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-6 | 61.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=103 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-7 | 61.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=205 |
| transparent-s20-transparent_shadow | transparent_shadow | 16.4 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-s20-transparent_shadow | transparent-shadow-replay-direct | 11.1 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_shadow | transparent-shadow-replay-indexed | 11.0 | PASS | source capture CPU film | maximumAbsoluteImageError=0, strictImageFailures=0 |
| materials-s20-principled_render | principled_render | 213.6 | FAIL: Rendered repeat=0 sample=6 stages=127 Rendered repeat=0 sample=7 stages=145 Independent CPU image 9114 actual=1.546950 expected=1.545995 | glibc, device-scene | ; host re-judged vs glibc FAIL: practical=2 strict=262 max=0.000954 |
| materials-s20-principled_render | principled-replay | - | not run (source job failed) | device's own CPU / gate |  |
| materials-s20-principled_svm | principled_svm | 85.2 | FAIL: r management disabled. (Specify the $OCIO environment variable to enable.) Native compiled graphs SVM error mask=8 first incomplete path=119 shader=12 | glibc, device-scene | Fixed in "Adreno 650 lane 2": PASS 413 s, strict 557, max 3.59e-06 |
| pixel-motion-s20-object-moving-images | object-moving-images | 139.9 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1276 max=6.08e-06 |
| pixel-motion-s20-object-moving-images | object-replay-motion-0 | 117.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.56e-06, strictImageFailures=12 |
| pixel-motion-s20-object-moving-images | object-replay-motion-1 | 120.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| pixel-motion-s20-object-moving-images | object-replay-motion-2 | 119.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.52e-06, strictImageFailures=301 |
| pixel-motion-s20-object-moving-images | object-replay-motion-3 | 118.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.31e-09, strictImageFailures=0 |
| pixel-motion-s20-object-moving-images | object-replay-motion-4 | 120.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=294 |
| pixel-motion-s20-object-moving-images | object-replay-motion-5 | 120.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.05e-06, strictImageFailures=70 |
| pixel-motion-s20-object-moving-images | object-replay-motion-6 | 122.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=338 |
| pixel-motion-s20-object-moving-images | object-replay-motion-7 | 160.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=249 |
| pixel-motion-s20-deforming-moving-images | deforming-moving-images | 315.3 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1213 max=6.08e-06 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-0 | 85.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.38e-07, strictImageFailures=2 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-1 | 119.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-07, strictImageFailures=19 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-2 | 119.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.4e-06, strictImageFailures=304 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-3 | 119.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.31e-09, strictImageFailures=0 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-4 | 120.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=280 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-5 | 119.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.17e-06, strictImageFailures=49 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-6 | 129.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=300 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-7 | 170.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=259 |
| materials-s20-principled_bounce | principled_bounce | 455.2 | PASS | device's own CPU / gate | strictFloatFailures=2796, maximumAbsoluteError=0.125 |

## Samsung render images and sampler on the glibc flow (lane S3, 2026-10-23)

Samsung SM-X700 (Adreno 730). Runtime unchanged (shipped `libcodebrix_wgpu.so` arm64 hash-verified before every
corpus); full tier by table. Every result below is judged against the glibc reference of the device's own dumped scene.

**Render gates: lockstep stages on the glibc flow (open items 4 and 5).** `render_gate.cpp` used to judge each
lockstep stage (the GPU's output state for one kernel dispatch against the CPU oracle run on the same GPU input) on
the device, with the device's own CPU and therefore with the device's own arithmetic adapters on the GPU, while its
image was judged against glibc. Lane S2 showed the consequence: with the device adapters the images followed the
device CPU (node render component 6720, Principled components 9114 and 9362); with the reference oracle's adapters
the Principled lockstep failed against the scalar device CPU at stage 1. In the device-scene flow
(`CODEBRIX_CYCLES_REFERENCE_IMPORT` with `CODEBRIX_CYCLES_SCENE_VERIFY`) the gate now:
- generates the reference oracle's (Linux x64 SSE4.2) arithmetic adapters, as the sampler and lighting gates do;
- records, for every lockstep stage of the first repeat, the GPU input state (every layout field of every path), the
  film before the stage, the kernel, the GPU output state, the film after it and the GPU queue counter, delta-encoded
  in `PREFIX.stages.bin` (about 23-27 MB for the node and Principled renders);
- keeps its GPU-only checks on the device (bitwise repeat, coverage, termination, the image against the imported
  glibc film, and the scene check of the local CPU image).
The Linux x64 gate binary then judges the record (`CODEBRIX_CYCLES_SCENE_LOAD` with
`CODEBRIX_CYCLES_STAGE_JUDGE=FILE`, CPU only; `native/tools/android_reference.py stage-judge`): it rebuilds each
stage's input, runs the glibc CPU oracle on it and compares the recorded GPU output with the same code as the local
check (practical criterion fatal, strict counted, integer fields exact, film, queue counters, the clay shared-edge
rule). A device job passes only when the device run and the stage judge both pass, and the judge must cover the
same number of stages as the device. On Linux the judge reproduces the local lockstep exactly (node render: 144
stages, 4,123 strict, maximum ratio 0.2488; Principled: 145 stages, 946 strict, 0.0502; same films). Render replays
of a device-scene render job are judged against the same glibc film. `CODEBRIX_RENDER_LOCAL_LOCKSTEP=1` restores the
earlier device pass (device adapters, local lockstep) as a diagnostic. Without these variables nothing changes:
Linux films are bit-identical (node render `b9d1da3f...`, Principled `e81feb12...`, glass `db8e84f9...`).

| Samsung job | Result | Image against glibc | Stages judged on Linux |
| --- | --- | --- | --- |
| `nodes_render` | **PASS** (112 s) | 0 practical, 1,728 strict, max 3.72e-5 | 144 stages, 4,028 strict, max 7.63e-6, ratio 0.0485 |
| `principled_render` | **PASS** (71 s) | 0 practical, 68 strict, max 6.44e-6 | 145 stages, 660 strict, max 0.0625, ratio 0.0496 |
| `glass_render` | PASS (47 s) | 0 practical, 63 strict, max 1.91e-6 | 149 stages, 1,070 strict, ratio 0.0034 |
| `nodes-replay`, `principled-replay` | PASS (88 s, 43 s) | 1,728 / 68 strict (glibc film) | - |

So no Adreno 730 deviation remains in either render: the earlier image failures were the device-CPU arithmetic the
GPU had been made to reproduce. The HP passes the same flow (Principled 142 s: image 92 strict, stages 927 strict;
node render 95 s: 1,843 / 3,987; glass 60 s: 104 / 1,157; both replays), with the same image counts as merge wave 5.

**Triangle sampler sample 3133 (open item 1): FIXED.** Store probes in `triangle_light_vertices_compute`, replayed on
the Samsung from the captured probe slice, showed the deforming emitter's interpolated object transform off by 4 and
2 ULPs in exactly the two elements dominated by the quaternion product `w*z` (rows x/y, columns y/x): the rotation's
z component differed. Ordering barriers on the normalized quaternion (`triangle_light_normalize4`) remove it; barriers
on the products downstream (earlier attempts) did not, so the Adreno 730 reassociated the reciprocal-length product
with the next product the caller applies to the normalized value (the slerp sine weight; the compose scale on the
linear branch) (inference from where the barrier works). Each component of `triangle_light_normalize4` now leaves through
the header-word-3 ordering barrier (XOR with a word the device keeps at zero, as `svmn_order`). Samsung replay of the
captured slice: all 1,024 samples equal the Linux replay bit for bit (before: 15 differed), sample 3133 `P.y`
0.3799915 = glibc. Gate: `triangle_sample` PASS on the Samsung (0 practical, 865 strict, max 4.88e-4; before 2
practical, 1,069 strict, max 2.19e-3), `triangle_lighting` and its six replays pass; the HP passes (865 strict, as
before). Linux GPU outputs of the sampler, emitter probe, triangle lighting, shadow terminator and the three render
films are bit-identical to merge wave 5; the device ARM64 CPU's own miss at 3133 (0.380744) is a CPU diagnostic for
the Raspberry Pi 5 glibc ARM64 reference (Phase F), not a GPU item.

Regression set on the final tree (Samsung): `nodes_svm` PASS (541 cases, 18,450 strict, max 1.95e-3, 1,500 s), `principled_svm` PASS (121 s), `surface` PASS,
`lighting_mis` PASS, `glass_render` PASS, `triangle_sample` and `triangle_lighting` PASS.

## Milestone 1 bench through the managed bundle path (lane m1-asset, 2026-10-23)

The textured ForestCommunity bench (784 triangles, three materials, six reviewed 2K CC0 JPEGs) is
converted with its original materials by the glTF example tool (mapping "blender": Principled BSDF,
Image Texture, Mix Color, Separate Color, tangent-space Normal Map from the glTF TANGENT; textures
decoded with CodeBrix.Imaging) into a cbcOracleScene bundle (`native/oracle/scenes/assets/bench_01.json`
plus locally generated raw files, `make_bench_bundle.py`). The same bundle is rendered by the C oracle
runner and by the library's `OracleSceneBundle` loader (bit-identical CPU films on Linux), on Linux
WGSL, and inside the Android validation app (`android_app_gate.py --mode bundle`), judged against the
Linux x64 CPU film of the same bundle. Lighting: the converter's default sun and a constant world
(the HDRI variant `bench_01-hdri.json` needs environment importance sampling on WGSL). 64x48, 16 samples,
12,288 components per film. Practical / strict counts against the Linux CPU film:

| Scene | Linux WGSL (Intel UHD, Mesa 25.0.7) | Samsung SM-X700 (Adreno 730) | HP Android x64 (Intel Xe, Mesa 24.0.8) |
| --- | --- | --- | --- |
| Textured-plane control (same graph, 64x64 synthetic textures) | 0 / 1,641, max 1.42e-4 | 0 / 1,598, max 8.89e-5; first render 142 s | 0 / 1,636, max 1.09e-4; first render 214 s |
| Bench, original materials | 47 / 1,590, max 8.46e-3 | 51 / 1,602, max 8.46e-3; first render 138 s | 47 / 1,587, max 8.46e-3; first render 201 s |

Findings:
- Device memory. The WebGPU device keeps all scene data in one storage binding. WebGPU's default
  limit (128 MiB) failed the bench on Linux ("device arena exhausted"); the device now requests the
  adapter's maxBufferSize and maxStorageBufferBindingSize (at most 2 GiB); allocation is unchanged
  for scenes that fit the default (the arena still grows on demand; Linux GPU films of untouched
  scenes stay within their repeat variation, CPU films bit-identical). The exhaustion message now
  reports the limit, the arena, the bytes in use and the request. With the base-colour textures in
  colorspace `__builtin_srgb`, Cycles converts 8-bit images to half4 at load (two 32 MiB images; 128 MiB
  of images in all), which exceeded the Samsung's binding; `scene_linear_srgb` keeps them 8-bit and
  decodes sRGB while sampling (what Blender does) and the bench fits.
- Comparator (`native/oracle/compare.py`): the textured-plane control is "perfect" over the reference
  backends (Linux CPU, Linux WGSL, Samsung WGSL, HP WGSL: every pair 0 practical failures). The in-app
  Android CPU films are diagnostics (bionic C library); the HP's differs from the Linux CPU in 3
  components of the control.
- The practical failures on the bench are not texture-specific defects. Comparator matrix (bench):
  the three WGSL films agree with each other far better than with the oracle (Linux WGSL vs HP WGSL 0
  failures / 34 strict; Samsung WGSL vs either 11); the ARM64 CPU on the Samsung differs from the Linux
  x64 CPU in 41 components; the three WGSL films vs the Linux CPU 47 / 51 / 47. The Linux x64 CPU oracle is built with
  Cycles' `WITH_CYCLES_NATIVE_ONLY` (`-march=native -ffp-contract=on -freciprocal-math`; AVX2 + FMA on
  the i7-12850HX), while the WGSL device models the SSE4.2 arithmetic the gates' references use. With
  the CPU kernels rebuilt `-msse4.2` (diagnostic, not shipped), the Linux WGSL bench has 11 failures
  (max 6.2e-4) instead of 47, barycentric differences drop from 531 to 74 of about 1,500 hit pixels
  (1 spp), and the remainder follows camera-ray directions that differ in the last bit (95 components
  at 1 spp; the camera row of docs/PARITY.md lists these). High-frequency 2K textures turn those
  ulp-level u/v differences into texel differences above the practical criterion. The textured-plane
  control (64x64 textures) passes everywhere. Decision needed (not taken by the lane): build the Linux
  CPU oracle as the SSE4.2 baseline, and close the camera-ray last-bit differences.
- Decoder identity matters: CodeBrix.Imaging and libjpeg-turbo decode the six JPEGs to different
  pixels, so bench bundles record the decoder in `bundle-manifest.json`; copy a verified bundle between
  machines instead of decoding again.

Open items of the bench were items 9 to 13 of "Open device items" (9 to 11 since resolved). Evidence, frozen in
`native/evidence/merge-20261023b/m1-asset/`: `android-app/device-3-bench3-samsung`, `device-3-plane2-samsung`,
`device-4-bench3-hp`, `device-4-plane2-hp`, `oracles/`, `comparator-proof/` and the run logs.

## Merge wave 6: device tables

Generated by `native/work/merge6/tools/device_tables.py` from each run's `results.json` (merge wave 6, part 2; the runs are frozen in `native/evidence/merge-20261023b/merge6/runs/<device>/`). Wall times are device seconds per job; "Judged against" names the reference the result was judged against (glibc device-scene flow, the device's own CPU, or the source capture's CPU film).

Summary (merge wave 6, both parts). Every job passed: the Samsung SM-X700 116 of 116 (jobs and replays), the HP 96
of 96, the S20 41 of 41 (`principled_svm` 418 s; `principled_render` PASS through the stage exchange, 64 strict).
Linux films unchanged (glass, node render and Principled gate films as in merge wave 5). The Samsung strict counts
dropped with the stage exchange, as lane S3 predicted: Principled render 267 -> 68, node render 3,998 -> 1,728,
glass render 97 -> 63, triangle sampler 1,069 -> 865. The Samsung `nodes_world` pipeline compile took 95.8 s, over
the 60 s budget (the job passes; open item 13). 59 leftover scratch folders from 2026-10-18/19 were removed on each of
the Samsung and the HP (about 5.8 GB each). The bench bundle failed against the old (`-march=native`) oracle as
expected (open item 9, since resolved).

### samsung

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-m6 | principled_svm | 118.6 | PASS | glibc, device-scene | strictFloatFailures=634, maximumAbsoluteError=3.61e-06 |
| materials-m6 | principled_bounce | 83.8 | PASS | device's own CPU / gate | strictFloatFailures=3466, maximumAbsoluteError=0.125 |
| materials-m6 | principled_render | 73.4 | PASS | glibc, device-scene | strictImageFailures=68, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=68 max=6.44e-06 |
| materials-m6 | nodes_svm | 1486.7 | PASS | glibc, device-scene | strictFloatFailures=18450, maximumAbsoluteError=0.00195 |
| materials-m6 | nodes_world | 492.8 | PASS | device's own CPU / gate | strictFloatFailures=16242, maximumAbsoluteError=6.1e-05 |
| materials-m6 | nodes_render | 113.5 | PASS | glibc, device-scene | strictImageFailures=1728, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1728 max=3.72e-05 |
| materials-m6 | principled-replay | 42.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.44e-06, strictImageFailures=68 |
| materials-m6 | nodes-replay | 90.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.72e-05, strictImageFailures=1728 |
| triangle-m6 | triangle_sample | 20.6 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| triangle-m6 | surface | 23.9 | PASS | device's own CPU / gate | strictFloatFailures=1246, maximumAbsoluteError=3.81e-06 |
| triangle-m6 | triangle_lighting | 77.5 | PASS | glibc, device-scene | maximumAbsoluteError=1.79e-06; host re-judged vs glibc PASS: practical=0 strict=516 max=1.79e-06 |
| triangle-m6 | replay-0 | 15.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| triangle-m6 | replay-1 | 20.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=5 |
| triangle-m6 | replay-2 | 20.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.41e-07, strictImageFailures=8 |
| triangle-m6 | replay-3 | 21.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-06, strictImageFailures=235 |
| triangle-m6 | replay-4 | 21.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.73e-07, strictImageFailures=11 |
| triangle-m6 | replay-5 | 34.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-06, strictImageFailures=245 |
| emitter-m6 | emitter_sample | 7.8 | PASS | glibc, device-scene | maximumAbsoluteError=9.06e-06; host re-judged vs glibc PASS: practical=0 strict=135 max=9.06e-06 |
| regression-m6 | glass_render | 48.4 | PASS | glibc, device-scene | strictImageFailures=63, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=63 max=1.91e-06 |
| regression-m6 | lighting_mis | 29.7 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1070 max=6.08e-06 |
| regression-m6 | transparent_lighting | 89.5 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=693 max=6.02e-06 |
| lighting-m6 | lighting_mis | 29.0 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1070 max=6.08e-06 |
| lighting-m6 | broad_lighting | 57.0 | PASS | glibc, device-scene | maximumAbsoluteError=3.81e-05; host re-judged vs glibc PASS: practical=0 strict=993 max=3.81e-05 |
| lighting-m6 | lighting_mis-replay-0 | 16.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m6 | lighting_mis-replay-1 | 16.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m6 | broad_lighting-replay-0 | 16.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m6 | broad_lighting-replay-1 | 17.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.17e-07, strictImageFailures=15 |
| transparent-m6 | transparent_shadow | 17.9 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-m6 | transparent_lighting | 90.5 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=693 max=6.02e-06 |
| transparent-m6 | transparent_lighting-replay-0 | 19.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m6 | transparent_lighting-replay-1 | 20.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m6 | transparent_lighting-replay-2 | 25.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=77 |
| transparent-m6 | transparent_lighting-replay-3 | 25.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.29e-06, strictImageFailures=134 |
| transparent-m6 | transparent_lighting-replay-4 | 26.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=168 |
| transparent-m6 | transparent_lighting-replay-5 | 26.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.9e-07, strictImageFailures=3 |
| transparent-m6 | transparent_lighting-replay-6 | 25.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=103 |
| transparent-m6 | transparent_lighting-replay-7 | 25.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=208 |
| transparent-m6 | transparent-shadow-replay-direct | 6.0 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m6 | transparent-shadow-replay-indexed | 6.3 | PASS | source capture CPU film | maximumAbsoluteImageError=0, strictImageFailures=0 |
| terminator-m6 | shadow_terminator | 98.0 | PASS | glibc, device-scene | maximumAbsoluteError=6.2e-05; host re-judged vs glibc PASS: practical=0 strict=124 max=6.2e-05 |
| terminator-m6 | terminator-replay-0 | 12.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-1 | 14.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-2 | 14.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-3 | 14.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-4 | 24.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| terminator-m6 | terminator-replay-5 | 24.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| terminator-m6 | terminator-replay-6 | 24.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| terminator-m6 | terminator-replay-7 | 25.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| terminator-m6 | terminator-replay-8 | 25.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.93e-05, strictImageFailures=8 |
| terminator-m6 | terminator-replay-9 | 33.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.91e-05, strictImageFailures=24 |
| spec-refusal-m6 | glass_render-spec | 46.3 | PASS | glibc, device-scene | strictImageFailures=63, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=63 max=1.91e-06 |
| spec-refusal-m6 | glass_render-nospec-refused | 0.2 | PASS | expected refusal |  |
| spec-refusal-m6 | glass_render-superset-refused | 0.2 | PASS | expected refusal |  |
| hostcap-linux-triangle | tri0 | 15.4 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| hostcap-linux-triangle | tri1 | 20.7 | PASS | source capture CPU film | maximumAbsoluteImageError=1.49e-07, strictImageFailures=1 |
| hostcap-linux-triangle | tri2 | 20.9 | PASS | source capture CPU film | maximumAbsoluteImageError=6.41e-07, strictImageFailures=14 |
| hostcap-linux-triangle | tri3 | 21.3 | PASS | source capture CPU film | maximumAbsoluteImageError=1.76e-06, strictImageFailures=236 |
| hostcap-linux-triangle | tri4 | 21.1 | PASS | source capture CPU film | maximumAbsoluteImageError=3.73e-07, strictImageFailures=8 |
| hostcap-linux-triangle | tri5 | 34.6 | PASS | source capture CPU film | maximumAbsoluteImageError=1.79e-06, strictImageFailures=257 |
| hostcap-linux-terminator | term0 | 12.2 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term1 | 14.3 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term2 | 14.5 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term3 | 14.7 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term4 | 24.9 | PASS | source capture CPU film | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| hostcap-linux-terminator | term5 | 25.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| hostcap-linux-terminator | term6 | 25.3 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| hostcap-linux-terminator | term7 | 25.1 | PASS | source capture CPU film | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| hostcap-linux-terminator | term8 | 25.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.93e-05, strictImageFailures=8 |
| hostcap-linux-terminator | term9 | 33.8 | PASS | source capture CPU film | maximumAbsoluteImageError=2.93e-05, strictImageFailures=22 |
| arm-m6 | microfacet_render | 44.7 | PASS | glibc, device-scene | strictImageFailures=100, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=100 max=2.38e-06 |
| motion-m6 | render-static | 45.3 | PASS | glibc, device-scene | strictImageFailures=327, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=327 max=7.63e-06 |
| motion-m6 | render-motion-0 | 43.7 | PASS | glibc, device-scene | strictImageFailures=345, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=345 max=2.53e-05 |
| motion-m6 | render-motion-1 | 43.7 | PASS | glibc, device-scene | strictImageFailures=306, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=306 max=7.63e-06 |
| motion-m6 | render-motion-2 | 43.8 | PASS | glibc, device-scene | strictImageFailures=446, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=446 max=0.000188 |
| motion-m6 | render-motion-3 | 42.1 | PASS | glibc, device-scene | strictImageFailures=655, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=655 max=4.01e-05 |
| motion-m6 | render-motion-4 | 42.2 | PASS | glibc, device-scene | strictImageFailures=445, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=445 max=1.53e-05 |
| motion-m6 | render-motion-5 | 42.9 | PASS | glibc, device-scene | strictImageFailures=465, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=465 max=3.05e-05 |
| motion-m6 | render-motion-6 | 41.3 | PASS | glibc, device-scene | strictImageFailures=586, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=586 max=4.58e-05 |
| motion-m6 | render-motion-7 | 41.8 | PASS | glibc, device-scene | strictImageFailures=443, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=443 max=1.53e-05 |
| pixel-motion-own | object-moving-images | 45.7 | PASS | device's own CPU / gate | maximumAbsoluteError=6.08e-06 |
| pixel-motion-own | object-stationary-images | 35.3 | PASS | device's own CPU / gate | maximumAbsoluteError=6.08e-06 |
| pixel-motion-own | object-replay-motion-0 | 29.6 | PASS | source capture CPU film | maximumAbsoluteImageError=3.58e-07, strictImageFailures=10 |
| pixel-motion-own | object-replay-motion-1 | 30.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.86e-06, strictImageFailures=26 |
| pixel-motion-own | object-replay-motion-2 | 30.9 | PASS | source capture CPU film | maximumAbsoluteImageError=2.4e-06, strictImageFailures=290 |
| pixel-motion-own | object-replay-motion-3 | 30.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.02e-07, strictImageFailures=1 |
| pixel-motion-own | object-replay-motion-4 | 31.2 | PASS | source capture CPU film | maximumAbsoluteImageError=6.08e-06, strictImageFailures=295 |
| pixel-motion-own | object-replay-motion-5 | 31.2 | PASS | source capture CPU film | maximumAbsoluteImageError=4.53e-06, strictImageFailures=59 |
| pixel-motion-own | object-replay-motion-6 | 31.5 | PASS | source capture CPU film | maximumAbsoluteImageError=6.08e-06, strictImageFailures=342 |
| pixel-motion-own | object-replay-motion-7 | 31.4 | PASS | source capture CPU film | maximumAbsoluteImageError=6.02e-06, strictImageFailures=246 |
| pixel-motion-x64 | object-moving-images | 45.3 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1306 max=6.08e-06 |
| pixel-motion-x64 | object-stationary-images | 36.3 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1157 max=6.08e-06 |
| pixel-motion-x64 | object-replay-motion-0 | 30.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.68e-06, strictImageFailures=18 |
| pixel-motion-x64 | object-replay-motion-1 | 32.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=16 |
| pixel-motion-x64 | object-replay-motion-2 | 32.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.52e-06, strictImageFailures=303 |
| pixel-motion-x64 | object-replay-motion-3 | 32.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.08e-09, strictImageFailures=0 |
| pixel-motion-x64 | object-replay-motion-4 | 32.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=302 |
| pixel-motion-x64 | object-replay-motion-5 | 33.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.29e-06, strictImageFailures=72 |
| pixel-motion-x64 | object-replay-motion-6 | 32.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=344 |
| pixel-motion-x64 | object-replay-motion-7 | 32.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=251 |
| volume-m6 | volume-state | 10.6 | PASS | device's own CPU / gate |  |
| volume-m6 | volume-absorption | 64.0 | PASS | glibc, device-scene | strictImageFailures=840, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=840 max=2.29e-05 |
| volume-m6 | volume-isotropic | 87.9 | PASS | glibc, device-scene | strictImageFailures=1437, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1437 max=3.05e-05 |
| volume-m6 | volume-forward | 82.4 | PASS | glibc, device-scene | strictImageFailures=1479, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1479 max=3.05e-05 |
| volume-m6 | volume-backward | 83.5 | PASS | glibc, device-scene | strictImageFailures=1369, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1369 max=3.05e-05 |
| volume-m6 | boundary-state | 23.2 | PASS | device's own CPU / gate |  |
| volume-m6 | boundary-compaction-guard | 4.4 | PASS | device's own CPU / gate |  |
| volume-m6 | closed-single | 97.0 | PASS | glibc, device-scene | strictImageFailures=819, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=819 max=3.05e-05 |
| volume-m6 | closed-overlap | 156.9 | PASS | glibc, device-scene | strictImageFailures=1013, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1013 max=3.05e-05 |
| volume-m6 | closed-inside | 147.0 | PASS | glibc, device-scene | strictImageFailures=2061, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=2061 max=3.05e-05 |
| volume-m6 | volume-replay-absorption | 15.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.29e-05, strictImageFailures=840 |
| volume-m6 | volume-replay-isotropic | 17.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1437 |
| volume-m6 | volume-replay-forward | 17.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1479 |
| volume-m6 | volume-replay-backward | 17.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1369 |
| volume-m6 | closed-replay-single | 18.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=819 |
| volume-m6 | closed-replay-overlap | 28.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1013 |
| volume-m6 | closed-replay-inside | 28.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=2061 |

### hp

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-m6 | principled_svm | 163.8 | PASS | glibc, device-scene | strictFloatFailures=946, maximumAbsoluteError=9.54e-07 |
| materials-m6 | principled_bounce | 236.7 | PASS | device's own CPU / gate | strictFloatFailures=5237, maximumAbsoluteError=0.125 |
| materials-m6 | principled_render | 140.6 | PASS | glibc, device-scene | strictImageFailures=92, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=92 max=6.44e-06 |
| materials-m6 | nodes_svm | 806.4 | PASS | glibc, device-scene | strictFloatFailures=10978, maximumAbsoluteError=0.0107 |
| materials-m6 | nodes_world | 256.4 | PASS | device's own CPU / gate | strictFloatFailures=9125, maximumAbsoluteError=6.1e-05 |
| materials-m6 | nodes_render | 94.5 | PASS | glibc, device-scene | strictImageFailures=1843, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1843 max=0.000103 |
| materials-m6 | principled-replay | 117.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.44e-06, strictImageFailures=92 |
| materials-m6 | nodes-replay | 72.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=0.000103, strictImageFailures=1843 |
| triangle-m6 | triangle_sample | 22.7 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| triangle-m6 | surface | 38.2 | PASS | device's own CPU / gate | strictFloatFailures=1813, maximumAbsoluteError=3.81e-06 |
| triangle-m6 | triangle_lighting | 87.5 | PASS | glibc, device-scene | maximumAbsoluteError=2.32e-06; host re-judged vs glibc PASS: practical=0 strict=887 max=2.32e-06 |
| triangle-m6 | replay-0 | 36.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=9 |
| triangle-m6 | replay-1 | 44.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| triangle-m6 | replay-2 | 45.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.41e-07, strictImageFailures=14 |
| triangle-m6 | replay-3 | 45.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-06, strictImageFailures=427 |
| triangle-m6 | replay-4 | 45.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.73e-07, strictImageFailures=10 |
| triangle-m6 | replay-5 | 63.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.26e-06, strictImageFailures=427 |
| emitter-m6 | emitter_sample | 19.8 | PASS | glibc, device-scene | maximumAbsoluteError=0.00513; host re-judged vs glibc PASS: practical=0 strict=235 max=0.00513 |
| regression-m6 | glass_render | 59.4 | PASS | glibc, device-scene | strictImageFailures=104, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=104 max=9.54e-07 |
| regression-m6 | lighting_mis | 49.5 | PASS | glibc, device-scene | maximumAbsoluteError=8.34e-06; host re-judged vs glibc PASS: practical=0 strict=2681 max=8.34e-06 |
| regression-m6 | transparent_lighting | 76.5 | PASS | glibc, device-scene | maximumAbsoluteError=7.75e-06; host re-judged vs glibc PASS: practical=0 strict=1682 max=7.75e-06 |
| lighting-m6 | lighting_mis | 48.1 | PASS | glibc, device-scene | maximumAbsoluteError=8.34e-06; host re-judged vs glibc PASS: practical=0 strict=2681 max=8.34e-06 |
| lighting-m6 | broad_lighting | 68.6 | PASS | glibc, device-scene | maximumAbsoluteError=5.34e-05; host re-judged vs glibc PASS: practical=0 strict=1742 max=5.34e-05 |
| lighting-m6 | lighting_mis-replay-0 | 38.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=3 |
| lighting-m6 | lighting_mis-replay-1 | 38.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=11 |
| lighting-m6 | broad_lighting-replay-0 | 38.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=1 |
| lighting-m6 | broad_lighting-replay-1 | 38.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.07e-07, strictImageFailures=26 |
| transparent-m6 | transparent_shadow | 12.8 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-m6 | transparent_lighting | 76.8 | PASS | glibc, device-scene | maximumAbsoluteError=7.75e-06; host re-judged vs glibc PASS: practical=0 strict=1682 max=7.75e-06 |
| transparent-m6 | transparent_lighting-replay-0 | 41.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.49e-07, strictImageFailures=1 |
| transparent-m6 | transparent_lighting-replay-1 | 42.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=8 |
| transparent-m6 | transparent_lighting-replay-2 | 47.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=93 |
| transparent-m6 | transparent_lighting-replay-3 | 48.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.01e-06, strictImageFailures=323 |
| transparent-m6 | transparent_lighting-replay-4 | 48.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.75e-06, strictImageFailures=435 |
| transparent-m6 | transparent_lighting-replay-5 | 49.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.75e-07, strictImageFailures=4 |
| transparent-m6 | transparent_lighting-replay-6 | 48.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.56e-06, strictImageFailures=299 |
| transparent-m6 | transparent_lighting-replay-7 | 48.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.79e-06, strictImageFailures=519 |
| transparent-m6 | transparent-shadow-replay-direct | 5.8 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m6 | transparent-shadow-replay-indexed | 5.8 | PASS | source capture CPU film | maximumAbsoluteImageError=7.45e-09, strictImageFailures=0 |
| terminator-m6 | shadow_terminator | 148.9 | PASS | glibc, device-scene | maximumAbsoluteError=1.53e-05; host re-judged vs glibc PASS: practical=0 strict=97 max=1.53e-05 |
| terminator-m6 | terminator-replay-0 | 31.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-1 | 39.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-2 | 39.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-3 | 39.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m6 | terminator-replay-4 | 66.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| terminator-m6 | terminator-replay-5 | 66.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| terminator-m6 | terminator-replay-6 | 67.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| terminator-m6 | terminator-replay-7 | 66.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| terminator-m6 | terminator-replay-8 | 67.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.38e-07, strictImageFailures=5 |
| terminator-m6 | terminator-replay-9 | 79.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.1e-06, strictImageFailures=12 |
| spec-refusal-m6 | glass_render-spec | 59.0 | PASS | glibc, device-scene | strictImageFailures=104, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=104 max=9.54e-07 |
| spec-refusal-m6 | glass_render-nospec-refused | 0.3 | PASS | expected refusal |  |
| spec-refusal-m6 | glass_render-superset-refused | 0.3 | PASS | expected refusal |  |
| hostcap-linux-triangle | tri0 | 39.6 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=9 |
| hostcap-linux-triangle | tri1 | 47.2 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| hostcap-linux-triangle | tri2 | 47.6 | PASS | source capture CPU film | maximumAbsoluteImageError=6.41e-07, strictImageFailures=14 |
| hostcap-linux-triangle | tri3 | 47.8 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-06, strictImageFailures=430 |
| hostcap-linux-triangle | tri4 | 47.4 | PASS | source capture CPU film | maximumAbsoluteImageError=3.73e-07, strictImageFailures=10 |
| hostcap-linux-triangle | tri5 | 66.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.26e-06, strictImageFailures=425 |
| hostcap-linux-terminator | term0 | 33.3 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term1 | 40.8 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term2 | 40.7 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term3 | 41.0 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term4 | 68.2 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| hostcap-linux-terminator | term5 | 68.0 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| hostcap-linux-terminator | term6 | 68.5 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=18 |
| hostcap-linux-terminator | term7 | 68.4 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=22 |
| hostcap-linux-terminator | term8 | 69.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.38e-07, strictImageFailures=5 |
| hostcap-linux-terminator | term9 | 82.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.07e-06, strictImageFailures=17 |
| arm-m6 | microfacet_render | 58.8 | PASS | glibc, device-scene | strictImageFailures=119, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=119 max=1.91e-06 |
| motion-m6 | render-static | 44.3 | PASS | glibc, device-scene | strictImageFailures=406, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=406 max=7.63e-06 |
| motion-m6 | render-motion-0 | 47.7 | PASS | glibc, device-scene | strictImageFailures=422, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=422 max=2.53e-05 |
| motion-m6 | render-motion-1 | 47.9 | PASS | glibc, device-scene | strictImageFailures=386, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=386 max=1.14e-05 |
| motion-m6 | render-motion-2 | 47.5 | PASS | glibc, device-scene | strictImageFailures=601, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=601 max=0.000188 |
| motion-m6 | render-motion-3 | 48.1 | PASS | glibc, device-scene | strictImageFailures=792, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=792 max=3.71e-05 |
| motion-m6 | render-motion-4 | 46.7 | PASS | glibc, device-scene | strictImageFailures=660, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=660 max=4.48e-05 |
| motion-m6 | render-motion-5 | 46.9 | PASS | glibc, device-scene | strictImageFailures=647, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=647 max=0.000135 |
| motion-m6 | render-motion-6 | 46.0 | PASS | glibc, device-scene | strictImageFailures=761, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=761 max=2.86e-05 |
| motion-m6 | render-motion-7 | 46.6 | PASS | glibc, device-scene | strictImageFailures=661, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=661 max=4.48e-05 |
| volume-m6 | volume-state | 11.8 | PASS | device's own CPU / gate |  |
| volume-m6 | volume-absorption | 59.6 | PASS | glibc, device-scene | strictImageFailures=1143, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1143 max=1.53e-05 |
| volume-m6 | volume-isotropic | 73.7 | PASS | glibc, device-scene | strictImageFailures=1611, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1611 max=3.24e-05 |
| volume-m6 | volume-forward | 75.1 | PASS | glibc, device-scene | strictImageFailures=1669, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1669 max=4.67e-05 |
| volume-m6 | volume-backward | 75.7 | PASS | glibc, device-scene | strictImageFailures=1617, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1617 max=4.01e-05 |
| volume-m6 | boundary-state | 45.9 | PASS | device's own CPU / gate |  |
| volume-m6 | boundary-compaction-guard | 6.9 | PASS | device's own CPU / gate |  |
| volume-m6 | closed-single | 89.2 | PASS | glibc, device-scene | strictImageFailures=976, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=976 max=3.05e-05 |
| volume-m6 | closed-overlap | 143.0 | PASS | glibc, device-scene | strictImageFailures=1260, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1260 max=4.58e-05 |
| volume-m6 | closed-inside | 141.1 | PASS | glibc, device-scene | strictImageFailures=2284, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=2284 max=2.29e-05 |
| volume-m6 | volume-replay-absorption | 25.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=1143 |
| volume-m6 | volume-replay-isotropic | 26.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.24e-05, strictImageFailures=1611 |
| volume-m6 | volume-replay-forward | 26.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.67e-05, strictImageFailures=1669 |
| volume-m6 | volume-replay-backward | 26.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.01e-05, strictImageFailures=1617 |
| volume-m6 | closed-replay-single | 27.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=976 |
| volume-m6 | closed-replay-overlap | 52.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.58e-05, strictImageFailures=1260 |
| volume-m6 | closed-replay-inside | 53.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.29e-05, strictImageFailures=2284 |

### s20

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-s20-principled_svm | principled_svm | 418.3 | PASS | glibc, device-scene | strictFloatFailures=557, maximumAbsoluteError=3.59e-06 |
| a650-refusals-m6 | nodes_world-refused | 0.5 | PASS | expected refusal |  |
| a650-refusals-m6 | nodes_svm-refused | 0.4 | PASS | expected refusal |  |
| a650-refusals-m6 | nodes_render-refused | 0.5 | PASS | expected refusal |  |
| triangle-s20-triangle_sample | triangle_sample | 79.4 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| regression-s20-glass_render | glass_render | 84.6 | PASS | glibc, device-scene | strictImageFailures=64, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=64 max=1.91e-06 |
| regression-s20-lighting_mis | lighting_mis | 63.7 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1057 max=6.08e-06 |
| triangle-s20-surface | surface | 45.4 | PASS | device's own CPU / gate | strictFloatFailures=1244, maximumAbsoluteError=3.81e-06 |
| transparent-s20-transparent_lighting | transparent_lighting | 193.5 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=683 max=6.02e-06 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-0 | 50.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-1 | 51.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-2 | 61.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=72 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-3 | 61.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.55e-06, strictImageFailures=133 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-4 | 62.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=167 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-5 | 63.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.9e-07, strictImageFailures=3 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-6 | 61.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=103 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-7 | 62.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=205 |
| transparent-s20-transparent_shadow | transparent_shadow | 15.5 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-s20-transparent_shadow | transparent-shadow-replay-direct | 11.1 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_shadow | transparent-shadow-replay-indexed | 11.2 | PASS | source capture CPU film | maximumAbsoluteImageError=0, strictImageFailures=0 |
| materials-s20-principled_render | principled_render | 207.5 | PASS | glibc, device-scene | strictImageFailures=64, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=64 max=6.44e-06 |
| materials-s20-principled_render | principled-replay | 168.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.44e-06, strictImageFailures=64 |
| pixel-motion-s20-object-moving-images | object-moving-images | 140.4 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1276 max=6.08e-06 |
| pixel-motion-s20-object-moving-images | object-replay-motion-0 | 120.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.56e-06, strictImageFailures=12 |
| pixel-motion-s20-object-moving-images | object-replay-motion-1 | 120.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| pixel-motion-s20-object-moving-images | object-replay-motion-2 | 121.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.52e-06, strictImageFailures=301 |
| pixel-motion-s20-object-moving-images | object-replay-motion-3 | 121.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.31e-09, strictImageFailures=0 |
| pixel-motion-s20-object-moving-images | object-replay-motion-4 | 131.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=294 |
| pixel-motion-s20-object-moving-images | object-replay-motion-5 | 177.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.05e-06, strictImageFailures=70 |
| pixel-motion-s20-object-moving-images | object-replay-motion-6 | 173.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=338 |
| pixel-motion-s20-object-moving-images | object-replay-motion-7 | 180.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=249 |
| pixel-motion-s20-deforming-moving-images | deforming-moving-images | 322.8 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1213 max=6.08e-06 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-0 | 120.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.38e-07, strictImageFailures=2 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-1 | 176.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-07, strictImageFailures=19 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-2 | 176.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.4e-06, strictImageFailures=304 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-3 | 176.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.31e-09, strictImageFailures=0 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-4 | 153.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=280 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-5 | 125.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.17e-06, strictImageFailures=49 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-6 | 123.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=300 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-7 | 123.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=259 |
| materials-s20-principled_bounce | principled_bounce | 336.0 | PASS | device's own CPU / gate | strictFloatFailures=2796, maximumAbsoluteError=0.125 |

## Environment lighting and non-constant emitters (lane m1-lighting, 2026-10-23)

The registered device now samples the world as a light, as the pinned Cycles does, and shades non-constant light
shaders at the sampled point.

- **Importance map.** Cycles' unmodified `LightManager::device_update_background` builds
  `light_background_marginal_cdf` / `light_background_conditional_cdf` from the world shader through `ShaderEval`;
  on this device that is the new WGSL entry `shader_eval_background` (`kernel_background_evaluate`, background module,
  dispatched in slices of the 4,096 SVM stack slots). The two tables are scene tables after the existing ones
  (`wavefront.h`), so the CPU references and the Android scene exchange carry exactly the device-built map.
  Cycles enables the background light only for a direction-dependent world with `use_mis`
  (`LightManager::test_enabled_lights`); a consumer must create a `backgroundlight` object for world MIS and should set
  its `map_resolution` (with 0 the pinned code picks 4,096 x 2,048 when there is no sky-texture sun, whose evaluation
  buffers exceed one 128 MiB storage binding and fail with an allocation error).
- **Light stage.** A `LIGHT_BACKGROUND` lamp samples the map (`background_map_sample`, binary32 steps in the host's
  order, precise sine/cosine/arccosine; `wavefront_background_light.wgsl`) and, with a sky-texture sun, the sun's cone
  (`BACKGROUND_SUN`, see "Entry splits, cameras, sampling patterns, adaptive sampling and lamps") and the portals
  (`BACKGROUND_PORTAL`, see "Background light portals, several background lights and the Ray Portal BSDF"), as do
  several background lights.
- **SHADE_LIGHT_NEE.** When the sampled light's shader has no constant emission, `connect_surface_light` skips the
  light-threshold roulette and queues the shadow path to `DEVICE_KERNEL_INTEGRATOR_SHADE_LIGHT_NEE`
  (`light_sample_shader_eval_nee_constant`). That kernel is two entries (`prepare_light_nee` writes the light point's
  ShaderData: world for the background light, `triangle_light_uv` + `shader_setup_from_ray` for a triangle;
  `shade_light_nee` evaluates the emission shader, applies the roulette with `bsdf_eval_average` and multiplies the
  shadow throughput), so each entry stays inside the compile envelope. Capture entries 18-20, recorder v9.
  [At Cycles v5.3.0: a shadow path made by shadow linking's dedicated light kernel (`PATH_RAY_SHADOW_FOR_LIGHT_LINKING`)
  carries the picked emitter's intersection in `shadow_isect[0]`, and `prepare_light_nee` then takes type, u, v and t from
  it and sets the ShaderData up as a hit on a triangle, a curve (`curve_setup_hit`) or a point (`point_setup_hit`); a lamp
  keeps the light-point path, and a path that is not shadow-linked keeps the arithmetic above; see "Re-pin to Cycles v5.3.0", "Surface
  integrator".]
- **Background stage.** `light_sample_mis_weight_forward_background` (background light PDF x lamp selection
  probability, power heuristic) and `background_light_clamp_dD` for non-camera rays.
- **Fixed along the way.** (a) The triangle self-intersection skip of `integrate_surface_direct_light` was missing
  in NEE; it is reachable once an emitter also has a BSDF (mixed emission/diffuse emitter failed by 1e-3 before).
  (b) The environment-texture equirectangular projection used the driver's atan2/acos and division (up to 2e-3
  relative on Intel; HDRI sample evaluations near bright texels were 5.7e-4 off). It now takes binary32 steps in
  the host's order with `trig_atan2` and `trig_acos` (`wavefront_trig.wgsl`), which equal glibc 2.41's correctly
  rounded atan2f/acosf bit for bit on a 65,536-input probe (`CODEBRIX_ENVIRONMENT_TRIG_PROBE`), and the map
  directions use `native_disk_sincos` (glibc sinf/cosf bit for bit on [-pi, pi]). This exactness is required, not
  cosmetic: with a 2000-radiance sun texel, one ULP of an environment coordinate moves a linearly interpolated
  lookup by more than the practical bound (the bench-like case 11 failed by 8e-4 relative with 1-ULP arithmetic).
  `motion_acos` (used by motion code, left unchanged) is one ULP off for about 9% of negative inputs because it
  rounds pi - acos(|x|) in two steps.
- **Feature bits** 64 `LIGHT_BACKGROUND` and 65 `LIGHT_NEE`; scenes without them compile the same handlers as
  before, and every film of the Linux regression set is bit-identical to merge wave 5 except 1-ULP differences in
  cases whose own repeat already differs (atomic film-add order: lighting_mis 5, transparent_lighting 4/5,
  broad_lighting 3/7/8/9, feature_combination 5).

Gate: `codebrix_cycles_environment_gate OUT [CASE...]` (12 cases: procedural and HDRI worlds with MIS at map
resolutions 32-512 (case 11: a 512 x 256 HDRI with a 1.5-degree, 2000-radiance sun, as in the bench HDRI), procedural and HDRI worlds without a background light, image/UV, procedural and mixed
emission/BSDF triangle emitters, and an emitter with an HDRI world). Each case checks the importance-map pixels and
2,048 light samples with the sampled light's shader evaluation against the original CPU kernels, then the native
scheduler image twice (repeat bitwise, command capture). All three CPU references go through the reference policy
(keys `case-N.map`, `.samples`, `.film`).

| Device | Environment gate (12 cases) | Wall | Regression set of the touched stages |
| --- | --- | --- | --- |
| Linux x64 (Intel, Mesa 25.0.7) | PASS: map 628,224 checks (56 strict, max 1.9e-6), samples 200,704 (3,393 strict, max 1.56e-3 on values up to 2000), films 73,728 (3,970 strict, max 1.63e-4), repeat bitwise, 12,572 SHADE_LIGHT_NEE paths | 127 s | PASS; films bit-identical to merge wave 5 apart from the atomic-order cases above; superset identity (glass, Principled, environment groups) bit-identical |
| HP (Mesa 24.0.8, Bliss) | PASS against the glibc device-scene references (host re-judged), 4 replays PASS | 350 s (slowest pipeline 33.5 s) | PASS (lighting_mis, triangle sampler and images, transparent lighting, emitter probe, background, glass/Principled/node renders, image, node worlds, replays) |
| Samsung SM-X700 (Adreno 730) | PASS against the glibc device-scene references (map max 0, films max 1.45e-5), 12 replays PASS | 433 s (slowest pipeline 18.4 s) | PASS except open items 1 and 4 with unchanged values (triangle sampler 3133, Principled render 9114, node render 6720; the lane's tree predates their fix by lane S3) |

Evidence: the lane's runs, frozen in `native/evidence/merge-20261023c/m1-lighting/runs/` (`dev26`, `regress3`,
`superset1/2`, `envelope2`, `samsung/m1l-s2`, `hp/m1l-hp4`; earlier rounds `hp/m1l-hp1` and `samsung/m1l-s1` ran the
same regression set on the earlier binaries); the ledger checkpoint `native/evidence/m1-lighting-20261023/environment-light/`.
Compile envelope of the new entries (Linux, gate scenes): prepare_light_nee 18,875, shade_light_nee 22,285,
shader_eval_background 39,118 backend instructions; on a Principled + texture scene shade_light_nee is about the size of
prepare_surface, so it carries that scene's size-guard warning too.

## Fixed-baseline CPU oracle, camera-ray and attribute parity, the bench passes (lane m1-oracle, 2026-10-23)

**Oracle definition (decision of 2026-10-23).** The CPU device every GPU film is judged against is an unmodified
Cycles CPU kernel built at a fixed arithmetic baseline, so its films do not depend on the machine that built it:

- x86-64: Cycles' SSE4.2 kernels only. `build_cycles.py` turns `WITH_CYCLES_NATIVE_ONLY` off (it added
  `-march=native`) and records Cycles' AVX2/F16C probes as absent (no AVX2 kernel, no FMA).
- No floating-point contraction and no reciprocal math: `inject_cycles.cmake` adds
  `-ffp-contract=off -fno-reciprocal-math` as directory compile options, which follow Cycles' own
  `-ffp-contract=on -freciprocal-math` on every command line (all Cycles and CodeBrix translation units; the
  reference colorspace object in `host/targets.cmake` gets them too). Android uses the same two options: its CPU
  is a diagnostic, but its scene preparation feeds the GPU, and with Cycles' flags clang turned `1/sqrtf` into an
  `rsqrtss` estimate on android-x64 (an area light's axis and direction 0.99999994 instead of 1, which moved a light
  tree probe state onto the lamp plane). Linux ARM64: the ARMv8-A base level (no `-march`/`-mcpu`), cross build verified here; macOS arm64
  and x64: the same rule in their recipes, UNTESTED (MACOS_ARM64.md, MACOS_X64.md).
- The CPU kernel compile line actually used (Linux x64, from the compile database, recorded in
  `native/work/cycles-build.json` and in every oracle run's `meta.json` as `cpuKernelCompile`):
  `-msse -msse2 -msse3 -mssse3 -msse4.1 -msse4.2 -ffp-contract=on -freciprocal-math -mfpmath=sse -O3
  -ffp-contract=off -fno-reciprocal-math` (the last occurrence decides). `build_cycles.py` refuses any other
  line. `native/cycles/cpu_arithmetic.cpp` is compiled into `cycles_kernel_cpu` with the kernels' flags, refuses
  an x86-64 oracle with AVX/FMA or reciprocal math, and states the arithmetic in the capability report:
  `backendScope.cpu.arithmetic` = `{"isa":"x86-64 SSE4.2","fpContract":"off","reciprocalMath":"off"}`.
- Fused multiply-add instructions in `libcodebrix_cycles_host.so`: 8,806 before, 0 after (x64); 21,010 in the
  previous ARM64 build, 0 after.

**What changes and what does not.**

- Unaffected (proved): the device-scene glibc flow. The gate binaries built before and after the flag change
  produce bit-identical references from the devices' dumped scenes (HP `triangle_lighting` 6 films and
  `triangle_sample`, S20 `lighting_mis` 8 films), equal to the merge-5 references.
- Changed: every Session-based CPU film (C runner, managed CpuReference backend, host-gate references) and the
  Linux-local independent CPU images of the gates. The gates' own reference programs were already compiled
  `-ffp-contract=off -msse4.2`, but they share the Cycles scene preparation, which was a `-march=native` FMA
  build: the glass render gate's CPU film is `5c441a51` with the old binaries and `da52a2d8` with the new
  ones, same sources. Repeat renders stay bitwise identical; no GPU-versus-CPU verdict got worse.

| Film set (same sources, old flags -> fixed baseline) | CPU films changed | GPU vs CPU practical failures (sum) | strict (sum) |
| --- | --- | --- | --- |
| Oracle corpus: 4 starters + 45 Linux-gate scenes (2 refused by WGSL, as before) | 49 of 49 | 0 -> 0 | 5,403 -> 4,859 |
| glTF tool: sample, sample-sun, factor-only bench, textured plane, bench (Blender mapping) | 5 of 5 | 50 -> 11 | 4,899 -> 3,773 |
| Host gate: 786 reference films + inputs + ABI CPU films | 809 of 854 files | 0 -> 0 | 149 -> 153 (ABI light films, strict not required) |

Selected old -> new CPU film-0 hashes: starter diffuse-triangle `e03583fd` -> `a9a2d6e7`, glass-and-area-light
`028cf600` -> `73dc5469`, glossy-sphere `7baffd34` -> `ea6832c7`, textured-plane `2b2c63e0` -> `0b443dbf`;
bench (Blender mapping) `445d954e` -> `f4b08b95`, factor-only bench `8873becc` -> `44683a24`, textured-plane
control `5a25410b` -> `a1d20c08`. The full table (54 films with practical/strict before and after) is frozen in
`native/evidence/merge-20261023c/m1-oracle/` (`hash-table-flags.md`, `hash-table-old-final.md`,
`hash-table-new-final.md` and their `.json`). The factor-only bench's pixel (45,22) (3 practical failures, max 0.0278, a single-path divergence at the
seed) was the FMA: it passes on the baseline without any WGSL change. The environment gate (12 cases) passes on the
baseline: map 628,224 checks (56 strict), samples 200,704 (3,179 strict, was 3,393), films 73,728 (2,684 strict,
max 2.86e-5; was 3,970 and 1.63e-4).

**Camera rays bit-exact (`wavefront_camera.wgsl`).** The camera gate now reports, per ray field, how many
components differ from the CPU in any bit (`rayBitDifferences`, by case and with examples). On the baseline it
found `ray.D` 15,258, `ray.P` 216, `dD` 12,519, `dP` 12,090 and `tmax` 15 of 22,972 paths (all within the
practical bound). Causes and fixes, all with integer `rounded_add` sums so no driver can contract them:

- `transform_direction` (camera to world): Cycles' SSE build accumulates `z*c2`, then `y*c1`, then `x*c0` with
  unfused `madd`; the WGSL let the driver fuse them. New `camera_direction` (SSE grouping, or the scalar
  `(x+y)+z` dot for a scalar oracle).
- `ray->P += nearclip*D`, `interp()` of the perspective motion, the filter and shutter table lookups
  (`(1-t)*a + t*b`) and `len()` of the differentials (the builtin `length` is not correctly rounded).
- The scrambling-distance Cranley-Patterson jitter in `native_rng` (`wavefront_common.wgsl`, shared): the
  product was fused into the sum (cases with distance 0.75 and 0.9 differed; 0.125 is exact either way).
- Rolling shutter: Intel Mesa reassociated `(1 - y/h) - 0.5` with the constant; every sum is now opaque.

Result: 0 differing bits in every ray field over the 24 cases. With camera motion (`--motion`) strict differences
fall from 3,533 (old binaries) to 1,616; time and tmax are exact, the rest is the shared decomposed-motion
interpolation (`wavefront_motion.wgsl`, not changed here; within the practical bound).

**Triangle attributes (`wavefront_attributes.wgsl`, shared).** With exact camera rays the bench still had 2
practical failures. Stage outputs rendered at 1 spp (emission shaders that output Incoming, Position,
Parametric, UV, texture colour, normal, roughness) located them: rays, positions and barycentrics equal the CPU
bit for bit, UVs differed in 296 components. `triangle_interpolate` `(1-u-v)*f0 + u*f1 + v*f2` and the
`dfdx/dfdy` sums were fused by the driver. Each product now passes the order word (header word 3, always 0; the
`svmn_order` mechanism) before the left-to-right sum: UVs are bit-identical and the bench passes. The cost is 112
backend instructions in the bench's `prepare_surface`.

`motion_inverse_cross` modelled Cycles' AVX2-only `_mm_fmsub_ps`; the baseline oracle takes the unfused
`cross()`, so it is now `rounded_cross` (object and deforming motion scenes: practical 0 before and after,
strict within run-to-run variation).

**The bench (Milestone 1 acceptance).** 64x48, 16 spp, 12,288 components, Blender mapping, judged against the
Linux CPU film of the same bundle; device films through the validation app's bundle mode (managed loader):

| Scene | Linux WGSL (Intel, Mesa 25.0.7) | Samsung SM-X700 | HP (Mesa 24.0.8) | compare.py over the four |
| --- | --- | --- | --- | --- |
| bench_01 (sun + constant world) | 0 / 199, max 6.97e-5 | 0 / 110, max 4.30e-5, 183 s | 0 / 212, max 3.78e-5, 236 s | perfect |
| bench_01-hdri (importance-sampled HDRI, map 512) | 0 / 367, max 9.16e-5 | 0 / 316, max 7.71e-5, 355 s | 0 / 435, max 9.17e-5, 330 s | perfect |
| textured-plane control | 0 / 656, max 5.53e-5 | 0 / 503, max 1.65e-4, 192 s | 0 / 776, max 1.62e-4, 241 s | perfect |

Practical / strict, maximum absolute error, first GPU render including pipeline compiles. The closest component
is bench pixel (46,19) R at 0.59 of the tolerance on Linux (HP against Linux WGSL 0.91): texture sampling still
differs from the CPU in the last bit (1,356 components at 1 spp, max 3.6e-7), the next site to make exact.

Open items (in "Open device items"): the bench's `prepare_surface` size (item 12), texture-sampling last-bit
parity (item 14), the motion arithmetic's last bits (item 15), the macOS recipes at the baseline (item 16).
Evidence, frozen in `native/evidence/merge-20261023c/m1-oracle/`: the hash tables above, `camera/` (per-field ray
bit differences), `android-app/s1-*` and `h1-*` (the bundle runs on the Samsung and the HP), `oracles-assets/` and `comparator/`,
`linux-arm64-record/`, `regress/`, and the S20 runs `runs/s20` and `runs/s20-run2-baseline-without-a650`.

## Merge wave 7 (2026-10-23)

Host gate criterion: the GPU 64-sample host film (`gpu/run.3`, `gpu-exit/run.3`, against the session64 CPU
reference) is judged practical-required with strict differences recorded, as the ABI light films are, in
`host_gate.py` and `android_host_gate.py`, because its atomic accumulation order varies between runs of one binary and
the fixed-baseline CPU reference moved one float step: on the merged tree it failed strict in 3 of 4 Linux runs at
component 1742 (difference 1.49e-7 against a bound of 1.30e-7, every run within practical). The default Android and
Linux ARM64 gate set (`build_cycles_android.py`) now includes `principled_svm`, `transparent_shadow` and
`codebrix_cycles_environment_gate`.

## Merge wave 7: device tables

Generated by `native/work/merge7/tools/device_tables.py` from each run's `results.json` (merge wave 7, part 2; the runs are frozen in `native/evidence/merge-20261023c/merge7/runs/<device>/`). Wall times are device seconds per job; "Judged against" names the reference the result was judged against (glibc device-scene flow, the device's own CPU, or the source capture's CPU film).

### samsung

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-m7 | principled_svm | 118.6 | PASS | glibc, device-scene | strictFloatFailures=634, maximumAbsoluteError=3.61e-06 |
| materials-m7 | principled_bounce | 85.3 | PASS | device's own CPU / gate | strictFloatFailures=3466, maximumAbsoluteError=0.125 |
| materials-m7 | principled_render | 68.4 | PASS | glibc, device-scene | strictImageFailures=67, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=67 max=6.44e-06 |
| materials-m7 | nodes_svm | 1506.7 | PASS | glibc, device-scene | strictFloatFailures=18450, maximumAbsoluteError=0.00195 |
| materials-m7 | nodes_world | 505.8 | PASS | device's own CPU / gate | strictFloatFailures=16230, maximumAbsoluteError=6.1e-05 |
| materials-m7 | nodes_render | 115.5 | PASS | glibc, device-scene | strictImageFailures=1689, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1689 max=3.72e-05 |
| materials-m7 | principled-replay | 43.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.44e-06, strictImageFailures=67 |
| materials-m7 | nodes-replay | 91.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.72e-05, strictImageFailures=1689 |
| triangle-m7 | triangle_sample | 21.3 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| triangle-m7 | surface | 24.1 | PASS | device's own CPU / gate | strictFloatFailures=1246, maximumAbsoluteError=3.81e-06 |
| triangle-m7 | triangle_lighting | 80.6 | PASS | glibc, device-scene | maximumAbsoluteError=1.79e-06; host re-judged vs glibc PASS: practical=0 strict=490 max=1.79e-06 |
| triangle-m7 | replay-0 | 16.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| triangle-m7 | replay-1 | 21.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=0 |
| triangle-m7 | replay-2 | 21.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.41e-07, strictImageFailures=6 |
| triangle-m7 | replay-3 | 22.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-06, strictImageFailures=233 |
| triangle-m7 | replay-4 | 21.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.58e-07, strictImageFailures=8 |
| triangle-m7 | replay-5 | 35.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-06, strictImageFailures=231 |
| emitter-m7 | emitter_sample | 8.0 | PASS | glibc, device-scene | maximumAbsoluteError=9.06e-06; host re-judged vs glibc PASS: practical=0 strict=135 max=9.06e-06 |
| regression-m7 | glass_render | 50.3 | PASS | glibc, device-scene | strictImageFailures=63, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=63 max=1.91e-06 |
| regression-m7 | lighting_mis | 29.5 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1057 max=6.08e-06 |
| regression-m7 | transparent_lighting | 91.4 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=685 max=6.02e-06 |
| lighting-m7 | lighting_mis | 29.4 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1057 max=6.08e-06 |
| lighting-m7 | broad_lighting | 59.6 | PASS | glibc, device-scene | maximumAbsoluteError=3.81e-05; host re-judged vs glibc PASS: practical=0 strict=953 max=3.81e-05 |
| lighting-m7 | lighting_mis-replay-0 | 16.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m7 | lighting_mis-replay-1 | 17.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m7 | broad_lighting-replay-0 | 17.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| lighting-m7 | broad_lighting-replay-1 | 17.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.17e-07, strictImageFailures=13 |
| transparent-m7 | transparent_shadow | 17.6 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-m7 | transparent_lighting | 92.8 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=685 max=6.02e-06 |
| transparent-m7 | transparent_lighting-replay-0 | 20.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m7 | transparent_lighting-replay-1 | 20.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m7 | transparent_lighting-replay-2 | 25.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=73 |
| transparent-m7 | transparent_lighting-replay-3 | 26.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.55e-06, strictImageFailures=133 |
| transparent-m7 | transparent_lighting-replay-4 | 27.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=167 |
| transparent-m7 | transparent_lighting-replay-5 | 27.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.9e-07, strictImageFailures=3 |
| transparent-m7 | transparent_lighting-replay-6 | 26.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=103 |
| transparent-m7 | transparent_lighting-replay-7 | 26.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=206 |
| transparent-m7 | transparent-shadow-replay-direct | 6.0 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m7 | transparent-shadow-replay-indexed | 6.1 | PASS | source capture CPU film | maximumAbsoluteImageError=0, strictImageFailures=0 |
| terminator-m7 | shadow_terminator | 100.7 | PASS | glibc, device-scene | maximumAbsoluteError=6.2e-05; host re-judged vs glibc PASS: practical=0 strict=114 max=6.2e-05 |
| terminator-m7 | terminator-replay-0 | 13.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-1 | 15.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-2 | 15.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-3 | 15.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-4 | 25.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| terminator-m7 | terminator-replay-5 | 25.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| terminator-m7 | terminator-replay-6 | 25.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| terminator-m7 | terminator-replay-7 | 25.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| terminator-m7 | terminator-replay-8 | 26.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.93e-05, strictImageFailures=8 |
| terminator-m7 | terminator-replay-9 | 37.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.91e-05, strictImageFailures=14 |
| spec-refusal-m7 | glass_render-spec | 47.5 | PASS | glibc, device-scene | strictImageFailures=63, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=63 max=1.91e-06 |
| spec-refusal-m7 | glass_render-nospec-refused | 0.2 | PASS | expected refusal |  |
| spec-refusal-m7 | glass_render-superset-refused | 0.2 | PASS | expected refusal |  |
| environment-m7 | environment | 455.8 | PASS | glibc, device-scene | maximumAbsoluteError=3.81e-06; host re-judged vs glibc PASS: practical=0 strict=349 max=3.81e-06 |
| environment-m7 | environment-replay-0 | 25.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.86e-06, strictImageFailures=48 |
| environment-m7 | environment-replay-1 | 39.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-06, strictImageFailures=36 |
| environment-m7 | environment-replay-2 | 33.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.86e-06, strictImageFailures=40 |
| environment-m7 | environment-replay-3 | 40.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-06, strictImageFailures=30 |
| environment-m7 | environment-replay-4 | 42.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=62 |
| environment-m7 | environment-replay-5 | 36.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=28 |
| environment-m7 | environment-replay-6 | 64.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=5 |
| environment-m7 | environment-replay-7 | 61.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| environment-m7 | environment-replay-8 | 61.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.54e-07, strictImageFailures=41 |
| environment-m7 | environment-replay-9 | 63.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.53e-07, strictImageFailures=4 |
| environment-m7 | environment-replay-10 | 64.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.43e-06, strictImageFailures=39 |
| environment-m7 | environment-replay-11 | 61.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.43e-06, strictImageFailures=16 |
| arm-m7 | microfacet_render | 46.0 | PASS | glibc, device-scene | strictImageFailures=100, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=100 max=2.38e-06 |
| motion-m7 | render-static | 45.7 | PASS | glibc, device-scene | strictImageFailures=326, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=326 max=7.63e-06 |
| motion-m7 | render-motion-0 | 42.9 | PASS | glibc, device-scene | strictImageFailures=322, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=322 max=2.53e-05 |
| motion-m7 | render-motion-1 | 43.8 | PASS | glibc, device-scene | strictImageFailures=287, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=287 max=7.63e-06 |
| motion-m7 | render-motion-2 | 44.4 | PASS | glibc, device-scene | strictImageFailures=351, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=351 max=1.67e-05 |
| motion-m7 | render-motion-3 | 44.4 | PASS | glibc, device-scene | strictImageFailures=602, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=602 max=3.36e-05 |
| motion-m7 | render-motion-4 | 43.8 | PASS | glibc, device-scene | strictImageFailures=328, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=328 max=1e-05 |
| motion-m7 | render-motion-5 | 44.5 | PASS | glibc, device-scene | strictImageFailures=312, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=312 max=1.57e-05 |
| motion-m7 | render-motion-6 | 42.7 | PASS | glibc, device-scene | strictImageFailures=515, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=515 max=4.58e-05 |
| motion-m7 | render-motion-7 | 43.1 | PASS | glibc, device-scene | strictImageFailures=327, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=327 max=1e-05 |
| pixel-motion-own | object-moving-images | 45.2 | PASS | device's own CPU / gate | maximumAbsoluteError=6.08e-06 |
| pixel-motion-own | object-stationary-images | 36.3 | PASS | device's own CPU / gate | maximumAbsoluteError=6.08e-06 |
| pixel-motion-own | object-replay-motion-0 | 31.2 | PASS | source capture CPU film | maximumAbsoluteImageError=2.38e-07, strictImageFailures=6 |
| pixel-motion-own | object-replay-motion-1 | 32.2 | PASS | source capture CPU film | maximumAbsoluteImageError=2.92e-06, strictImageFailures=17 |
| pixel-motion-own | object-replay-motion-2 | 32.2 | PASS | source capture CPU film | maximumAbsoluteImageError=2.43e-06, strictImageFailures=290 |
| pixel-motion-own | object-replay-motion-3 | 32.5 | PASS | source capture CPU film | maximumAbsoluteImageError=1.02e-07, strictImageFailures=1 |
| pixel-motion-own | object-replay-motion-4 | 32.9 | PASS | source capture CPU film | maximumAbsoluteImageError=6.08e-06, strictImageFailures=288 |
| pixel-motion-own | object-replay-motion-5 | 33.9 | PASS | source capture CPU film | maximumAbsoluteImageError=4.53e-06, strictImageFailures=59 |
| pixel-motion-own | object-replay-motion-6 | 33.0 | PASS | source capture CPU film | maximumAbsoluteImageError=6.08e-06, strictImageFailures=335 |
| pixel-motion-own | object-replay-motion-7 | 32.9 | PASS | source capture CPU film | maximumAbsoluteImageError=6.02e-06, strictImageFailures=241 |
| pixel-motion-x64 | object-moving-images | 46.7 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1180 max=6.08e-06 |
| pixel-motion-x64 | object-stationary-images | 36.8 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1135 max=6.08e-06 |
| pixel-motion-x64 | object-replay-motion-0 | 33.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.62e-06, strictImageFailures=8 |
| pixel-motion-x64 | object-replay-motion-1 | 34.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.36e-07, strictImageFailures=10 |
| pixel-motion-x64 | object-replay-motion-2 | 34.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.4e-06, strictImageFailures=291 |
| pixel-motion-x64 | object-replay-motion-3 | 34.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.31e-09, strictImageFailures=0 |
| pixel-motion-x64 | object-replay-motion-4 | 34.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=271 |
| pixel-motion-x64 | object-replay-motion-5 | 34.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.29e-06, strictImageFailures=45 |
| pixel-motion-x64 | object-replay-motion-6 | 34.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=329 |
| pixel-motion-x64 | object-replay-motion-7 | 35.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=226 |
| volume-m7 | volume-state | 10.3 | PASS | device's own CPU / gate |  |
| volume-m7 | volume-absorption | 62.0 | PASS | glibc, device-scene | strictImageFailures=834, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=834 max=2.29e-05 |
| volume-m7 | volume-isotropic | 84.0 | PASS | glibc, device-scene | strictImageFailures=1429, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1429 max=3.05e-05 |
| volume-m7 | volume-forward | 79.0 | PASS | glibc, device-scene | strictImageFailures=1472, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1472 max=3.05e-05 |
| volume-m7 | volume-backward | 79.3 | PASS | glibc, device-scene | strictImageFailures=1366, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1366 max=3.05e-05 |
| volume-m7 | boundary-state | 23.2 | PASS | device's own CPU / gate |  |
| volume-m7 | boundary-compaction-guard | 4.4 | PASS | device's own CPU / gate |  |
| volume-m7 | closed-single | 98.9 | PASS | glibc, device-scene | strictImageFailures=813, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=813 max=3.05e-05 |
| volume-m7 | closed-overlap | 153.2 | PASS | glibc, device-scene | strictImageFailures=1007, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1007 max=3.05e-05 |
| volume-m7 | closed-inside | 145.5 | PASS | glibc, device-scene | strictImageFailures=2054, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=2054 max=3.05e-05 |
| volume-m7 | volume-replay-absorption | 16.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.29e-05, strictImageFailures=834 |
| volume-m7 | volume-replay-isotropic | 17.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1429 |
| volume-m7 | volume-replay-forward | 17.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1472 |
| volume-m7 | volume-replay-backward | 17.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1366 |
| volume-m7 | closed-replay-single | 18.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=813 |
| volume-m7 | closed-replay-overlap | 28.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=1007 |
| volume-m7 | closed-replay-inside | 28.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=2054 |
| hostcap-linux-triangle | tri0 | 16.8 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=12 |
| hostcap-linux-triangle | tri1 | 21.2 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| hostcap-linux-triangle | tri2 | 21.3 | PASS | source capture CPU film | maximumAbsoluteImageError=6.41e-07, strictImageFailures=12 |
| hostcap-linux-triangle | tri3 | 22.1 | PASS | source capture CPU film | maximumAbsoluteImageError=1.76e-06, strictImageFailures=233 |
| hostcap-linux-triangle | tri4 | 21.8 | PASS | source capture CPU film | maximumAbsoluteImageError=2.53e-07, strictImageFailures=5 |
| hostcap-linux-triangle | tri5 | 35.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.79e-06, strictImageFailures=237 |
| hostcap-linux-terminator | term0 | 12.7 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term1 | 14.7 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term2 | 14.9 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term3 | 15.0 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term4 | 25.5 | PASS | source capture CPU film | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| hostcap-linux-terminator | term5 | 26.0 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| hostcap-linux-terminator | term6 | 25.6 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-05, strictImageFailures=19 |
| hostcap-linux-terminator | term7 | 26.6 | PASS | source capture CPU film | maximumAbsoluteImageError=6.2e-05, strictImageFailures=27 |
| hostcap-linux-terminator | term8 | 26.2 | PASS | source capture CPU film | maximumAbsoluteImageError=2.93e-05, strictImageFailures=9 |
| hostcap-linux-terminator | term9 | 35.2 | PASS | source capture CPU film | maximumAbsoluteImageError=2.91e-05, strictImageFailures=15 |

### hp

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-m7 | principled_svm | 162.3 | PASS | glibc, device-scene | strictFloatFailures=946, maximumAbsoluteError=9.54e-07 |
| materials-m7 | principled_bounce | 234.2 | PASS | device's own CPU / gate | strictFloatFailures=5230, maximumAbsoluteError=0.125 |
| materials-m7 | principled_render | 140.2 | PASS | glibc, device-scene | strictImageFailures=91, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=91 max=6.44e-06 |
| materials-m7 | nodes_svm | 802.8 | PASS | glibc, device-scene | strictFloatFailures=10978, maximumAbsoluteError=0.0107 |
| materials-m7 | nodes_world | 257.2 | PASS | device's own CPU / gate | strictFloatFailures=9052, maximumAbsoluteError=6.1e-05 |
| materials-m7 | nodes_render | 96.4 | PASS | glibc, device-scene | strictImageFailures=1794, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1794 max=0.000103 |
| materials-m7 | principled-replay | 118.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.44e-06, strictImageFailures=91 |
| materials-m7 | nodes-replay | 73.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=0.000103, strictImageFailures=1794 |
| triangle-m7 | triangle_sample | 23.1 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| triangle-m7 | surface | 38.8 | PASS | device's own CPU / gate | strictFloatFailures=1801, maximumAbsoluteError=3.81e-06 |
| triangle-m7 | triangle_lighting | 102.6 | PASS | glibc, device-scene | maximumAbsoluteError=2.32e-06; host re-judged vs glibc PASS: practical=0 strict=867 max=2.32e-06 |
| triangle-m7 | replay-0 | 37.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=9 |
| triangle-m7 | replay-1 | 46.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| triangle-m7 | replay-2 | 47.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.41e-07, strictImageFailures=12 |
| triangle-m7 | replay-3 | 46.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-06, strictImageFailures=426 |
| triangle-m7 | replay-4 | 46.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.38e-07, strictImageFailures=7 |
| triangle-m7 | replay-5 | 66.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.32e-06, strictImageFailures=413 |
| emitter-m7 | emitter_sample | 20.0 | PASS | glibc, device-scene | maximumAbsoluteError=0.00513; host re-judged vs glibc PASS: practical=0 strict=235 max=0.00513 |
| regression-m7 | glass_render | 60.9 | PASS | glibc, device-scene | strictImageFailures=104, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=104 max=9.54e-07 |
| regression-m7 | lighting_mis | 52.2 | PASS | glibc, device-scene | maximumAbsoluteError=8.34e-06; host re-judged vs glibc PASS: practical=0 strict=2682 max=8.34e-06 |
| regression-m7 | transparent_lighting | 79.7 | PASS | glibc, device-scene | maximumAbsoluteError=7.75e-06; host re-judged vs glibc PASS: practical=0 strict=1679 max=7.75e-06 |
| lighting-m7 | lighting_mis | 52.1 | PASS | glibc, device-scene | maximumAbsoluteError=8.34e-06; host re-judged vs glibc PASS: practical=0 strict=2682 max=8.34e-06 |
| lighting-m7 | broad_lighting | 68.0 | PASS | glibc, device-scene | maximumAbsoluteError=5.34e-05; host re-judged vs glibc PASS: practical=0 strict=1732 max=5.34e-05 |
| lighting-m7 | lighting_mis-replay-0 | 39.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=3 |
| lighting-m7 | lighting_mis-replay-1 | 39.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=11 |
| lighting-m7 | broad_lighting-replay-0 | 39.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.79e-07, strictImageFailures=1 |
| lighting-m7 | broad_lighting-replay-1 | 39.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.07e-07, strictImageFailures=26 |
| transparent-m7 | transparent_shadow | 12.4 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-m7 | transparent_lighting | 78.9 | PASS | glibc, device-scene | maximumAbsoluteError=7.75e-06; host re-judged vs glibc PASS: practical=0 strict=1679 max=7.75e-06 |
| transparent-m7 | transparent_lighting-replay-0 | 43.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.49e-07, strictImageFailures=1 |
| transparent-m7 | transparent_lighting-replay-1 | 43.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=8 |
| transparent-m7 | transparent_lighting-replay-2 | 49.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.91e-06, strictImageFailures=89 |
| transparent-m7 | transparent_lighting-replay-3 | 49.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.01e-06, strictImageFailures=323 |
| transparent-m7 | transparent_lighting-replay-4 | 49.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.75e-06, strictImageFailures=435 |
| transparent-m7 | transparent_lighting-replay-5 | 50.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.75e-07, strictImageFailures=4 |
| transparent-m7 | transparent_lighting-replay-6 | 48.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.56e-06, strictImageFailures=299 |
| transparent-m7 | transparent_lighting-replay-7 | 50.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.79e-06, strictImageFailures=520 |
| transparent-m7 | transparent-shadow-replay-direct | 5.8 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-m7 | transparent-shadow-replay-indexed | 5.8 | PASS | source capture CPU film | maximumAbsoluteImageError=7.45e-09, strictImageFailures=0 |
| terminator-m7 | shadow_terminator | 155.1 | PASS | glibc, device-scene | maximumAbsoluteError=1.53e-05; host re-judged vs glibc PASS: practical=0 strict=107 max=1.53e-05 |
| terminator-m7 | terminator-replay-0 | 32.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-1 | 40.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-2 | 41.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-3 | 40.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| terminator-m7 | terminator-replay-4 | 68.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=25 |
| terminator-m7 | terminator-replay-5 | 68.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=21 |
| terminator-m7 | terminator-replay-6 | 68.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=21 |
| terminator-m7 | terminator-replay-7 | 68.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=25 |
| terminator-m7 | terminator-replay-8 | 67.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.38e-07, strictImageFailures=5 |
| terminator-m7 | terminator-replay-9 | 82.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.54e-07, strictImageFailures=10 |
| spec-refusal-m7 | glass_render-spec | 59.7 | PASS | glibc, device-scene | strictImageFailures=104, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=104 max=9.54e-07 |
| spec-refusal-m7 | glass_render-nospec-refused | 0.3 | PASS | expected refusal |  |
| spec-refusal-m7 | glass_render-superset-refused | 0.3 | PASS | expected refusal |  |
| environment-m7 | environment | 348.2 | PASS | glibc, device-scene | maximumAbsoluteError=2.86e-05; host re-judged vs glibc PASS: practical=0 strict=1343 max=2.86e-05 |
| environment-m7 | environment-replay-0 | 46.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.25e-06, strictImageFailures=122 |
| environment-m7 | environment-replay-1 | 71.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-06, strictImageFailures=135 |
| environment-m7 | environment-replay-2 | 62.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.96e-06, strictImageFailures=146 |
| environment-m7 | environment-replay-3 | 71.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=8.82e-06, strictImageFailures=123 |
| environment-m7 | environment-replay-4 | 71.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=216 |
| environment-m7 | environment-replay-5 | 62.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.86e-05, strictImageFailures=130 |
| environment-m7 | environment-replay-6 | 108.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=8.52e-06, strictImageFailures=65 |
| environment-m7 | environment-replay-7 | 110.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.77e-07, strictImageFailures=7 |
| environment-m7 | environment-replay-8 | 110.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.69e-05, strictImageFailures=163 |
| environment-m7 | environment-replay-9 | 110.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.66e-06, strictImageFailures=47 |
| environment-m7 | environment-replay-10 | 110.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.91e-06, strictImageFailures=136 |
| environment-m7 | environment-replay-11 | 110.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.43e-06, strictImageFailures=53 |
| hostcap-linux-triangle-run1 | tri0 | 39.9 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=9 |
| hostcap-linux-triangle-run1 | tri1 | 49.2 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| hostcap-linux-triangle-run1 | tri2 | 49.7 | PASS | source capture CPU film | maximumAbsoluteImageError=6.41e-07, strictImageFailures=12 |
| hostcap-linux-triangle-run1 | tri3 | 49.1 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-06, strictImageFailures=426 |
| hostcap-linux-triangle-run1 | tri4 | 49.4 | PASS | source capture CPU film | maximumAbsoluteImageError=2.38e-07, strictImageFailures=7 |
| hostcap-linux-triangle-run1 | tri5 | 69.3 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-06, strictImageFailures=412 |
| hostcap-linux-terminator-run1 | term0 | 34.4 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator-run1 | term1 | 41.5 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator-run1 | term2 | 42.2 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator-run1 | term3 | 41.3 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator-run1 | term4 | 69.2 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=25 |
| hostcap-linux-terminator-run1 | term5 | 68.4 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=21 |
| hostcap-linux-terminator-run1 | term6 | 69.5 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=21 |
| hostcap-linux-terminator-run1 | term7 | 69.5 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=25 |
| hostcap-linux-terminator-run1 | term8 | 70.2 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=8 |
| hostcap-linux-terminator-run1 | term9 | 83.8 | PASS | source capture CPU film | maximumAbsoluteImageError=1.07e-06, strictImageFailures=12 |
| arm-m7 | microfacet_render | 60.3 | PASS | glibc, device-scene | strictImageFailures=119, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=119 max=1.91e-06 |
| motion-m7 | render-static | 45.1 | PASS | glibc, device-scene | strictImageFailures=400, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=400 max=7.63e-06 |
| motion-m7 | render-motion-0 | 49.3 | PASS | glibc, device-scene | strictImageFailures=407, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=407 max=2.53e-05 |
| motion-m7 | render-motion-1 | 48.9 | PASS | glibc, device-scene | strictImageFailures=361, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=361 max=1.14e-05 |
| motion-m7 | render-motion-2 | 49.7 | PASS | glibc, device-scene | strictImageFailures=442, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=442 max=1.67e-05 |
| motion-m7 | render-motion-3 | 49.9 | PASS | glibc, device-scene | strictImageFailures=657, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=657 max=3.36e-05 |
| motion-m7 | render-motion-4 | 49.1 | PASS | glibc, device-scene | strictImageFailures=443, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=443 max=4.48e-05 |
| motion-m7 | render-motion-5 | 49.4 | PASS | glibc, device-scene | strictImageFailures=382, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=382 max=1.57e-05 |
| motion-m7 | render-motion-6 | 48.3 | PASS | glibc, device-scene | strictImageFailures=592, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=592 max=4.58e-05 |
| motion-m7 | render-motion-7 | 48.4 | PASS | glibc, device-scene | strictImageFailures=444, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=444 max=4.48e-05 |
| volume-m7 | volume-state | 11.8 | PASS | device's own CPU / gate |  |
| volume-m7 | volume-absorption | 60.2 | PASS | glibc, device-scene | strictImageFailures=1133, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1133 max=1.53e-05 |
| volume-m7 | volume-isotropic | 76.5 | PASS | glibc, device-scene | strictImageFailures=1607, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1607 max=3.24e-05 |
| volume-m7 | volume-forward | 76.6 | PASS | glibc, device-scene | strictImageFailures=1665, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1665 max=4.67e-05 |
| volume-m7 | volume-backward | 75.8 | PASS | glibc, device-scene | strictImageFailures=1609, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1609 max=4.01e-05 |
| volume-m7 | boundary-state | 46.7 | PASS | device's own CPU / gate |  |
| volume-m7 | boundary-compaction-guard | 7.1 | PASS | device's own CPU / gate |  |
| volume-m7 | closed-single | 91.6 | PASS | glibc, device-scene | strictImageFailures=974, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=974 max=3.05e-05 |
| volume-m7 | closed-overlap | 148.6 | PASS | glibc, device-scene | strictImageFailures=1251, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=1251 max=4.58e-05 |
| volume-m7 | closed-inside | 144.5 | PASS | glibc, device-scene | strictImageFailures=2283, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=2283 max=2.29e-05 |
| volume-m7 | volume-replay-absorption | 27.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.53e-05, strictImageFailures=1133 |
| volume-m7 | volume-replay-isotropic | 27.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.24e-05, strictImageFailures=1607 |
| volume-m7 | volume-replay-forward | 27.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.67e-05, strictImageFailures=1665 |
| volume-m7 | volume-replay-backward | 27.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.01e-05, strictImageFailures=1609 |
| volume-m7 | closed-replay-single | 28.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.05e-05, strictImageFailures=974 |
| volume-m7 | closed-replay-overlap | 54.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.58e-05, strictImageFailures=1251 |
| volume-m7 | closed-replay-inside | 55.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.29e-05, strictImageFailures=2283 |
| hostcap-linux-triangle | tri0 | 40.4 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=9 |
| hostcap-linux-triangle | tri1 | 49.1 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| hostcap-linux-triangle | tri2 | 49.0 | PASS | source capture CPU film | maximumAbsoluteImageError=6.41e-07, strictImageFailures=12 |
| hostcap-linux-triangle | tri3 | 48.9 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-06, strictImageFailures=426 |
| hostcap-linux-triangle | tri4 | 49.5 | PASS | source capture CPU film | maximumAbsoluteImageError=2.38e-07, strictImageFailures=7 |
| hostcap-linux-triangle | tri5 | 68.9 | PASS | source capture CPU film | maximumAbsoluteImageError=2.32e-06, strictImageFailures=412 |
| hostcap-linux-terminator | term0 | 34.4 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term1 | 41.3 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term2 | 41.6 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term3 | 41.6 | PASS | source capture CPU film | maximumAbsoluteImageError=5.96e-08, strictImageFailures=0 |
| hostcap-linux-terminator | term4 | 68.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=25 |
| hostcap-linux-terminator | term5 | 68.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=21 |
| hostcap-linux-terminator | term6 | 68.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=21 |
| hostcap-linux-terminator | term7 | 69.1 | PASS | source capture CPU film | maximumAbsoluteImageError=1.53e-05, strictImageFailures=25 |
| hostcap-linux-terminator | term8 | 70.1 | PASS | source capture CPU film | maximumAbsoluteImageError=4.77e-07, strictImageFailures=8 |
| hostcap-linux-terminator | term9 | 84.9 | PASS | source capture CPU film | maximumAbsoluteImageError=1.07e-06, strictImageFailures=12 |

### s20

| Corpus | Job | Wall s | Result | Judged against | Numbers |
| --- | --- | --- | --- | --- | --- |
| materials-s20-principled_svm | principled_svm | 413.4 | PASS | glibc, device-scene | strictFloatFailures=557, maximumAbsoluteError=3.59e-06 |
| a650-refusals-m7 | nodes_world-refused | 0.5 | PASS | expected refusal |  |
| a650-refusals-m7 | nodes_svm-refused | 0.4 | PASS | expected refusal |  |
| a650-refusals-m7 | nodes_render-refused | 0.5 | PASS | expected refusal |  |
| triangle-s20-triangle_sample | triangle_sample | 82.6 | PASS | glibc, device-scene | maximumAbsoluteError=0.000488; host re-judged vs glibc PASS: practical=0 strict=865 max=0.000488 |
| regression-s20-glass_render | glass_render | 87.6 | PASS | glibc, device-scene | strictImageFailures=64, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=64 max=1.91e-06 |
| regression-s20-lighting_mis | lighting_mis | 66.9 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1057 max=6.08e-06 |
| triangle-s20-surface | surface | 46.5 | PASS | device's own CPU / gate | strictFloatFailures=1244, maximumAbsoluteError=3.81e-06 |
| transparent-s20-transparent_lighting | transparent_lighting | 203.8 | PASS | glibc, device-scene | maximumAbsoluteError=6.02e-06; host re-judged vs glibc PASS: practical=0 strict=683 max=6.02e-06 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-0 | 52.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-1 | 54.0 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-2 | 64.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=3.81e-06, strictImageFailures=72 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-3 | 64.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=1.55e-06, strictImageFailures=133 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-4 | 65.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=167 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-5 | 65.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=7.9e-07, strictImageFailures=3 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-6 | 64.2 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=103 |
| transparent-s20-transparent_lighting | transparent_lighting-replay-7 | 64.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=205 |
| transparent-s20-transparent_shadow | transparent_shadow | 16.2 | PASS | device's own CPU / gate | maximumAbsoluteError=1.19e-07 |
| transparent-s20-transparent_shadow | transparent-shadow-replay-direct | 11.2 | PASS | source capture CPU film | maximumAbsoluteImageError=1.19e-07, strictImageFailures=0 |
| transparent-s20-transparent_shadow | transparent-shadow-replay-indexed | 11.0 | PASS | source capture CPU film | maximumAbsoluteImageError=0, strictImageFailures=0 |
| materials-s20-principled_render | principled_render | 212.2 | PASS | glibc, device-scene | strictImageFailures=64, strictStageFailures=0; host re-judged vs glibc PASS: practical=0 strict=64 max=6.44e-06 |
| materials-s20-principled_render | principled-replay | 173.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.44e-06, strictImageFailures=64 |
| pixel-motion-s20-object-moving-images | object-moving-images | 149.7 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1181 max=6.08e-06 |
| pixel-motion-s20-object-moving-images | object-replay-motion-0 | 128.4 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.62e-06, strictImageFailures=7 |
| pixel-motion-s20-object-moving-images | object-replay-motion-1 | 133.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=5.36e-07, strictImageFailures=10 |
| pixel-motion-s20-object-moving-images | object-replay-motion-2 | 182.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.4e-06, strictImageFailures=291 |
| pixel-motion-s20-object-moving-images | object-replay-motion-3 | 189.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.31e-09, strictImageFailures=0 |
| pixel-motion-s20-object-moving-images | object-replay-motion-4 | 190.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=272 |
| pixel-motion-s20-object-moving-images | object-replay-motion-5 | 189.6 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.29e-06, strictImageFailures=45 |
| pixel-motion-s20-object-moving-images | object-replay-motion-6 | 191.1 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=329 |
| pixel-motion-s20-object-moving-images | object-replay-motion-7 | 191.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=227 |
| pixel-motion-s20-deforming-moving-images | deforming-moving-images | 234.5 | PASS | glibc, device-scene | maximumAbsoluteError=6.08e-06; host re-judged vs glibc PASS: practical=0 strict=1151 max=6.08e-06 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-0 | 85.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.38e-07, strictImageFailures=2 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-1 | 131.3 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=4.17e-07, strictImageFailures=7 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-2 | 143.5 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.4e-06, strictImageFailures=304 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-3 | 188.9 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=9.31e-09, strictImageFailures=0 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-4 | 188.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=280 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-5 | 188.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=2.98e-06, strictImageFailures=34 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-6 | 187.7 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.08e-06, strictImageFailures=300 |
| pixel-motion-s20-deforming-moving-images | deforming-replay-motion-7 | 186.8 | PASS | glibc device-scene (replay) | maximumAbsoluteImageError=6.02e-06, strictImageFailures=224 |
| materials-s20-principled_bounce | principled_bounce | 337.3 | PASS | device's own CPU / gate | strictFloatFailures=2796, maximumAbsoluteError=0.125 |

## Surface entries under the Intel compile envelope (lane m2-shrink, 2026-10-24)

The textured-Principled bench made the largest consumer-scene entries of the tree: the HDRI bench's `prepare_surface`
measured 61,690 Intel backend instructions on Mesa 25.0.7 (above the 60,000 envelope every gate entry keeps, below the
65,535 limit of "Linux reference fixes on the updated Mesa"), and the size guard warned on `prepare_surface`,
`shade_light_nee`, `shade_background`, `shader_eval_background` and `shade_shadow_transparent`.

**Where the size was.** Not in the entry partition. The contraction-proof binary32 add `rounded_add`
(`wavefront_float.wgsl`, an integer implementation, about 1.3 KB of WGSL and about 56 Intel instructions per inlined
copy) was inlined 355 times into the HDRI bench's `prepare_surface`: 34% of its inlined WGSL. The copies came from the
helpers that call it two to six times per call (`rounded_add3` 96, `rounded_dot` 82, `surface_transform_row` 54,
`surface_decode_normal` 30, the trigonometry helpers 36). In the background module 475 KB of `shade_background`'s
1.57 MB were the closure setup behind `if(SVM_SURFACE)`, which is false there: the driver removes it, the size guard's
text measure did not.

**Change** (no entry, dispatch, record, region, feature bit, tier or threshold changes):
- Single-body loops. `rounded_add3`, `rounded_dot`, `rounded_normalize`, `rounded_sqrt` (root steps),
  `rounded_divide` (quotient steps), `surface_transform_row`, `surface_decode_normal` and `trig_two_sum` run their
  sums (steps, quotients) through one inlined body in a loop, the pattern of "Adreno 650 lane 2". The bound is
  `rounded_steps(n)` = `n|p(31u)`: push word 31, which no dispatch sets (0), so the compiler cannot unroll the loop;
  iterations past n write nothing. Operands are selected by `select` chains or branches, never by dynamic vector
  indexing. Each sum keeps its operands, operation and order, so every result is bit-identical. Push word 31 is
  reserved for this bound.
- `trig_coeff` keeps its three inlined sums. With its loop form as well, the Adreno 650 (S20) compiler dropped an SVM
  store in the Principled SVM probe (error 8 at path 119, shader 12, the "Adreno 650 lane 2" signature). Arena
  replays of the failing capture on the S20 with single helpers reverted: reverting `trig_coeff`, `rounded_add3` or
  `rounded_dot` each removes the error; reverting `surface_transform_row` or `surface_decode_normal` does not. The
  shipped form passes the replay (0 practical, the same 114 strict as the unchanged module) and the full gate.
- The `NODE_CLOSURE_BSDF` case calls `svm_closure_bsdf`, emitted by `svm_layout()` next to `SVM_SURFACE`: `svm_bsdf`
  in surface modules, error 2 elsewhere (what `if(SVM_SURFACE)` compiled to). The background module's text no longer
  carries the dead closure setup.

Intel backend instructions / inlined WGSL bytes (`intel_compile_envelope.py`, Mesa 25.0.7, before -> after):

| Entry (HDRI bench) | Instructions | Inlined bytes |
| --- | --- | --- |
| `prepare_surface` | 61,690 -> 51,287 | 1,362,166 -> 1,101,295 |
| `shade_light_nee` | 53,393 -> 44,135 | 1,339,634 -> 1,078,251 |
| `shader_eval_background` | 44,352 -> 40,944 | 1,612,338 -> 935,537 |
| `shade_surface` | 43,969 -> 36,166 | 838,577 -> 644,252 |
| `shade_surface_light` | 43,030 -> 40,293 | 858,649 -> 708,769 |
| `shade_shadow_transparent` | 38,964 -> 31,689 | 1,357,328 -> 1,096,457 |
| `shade_background` | 33,086 -> 30,682 | 1,572,290 -> 876,791 |
| `prepare_shader_data` | 12,894 -> 8,396 | 393,257 -> 240,132 |

Every entry of the three bench modules is below 60,000 (worst: bench and HDRI bench 51,287, textured-plane control
52,126; the check exits 0). The size guard no longer warns on the bench or the HDRI bench; it still warns on the
textured-plane control's `prepare_surface` (1,114,357 bytes, 4,357 over; 52,126 instructions). No scene-specialized
gate entry grew: worst gate entries ABI set 44,585 -> 40,441, environment set 43,078 -> 40,341, materials set 52,341 ->
46,850. Smaller entries change the superset grouping (`specialization_check.py`; superset-group entries can be larger
because each group now holds more regions), all groups bit-identical: glass 5 -> 3 groups, Principled 11 -> 6
(unfit regions 9 -> 1), node render 1 -> 4 (unfit 21 -> 9; the scene's own entries are now below the
1,000,000-byte group budget), node world 7 -> 6.

**Bit identity (Linux x64, Intel UHD ADL-S GT1, Mesa 25.0.7).** A GPU identity probe compares every rewritten helper
with its previous definition on 4 x 1,000,000 records of random and special binary32 inputs: 0 differing results
(a deliberately reordered `rounded_dot` is detected). Films, against the unchanged tree's runs: bench, HDRI bench and
textured-plane control at 1 spp (WGSL and CPU, three repeats each) bit-identical; at 16 spp the WGSL films vary run to
run on the unchanged tree too (repeat 0 against 1: 1,178 / 2,689 / 2,361 differing components) and after against
before is within that (0 practical, at most 11 strict); CPU films `f4b08b95` / `fc72f30a` / `a1d20c08` unchanged.
Principled gate (GPU `2e11701d`, CPU `cc861de5`), node gate and node render (`39fa5c6b` / `58156b43`), glass
(`f7c827af` / `da52a2d8`), environment gate (36 films), triangle images (18), the SVM probes and the state gates
(svm_surface, svm_world, nodes_svm, principled_svm, surface, shader_data, closest, camera, device, attribute, image,
normal, image files, render with attributes, images and normals, nodes_world): identical films and reports.
Differences only in the known run-to-run atomic family (transparent-shadow suite: broad_lighting 3/7/8/9,
feature_combination 5, lighting_mis 5, transparent_lighting 2/4/5), the capture-date headers of the gates' input EXRs
(host gate 12, image-file gate 8), and the background gate's film statistics, which vary run to run (strict 196 and
210 in two runs of the same binary; 206, 212 and 180 at merge waves 5, 6 and 7).

**Devices** (judged as the gates define: the glibc reference of the device's own scene, or the Linux CPU film for
the managed-app bundles; practical / strict / maximum):

| Device | Job | Result | Numbers (practical / strict / max) | Merge wave 7 strict |
| --- | --- | --- | --- | --- |
| Samsung SM-X700 | principled_svm | PASS | strict 634, max 3.61e-06 | 634 |
| Samsung SM-X700 | principled_render | PASS | 0 / 67 / 6.44e-06, stage strict 0 | 67 |
| Samsung SM-X700 | nodes_render | PASS | 0 / 1,689 / 3.72e-05 | 1,689 |
| Samsung SM-X700 | environment | PASS | per case as merge wave 7 | as merge wave 7 |
| Samsung SM-X700 | bench bundle (managed app) | PASS | 0 / 113 / 4.29e-05 | 113 |
| Samsung SM-X700 | HDRI bench bundle (managed app) | PASS | 0 / 329 / 7.71e-05 | 329 |
| HP (Android x64) | principled_svm | PASS | strict 946, max 9.54e-07 | 946 |
| HP | principled_render | PASS | 0 / 91 / 6.44e-06 | 91 |
| HP | nodes_render | PASS | 0 / 1,794 / 1.03e-04 | 1,794 |
| HP | environment | PASS | per case as merge wave 7 | as merge wave 7 |
| HP | bench bundle (managed app) | PASS | 0 / 209 / 3.78e-05 | 213 |
| HP | HDRI bench bundle (managed app) | PASS | 0 / 446 / 9.16e-05 | 430 |
| S20 (Adreno 650) | principled_svm | PASS | strict 557, max 3.59e-06 | 557 |
| S20 | transparent_shadow | PASS | strict 0, max 1.19e-07 | 0 |

The lockstep and SVM gates give merge wave 7's strict counts exactly; the managed-app bundle films move a little run
to run (atomic accumulation).

First-render compile times (seconds, cold, merge wave 7 -> this change):

| Entry | Samsung bench | Samsung HDRI | HP bench | HP HDRI |
| --- | --- | --- | --- | --- |
| `prepare_surface` | 115.5 -> 70.9 | 116.5 -> 73.5 | 146.5 -> 122.8 | 146.5 -> 123.6 |
| `shade_light_nee` | | 117.7 -> 72.9 | | 54.6 -> 44.5 |
| `shade_background` | 35.6 -> 5.4 | 39.9 -> 23.6 | 11.7 -> 10.5 | 17.2 -> 15.5 |
| `shader_eval_background` | | 36.9 -> 9.4 | | 22.6 -> 21.3 |
| first GPU render | 177.2 -> 97.2 | 343.8 -> 206.1 | 232.8 -> 189.3 | 326.9 -> 270.1 |

The S20 `principled_svm` gate took 365 s (413 s at merge wave 7).

## Light trees and light linking (lane m2-lighttree, 2026-10-24)

The integrator's light tree (`use_light_tree`, `KERNEL_FEATURE_LIGHT_TREE`) and light linking
(`KERNEL_FEATURE_LIGHT_LINKING`: receiver light sets and emitter set membership) render on the WebGPU device, as the
pinned kernel does them, on the flat light distribution and on the tree. The unmodified `LightManager` builds the tree
(`device_update_tree`, including the per-receiver specialized trees of light linking); the device uploads its arrays
unchanged and validates them before any dispatch (`validate_light_tree`, `native/cycles/lighting.cpp`: node kinds,
child, instance, emitter and lamp indices, leaf sizes, per-object lookups and every light-set root).

Data and stages
- Scene tables: `light_tree_nodes`, `light_tree_emitters`, `light_to_tree`, `object_lookup_offset`,
  `triangle_to_tree` and `object_prim_offset` (`CBC_LIGHT_TREE_TABLES`, `native/cycles/wavefront.h`). Their GPU
  descriptors follow the device tables, so no earlier table index moved; the CPU references and the Android scene
  exchange carry them.
- `wavefront_light_tree.wgsl`: `light_tree_sample<false>` and `light_tree_pdf<false>` (node and emitter importance
  for point, spot, area, sun, background and triangle emitters, the distant node, the leaf reservoirs with their
  uniform fallback, inner-node splitting, mesh subtrees in object space, instance nodes, bit trails). Cycles'
  `fast_sincosf`, `fast_cosf` and `fast_acosf` are reproduced operation by operation and glibc `cosf` through the
  existing glibc-exact disk sine/cosine; every sum of products goes through `rounded_add` (contraction- and
  reassociation-proof), and divisions and square roots are correctly rounded. Selections are integer decisions on
  these values: the selected emitter equals the CPU's for every probe state on Linux, the Samsung and the HP.
- `wavefront_light_link.wgsl`: `light_link_object_match`, the NEE receiver and the forward receiver
  (`path.mis_ray_object`, written at path start and at every non-transparent surface bounce).
- New surface entry `shade_surface_light_select` (feature bit 96 `LIGHT_SELECT`): selects the emitter for each surface
  path (tree or flat distribution, then the link match) and computes the tree's pdf of an emissive-triangle hit for
  its forward MIS weight; the lamp and triangle samplers read the 8-word record (stage record byte 360). New
  background entry `light_tree_forward` (bit 94 `LIGHT_TREE`): per-path tree pdfs of the background light, of every
  MIS sun and of a lamp hit, before `shade_background` and `shade_light_forward` read them. Both are their own
  entries because the traversal alone inlines to about 0.55 MB of WGSL (0.70 MB with object motion); Linux Intel
  measures `shade_surface_light_select` at 40,987 backend instructions and `light_tree_forward` at 23,149. The
  worst gate entry of the light-tree gate is the existing `shade_surface_light` (lamp sampling with the
  background light and an area light) in case 2 (lamps and emissive triangles under an HDRI world): 58,001
  backend instructions, 1,999 below the 60,000 envelope (1,101,856 bytes inlined, under the size guard's threshold of that time,
  1,110,000 bytes); the next additions to that entry need a split. A probe
  entry that inlined the traversal and both emitter samplers (1.5 MB) was miscompiled by Intel Mesa 25.0.7 (wrong
  selections that moved with unrelated code edits): the gate's probes keep the device's split.
- Bit 95 `LIGHT_LINKING`: link checks on lamp intersection (closest), emissive surfaces (connect), sun lights
  (background) and NEE. With the tree, the threshold roulette and `shadow_path.bsdf_eval_average` are skipped as in
  the pinned kernel. Capture entries 21 and 22 (recorder format v10).
- Refused (unchanged): volumes with direct light (so the tree's volume-segment variant is not used).

Gate `codebrix_cycles_light_tree_gate` (`native/cycles/light_tree_gate.cpp`, `native/tools/light_tree_gate.py`), 7 cases:
0 lamps (point, spot, area, sun), 1 a 12-triangle mesh light with a second mesh light and a point, 2 lamps with
emissive triangles under an HDRI world with its background light, 3 one emitter mesh instanced three times (instance
nodes), 4 a moving and deforming emitter, 5 light linking on the flat CDF (tree off), 6 light linking on the tree
(per-receiver trees). Per case: a 4,096-state probe of the selection and the light sample (selection validity,
emitter, sample validity, prim and object exact; selection pdf, point, direction, distance, pdf and eval factor
practical), the tree's forward pdf of a target emitter (`light_tree_pdf<false>`), the GPU image against the
original CPU render (twice, the second captured), and host guards (corrupted tree tables refused).

| Device | Probe valid / forward pdfs / link rejections | Probe numeric strict / max | Films strict / max | Wall |
| --- | --- | --- | --- | --- |
| Linux | 24,047 / 12,820 / 2,379 | 26,771 / 0.0227 | 4,874 / 2.85e-5 | 110 s |
| Samsung SM-X700 | 24,048 / 12,820 / 2,378 | 13,498 / 0.0145 (host re-judge per key 663-3,992) | 3,012 / 1.53e-5 | 732 s |
| HP | 24,047 / 12,820 / 2,379 | 26,731 / 0.0227 (host re-judge per key 1,048-8,165) | 4,932 / 2.85e-5 | 485 s |
All practical PASS; Android judged against the glibc references computed from the device's own scene, host
re-judged (14 references per device, 0 practical failures). The slowest pipeline compile is 17.8 s on the Samsung and 26.2 s on the HP. Replays on Linux,
the Samsung and the HP: all seven captures replay exactly (case 2 since the stable shadow-slot reservation for every
scene with direct light; "Open device items", item 17, resolved). Regression on the devices (Samsung and HP): lighting_mis,
triangle_sample, emitter_sample, triangle_lighting, transparent_lighting, light_state, broad_lighting, glass_render and
principled_render pass; the Samsung environment gate passes with replays of cases 2, 8 and 11. The S20 pair
(principled_svm, transparent_shadow) passes.
Regression (Linux): every gate of the lighting, emitter, environment and materials set passes; films bit-identical to
the wave-7 references except GPU films whose own repeat differs (atomic film accumulation: lighting_mis 5,
transparent_lighting 3, 4, 5). Superset on/off identity (glass_render, 5 groups including the new regions) holds.
Oracle scenes `light-tree/lamps-and-mesh-lights` and `light-tree/light-linking` (Session through the public host
API): CPU vs WGSL on Linux "perfect" (0 practical, 825 and 928 strict).

Light tree gate case 7 (lane cov-a, 2026-10-30): a GGX glass/diffuse receiver (transmission at every hit: full-sphere
importance and `PATH_RAY_MIS_HAD_TRANSMISSION` forward pdfs), with a panel and an area lamp seen through it; the gate
now has 8 cases and 8 replays.

Approximate shadow catcher with the light tree (lane cov-a, 2026-10-30): the split-off background path keeps its catcher
primitive in `isect.prim`, which the pinned `integrate_sun_lights` uses as its lamp offset. `integrate_suns`
(LIGHT_TREE region) now counts the MIS suns below that offset for its tree pdf slots instead of refusing (it failed
with invalid data before). Only light-tree background modules change. Gated by the oracle scene
`combinations/tree-catcher-approximate` (perfect).

Combination oracle scenes (lane cov-a, 2026-10-30): `native/oracle/scenes/combinations/` (`author_combinations.py`),
42 existing scenes with the light tree, light linking, AO, glass/Principled, image textures with normal maps, a
textured emitter, camera motion, terminator offsets or transparent shadows added, CPU against WGSL on Linux: all
perfect.

## Shadow linking

Objects carry a `blocker_shadow_set` and emitters a `shadow_set_membership` (`KERNEL_FEATURE_SHADOW_LINKING`): a shadow ray towards a
shadow-linked emitter passes through objects whose set is not in the emitter's membership, and a bounce also looks for the linked emitters that
the main path's ray cannot reach past its blocker. The WebGPU device renders this as the pinned kernel does, on the flat light distribution and on the tree
(the bracketed notes below give what Cycles v5.3.0 changed in these kernels):

- **Blocker sets** (`intersection_skip_shadow_link`): `shadow_link_skip` in both traversals (`wavefront_closest.wgsl`, `wavefront_shadow_traversal.wgsl`), so next-event
  and dedicated shadow rays, MNEE's probe rays included, follow the light object's membership. A ray without a light object is unaffected.
- **Main path** (`lights_intersect_impl<true>`, `integrate_surface_emission`, `integrate_sun_lights`): indirect rays leave shadow-linked lamps and emissive surfaces to
  the dedicated kernels; suns with a shadow set are skipped by every ray. A surface bounce other than a transparent one, and a phase scatter, go to
  `INTERSECT_DEDICATED_LIGHT` instead of `INTERSECT_CLOSEST`.
- **`INTERSECT_DEDICATED_LIGHT`** (`intersect_dedicated_light`, closest module; `shadow_linking_pick_light_intersection`): up to 1024 closest hits along the bounce's ray,
  through blockers with a set, transparent surfaces and volume boundaries within the bounce limits; emissive hits and lamps (suns only for a ray that
  reaches infinity) of a linked membership are candidates, one picked with the path's LCG (`lcg_step_float` correctly rounded in integers), the count becoming the
  weight. The path's self primitives are stored and its intersection state names the emitter.
- **`SHADE_DEDICATED_LIGHT`**: `shade_dedicated_light_lamp` (background module, after `light_tree_forward`) evaluates a lamp or sun with the forward lamp arithmetic;
  `dedicated_light_tree_pdf` and `shade_dedicated_light` (surface module) take an emissive triangle's forward weight (`triangle_light_forward_weight`), build the shadow path in
  a reserved slot (control op 5, so slot numbers do not depend on atomic order; bounce one less, `PATH_RAY_SHADOW_FOR_LIGHT_LINKING`), and restore the path. The MIS pdf
  comes from either sampler: the distribution's selection pdf or the tree's forward pdf. A non-constant emitter's shadow path goes through `SHADE_LIGHT_NEE`.
  [At Cycles v5.3.0: for a non-constant emitter the kernel also writes the main path's intersection (t, u, v, prim, object, type) to `shadow_isect[0]` of that shadow path
  (`integrator_state_write_shadow_light_isect`), which `SHADE_LIGHT_NEE` reads back; `dedicated_light_weight` is a 16-bit hit count, not a float; and with shadow linking every
  referenced shader with emission that is not constant makes the scene compile `SHADE_LIGHT_NEE` and joins the Light Path node's emitter list. Before, such an emitter that no
  lamp, distribution triangle or tree emitter had made compile was shaded as constant emission; see "Re-pin to Cycles v5.3.0", "Surface integrator".]
- **Specialization**: bit 120 `SHADOW_LINKING`; every edit of shared WGSL is inside a `SHADOW_LINKING` region, so other scenes compile byte-identical modules. Capture entries 51-54 (recorder format v10).
- **Shadow catcher and ambient occlusion**: a path split at a shadow catcher takes the dedicated light kernels with its catcher-pass flag (the shifted visibility of
  `path_state_ray_visibility`, lamps excluded from catcher rays skipped, the shadow path's flag carried to the catcher passes); fast GI's additive AO and the AO pass trace their
  AO shadow rays beside the dedicated ones (a ray without a light object is unaffected by blocker sets), and the dedicated ray keeps the bounce's full length at an AO bounce, as the pinned kernel.
- **Volumes**: shadow linking renders with volumes on the flat distribution and on the light tree, with point, sun, background, spot and area lights and
  sampled emissive triangles: next-event rays from scatter positions carry the light object, so blocker sets apply, and a phase scatter's dedicated ray
  picks spot, area and triangle emitters as a surface bounce's does; on the tree its forward pdfs take the ray segment (`previous_dt`, `light_tree_pdf<true>`), as the
  main path's forward MIS after a phase scatter. With the volume light passes the dedicated shadow path of a phase scatter carries `PATH_RAY_VOLUME_PASS` and the
  main path's pass weights into `film_write_direct_light`; volume emission's emission and light group passes do not depend on shadow linking.
- **Subsurface scattering** with shadow linking renders (section "Subsurface scattering").
- **Refused by name**: path guiding (outside the target) is the only feature
  `enqueue_dedicated_light` refuses ("WebGPU dedicated light optional integration features not implemented"): the pinned dedicated kernels read no other
  optional feature.

Gate `codebrix_cycles_shadow_linking_gate` (`native/cycles/shadow_linking_gate.cpp`, `native/tools/shadow_linking_gate.py`), 23 cases, one device per case, against the unmodified pinned kernels on
the same tables: real path states from the CPU render through both kernels (successor, picked emitter, hit count, stored and restored self primitives, every integer of the shadow path and the
shadow traversal's decision exact; MIS weight, throughput and rays practical); next-event rays towards linked emitters through `intersect_shadow` (decision and hit count exact); the image twice, with the
repeat captured for its replay. Cases: lamps and panels on the flat distribution and on the tree; an HDRI world on each; transparent blockers with a transparent and non-constant emitters; light linking on each;
motion (a moving blocker, a moving emitter, a deforming emitter); a glass receiver; a scattering box with an HDRI world; shadow caustics on each; one emitter both moving and deforming;
a shadow catcher floor (the CPU kernel's split state mapped onto the next free path, as the shadow catcher gate); fast GI with additive AO; the AO pass on the tree; a scattering box with spot and area lamps; a scattering box with sampled emissive panels; a scattering box with every light kind on the tree (these three and the next two also judge the
next-event rays from scatter positions); a scattering box with the volume and light passes; an emissive scattering box with the emission pass and a light group; the scattering box with every light kind rendered with linking, then with its memberships and blocker sets removed on the same scene and device, and then a second scene without linking on the same device (no dedicated kernel queued; the image against the CPU's). Oracle scenes: `shadow-linking/*`.

## Shadow catcher and its film passes (lane m2-shadowcatcher, 2026-10-23/24)

The registered device renders the shadow catcher as the pinned Cycles does and writes the first film passes beyond
Combined: `PASS_SHADOW_CATCHER`, `PASS_SHADOW_CATCHER_SAMPLE_COUNT` and `PASS_SHADOW_CATCHER_MATTE` (and the background
pass of the approximate shadow catcher). The host reads them with the pinned pass accessor (`HostOutput`,
`cbc_host_pass_floats`, managed `ReadPass`); nothing on the device converts passes.

- **Passes.** The surface stage's data-pass refusal now masks only the three shadow catcher bits; every other data
  pass keeps "WebGPU surface data passes not implemented". `validate_shadow_catcher()` (`shadow_catcher.cpp`, called by
  the closest, surface, background and shadow stages) checks the three offsets (3, 1 and 4 floats) and requires them
  with `integrator.has_shadow_catcher`. Writes follow `film/light_passes.h` exactly (`wavefront_shadow_catcher.wgsl`):
  matte paths (no `PATH_RAY_SHADOW_CATCHER_HIT`) add to the matte, shadow catcher paths
  (`PATH_RAY_SHADOW_CATCHER_PASS`) add to the catcher pass instead of Combined, `PATH_RAY_SHADOW_CATCHER_BACKGROUND`
  paths write only the background pass, transparency goes to the matte alpha, light passes and light groups are skipped
  for catcher paths, and `film_write_data_passes` keeps its `PATH_RAY_SINGLE_PASS_DONE` bookkeeping.
  A matte path's matte and combined colours are written together under a lock on the matte pass's first word, so the
  two sums take the same order where the CPU's are equal (item 122).
- **Path split.** `intersect_closest` makes the split decision (`kernel_shadow_catcher_is_path_split_bounce`), writes
  the sample count and matte alpha, sets `PATH_RAY_SHADOW_CATCHER_HIT` and records the new path's kernel and shader in
  a per-path mark. Two dispatches of the `shadow_catcher` module then take new path indices from
  `next_main_path_index` in ascending path order (one of the orders the upstream atomic allows; renders and the
  integer state stay reproducible), copy every main-path field with the compaction descriptors
  (`integrator_state_copy_only`) and initialize the copy: `PATH_RAY_SHADOW_CATCHER_PASS`, and the sorted
  `SHADE_SURFACE` (key from the new index) or `SHADE_BACKGROUND` with `PATH_RAY_SHADOW_CATCHER_BACKGROUND` when the
  background pass exists and the film is opaque. The background stage continues such paths to the sorted surface
  kernel. `DEVICE_KERNEL_INTEGRATOR_SHADOW_CATCHER_COUNT_POSSIBLE_SPLITS` is implemented, so the pinned
  `PathTraceWorkGPU` halves new paths and predicts splits as upstream.
- **Visibility and lights.** Shadow catcher paths and their shadow rays trace with the visibility shifted by 16 bits
  (opaque mask likewise); lamps with `SHADER_EXCLUDE_SHADOW_CATCHER` and mesh lights of non-catcher objects are not
  sampled by them.
- **Caustics.** A shadow catcher that is a caustic receiver splits after its INTERSECT_MNEE routing, the catcher-pass copy
  goes to INTERSECT_MNEE, the shadow catcher background continues to it, and MNEE's own light samplers skip lamps with
  `SHADER_EXCLUDE_SHADOW_CATCHER` on catcher-pass paths (pinned `integrator_intersect_next_kernel`,
  `integrator_split_shadow_catcher`, `light_sample`); the code sits in SHADOW_CATCHER regions nested with MNEE regions
  (`shadow_catcher_gate` case 23). With volumes the shadow catcher renders (see "Shader-defined volumes").
- **Refused.** On the Adreno 650 (S20, not a reference device) a shadow catcher with transparent shadows and direct light is
  refused before any pipeline compiles: the transparent shadow stage of such a scene stopped with SVM error 8
  ("invalid/uninitialized SVM stack"); every other case, a transparent pane without direct light included, passes
  there. The cause on that compiler is not determined.
- **Feature bit** 102 `SHADOW_CATCHER` (scene-only in superset mode). Every edit is a specialization region whose
  fallback is the previous line verbatim, so modules of scenes without a shadow catcher are byte-identical to merge
  wave 7 after specialization. Capture entries 21-23 (the `shadow_catcher` module), recorder v10.

Gate: `codebrix_cycles_shadow_catcher_gate OUT` (`native/tools/shadow_catcher_gate.py`). Cases 0-3 (no direct light:
transparent film; the approximate catcher with an opaque film; a transparent pane over the catcher; a holdout object)
judge every GPU stage against the original CPU kernels on the same input states: all path fields (flags, visibility,
sort keys), every film float, the queue counters, `next_main_path_index` and the split-count kernel. Cases 4-9 (point
light; a light marked as catcher plus a sun; HDRI world with background-light MIS and an area light; a
transparent-shadow caster; the approximate catcher with a point light; a mesh light over a glossy catcher) compare the
raw film (Combined and the three passes) with an independent CPU render (two CPU states per pixel, as the CPU
megakernel). Case 10 renders a world volume without an error on the same device, before cases 7-9, so the later cases run on modules that keep the volume regions. Cases 11-13 (ambient occlusion with a point light: the AO pass, fast
GI with one AO bounce and additive AO, both) compare the raw film (Combined, the AO pass and the three catcher
passes) with the independent CPU render, AO shadow paths included; replays of cases 0, 1, 2, 4, 7, 8 and 11-13. Device-scene flow: images through the scene exchange; the state stages
are recorded per case (`run/case-N/run.stages.bin`) and judged on Linux (`CODEBRIX_CYCLES_STAGE_JUDGE` = the device's
run directory).

| Device | Shadow catcher gate (11 cases) | Wall | Regression |
| --- | --- | --- | --- |
| Linux x64 (Intel, Mesa 25.0.7) | PASS: 447 state stages (13,046,589 integer and 20,957,184 float checks, 5,824 strict, max 1.38e-4), images max 2.69e-5, repeat bitwise, volume refused, 6 replays PASS | 28 s | PASS: device reference export films bit-identical to merge wave 7 except the atomic-order cases lighting_mis 5 and transparent_lighting 4/5; render static and camera motion, volume renders, transparent shadow, microfacet render, host gate, background and closest queue gates, glass superset identity, `dotnet test` Release and Debug 183/183, compile envelope (gate entries worst 58,250), size guard |
| Samsung SM-X700 (Adreno 730) | PASS against the glibc device-scene references (films max 1.74e-5); the 447 state stages judged on Linux (148 strict, max 9.5e-7); 6 replays PASS | 210 s (slowest pipeline 16.0 s) | not rerun: no module of a scene without a shadow catcher changes |
| HP (Mesa 24.0.8, Bliss) | PASS against the glibc device-scene references (films max 2.67e-5); state stages judged on Linux (1,347 strict, max 1.38e-4); 6 replays PASS | 219 s (slowest pipeline 25.8 s) | not rerun (as above) |
| Samsung Galaxy S20 FE (Adreno 650) | PASS with case 7 refused as above (films max 1.74e-5); state stages judged on Linux; 5 replays PASS | 502 s (slowest pipeline 43.8 s) | principled_svm and transparent_shadow PASS |

Oracle scenes `native/oracle/scenes/shadow-catcher/catcher-point-light.json` and `catcher-approximate.json`
(`author_shadow_catcher.py`; the passes are named pass nodes, the output contract records Combined): WGSL against the CPU
oracle on Linux "perfect" (practical 0; 334 and 23 strict). Managed test `gpu_shadow_catcher_passes_match_the_cpu_reference`
reads the three passes through `ReadPass` on both backends (transparent and approximate film).

Shadow catcher with the light tree and a mesh light (lane cov-b, 2026-10-30): the catcher-pass exclusion of
non-catcher mesh lights (`sc_triangle_excluded`, pinned `light_sample`) read the emitter object through
`selection.distribution`, which under LIGHT_SELECT is the light-tree emitter index; it now reads `selection.object`
(LIGHT_SELECT region; other modules unchanged). `shadow_catcher_gate` cases 14-22 image the catcher with object,
deformation and camera motion, the light tree, light linking, a spot lamp, glass/Principled transmission, shadow
terminator offsets and a non-constant emitter (replays 14-22); case 17 failed on the catcher pass before the fix.
Fixture rule: a light-tree node's bounding-box face lying in a receiver's plane puts every shading point of that
receiver on the pinned horizon test's zero, and last-bit hit-point differences then flip discrete tree decisions
(case 17's panel is at x=-2.45 for this reason).

Light linking, light settings, motion and clamp combinations (lane cov-b, 2026-10-30): oracle family
`native/oracle/scenes/light-motion/` (`author_light_motion_combinations.py`), 14 scenes: light linking with motion,
transparent shadows, an importance-sampled environment and glass; light `cast_shadow` off and light `max_bounces`, with
and without the light tree; camera motion with object or deformation motion; motion with glass/Principled, spot and
area lamps, the environment and a non-constant emitter; sample clamps, caustic filters and light exclude flags. CPU
against WGSL on Linux: all within the practical criterion; CPU control renders confirm each feature changes its image.
`light_state_gate` modes 18-19 set `cast_shadow` off and `max_bounces` below the path depth (closest, lamp-forward and
background stages). Glossy filtering renders (`SURFACE_FILTER_GLOSSY`, see "Integrator features added with the BSDF port").

## Ambient occlusion (lane m2-ao, 2026-10-23)

The registered device implements Cycles' ambient occlusion in its three forms, as the pinned kernels do.

- **Fast GI, replace mode** (`ao_bounces` with a non-zero `ao_factor`, `ao_distance`; per-object `ao_distance`).
  Already present in the closest stage (AO bounce termination, the shortened ray `tmax`, the object's AO distance)
  and the background stage (`ao_bounces_factor`); this section adds its image gates.
- **AO shadow rays** (`integrate_surface_ao`, for fast GI's additive mode, `KERNEL_FEATURE_AO_ADDITIVE` with
  `ao_additive_factor`, and for the AO pass, `KERNEL_FEATURE_AO_PASS`). `connect_surface_light` calls
  `surface_ao` (`wavefront_ao.wgsl`) after the direct light, before the BSDF bounce: `surface_shader_ao` (diffuse
  closure weights times the additive factor, their weighted normal), the cosine-weighted direction from
  `PRNG_SURFACE_BSDF`, the shadow-terminator origin and self-intersection offset, `tmax = ao_distance`, throughput
  times `surface_shader_alpha`, flag `PATH_RAY_SHADOW_FOR_AO`, `unshadowed_throughput`; no AO ray for paths split
  off for a shadow catcher (`PATH_RAY_SHADOW_CATCHER_PASS`). The shadow stage traces it
  like every shadow path (opaque or transparent); `shadow_write_film` has the pinned AO branch of
  `film_write_direct_light` (the AO pass for camera paths, the additive term through the shadow catcher split of
  `film_write_combined_pass`). With AO on, every surface
  input gets two fixed shadow slots (control op 5, as every scene with direct light gets one) and the path arrays use
  the stable serial scan: with atomic slots and atomic path-array indices the shadow compaction moved paths in a
  run-dependent order, so the scheduler's counts, and the command replays, differed between runs.
- **The AO pass.** Written by those rays, read back unchanged by the host (`cbc_host_pass_floats`) and the managed
  `CyclesScene.ReadPass`; the capability report lists `ao` under `backendScope.webgpu.passes`.
- **The Ambient Occlusion node** (`NODE_AMBIENT_OCCLUSION`). Shaders with the node are flagged `SD_HAS_RAYTRACE`
  and the closest stage queues them to `DEVICE_KERNEL_INTEGRATOR_SHADE_SURFACE_RAYTRACE`, which now runs the surface
  stage with one different SVM entry: `prepare_surface_raytrace`, the surface module specialized with
  `SVM_NODE_RAYTRACE` (`svm_ao_occlusion`: `num_samples` hemisphere rays from `PRNG_SURFACE_AO` through
  `path_branched_rng_2D`, `inside`, the global radius when the distance is 0 and unlinked, an opaque any-hit
  traversal, or with `only_local` the object's own BVH from `object_node` with the instance transform pushed, as
  `bvh/local.h`). The traversal stack (192 entries, as `BVH_STACK_SIZE`) is a per-input slot of the
  surface stage's arena records (push word 30), not a private array: with object motion the Adreno 730 driver failed
  to link `prepare_surface_raytrace` with the private array (`AdrenoVK-0: Failed to link shaders`, then `Parent device
  is lost`; compile probes on the tablet: the static entry links, the object-motion entry fails, and links with the
  stack in storage memory or with a 64-entry private stack), the per-invocation private-memory class of "Samsung
  reference fixes" item 8. The object transform of the traversal (the local object, or an instance below a leaf) is
  applied in one place at the top of the traversal loop, so the entry holds one copy of the motion transform: on
  Intel Mesa 25.0.7 the object-motion `prepare_surface_raytrace` measured 62,747 and 69,631 backend instructions
  before (above the 60,000 envelope) and 47,413 and 54,297 after; the static entry 34,756. Every other SVM evaluation runs the node as Cycles' non-raytrace node masks do (`ao = 1`). The
  other surface entries are shared; push word 29 names the queue. Capture entry 21, recorder v10.
- **Specialization.** Bits 106 `SVM_NODE_AO` (scene feature), 107 `SVM_NODE_RAYTRACE` (a module variant used only
  for `prepare_surface_raytrace`, not a scene feature and not in the off mode) and 108 `AO_SHADOW`. Modules of
  scenes without AO are unchanged; on Intel Mesa 25.0.7 `prepare_surface_raytrace` measures 42,215 backend
  instructions (envelope run over the AO gate modules, worst entry 43,078).
- **Refused, never approximated.** `only_local` from an object without its own BVH in a scene with instanced objects
  (a local traversal that reaches an instance leaf reports error 16); bevel and raycast nodes stay unported (error
  2). Transparent shadows with motion blur render for AO rays as for every shadow ray (`SHADOW_TRANSPARENT_MOTION`). On the Adreno 650 (S20) the AO node and
  the AO shadow rays are refused before any pipeline compiles (below).

Gates (Linux, Samsung SM-X700 and HP; images judged against the glibc reference of each device's own scene):

| Gate | Linux | Samsung SM-X700 | HP |
| --- | --- | --- | --- |
| `ao_state` (9 cases: AO ray setup and shadow-stage film against the CPU; AO node on the raytrace queue and under the non-raytrace mask) | PASS, 6,324 AO rays (311 occluded), 288 node paths, max 7.63e-6, strict 1,055 | PASS (device CPU), max 7.63e-6, strict 602, 177 s | PASS (device CPU), max 7.63e-6, strict 908, 330 s |
| `ao_render` (8 images: replace, per-object distance, additive, additive with transparent shadows, additive with an HDRI world, AO pass, AO node, local AO on instances) | PASS, max 1.57e-5, strict 8,730 | PASS, max 1.38e-5, strict 1,739 (glibc), 164 s | PASS, max 1.57e-5, strict 4,361 (glibc), 270 s |
| `ao_render` on-device replays (8) | n/a | 8/8 PASS | 8/8 PASS |
| AO oracle scenes (`ao/fast-gi-additive`, `ao/ao-node`, `compare.py`) | perfect (max 1.91e-6) | | |
| Managed AO pass read-back (`WebGpuAmbientOcclusionTests`) | PASS | | |
| AO corpus rerun on the final binaries (state + image) | | PASS, 378 s | PASS, 662 s |

Motion and shadow catcher cases (on the maintainer's go-ahead, 2026-10-29): `ao_state` also runs the AO shadow
rays with a shadow catcher (three variants, item 23 of "Open device items"), with object motion and with deformation
motion (two variants each; opaque shadows), and the AO node cases with object motion and with deformation motion (an
only_local instanced box among the moving objects), 20 cases in all; `ao_render` adds four images (fast GI with
additive AO and the AO pass, and the AO node, each with object motion and with deformation motion), 12 in all. Linux:
`ao_state` PASS (max 3.8e-6 static and with the shadow catcher, 1.21e-4 with object motion, strict 3,282), `ao_render`
PASS (max 1.57e-5; the motion images max 1.38e-5).

The fast GI termination and per-object AO distance state checks remain the closest gate's cases. The regression set
on the same binaries passes on Linux (surface, closest, shadow, transparent shadow and lighting, lighting MIS, broad
lighting, feature combination, glass, Principled and node gates with their superset identity, host gate; untouched
films bit-identical apart from the known run-to-run atomic family; bench, HDRI bench and control bundles: CPU films
identical, WGSL films practical 0), on the Samsung SM-X700 and on the HP (surface, closest, shadow, transparent
shadow and lighting, lighting MIS, glass render, Principled SVM and render, node SVM and render).

**Adreno 650 (S20, not a reference device).** Fast GI images 0, 1 (replace) and 2-5 (AO shadow rays, AO pass) passed,
but the AO node image and the AO state gate failed with SVM error 8 (invalid stack). The known-adapter table now
refuses scenes with the AO node or AO shadow rays on this GPU class before any pipeline compiles ("ambient occlusion
shader nodes and ambient occlusion shadow rays (fast GI additive mode, AO pass) are not supported on Adreno (TM) 650
GPUs"; `KnownAdapter::also_refused_region` = `AO_ANY`); the capability scope lists it under `renderTimeRejections`.
On the S20 the three refusals and the replace-mode images pass, as do principled_svm, transparent_shadow, surface,
closest, shadow, lighting_mis and glass_render.

AO combinations (lane cov-a, 2026-10-30): `ao_render` cases 12-23: fast GI replace and additive with transparent
shadows at ao_bounces 1; fast GI and the AO node with the light tree, light linking, glass/Principled materials, camera
motion and terminator offsets; 24 cases, 24 replays. The raytrace surface entry (`prepare_surface_raytrace`) is
specialized to the SVM node and closure regions of the `SD_HAS_RAYTRACE` shaders only (`raytrace_unused_svm_features`,
scene specialization mode): an AO node scene with a Principled floor otherwise compiled Principled into it (67,787 Intel
instructions, 1,292,392 inlined bytes, size-guard warning); after the change the ao_render gate's largest entry is
916,174 bytes with no warning, films unchanged.

## Manifold next-event estimation (caustics)

`DEVICE_KERNEL_INTEGRATOR_INTERSECT_MNEE` runs on the WebGPU device (`cycles/mnee.cpp`,
`shaders/wavefront_mnee.wgsl`). The device reports `has_mnee`, so a scene with a caustic caster,
a caustic receiver and a lamp with shadow caustics renders with `integrator.use_caustics` and
`KERNEL_FEATURE_MNEE` exactly as on the CPU device. Before this, the device reported no MNEE
support and such a scene rendered without the manifold walk on WebGPU while the CPU rendered
with it.

What runs, in the pinned order (`kernel/integrator/intersect_mnee.h`, `mnee.h`):

- **Closest stage.** The `PATH_MNEE_RECEIVER_ANCESTOR` / `PATH_MNEE_CULL_LIGHT_CONNECTION`
  update after the intersection, the caustic-lamp culling of the lamp-intersection test, and
  the routing of a caustic receiver to `INTERSECT_MNEE` instead of the surface queue.
- **`INTERSECT_MNEE`**, seven dispatches over one GPU-private record per path, so every entry
  stays inside the pipeline size guard: `mnee_receiver` (ShaderData), `mnee_seed` (the light
  sample and the probe ray: caster hits, triangle and smooth-normal checks), `mnee_eval` (the
  caster shaders with the caustics closure limit, the first refractive or glass closure, the
  index of refraction and the sampled half-vector offset), `mnee_setup` (the manifold
  vertices), `mnee_solve` (the Newton walk: constraint derivatives, the block-tridiagonal
  solve, projection to the surfaces, step control; the pinned constants and limits),
  `mnee_transfer` (the light-sample update, the transfer matrix, the clamped geometry term, the
  visibility of every vertex) and `mnee_contribute` (the shaders at the solution vertices, the
  refractive BSDF terms, the shadow ray from the last vertex, the MNEE shadow slot and the move
  to the sorted surface queue). The bounce counters the pinned kernel leaves modified when the
  transfer matrix or a visibility check fails are reproduced.
- **Surface stage.** A path with `PATH_MNEE_SAMPLED` takes its light sample, throughput and
  ray from the MNEE slot (no MIS weight, no light-threshold roulette); on a caustic caster a
  caustic lamp's transmitted light is skipped; `mnee_cleanup` (after `shade_surface`) clears
  the flag and terminates a slot the surface did not use.
- **Background stage.** Caustic background and sun lamps are culled for paths with
  `PATH_MNEE_CULL_LIGHT_CONNECTION`.
- **Queue.** Main and shadow compaction rewrite the MNEE ownership words as the pinned state
  moves do (`controls.wgsl` op 4). In caustic scenes the MNEE and surface shadow slots are
  reserved one per dispatched path and the queue selection is serial, as with transparent
  shadows, so slot numbers and compaction decisions do not depend on atomic order and command
  replays reproduce every scheduler readback.

Every MNEE region is the specialization feature `MNEE` (bit 110, superset scene-only): a scene
without caustics compiles byte-identical WGSL. Command captures with MNEE dispatches are
recorder v10 (entries 21-27 the INTERSECT_MNEE entries, 28 `mnee_cleanup`, all in
`surface.wgsl`); captures without them keep the v9 layout.

Arithmetic. The walk is chaotic: one unit in the last place in a Jacobian changes the
iteration count. Every sum of products, division and square root goes through the correctly
rounded adapters in the pinned operation order, including the float4 rule of the oracle
(`float4 / float` multiplies by the reciprocal on every host, `float3 / float` divides each
lane on SSE hosts), Cycles' `fast_sincosf` with unfused steps, and MNEE's own point and sun
light sampling (the shared lamp sampler divides where the oracle multiplies by `1/d`; changing
it would change untouched films). With these, the solver's outcome and iteration count equal
the pinned walk path by path on Linux.

Caustic lights. Spot and background lights with `use_caustics` take MNEE's own samplers in the oracle's order, in regions
of their own (feature bits 238 `MNEE_SPOT`, 240 `MNEE_BACKGROUND`, set when a light of that type has caustics; a scene
without one compiles the modules it compiled before): the walk's seed takes `spot_light_sample` (the point light's sampler,
then the spread cone where it is the smaller one and the spot attenuation) or the background branch of `light_sample`
(`background_light_sample` through the shared importance-map and portal sampler), and the light update after the walk
`spot_light_mnee_sample_update`. A background light is enabled only under a direction-dependent world
(`LightManager::test_enabled_lights`). A light shader whose emission is not constant needs nothing of MNEE's: the MNEE
shadow path goes to `shade_light_nee`, which evaluates the shader at the light point of the shadow ray, as for any other
light sample. Area lights with caustics (feature bit 239 `MNEE_AREA`): `area_light_sample` (the spread clamp region, the
rectangle sampler of the shared emitter code, the disk, the out-of-light check) and `area_light_mnee_sample_update` (zero spread:
the point moves to keep the direction; otherwise the pdf in the vertex's area measure), and the walk's fixed direction for an
area light with zero spread. Inlined into `mnee_seed` and `mnee_transfer` they measured 1,379,440 and 1,184,102 bytes, so the
spot and area samplers and the light update have entries of their own (region `MNEE_LIGHT_STAGES`, spot or area caustics):
`mnee_light_sample` before `mnee_seed` (the same selection; it writes the sample into the record's light slot, which the seed
reads; capture entry 65) and `mnee_light_update` after `mnee_solve` (`light_sample_update` at the walk's last vertex, done by
`mnee_transfer` itself in modules without the region; capture entry 66; entries 63 and 64 are reserved). A scene without spot
or area caustics compiles the modules it compiled before. Gates: `mnee_gate` and `mnee_render_gate` cases 19 to 22 (a spot
light with a disk radius, a spherical spot light, a background light beside the point light, a point light with a Light
Falloff strength) and 26 to 28 (a rectangular area light with the full spread, a disk area light with a narrow spread, a
rectangular area light with zero spread), oracle scenes `mnee/spot-caustic`, `spot-sphere-caustic`, `background-caustic`,
`lamp-shader-caustic`, `area-caustic`, `area-disk-spread-caustic` and `area-zero-spread-caustic`.

Beckmann refraction casters (feature bit 241 `MNEE_BECKMANN`, set with caustics in a scene with Beckmann closures). The pinned
walk treats `CLOSURE_BSDF_MICROFACET_BECKMANN_REFRACTION_ID` apart (Beckmann glass takes the GGX forms, as pinned): the sampled
half-vector offset takes `tan2_theta = alpha2 * -logf(1 - u)`, the contribution `bsdf_G<BECKMANN>` and the Fresnel of a refraction
lobe. Before, the device took GGX's offset, GGX's Smith term and the glass Fresnel formula for such a caster and rendered it
differently from the CPU without an error. The logf there is correctly rounded (double-float, rounded once); this machine's
glibc logf is not for about 0.02% of the arguments in (0, 1], so a walk whose offset meets such an argument may take another
course than the CPU's (none did in the gate). Gate case 23 (case 1's rough slab with Beckmann refraction), oracle scene
`mnee/beckmann-refraction-caustic`.

Volumes (feature bit 242 `MNEE_VOLUME`, caustics in a scene with `KERNEL_FEATURE_VOLUME`). Two pinned steps had no device
counterpart: `integrator_intersect_next_kernel_after_volume` sends a caustic receiver reached after `shade_volume` to
`INTERSECT_MNEE` (unsorted; `volume_after`, `wavefront_volume.wgsl`), and `integrate_direct_light_shadow_init_common` copies the
main path's volume stack to the MNEE shadow path (`mnee_direct_light`), so the shadow ray from the last manifold vertex is
attenuated by the receiver's media, as pinned. The walk's own rays pass volume boundaries as any non-caster. Image gate case 24 (the
sphere and the floor under it inside an absorbing box) and its replay, oracle scene `mnee/volume-caustic`. With a shadow catcher too,
the catcher-pass copy goes to `INTERSECT_MNEE` after its volume stack (`integrator_intersect_next_kernel_after_shadow_catcher_volume`;
`wavefront_volume_stack.wgsl`). The state gate takes
case 24 too, since the device keeps the data-pass bookkeeping of volume scenes (open item 125).

No caustic light type is refused. At
the previous pinned revision an anisotropic refractive caster could not occur: every refractive and glass closure setup set
`alpha_y = alpha_x` (`bsdf_microfacet_ggx_refraction_setup`, `_ggx_glass_setup`, `_beckmann_refraction_setup`,
`_beckmann_glass_setup`), so `mnee_sample_bsdf_dh`'s anisotropic branch was never taken. At Cycles v5.3.0 that is no longer
true: the glass and refraction setups keep `alpha_y` (the Glass BSDF has Anisotropy, Rotation and Tangent inputs, and the
Principled BSDF's transmission lobe follows its Anisotropic input), so a caustic caster can be anisotropic, and the device's
walk takes the anisotropic branch of `mnee_sample_bsdf_dh` for it (see "Re-pin to Cycles v5.3.0", "Closures"). MNEE takes the light tree's or light linking's selection in its own entry (`mnee_select`, between `mnee_receiver` and `mnee_seed`: the walk stays out of the seed for
compiler pressure; 8 record words, capture entry 57), with the pinned `pdf_selection` re-applied by the light update; a selection that fails or is not linked is no sample. The `mnee` and
`mnee_render` gates carry nine more cases: cases 0, 1, 2, 4, fast GI and receiver motion on the tree, case 4 with light linking on each sampler. With shadow linking the probe and shadow rays follow the
light's membership (`shadow_linking_gate` cases 10 and 11). A moving caster renders (item 33).

On the Adreno 650 (Samsung Galaxy S20, not a reference device) every scene with
`integrator.use_caustics` is refused before any pipeline compiles: "WebGPU: caustics (manifold
next-event estimation) are not supported on Adreno (TM) 650 GPUs: caustic scenes render
incorrectly on this GPU class; render the scene on another GPU or on the CPU device". With the
Adreno 730 fix below and no refusal, the Adreno 650 rendered `mnee_render` case 0 outside the
practical criterion (a film value 0.839279 where the glibc reference has 0.840097) and the state
gate failed (case 2: 5 surface shadow paths where the pinned kernel queues 7); before that fix it
stopped with the invalid-data error like the Adreno 730. The cause on the Adreno 650 is not
diagnosed.

**Adreno 730 fix.** On the Samsung SM-X700 (driver EV031.36.08.33) the first `INTERSECT_MNEE`
dispatches stopped with the invalid-data error (mask 1). Found with WGSL overrides on the unchanged
binaries (`CODEBRIX_CYCLES_WGSL_LOAD`, every `fail()` call tagged): the check that fired was the
corner-normal index range check (`triangle_frame_index`), reached from `terminator_normals` in
`mnee_setup`, because the caster triangle's third vertex index read `0x00108039` instead of 76.
The same word read 76 at the start of every entry before `mnee_setup`, and changed while
`mnee_setup` ran although no MNEE entry stores to the scene tables: with `mnee_setup` writing no
vertex data at all the word still changed; with its `native_triangle_vertices` call removed it
did not. The same WGSL (with either host's arithmetic constants) hits no `fail()` on Intel Mesa.
The fix keeps every computation and comparison: the three MNEE call sites of the shared vertex fetch
(`mn_setup_vertex`, `mn_setup_from_sample`, and the shadow-terminator origin of `mn_contribution`)
use `mn_static_vertices`, the same checks and corner reads for a static triangle in straight-line
code (no `vec3` index or corner array written in a loop), and the terminator origin goes through an
MNEE copy of `terminator_shadow_origin` / `terminator_smooth_offset` that differs only in that
fetch. Removing `mn_setup_vertex`'s own corner and normal arrays (constant indices, or plain
variables) or unrolling its normal fetch did not help; moving the solver's arrays to module scope
(the Adreno 640 pattern) did not either. The fault is in shared code only as it compiles inside
these entries (INFERENCE: an Adreno 730 compiler defect; the same fetch works in the other entries
on this device). Every edit is in the MNEE region, so scenes without caustics compile
byte-identical WGSL.

Gates (`native/tools/mnee_gate.py`; fixtures `cycles/mnee_fixture.h`: sharp glass sphere and
point lamp, rough refraction slab and spherical lamp, glass sphere and glossy caster under a
sun, casters without a receiver, one caustic and one ordinary lamp):

- `codebrix_cycles_mnee_gate`, lockstep state: every path the pinned CPU wavefront queues at
  `INTERSECT_MNEE` (all bounces) through the WGSL kernel and the pinned
  `integrator_intersect_mnee` on the same input state; main-path fields, sort keys, queue
  counters and the MNEE slot payload compared (integers exact); the walk's outcome, iteration
  count, half-vector offsets and final vertices against the pinned helpers replayed step by
  step; then the surface stage (MNEE consumption and cleanup), the MNEE shadow paths and the
  closest stage of the same paths.
- `codebrix_cycles_mnee_render_gate` (lighting-gate variant), independent CPU images of the five
  fixtures, a captured repeat and an uncaptured repeat that queues four samples per work tile.
- the queue control gate's two MNEE compaction cases (the pinned moves with `__MNEE__`).
- command replays of the five captures.

Oracle scene: `native/oracle/scenes/mnee/glass-sphere-caustic.json` (fixture case 0 through the
public host API).

Linux x64 (Intel Mesa 25.0.7):

| Check | Result |
| --- | --- |
| `codebrix_cycles_mnee_gate` (cases 0, 1, 2, 4; 8 samples, every bounce) | PASS: 23,757 INTERSECT_MNEE paths, 52 sampled, 2,358,243 integer and 5,477,650 float checks; walk outcome and iteration count equal the pinned walk for every solved path; 458 strict values, maximum 0.125 (a singular-lobe `mis_ray_pdf` near 1e6 in the surface lockstep) |
| `codebrix_cycles_mnee_render_gate` (5 cases, 32 x 24, 8 samples) | PASS, 0 practical; strict 159 / 2,834 / 0 / 161 / 236, maximum 6.1e-5 (case 1: spherical lamp, whose ordinary NEE uses the shared lamp sampler); MNEE-sampled paths 10 / 19 / 17 / 0 / 6 |
| Command replays of the five captures | PASS (strict 45 / 940 / 0 / 43 / 48) |
| Queue control gate | PASS, compaction cases 4 (2 with MNEE ownership against the pinned moves) |
| Oracle scene `mnee/glass-sphere-caustic` | wgsl-linux-intel against cpu-x64-linux: perfect, 0 practical, 3 strict, maximum 5.1e-7 |
| Intel compile envelope (Mesa 25.0.7) | PASS, largest `mnee_solve` 48,339 instructions; `mnee_contribute` 42,207, `mnee_seed` 34,658 |
| Scenes without caustics | glass, microfacet and Principled render films, the superset films (`f7c827af`/`da52a2d8`, `2e11701d`/`cc861de5`) and the bench, HDRI bench and control CPU films (`f4b08b95`, `fc72f30a`, `a1d20c08`) unchanged; lighting/lighting MIS case 5 and transparent lighting 2/4/5 vary run to run as before |

Android:

| Device | Gate | Wall | Result |
| --- | --- | --- | --- |
| HP (Mesa 24.0.8) | `mnee_render`, glibc device-scene reference | 224 s | PASS, 0 practical; strict 43 / 940 / 0 / 41 / 48, maximum 1.23e-5; local (bionic) CPU identical to glibc |
| HP | `mnee` (state, device's own CPU) | 268 s | PASS: 23,757 paths, 54 sampled, walk outcome and iteration count exact, 461 strict, maximum 0.125 (`mis_ray_pdf` near 1e6) |
| HP | queue control gate, closest gate | 2 s, 27 s | PASS (MNEE compaction cases included) |
| HP | five on-device replays of the device's own captures | 101-177 s each | PASS (strict 43 / 940 / 0 / 41 / 48) |
| Samsung SM-X700 (Adreno 730) | `mnee_render`, glibc device-scene reference | 120 s | PASS, 0 practical; strict 776, maximum 3.05e-5 (before the Adreno 730 fix: invalid data at the first `INTERSECT_MNEE` dispatch) |
| Samsung SM-X700 | `mnee` (state, device's own CPU) | 192 s | PASS: 23,757 paths, 53 sampled, walk outcome and iteration count exact, 409 strict, maximum 0.125 |
| Samsung SM-X700 | five on-device replays of the device's own captures | 20-56 s each | PASS (strict 24 / 696 / 0 / 22 / 35) |
| Samsung SM-X700 | queue control gate, closest gate | 3 s, 16 s | PASS |
| S20 (Adreno 650, not a reference device) | `principled_svm`, `transparent_shadow` | 415 s, 16 s | PASS (shared-WGSL regression) |
| S20 | `mnee_render`, `mnee` | about 1 s each | refused before any pipeline compiles (caustics on the Adreno 650), no image |

## Remaining SVM BSDFs and the bevel, raycast and radial tiling nodes

The WebGPU device implements every BSDF the SVM compiler can emit except the hair BSDFs (the
Christensen-Burley and thin-walled subsurface closures: section "Subsurface scattering"): the Metallic BSDF (physical conductor and
F82 tint, with GGX, multiscatter GGX or Beckmann), Beckmann glossy, refraction and glass,
Ashikhmin-Shirley, Ashikhmin velvet and diffuse and glossy Toon. It also implements the Bevel,
Raycast and Radial Tiling surface nodes. Each family is its own specialization feature, so a scene
that does not reach it compiles byte-identical WGSL:

| Bit | Feature | Regions (WGSL) |
| --- | --- | --- |
| 128 | `SVM_BSDF_METALLIC` | Metallic closure setup (`svm_metallic`), conductor Fresnel model 3 |
| 129 | `SVM_BSDF_BECKMANN` | Beckmann setup, distribution, Smith terms, VNDF sampling, unified microfacet eval/sample |
| 130 | `SVM_BSDF_ASHIKHMIN_SHIRLEY` | setup, eval, sample |
| 131 | `SVM_BSDF_VELVET` | setup, eval, sample |
| 132 | `SVM_BSDF_TOON` | diffuse and glossy setup, eval, sample |
| 133 | `SVM_NODE_BEVEL` | bevel node, shared local traversal |
| 134 | `SVM_NODE_RAYCAST` | raycast node, shared local traversal, closest-hit traversal in the surface module |
| 135 | `SVM_NODE_RADIAL_TILING` | radial tiling node |

Group names: `SVM_BSDF_FAMILIES` (128-132: the range-based closure classification and the family
eval/sample hooks), `SVM_BSDF_FRESNEL_MODELS` (Principled or Metallic), `SVM_BSDF_ROTATE`,
`SVM_BSDF_ROTATION` (Beckmann or Ashikhmin-Shirley: the precise tangent rotation of the Glossy
node), `SVM_RAYTRACE_NODES` (133-134: the shared traversal, hit setup and the one dispatch case) and
`SVM_RAYTRACE_QUEUE` (AO, bevel or raycast: the SHADE_SURFACE_RAYTRACE queue in `surf_queue`). All eight bits are
superset scene-only. Region markers may be negated (`//#if !NAME`), so an old line can be swapped for a scene that
reaches a new family while every other scene's specialized WGSL stays byte-identical.

### What is implemented

- **Metallic BSDF** (`svm_metallic`, pinned `svm/closure.h` NODE_CLOSURE_BSDF metallic case): the physical conductor
  (Fresnel model 3, complex IOR n in `multiscatter`, k in `reflection_tint`) and the F82 tint (model 5), on GGX,
  multiscatter GGX or Beckmann records, anisotropy and rotation through the precise `rotate_around_axis`. Both Fresnel
  types with a thin film use the Principled thin-film handler (the physical conductor's polarized bottom interface in
  the `SVM_BSDF_THIN_FILM_CONDUCTOR` region). A Metallic closure that `closure_alloc_extra` removes stays in slot 0
  and the native pick samples it when no closure is left, as the CPU does (marker `a = -1`).
- **Beckmann** glossy, refraction and glass: the pinned distribution, Smith G1 (`beckmann_smith`), VNDF sampling
  (`microfacet_beckmann_sample_vndf`: erf, its inverse, Newton/bisection) with expf through a double-float adapter
  (`family_exp`; the driver exp flipped a Newton decision), one unified microfacet eval/sample (one Fresnel inline).
- **Ashikhmin-Shirley**: the lobe hn^n has exponents up to about 2e8, so one ULP of hn changes the pdf by n x 6e-8.
  Every value feeding the half vector is host-exact: correctly rounded dot products, normalize and quotients, correctly rounded
  tanf, atanf, sinf and cosf (`family_tan`, `family_atan`, `family_sincos`: double-float series of the
  two-part reduced angle, rounded once; glibc's tanf and atanf are correctly rounded, its sinf and cosf are not for about 0.65%
  and 0.015% of arguments in [1e-4, 0.5], and the Ashikhmin-Shirley gates pass with the correctly rounded values) and powf
  through `family_pow` (double-float log/exp). The precise adapter
  `trig_sincos_wide` is one ULP off for some angles (cos(2.5302267)), which moved the pdf of a roughness-0.05 lobe by 3.7%.
- **Ashikhmin velvet**: expf and the products after it reach the subnormal range at grazing half vectors, which the CPU
  keeps and the GPU flushes. The chain runs scaled by expf's power of two (exact for normal values) and flushes every
  intermediate whose unscaled value is below FLT_MIN to zero (`velvet_ftz`): the pinned chain on a flush-to-zero
  processor, independent of where the driver would flush (open item 29).
- **Toon** (diffuse and glossy): size and smooth scaled by pi/2, glibc's correctly rounded acosf (`trig_acos`), the
  precise cosine.
- **Bevel and Raycast** (pinned `svm/bevel.h`, `svm/raycast.h`, `bvh/local.h`): on the SHADE_SURFACE_RAYTRACE queue
  (`prepare_surface_raytrace`) like the AO node; every other evaluation runs them with Cycles' non-raytrace node masks
  (bevel: sd->N; raycast: a miss with zero attribute outputs). One traversal (`raytrace_traverse`) serves both: the
  local mode records hits with the native reservoir (`local_intersect_get_record_index`, lcg seeded `0x64c6a40e`) or
  the closest local hit, from the shading object's BVH root with the shading point's motion transform; the scene mode
  is the raycast node's `scene_intersect` with `PATH_RAY_VISIBILITY_RAYCAST` (the closest stage's traversal arithmetic,
  instances pushed and popped, the hit object's motion transform kept for the hit setup). The raycast node's attribute
  records are evaluated at the hit. Both nodes share one dispatch case and one function, so the traversal, the motion
  transform and the hit setup each have one call site: with motion blur the entry otherwise exceeded the Intel Mesa
  25.0.7 compile envelope (84,207 backend instructions). An `only_local` ray from an object without its own BVH in a
  scene with instances reports error 16, as for AO.
- **Radial Tiling** (pinned `svm/radial_tiling.h` and the SVM build of `radial_tiling_shared.h`), translated statement by
  statement. The driver's sin, cos and tan moved outputs beyond the practical bound and lose the tangent pole at two
  sides: sine, cosine and tangent go through `rt_sincos` (three-part Cody-Waite reduction, Taylor series, a few ULP),
  atanf and atan2f through glibc's correctly rounded ones at one call site (`rt_prepare` computes the three atanf arguments
  and the polar angle once; `rt_atan`/`rt_atan2` return the cached value for a bitwise equal argument). Two sides with a
  roundness strictly between 0 and 1 is refused (census for
  constant inputs, error 16 for linked ones; Cycles' Metal device does not reproduce the CPU there either, item 30): there the CPU
  outputs are binary32 rounding residue (tangent and secant of the binary32 pi/2, cancellation of terms near 1e14,
  subnormal and NaN intermediates).

**The BSDF sample stage.** In scenes with any of these families (`SVM_BSDF_FAMILIES`) the surface stage's BSDF
continuation is two entries: `shade_surface_sample` samples the picked closure and writes a 64-byte record per input
(push word 0, after the stage records), and `shade_surface` evaluates the other closures for MIS and continues the
path. Each one inlines a single copy of the microfacet, Fresnel and family code. With Metallic (F82 thin film),
Beckmann, GGX and multiscatter GGX in one scene, the single entry had reached 65,432 Intel backend instructions, over
the 60,000 envelope. Command captures record the new entry as recorder entry 35 (`render_replay`). Other scenes keep
the single entry and byte-identical WGSL.

Not ported, by design: Burley diffuse (`bsdf_burley_setup` is reached only from OSL closures; the Diffuse BSDF node has
no Burley mode) and diffuse and Phong ramp (OSL only). The rough translucent closure, which SVM creates only through
`bsdf_thin_subsurface_setup` (a thin-walled Principled BSDF with subsurface), renders with it (section "Subsurface
scattering").

Gates (`native/tools/bsdf_gate.py` drives the nine BSDF gates; fixtures `cycles/bsdf_fixture.h` in three sets so each
gate's `shade_surface` stays under the size guard: 1 Metallic and Beckmann, 2 Ashikhmin-Shirley, 3 velvet, Toon and
radial tiling; `cycles/raytrace_nodes_fixture.h` for the bevel and raycast nodes on the AO state and image gates):

- `bsdf*_svm`, closure setup against the original CPU SVM: 20 Cycles-compiled graphs per set plus typed programs over
  the parameter extremes (every Metallic Fresnel and distribution, anisotropy with and without a tangent, thin film,
  closure capacity; Beckmann glossy/refraction/glass; Ashikhmin-Shirley roughness 0 to 2 and anisotropy -2 to 2;
  velvet sigma; Toon size and smooth; radial tiling sides, roundness and normalize), the shared rejection cases, and
  for set 3 the radial tiling refusals (four constant-input programs refused natively, one linked program reporting 16).
- `bsdf*_bounce`, surface integration against the original CPU integrator: 29 cases (closure limits, evaluation
  modes, transparent, emission, mixtures) and 21 rejected cases per set.
- `bsdf*_render`, independent original-Cycles images (64 x 48, 8 samples, five bounces) with every lockstep stage.
- `raytrace_nodes_state` (static, object motion, deforming motion; raytrace queue and non-raytrace mask) and
  `raytrace_nodes_render` (nine images: bevel, raycast hit distance, raycast attributes, bevel with a linked normal and
  an only_local raycast into instanced boxes, bevel radius and hit normal, object and deforming motion, the light tree,
  camera motion).

Linux x64 (Intel UHD, Mesa 25.0.7), practical criterion `5e-5 + 2e-4 |ref|`:

| Gate | Result |
| --- | --- |
| `bsdf_svm` (Metallic, Beckmann) | PASS: 434 cases, 29,835 paths, 9 closure families; strict 5,033, maximum 7.15e-7 |
| `bsdf_bounce` | PASS: 29 cases, 28,560 paths; maximum practical ratio 0.065, strict 4,824 |
| `bsdf_render` | PASS: 147 stages, stage ratio 0.0078, strict stages 892; image strict 1, maximum 4.77e-7; repeat bitwise identical |
| `bsdf2_svm` (Ashikhmin-Shirley) | PASS: 71 cases, 11,322 paths; strict 0, maximum 5.96e-8 |
| `bsdf2_bounce` | PASS: 29 cases; ratio 0.061, strict 1,000 |
| `bsdf2_render` | PASS: 151 stages, stage ratio 0.101, strict stages 202; image strict 2, maximum 2.38e-7 |
| `bsdf3_svm` (velvet, Toon, radial tiling) | PASS: 166 cases, 16,167 paths; strict 2,233, maximum 1.91e-6; 4 native refusals |
| `bsdf3_bounce` | PASS under the velvet rule (open item 29): 2,804 path-state differences at 104 velvet paths in 24 evaluations against the normal CPU, 0 against the FTZ/DAZ CPU oracle |
| `bsdf3_render` | PASS under the velvet rule (open item 29): 255 stage-state differences at 12 velvet paths in 10 stages, 0 against the FTZ/DAZ CPU oracle; image against the normal CPU: 0 practical failures, strict 39, maximum 3.81e-6 |
| `raytrace_nodes_state` | PASS: 6 cases, 1,728 paths (1,152 with motion); strict 320, maximum 9.06e-5 |
| `raytrace_nodes_render` | PASS: 9 images, 7,151 raytrace paths; strict 11,091, maximum 1.38e-5 |
| Intel compile envelope (Mesa 25.0.7) | PASS, 51 entries of the largest gate modules: largest `prepare_surface_raytrace` 53,580 instructions (deforming motion), `shade_surface_sample` 39,948 (Ashikhmin-Shirley), `prepare_surface` 42,989 (Metallic and Beckmann) |

The radial tiling WGSL was also checked outside the gates: about 900,000 inputs (regular and irregular sides from
1.5 to 16, roundness outside and inside [0, 1], normalize, coordinates from 1e-3 to 10) through a GPU replay of the
node code against the glibc build of `radial_tiling_shared.h`: no practical failure, one NaN mismatch, at two sides
(refused).

Scenes without the new closures and nodes compile byte-identical specialized WGSL (every module of the reference
dumps) and render bit-identical films.

## Integrator features added with the BSDF port

Further integrator features that the WebGPU device used to refuse, each its own specialization feature (scenes that
do not reach it compile byte-identical WGSL), each gated on Linux x64 (Intel UHD, Mesa 25.0.7) against the unmodified
CPU kernels with the practical criterion `5e-5 + 2e-4 |ref|`:

| Bit | Feature | What it adds |
| --- | --- | --- |
| 136 | `SURFACE_FILTER_GLOSSY` | Integrator glossy filtering (`filter_glossy` below FLT_MAX) |
| 137 | `SHADOW_TERMINATOR_WIDE` | Shadow terminator shading offsets above 1 |
| 138 | `SHADOW_TRANSPARENT_MOTION` | Transparent shadows with object and deformation motion blur |
| 139 | `MNEE_MOTION` | Shadow caustics (MNEE) with motion blur |
| 140 | `SVM_NODE_DISPLACEMENT` | The Displacement and Vector Displacement nodes and the displacement output |
| 141 | `SHADER_EVAL_DISPLACE` | True displacement: `DEVICE_KERNEL_SHADER_EVAL_DISPLACE` |
| 142 | `SVM_BUMP_UNDISPLACED` | The bump from displacement at the undisplaced position (method Both) |
| 76 | `DISPLACE_VERTEX_MOTION` | True displacement of a mesh with deformation motion (open item 179) |
| 77 | `LIGHT_PATH_STATE` | The Light Path node's path-state outputs in shadow, volume, lamp and world evaluations (item 173) |
| 78 | `PRINCIPLED_VOLUME_ATTRIBUTE` | A Principled Volume attribute with a non-standard name (open item 177) |

- **Glossy filtering** (`surface_shader_prepare_closures`' `bsdf_blur` after the closure filtering): the blur roughness
  `sqrt(1 - filter_glossy * min_ray_pdf) * 0.5` (each sum and the square root correctly rounded) raises the alpha of
  every GGX, multiscatter GGX, Beckmann, refraction, glass and Ashikhmin-Shirley closure to at least that value and
  marks the evaluation flag as `bsdf_blur` does. Gates: `bsdf_bounce`/`bsdf2_bounce` case 27 (filter_glossy 1 and 0.8,
  a spread of `min_ray_pdf`), oracle `bsdf/glossy-filter` (perfect, strict 274, maximum 1.91e-6; the filter changes
  811 of 3,072 CPU film values against the same scene without it).
- **Shading offsets above 1.** The kernel multiplier `1/(1 - offset/2)` exceeds 2 there, is infinite at 2 and negative
  above (then `shift_cos_in` returns its input unchanged). `shift_cos_in`'s cosine of `angle * frequency` beyond pi
  runs through a correctly rounded wide cosine (`terminator_wide_cos`: the existing adapter up to pi, a two-part
  reduction beyond); a NaN offset is the only refusal left. Gate: `shadow_terminator_gate.py` 14 cases (modes 10-13:
  offsets 1.5, 1.9, 2 and 3), maximum 3.0e-5, with 14 command replays.
- **Transparent shadows with motion blur.** The all-hits traversal (`wavefront_shadow_traversal.wgsl`) intersects motion
  triangles at the shadow ray's time, records the hit's primitive type without the motion bit (as
  `integrator_intersect_shadow` stores it) and pushes moving instances with their motion transform. Gates:
  `transparent_shadow_gate.py` with the new `transparent_shadow_motion` state gate (60 cases, maximum 4.77e-7) and
  transparent lighting images 8-9 (moving panes; a deforming pane, maximum 6.9e-6); AO render gate cases 24-25 (AO and
  light shadow rays through a moving and a deforming transparent pane, maximum 4.29e-6); oracle
  `combinations/moving-transparent-fast-gi`.
- **Shadow caustics (MNEE) with fast GI, the AO pass and motion blur.** With AO the surface stage reserves the AO
  shadow slot `n + id` beside the MNEE path's own slot, as without caustics; nothing else changes. With motion blur the
  MNEE walk follows the last bit of every motion transform (iteration counts and outcomes are compared exactly), so in
  `MNEE_MOTION` scenes the motion transforms are the host's: `transform_point`/`transform_direction` in the host order with
  every product rounded, `transform_compose` with rounded sums and DPPS-ordered dot products, the step fraction
  `time*maxstep - step` with the product rounded, `quat_interpolate`'s acosf correctly rounded and its sinf and cosf as the C library's polynomials (item 15, resolved); static
  and moving objects share one transform body per call there (pipeline size guard). A deforming caster keeps its
  centre-frame corners, as the pinned `mnee_setup_manifold_vertex` does (its `type & PRIMITIVE_TRIANGLE` test is true
  for motion triangles), so walks through deforming casters mostly fail on the CPU as on the device. Moving caustic
  casters (object motion) render: once the motion transforms reproduced glibc's sinf/cosf (item 15), every walk of the
  moving-caster case equals the CPU's (item 33, resolved). Gates: `mnee_gate.py` (state gate cases 5 fast GI, 6 a moving
  receiver, 7 deforming receivers, 8 a deforming caster, 18 a moving caster; image gate cases 5-8 and 18), AO render gate case 26 (fast GI,
  the AO pass and caustics), oracle scenes `mnee/glass-sphere-fast-gi`, `glass-sphere-object-motion`,
  `glass-sphere-deforming` (perfect) and `glass-sphere-moving-caster`.
- **Displacement without subdivision.** The host's `GeometryManager::displace` (pinned, unchanged) evaluates the
  displacement programs through `DEVICE_KERNEL_SHADER_EVAL_DISPLACE` before the BVH build: `shader_eval_displace` in
  the surface module sets the shading point up as `shader_setup_from_displace` does (object space unless the transform
  is applied, smooth normal forced, time 0.5, `wi = N`, triangle-sized differentials), runs the displacement program
  (`NODE_SHADER_JUMP` takes `offset_displacement`), and adds the object-space offset (`ensure_finite`) to the output.
  The Displacement node (object and world space), the Vector Displacement node (object, world and tangent space; the
  UV-map tangent and sign attributes, or `normalize(dPdu)` without them) and `NODE_SET_DISPLACEMENT` run in bump and
  displacement programs (`IF_KERNEL_NODES_FEATURE(BUMP)`: other evaluations store zero). For displacement method Both,
  `enter_bump_eval` moves the shading point to `ATTR_STD_POSITION_UNDISPLACED` (value and differentials through the
  object transform; the full differential saved for `set_bump`) and sets the undisplaced normal (the smooth
  `ATTR_STD_NORMAL_UNDISPLACED`, or the face normal of the undisplaced corners). The displacement programs are censused on
  their own and run under `KERNEL_FEATURE_NODE_MASK_DISPLACEMENT` without path state: the Light Path node reads its
  ray types, ray length and depths as zero (`svm_displace_program`), Ambient Occlusion is 1, Bevel returns N, Raycast
  misses, and Wireframe works from the triangle (the handlers outside `prepare_surface_raytrace` do so). A closure cannot feed the displacement output, so the remaining
  Principled refusal is not reached. `shader_eval_displace` is compiled without the scene's other SVM handlers (closures,
  bump), which keeps it inside the pipeline size guard. Gates: `codebrix_cycles_displacement_gate` (7 cases: height in
  object space under a rotated, scaled object and in world space on a flat grid; vector displacement in object, world and
  tangent space, with and without a UV map; method Both; 24,192 offset components at the corners and centres of every
  triangle against `kernel_displace_evaluate` on the same scene tables; strict 4,125, maximum 1.13e-6; the host path moved
  1,183 grid vertices) and the oracle scenes `displacement/true-height`, `true-vector`, `both` and `bump` (all perfect;
  methods True and Both change 141 to 158 of 3,072 CPU film values against the same scenes with method Bump).
- **Open item 28, the remaining driver-arithmetic sites (resolved).** `svm_divide` (the Vector Math node's
  division and the MNEE pass weights) divides each lane correctly rounded, 0 where the divisor is 0, as the pinned
  `safe_divide`; `surface_orthogonal` is `make_orthonormals`' `normalize()` (a division per lane on SSE hosts, not the
  reciprocal product of `safe_normalize`) and the cross products after it (`make_orthonormals`,
  `differential_from_compact`) are unfused. These add at most about 6 KB to the inlined entries. The shared shader data
  carries them, so 139 of the 150 modules of the f32 reference dumps compile different WGSL. Film changes, every Linux
  gate film against its CPU film before and after: 3,786 components changed; 1,934 moved closer to the CPU value, 1,642
  farther (at most 2 ULP, except in the volume image: up to 256 ULP), 51 are run-to-run variation; the summed distance to
  the CPU over the changed components fell by 10.5%; strict differences 55,302 to 55,277; no practical failure before or
  after (Node SVM strict failures 10,174 to 10,157; volume stage strict failures 76,204 to 74,928). The last sites,
  `surf_bump` with the pinned `bsdf_G<GGX>` form and the correctly rounded `c_acos`/`c_asin` and `trig_acos` near 0
  (open item 35), are resolved too (open items, "Resolved").

## Film passes, light groups, AOVs, cryptomatte and denoising features

The WebGPU device writes every film pass the pinned Cycles kernels write for the scenes it renders (the
target's pass list), through the pinned film layout (`Film::device_update` offsets in `KernelFilm`); the host reads
every pass with the pinned pass accessor (`HostOutput`, `cbc_host_pass_floats`, managed `ReadPass`), so the device
converts nothing. Passes it does not write are refused by name before any pipeline compiles
(`validate_film_passes`, film_passes.cpp: "WebGPU film pass <name> not implemented"), never left unwritten:

| Family | Passes | Where (pinned function) |
| --- | --- | --- |
| Light | emission, background, AO, diffuse/glossy/transmission direct and indirect, light groups | surface emission, background, forward light hits, shadow rays (`film_write_emission_or_background_pass`, `film_write_direct_light`) |
| Colour | diffuse, glossy and transmission colour | `shade_surface_passes` (`film_write_data_passes`: `surface_shader_diffuse/glossy/transmission` with `bsdf_albedo`) |
| Data | depth, position, normal, roughness, UV, object and material index, mist | `shade_surface_passes`; the background's zero depth/position/indices |
| Motion | motion, motion weight (Scene::MOTION_PASS: no motion blur) | `shade_surface_passes` (`primitive_motion_vector`); at Cycles v5.3.0 the background writes neither (before: `camera_motion_vector_direction`) |
| Sample count | sample count | camera (`film_write_sample`, already implemented) |
| AOV | AOV colour and value | the SVM AOV records in `prepare_surface` and the background's shader evaluation |
| Cryptomatte | object, material and asset id/weight slots | `shade_surface_passes` (`film_write_cryptomatte_slots`); `DEVICE_KERNEL_CRYPTOMATTE_POSTPROCESS` (`film_cryptomatte_post`) |
| Denoising features | albedo, normal, specular albedo, roughness, depth, backward and specular motion | camera (`PATH_RAY_DENOISING_FEATURES`, feature throughput), `shade_surface_passes` (`film_write_denoising_features_surface`), emission and background albedo, background depth; at Cycles v5.3.0 also the background's backward motion, the volume-bounds depth segment (`film_write_denoising_features_surface_volume`) and an accumulated, finite background depth (see "Re-pin to Cycles v5.3.0", "Film") |
| Render time | render time | not written: the pinned GPU devices never write it (only `PathTraceWorkCPU` measures it), so it reads zero as on Cycles' Metal device |

Light passes and light groups were already written by the shared film code; the light-pass refusal came from the
colour passes that `Film::update_passes` adds for every direct/indirect pass (`divide_type`). Each new region is its own
specialization feature, superset scene-only, so a scene that does not reach it compiles byte-identical WGSL:

| Bit | Feature | What it adds |
| --- | --- | --- |
| 143 | `FILM_DATA_PASSES` | `film_write_data_passes` in `shade_surface_passes` (a surface data or colour pass is enabled) |
| 144 | `SVM_NODE_AOV` | `NODE_AOV_START`, `NODE_AOV_COLOR`, `NODE_AOV_VALUE` (film-writing evaluations only) |
| 145 | `FILM_CRYPTOMATTE` | the cryptomatte slot writes (`film.cryptomatte_passes`) |
| 146 | `FILM_DENOISING` | the denoising features (`KERNEL_FEATURE_DENOISING`) |
| 147 | `FILM_MOTION` | the motion vectors (motion pass or a denoising motion feature) |
| 148 | `FILM_MOTION_EXACT` | every scene with object, deformation or camera motion: the host-exact motion transforms of the `MNEE_MOTION` regions (the marker name covers both) |

Group name: `FILM_PASSES_ANY` (143 or 146: the `shade_surface_passes` entry and its shared helpers).

- **`shade_surface_passes`** (surface module, recorder entry 36) runs after `connect_surface_light` (holdout, emission
  and termination done: records in state 2) and before the BSDF sample and bounce change the path's flag and throughput,
  the pinned order of `integrate_surface`. It reads the same GPU records (ShaderData and closures after holdout), so the
  existing surface entries are unchanged; in scenes with these passes the shadow catcher's `PATH_RAY_SINGLE_PASS_DONE`
  bookkeeping moves into it with the rest of `film_write_data_passes`.
- **Colour and denoising albedo** follow `bsdf_albedo` and `bsdf_microfacet_estimate_albedo` per Fresnel model of the
  closure record (surface_closure.h): the lookup-table branches (generalized Schlick with exponent below zero, which the
  Glass node and Principled use; F82 tint; dielectric with IOR above 1) unless a thin film is active, the thin glass
  transmission lobe, otherwise `microfacet_fresnel` at `dot(wi, N)` with the lobes of the closure kind (Beckmann
  records take the GGX kind with the same lobes).
- **Cryptomatte**: the first empty slot is claimed with a compare-and-swap (a weak exchange retried while the slot
  still holds `ID_NONE`), as `__ATOMIC_PASS_WRITE__`; `cryptomatte_postprocess` (film post-processing module
  `film_post`, recorder entry 37) sorts the slots by weight. The ids hash the node names: the host exposes the object
  and shader node name as a string property `name`, and accepts unions of the `cryptomatte_passes` flags.
- **Colour passes with motion blur** (`FILM_MOTION_EXACT`): the pass accessor divides the direct and indirect light
  passes by the colour passes, which amplifies last-bit differences where a colour is close to zero (for example a
  texture-coordinate colour of 1e-9 on a moving object: 18 practical failures in the diffuse direct pass of the
  object-motion gate scene). With the host-exact motion transforms, which every scene with motion now compiles, those
  passes are within the strict bound there.
- **Motion**: the object motion pass transforms come in push words 5 and 8 (the `object_motion_pass` table), the
  camera's pre/post projections from KernelData; with deforming geometry the pre and post positions come from the
  motion steps of the position table (`FILM_MOTION_DEFORM`, open item 36, resolved).
- **Refused**: the path guiding passes (path guiding is outside the target), by name; the volume light passes render
  (see "Shader-defined volumes"). The volume majorant passes are written (see "Volume scattering probability guidance"). The adaptive sampling buffer is written (see
  "Entry splits, cameras, sampling patterns, adaptive sampling and lamps").

### Gates (Linux x64, Intel UHD, Mesa 25.0.7, against the unmodified CPU kernels)

- **Oracle pass scenes** (`native/oracle/scenes/passes/`, `author_passes.py`; CPU and WGSL, 48x36 or the source
  scene's size, two repeats): 11 dedicated scenes (light passes, data passes, light groups, AOVs, cryptomatte, motion,
  sample count, holdouts with a transparent film, the denoising features with and without following reflections,
  and with the motion features) and 36 pass variants of the closure, raytrace node, displacement, MNEE, AO, shadow
  catcher, light tree and linking, texture, Principled, transparent lighting, gate-corpus lighting, motion blur and
  light-motion scenes, each with every light, data, AO and denoising feature pass: 47 of 47 perfect (every pass of
  every scene within the practical criterion; Combined 0 practical failures, maximum 4.58e-5). Per pass type over the
  scenes: practical failures 0; maximum absolute differences 1.2e-4 (glossy indirect, at values near 1), 1.2e-5
  (diffuse indirect), 6.5e-5 (glossy direct), 5.7e-6 (denoising albedo), 5.1e-6 (normal), 3.8e-6 (position,
  denoising depth), 2.4e-6 (depth), 2.4e-7 or less for the colour passes, UV, mist, motion, roughness, the AOVs and the
  cryptomatte weights; object index, material index, sample count, motion weight and the cryptomatte ids exact.
- **Found by the variants and fixed:** the colour and denoising albedo of Beckmann refraction and glass (the
  `microfacet_fresnel` path read the lobes from the GGX kinds); the colour passes in scenes with motion blur (the
  accessor's division amplified last-bit differences of a near-zero colour, now the host-exact motion transforms,
  `FILM_MOTION_EXACT`); the data passes with a shadow catcher (the shadow catcher's `PATH_RAY_SINGLE_PASS_DONE`
  bookkeeping in `connect_surface_light` ran before `shade_surface_passes`; with data passes that entry does it).
- **Every gate** (65 gate programs; the ones whose sources changed afterwards rerun on the final build): exit 0 except
  the velvet pair of fixture set 3 (`bsdf3_bounce`, `bsdf3_render`, open item 29's interim rule, the same first
  differences as before). `codebrix_cycles_shader_data_gate` could not compile its probe since the `MNEE_MOTION` region
  alternatives (its raw `shader_data_source()` declared both); it now specializes every region except those and passes.
- **Stale film offsets:** `Film::device_update` does not reset every pass offset (the AOV, mist and cryptomatte offsets
  of a removed pass stay, and the film's `cryptomatte_passes` setting outlives its passes), so the device checks and
  writes only enabled passes, and cryptomatte only with cryptomatte passes in the film (the ABI consumer removes its
  AOV and depth passes and renders again).
- **Bit identity:** the WGSL of 131 of the 133 committed oracle scenes is byte-identical to the tree before these
  passes (every region is off for scenes without these passes); the other two (`linux-gates/closed-volumes` and
  `linux-gates/world-volume`, refused on WebGPU before and after) are now refused earlier, naming the
  `volume_majorant` pass, so they compile fewer modules. The CPU films of all 133 committed oracle scenes are
  bit-identical, every repeat. Motion features are decided from the film's pass flags only: `KernelData` can reach
  the device before `Film::device_update` has written the pass offsets (displacement, background importance), and
  specialization features only grow per device.
- **Compile envelope** (`intel_compile_envelope.py`, the 40 largest entries of the pass scenes): all below 60,000,
  worst 54,486 (`connect_surface_light` of MNEE with the AO pass); `shade_surface_passes` at most 38,434 (875,545
  inlined bytes), `cryptomatte_postprocess` 90.
- **Managed and C ABI:** the ABI consumer renders the depth, normal and AOV passes and the light passes on WebGPU as on
  the CPU; the managed tests compare light, data, denoising feature, AOV and light group passes and cryptomatte on
  WebGPU with the CPU (practical criterion; indices exactly; cryptomatte as id sets).

## Denoising (Open Image Denoise on the CPU)

The WebGPU device has no denoiser of its own and needs none: Cycles' `Denoiser::create`
(`integrator/denoiser.cpp`, unmodified) finds no GPU denoiser for a WebGPU device (no OptiX, no GPU Open Image
Denoise) and falls back to `OIDNDenoiser` on the CPU fallback device ("Always fallback to OIDN on CPU"): the render
buffers are copied to the host, denoised by Open Image Denoise's CPU device, and the result is read back through the
same film path. The WGSL side only writes the denoising feature passes (albedo, normal; see the section above); the
`FILTER_*` kernels serve GPU denoisers only and are not ported. Open Image Denoise 2.5.1 is built from the reviewed
snapshot `third_party/deps/oidn` with its CPU device on every RID (its Metal device as well on osx-arm64, where Cycles'
Metal device can denoise on the GPU), under the build conditions of `docs/RELEASE-LICENSE-PLAN.md`.

- **Off by default.** The integrator's `use_denoise` is false (the pinned default); renders that do not ask for
  denoising are unchanged: CPU films bit-identical with and without Open Image Denoise compiled in, WGSL modules
  byte-identical (the denoise switch does not reach the shader specialization).
- **Controls** are the integrator's sockets: `use_denoise`, `denoiser_type` (`openimagedenoise`),
  `denoise_start_sample`, `denoiser_passes` (albedo and normal guides by default), `denoiser_prefilter`,
  `denoiser_quality`, `denoise_use_gpu` (a WebGPU render denoises on the CPU either way). The capability report states
  `denoising.available` and the Open Image Denoise device per backend (`denoising.denoiseDevice`).
- **Host pass modes:** Cycles' `Film::finalize_passes` switches a pass to noisy mode whenever a render does not
  denoise and nothing switches it back (Blender re-syncs its passes before every render). With denoising,
  `cbc_host_render` gives the passes the Open Image Denoise denoiser writes (Combined, shadow catcher, shadow catcher
  matte, caller-created included) denoised mode unless the caller set `mode` noisy, so denoising switched on between
  two renders takes effect and the noisy version is an explicit request (Blender's "Noisy Image"). Without
  denoising, a noisy request would be a second named pass of the same type and mode, which gets a buffer the kernel
  never writes; for that render the host parks it (type none) and reads its twin. Light group passes with denoising
  stay noisy (no denoiser writes them; in denoised mode their buffers are never written): `finalize_passes` merges an
  unnamed pass into the first earlier pass of its type and mode, light group or not, so the main noisy combined pass
  that `Film::update_passes` adds unnamed after the scene's passes would merge into a light group. The host puts a named
  noisy combined pass without a light group before the first light group pass: the caller's own noisy request (moved
  there), or one it adds for that render only (`CodeBrix Noisy Combined`, never listed). Every backend.
- **Determinism:** the same input denoised twice gives the same bits (CPU renders, repeated). A WGSL film that varies
  run to run (film atomics, at the 1e-7 level) varies more after denoising (a neural filter; 1e-5 level in the first
  scenes measured on Linux x64). The judging criterion for denoised films is not defined yet.
- **Device modules:** Open Image Denoise's core library loads `libOpenImageDenoise_device_cpu` (`_metal` on
  osx-arm64) at run time from its own directory; every staging step ships it beside the core library (Android:
  unversioned file names, bionic's thread affinity through `sched_{get,set}affinity`).

## Entry splits, cameras, sampling patterns, adaptive sampling and lamps

**Compiler pressure (entry splits).** The largest consumer and gate entries sat near or above the size guard's threshold of that time,
1,110,000 bytes (the glTF Blender-mapping `prepare_surface` 1,212,771 bytes, the shadow catcher's 1,117,147, MNEE
`connect_surface_light` 1,078,476). Four changes make room; each keeps every operation, operand and order, so results
are unchanged:
- **Image texture projections** (bits 149 `SVM_TEX_ENVIRONMENT`, 150 `SVM_TEX_IMAGE_BOX`, census-driven): the shared
  `svm_image` handler inlined the environment projections (equirectangular with the precise arctangent and arccosine,
  mirror ball) and the three-lookup box projection into every SVM entry with an image texture. They are now compiled
  only when a reachable Environment Texture node or a box-projected Image Texture node needs them (about 179,000
  inlined bytes less in each image-textured SVM entry).
- **One terminator and bump body in `surf_sample`**: the BSDF sample applies the shadow terminator shading offset and
  the bump term once, after the closure branch, instead of in four branches (about 117,000 bytes less in the shadow
  catcher's `shade_surface`).
- **`connect_surface_ao`** (surface module, recorder entry 38): the AO shadow ray of fast GI's additive mode and of the
  AO pass (`integrate_surface_ao`) is its own entry, dispatched right after `connect_surface_light` (stage record state
  6 -> 2), with the same record, path state and reserved shadow slot `n + id.x` (about 307,000 bytes less in
  `connect_surface_light`).

Inlined bytes / Intel backend instructions (Mesa 25.0.7, `intel_compile_envelope.py`) after the change: glTF
Blender-mapping `prepare_surface` 1,033,878 / 48,236; shadow catcher `prepare_surface` 1,021,748 / 50,140 (834,991 in
the gate's heaviest catcher module); MNEE with fast GI `connect_surface_light` 768,199 (was 1,075,652);
`connect_surface_ao` at most 317,224 / 16,527; raytrace-node `prepare_surface_raytrace` 1,091,931 / 52,983
(unchanged, its own handlers). Validation: the shadow catcher, MNEE image, raytrace node image, AO image and state,
light tree, Principled, node, terminator and BSDF image gates give the same results as before (every stage count and
maximum identical; image strict counts move by at most two, only in cases whose repeat renders differ: film atomics),
and 34 representative oracle scenes (image textures and environments, AO and fast GI, MNEE, raytrace nodes, shadow
catcher, light tree, terminator, the BSDF families, with pass variants) are perfect with strict counts inside the
run-to-run spread of the tree before.

**Cameras** (bit 152 `CAMERA_PROJECTIONS`: every camera but the pinhole perspective camera, `camera_projected_ray` in
`wavefront_camera.wgsl`): orthographic, panoramic (equirectangular with its latitude and longitude ranges,
equiangular cubemap face, mirror ball, fisheye equidistant, fisheye equisolid, fisheye lens polynomial, central
cylindrical) and depth of field for all three (`camera_sample_aperture`: the concentric disk or `regular_polygon_sample`
with blades and rotation, the anamorphic ratio), with ray differentials as `camera_sample_to_ray` and the pinned
near-clip handling of each type. Every sum, quotient and square root is a correctly rounded binary32 step in the pinned
order; sines and cosines follow the scalar platform polynomial (`native_disk_sincos`, up to 5*pi/4) or the wide
correctly rounded adapter; arccosine, arcsine and tangent are correctly rounded (as glibc's). Each trigonometric stage has
one inlined body (the three panorama directions of a sample in one loop, the lens and shutter time from one
`rand_time_lens` sample as `integrate_camera_sample`): a first form inlined `init_camera` to 3.5 MB and the Intel driver
died compiling it; now at most 799,438 bytes / 41,574 instructions. Samples a panorama maps outside its image (fisheye
circle, mirror ball) start no path, as the pinned camera. The depth and denoising depth passes take the panoramic
`camera_z_depth` (distance to the camera). Stereo renders (bit 248; Resolved, item 39 of "Open device items"); custom
(OSL) cameras are refused.
Gate: `codebrix_cycles_camera_gate --projections` (24 cases over 13 projections and four sampling patterns, 22,751
paths, 65 retries): every ray component (origin, direction, differentials, tmin, tmax, time) bit-identical to the
pinned CPU camera kernel; 12 rejection cases (custom camera, stereo, unknown pattern added). Oracle scenes
`native/oracle/scenes/cameras/` (13, `author_cameras.py`): perfect.

**Sampling patterns** (bit 151 `SAMPLING_SOBOL_BURLEY`: a pattern other than tabulated Sobol): Sobol-Burley and the
blue-noise patterns (pure, first; round becomes pure in `Integrator::device_update`) through `native_rng_pattern`
(`kernel/sample/pattern.h` path_rng_1D-4D with each call site's dimension count, `sobol_burley.h`, the blue-noise
indexing and the scrambled Morton pixel seed of `path_rng_pixel_init`), integer arithmetic throughout, the final
conversion the correctly rounded binary32 of the integer times 1/4294967808 and made opaque to contraction. Every
random-number site of the device swaps to it in these scenes only (light sampling and termination, the BSDF pick, AO,
the AO and Bevel nodes, MNEE, the camera); volumes take it in `VOLUME_SAMPLING_PATTERN` regions (bit 220). Oracle scenes
`native/oracle/scenes/sampling/` (`author_sampling.py`): the patterns, scrambling distance 0.25 and ten pattern
variants of committed scenes: perfect; the variants differ from the tabulated CPU films in 1,243 to 3,793 values.

**Adaptive sampling** (module `film_adaptive`, `wavefront_film_adaptive.wgsl`; recorder entries 39-41):
`DEVICE_KERNEL_ADAPTIVE_SAMPLING_CONVERGENCE_CHECK` (`film_adaptive_sampling_convergence_check`: the error in the
pinned order with correctly rounded steps, the active pixel count), `_FILTER_X` and `_FILTER_Y` (the box filter, a row
or a column per invocation); the camera's converged-pixel skip and the auxiliary buffer writes already followed the
pinned film code, and the pass is accepted. Oracle scenes `sampling/adaptive-*` (5, with the per-pixel sample count
compared exactly, so the convergence decisions are equal): perfect, including the render ending at the first check
when every pixel converges and with the Sobol-Burley and blue-noise patterns.

| Bit | Feature | What it adds |
| --- | --- | --- |
| 149 | `SVM_TEX_ENVIRONMENT` | The Environment Texture node's projections in `svm_image` |
| 150 | `SVM_TEX_IMAGE_BOX` | The Image Texture node's box projection |
| 151 | `SAMPLING_SOBOL_BURLEY` | Sobol-Burley and the blue-noise patterns |
| 152 | `CAMERA_PROJECTIONS` | Orthographic and panoramic cameras and depth of field |
| 153 | `SVM_NODE_LIGHT_FALLOFF` | The Light Falloff node |
| 154 | `LIGHT_LAMP_SHADER` | Point, spot, area and sun lights with emission shaders that are not constant |
| 155 | `SVM_NODE_IES` | The IES Texture node (scene table `ies`) |
| 156 | `SVM_BSDF_THIN_FILM_CONDUCTOR` | The Metallic BSDF thin film over the physical conductor Fresnel |
| 157 | `SVM_TEX_SKY_ANALYTIC` | The Sky Texture node's Preetham and Hosek-Wilkie models |
| 158 | `BACKGROUND_SUN` | Background light sun guiding (a scattering sky with the sun disc) |
| 159 | `SVM_TEX_SKY_SCATTERING` | The Sky Texture node's single and multiple scattering models |
| 160 | `SVM_MATH_ARC` | The Math node's arcsine and arccosine (correctly rounded `trig_arc`) |
| 161 | `BACKGROUND_SAMPLE_ENTRY` | Module variant (not a scene feature): the background light's sample in `shade_surface_light_background` |
| 162 | `VOLUME_SHADOW` | Shader-defined volumes with shadow paths: the shadow volume stack and the attenuation between hits |
| 163 | `VOLUME_LIGHT` | Volume direct light: `shade_volume_segment`, the distance/equiangular/MIS scatter and `shade_volume_light` |
| 164 | `VOLUME_PHASES` | The Fournier-Forand, Rayleigh, Draine and Mie phase functions (any of them; `shade_volume_phase`) |
| 165 | `SVM_NODE_VOLUME_COEFFICIENTS` | The Volume Coefficients node |
| 166 | `SVM_NODE_PRINCIPLED_VOLUME` | The Principled Volume node (no voxel attributes) |
| 167 | `VOLUME_EMISSION` | Volume emission (homogeneous `volume_emission_integrate` and its film write) |
| 168 | `SUBSURFACE` | Subsurface scattering: the BSSRDF closures, their pick and `subsurface_bounce`, the exit point's diffuse closure |
| 169 | `SUBSURFACE_ENTRY` | Module variant (not a scene feature): the `intersect_subsurface` entry (the random walk) |
| 170 | `FILM_MOTION_DEFORM` | The motion pass or denoising motion features with deforming geometry (vertex motion of plain triangles) |
| 171 | `PHASE_FOURNIER_FORAND` | The Fournier-Forand phase function (closure setup, evaluation, sampling) |
| 172 | `PHASE_RAYLEIGH` | The Rayleigh phase function |
| 173 | `PHASE_DRAINE` | The Draine phase function (also set by Mie) |
| 174 | `PHASE_MIE` | The Mie phase function's fit (a Henyey-Greenstein and a Draine lobe) |
| 175 | `VOLUME_HETEROGENEOUS` | Heterogeneous media: the density prepass, the majorant octree, null scattering (`shade_volume_heterogeneous`) and the heterogeneous shadows |
| 176 | `VOLUME_RAY_MARCHING` | Biased ray marching (`shade_volume_ray_marching`, ray-marched shadows; set with `VOLUME_HETEROGENEOUS`) |
| 177 | `VOLUME_LIGHT_SHAPES` | Volume direct light from spot, area and emissive-triangle lights (`light_sample<true>`, `volume_valid_direct_ray_segment`) |
| 178 | `VOLUME_LIGHT_TREE` | The light tree's volume segments (`shade_volume_tree_select`, `light_tree_sample<true>`, `light_tree_pdf<true>`) |
| 179 | `VOLUME_LIGHT_PASSES` | Light passes with volumes (volume direct and indirect passes, the light passes of volume emission) |
| 180 | `VOLUME_SHADOW_CATCHER` | The shadow catcher with volumes (the split after a volume segment, the stack re-init of the catcher path) |
| 216 | `SUBSURFACE_DISK` | The Christensen-Burley method: `subsurface_bounce`'s disk branch, the walk entry passing disk paths over |
| 217 | `SUBSURFACE_DISK_ENTRY` | Module variant (not a scene feature): the `intersect_subsurface_disk` entry (`subsurface_disk`) |
| 218 | `SVM_BSDF_THIN_SUBSURFACE` | A thin-walled Principled BSDF with subsurface (`bsdf_thin_subsurface_setup`) and the rough translucent closure |
| 232 | `SUBSURFACE_VOLUME` | Subsurface scattering with volumes: the volume stack update of `subsurface_scatter` (`intersect_subsurface_volume_stack`) and the exit records of the subsurface entries |
| 233 | `SUBSURFACE_HOLDOUT` | Subsurface scattering with a holdout object: no holdout at the exit point (`connect_surface_light`) |
| 220 | `VOLUME_SAMPLING_PATTERN` | The volume integrators' random numbers with a sampling pattern other than tabulated Sobol (from KernelData at each call) |
| 221 | `VOLUME_LIGHT_PATH` | A Light Path node in a volume shader: its ray type outputs, and the extrema estimate of heterogeneous media for rays other than camera rays |
| 223 | `VOLUME_MOTION` | Volumes in a scene with BVH motion: the stack initialization's motion traversal and the object motion transforms of the volume shader evaluations |
| 226 | `BACKGROUND_PORTAL` | Background light portals: the portal strategy of the background light's sample and pdf |
| 227 | `RAY_PORTAL` | The Ray Portal BSDF: its closure, the portal bounce, the shadow rays it blocks and the Light Path node's portal depth |

**Lamps.** The Light Falloff node (`svm_node_light_falloff`: the ray length's linear or squared scale and the smooth
term with a correctly rounded quotient; distant lights pass the strength through) and the IES Texture node
(`svm_node_ies`, `kernel_ies_interp`: the table looked up at the vector's spherical angles, bicubic interpolation in the
pinned order, the four vertical interpolations through one body) render in surface, mesh emitter, world and lamp
shaders. Point, spot, area and sun lights whose emission shader is not constant render: next-event estimation defers
them to `shade_light_nee` as the pinned `integrate_light_nee` (the light point `P + tmax * D`, or `-D` for a sun, then
`light_normal_uv_from_position` and `shader_setup_from_sample` for a lamp: the lamp normal and the point, spot, area
and sun coordinates of `light/point.h`, `spot.h`, `area.h` and `sun.h`), and camera and bounce hits evaluate the shader
in `shade_light_forward` and the sun lights as `light_sample_shader_eval_forward`. Shadow caustics from such a light
are refused. An area light of size zero never reaches the device: `Light::has_contribution` disables it on the host
(the device's area-light check only guards invalid records). Oracle scenes `native/oracle/scenes/lamps/`
(`author_lamps.py`: light falloff on mesh emitters and surfaces, lamp shaders with light falloff, checker textures on
the spot, area and point coordinates, the sun disc coordinates, an IES distribution, a zero-size area light): perfect;
each shader scene differs from the same scene with constant emission in 1,082 to 1,372 values.

**Metallic thin film on the physical conductor** (bit 156, with `SVM_BSDF_THIN_FILM`): `fresnel_iridescence_channel<true>`
with the conductor's own n and k per channel and `fresnel_conductor_polarized` without the F82 fit at the film's bottom
interface (s and p reflectances, `safe_divide`'s zero), in `microfacet_fresnel` and in the albedo estimate; the energy
preservation keeps `fresnel_conductor_Fss` of the bare conductor, as pinned. Gate: `bsdf_svm` (fixture 1) adds 36
physical-conductor film records (film 0.05 to 1,500 nm, the 0.1 cutoff, the sub-nanometre blend). Oracle scene
`bsdf/metallic-film` (`author_bsdf.py`).

**Sky texture** (bits 157 and 159, composite `SVM_TEX_SKY`; `svm_node_tex_sky`): Preetham and Hosek-Wilkie (`sky_angle_between`, the theta clamp, the
Perez and Hosek-Wilkie radiance functions, the three channels through one body, xyY to XYZ, the 2 pi / 683 scale) and
the single and multiple scattering models (the host-precomputed sky image read as `kernel_image_interp`, the sun disc
with limb darkening between the precomputed bottom and top pixels, left out of the importance-map bake under sun
guiding), then `xyz_to_rgb_clamped`. sinf/cosf, acosf and atan2f go through the precise adapters, expf and powf through
double-float (as the BSDF families' `family_exp`/`family_pow`), quotients and roots are correctly rounded and sums of
products rounded before they add. **Sun guiding** (bit 158, census: a scattering sky node with the sun disc): the
background light's sun strategy (`background_sun_sample`: `sample_uniform_cone` around `kernel_data.background.sun`;
`background_sun_pdf`: `pdf_uniform_cone` with `precise_angle`) with the map strategy and MIS in the pinned order of
`background_light_sample` and `background_light_pdf` (the sun's `precise_angle` and the map's equirectangular arctangent
share one body, and `one_minus_cos` is evaluated once per call; the sample itself runs in its own entry, below). The two model families are separate regions so a scene compiles
only the one it uses (the node is inlined into every entry that runs the SVM interpreter). Oracle scenes
`native/oracle/scenes/sky/` (`author_sky.py`).

**Background light sample entry** (bit 161 `BACKGROUND_SAMPLE_ENTRY`, a module-variant bit like `SVM_NODE_RAYTRACE`,
never a scene feature): in scenes with sun guiding (`BACKGROUND_SUN`) the two-strategy background sampler with MIS
made `shade_surface_light` the largest sky entry (56,732 Intel instructions, 966,449 inlined bytes), and an area,
spot or triangle lamp added to such a scene would have pushed it past the compile envelope. `surface.cpp` then builds
the light entries from the module variant with bit 161: `light_sample_lamp` leaves a sampled background light pending
(its lamp fields stored, the record in state 7, or 8 with emissive triangles) and `shade_surface_light_background`
(recorder entry 42), dispatched right after `shade_surface_light`, recomputes the same selection from the unchanged
stage record and path state, runs `bgl_sample` and applies the selection's pdf factor, the same operations in the same
order, then hands the record on (state 3, or 5 for `shade_surface_light_triangle`). After the split:
`shade_surface_light` 503,347 inlined bytes, `shade_surface_light_background` 493,836. Scenes without sun guiding
compile byte-identical modules. Oracle scenes `sky/sun-guiding-emissive-panel`, `sky/sun-guiding-light-tree` and
`sky/sun-guiding-light-tree-panel` cover the triangle and light selection stages with the split entry.

**Small-angle arctangent** (composite `TRIG_ATAN2_GUARD`: environment textures, the background light, lamp shaders,
the IES node and the sky texture): the equirectangular lookup and the lamp and IES coordinates use `trig_atan2_guarded`: for |y/x| or
|x/y| below 1e-6 (which covers open item 31's 2^-40) the correctly rounded quotient, offset by pi or pi/2 in two
rounded steps (atan t and t differ there by a relative t^2/3, below 3.4e-13, so this is the correctly rounded atan2 except
at rare rounding boundaries); otherwise the shared adapter. It changes the
modules of scenes with a background light map or an environment texture.

All eleven are superset scene-only. Scenes that reach none of them (and no `TRIG_ATAN2_GUARD` feature) compile the same WGSL as before the cameras, patterns,
adaptive sampling, lamp, thin-film and sky features (every module of the committed oracle scenes); the entry splits change the surface modules of
most scenes, as above. Shadow terminator shading offsets above 1, glossy filtering and moving transparent shadows
(bits 136-138, "Integrator features added with the BSDF port") were already implemented.

## Android x64 (HP 87FE, Intel Xe, Mesa 24.0.8) on the reference tree

Every device gate with an Android build kind ran on the HP in the device-scene flow (glibc x64 reference computed on
Linux from the HP's own dumped scene, stage judge for the render-gate and shadow-catcher stages), with the case counts
of the Linux drivers: MNEE (image 9, state, queue control, closest, 9 replays), shader data (11), ambient occlusion
(state 20, image 27, 27 replays), motion, materials, triangle, emitter, lighting (with every replay), transparent
shadows (static and motion), shadow terminator (14 and 14 replays), environment, light tree (8 and 8; counters equal to
Linux), shadow catcher (23 and 18), probes, superset refusals, glass/GGX, volumes, the remaining BSDF families
(`bsdf*_svm`, `_bounce`, `_render`), the raytrace-node gates, displacement and the camera projections; plus the
Android host gate and the managed validation app (CPU suite, WebGPU mode, the control, bench, HDRI and glTF-sample
bundles). Every job passes the practical criterion; no HP exception is used.

- Velvet subnormal rule on x86-64 Android: the device's state gate (`bsdf3_bounce`, its own CPU oracle with MXCSR
  FTZ+DAZ) accepts exactly the Linux set (2,804 differences on 104 velvet paths, 0 FTZ mismatches), and the image
  gate's stages, judged on Linux, accept 255 differences on 12 velvet paths (0 FTZ mismatches), as on Linux.
- The HP's GPU films of the motion gates are deterministic run to run (a repeat is bitwise identical).
- Pipeline builds (no driver shader cache, every compile cold): the largest inlined entries are the node-world
  `shade_background` entries already over the size guard on Linux; first compiles of the raytrace-node, AO, MNEE and
  shadow-catcher surface entries take 60 to 104 s (compile-budget warnings, open item 13). The HDRI bench bundle's
  `prepare_surface` reaches 1,113,668 bytes on the HP (a consumer scene; the Linux build reports the same entry over
  the guard; open item 42 has since taken it below the guard); its film passes.
- Shakedown of the later merged features on the HP (product default arithmetic, `x64-sse4.2`, judged against the
  Linux x64 CPU films): 103 new and changed oracle scenes are within the practical criterion with no non-finite value:
  shadow linking, MNEE on the light tree and with light linking, the volume spot, area and mesh lights, light tree,
  light passes and shadow catcher, the ray-marching scenes, the motion scenes with the exact motion regions, and the
  denoising (Open Image Denoise on the device's CPU), passes and sky-guiding scenes. The `shadow_linking` gate passes
  in the device-scene flow (13 cases against the glibc reference computed from the HP's own scene, every integer
  exact, film maximum 7.6e-6) with its 13 replays; its shadow-ray rows are resolved before a scene-exchange pass
  stops, so the Linux reference pass exports them. No HP exception is used. The volume entries over the size guard
  that were rendered compile and render on the HP. All of this ran before the normalize of item 54; the 60 scenes that
  normalize reaches were then rendered again with it, all perfect (item 54). Not yet run on the HP: the MNEE, glass,
  microfacet, Principled, area-light and volume gates (item 52 records one measurement of volume case 55), and two
  light-tree scenes.

## Linux x64 validation of the merged tree (surf_bump, arc adapters, ARM64 adapters, CPU denoising)

The full Linux x64 job set (clean all-targets build, dotnet Release and Debug, the host gate, the oracle corpus with
the bench bundles, the managed reference export, the gate binaries and drivers, the compile envelope and size
guard over every module dump) ran on the tree with the bump-correction `bsdf_G<GGX>` form, the correctly rounded
`c_acos`/`c_asin`, the ARM64 light-sampling and motion adapters, the MNEE record traversal stack and CPU Open Image
Denoise. Evidence: `native/evidence/linux-x64-reference-20261101/` and `native/evidence/linux-x64-ledger-20261101/`.

- Oracle corpus (231 committed scenes and the 2 bench scenes): 229 WGSL films compared with their CPU films; 228
  perfect, `passes/cryptomatte` not (open item 44). Every `cpu-x64-linux` film is bitwise identical to the previous
  Linux run's except `passes/data-passes`' render-time pass (wall clock). Every WGSL film records `wgslArithmetic`
  `x64-sse4.2` and the RID.
- The velvet rule holds both ways: the real `bsdf3_bounce`/`bsdf3_render` pass with 0 flush-to-zero mismatches, and
  WGSL overrides that scale the velvet or the Oren-Nayar value by 1.001 make both gates fail with no rule acceptance.
- The ARM64-only adapter text (`NATIVE_FLOAT3_RECIPROCAL_NORMALIZE` branches, the straight-line `motion_compose`)
  compiles to the same results on x64: with that text removed, the deterministic gates (MNEE state, shader data,
  camera motion, closest, emitter sample) are bit-identical and the film gates differ only where the repeat render
  of the same run also differs (film atomics).
- Denoising: WGSL plus CPU OIDN against CPU plus CPU OIDN is within the practical criterion for the enclosure,
  Beckmann and shadow catcher scenes (Combined, Shadow Catcher, Shadow Catcher Matte); CPU denoising repeats are
  identical, noisy pass requests equal the undenoised passes bit for bit, and light groups with denoising are refused.
- The true-displacement entry `shader_eval_displace` is 738,268 inlined bytes in the device's own build of
  `displacement/both` and `passes/with-displacement-both` (module dumps measure the entry in other surface modules,
  where it is larger).
- Compile envelope: every entry of every gate dump and of the corpus dump (2,449 distinct corpus entries) is below
  60,000 Intel instructions except item 43 (since resolved). Size guard: the node-world gate's `shade_background` entries stay the
  known warnings.
- Gate drivers: `device_gate.py` and `svm_surface_gate.py` expected stale coverage values (4 compaction cases with the
  MNEE ownership repair; 4,416 guard bytes with the shader-data cache guard), and `arena_replay.py` now treats the
  per-invocation SVM stack slots as scratch when it checks that a replay left scene and state bytes unchanged.

## Shader-defined volumes: guidance, direct light, shadows, phase functions and volume nodes

**Volume scattering probability guidance.** The volume majorant passes (`volume_majorant`,
`volume_majorant_sample_count`) are accepted film passes, and the guidance filters run on the device
(`DEVICE_KERNEL_VOLUME_GUIDING_FILTER_X` and `_Y`, module `film_volume_guiding`, `wavefront_film_volume_guiding.wgsl`,
recorder entries 43 and 44): the Gaussian filter in the pinned order with correctly rounded sums, the RGBE encoding
with the channels rounded half to even (as SSE4.2 and NEON `round`) and the overflow test half away from zero
(`roundf`). The guidance of a primary ray reads the majorant passes that the pixel's earlier samples wrote at their
path's end; the CPU device renders a pixel's samples one after another, so with volumes the WebGPU device renders one
sample per update (an overlay edit of `integrator/path_trace.cpp`, `native/tools/cycles_overlay.py`; scheduling only,
the CPU device is unchanged). Shadow paths and lamp hits write the guidance pass as `film_write_combined_pass`.
With these the two committed volume scenes `linux-gates/closed-volumes` and `linux-gates/world-volume` render.

**Direct light in volumes** (bits 162 `VOLUME_SHADOW`, 163 `VOLUME_LIGHT`): three dispatches serve
`DEVICE_KERNEL_INTEGRATOR_SHADE_VOLUME`. `shade_volume_segment` (surface module, recorder entry 45) samples the light
from the segment start as `light_sample_from_volume_segment` (the point light's sample with N = ray direction and
transmission, distant lights as the dummy sample) and decides the method of `volume_direct_sample_method`
(`volume_stack_sample_method`); `shade_volume` integrates the homogeneous segment with the direct scatter by distance,
equiangular (correctly rounded `atan2f` and `tanf`) or MIS sampling and `volume_direct_scatter_mis`; `shade_volume_light`
(surface module, recorder entry 46) samples the light again from the scatter position (N = 0, transmission), evaluates
the phase functions with MIS, applies the light termination and creates the shadow path (`light_sample_to_volume_shadow_ray`,
reserved shadow slots as the surface stage), then runs the indirect phase scatter that `shade_volume` left to it, so the
direct light reads the path state before the bounce. Every shadow path of a volume scene carries the path's volume stack
(`integrator_state_copy_volume_stack_to_shadow`, also from surfaces and AO); the shadow traversal records volume-only
boundaries as transparent hits, and `shade_shadow_transparent` attenuates by the homogeneous media between the hits and
after the last one (`integrate_transparent_volume_shadow`, `volume_shadow_null_scattering`) and enters or exits the
volumes. Paths scattered in a volume reach lamps (forward MIS with the phase pdf). Refused with volume direct light:
light linking.

**Phase functions and volume nodes** (bits 164-167, 171-174): the Fournier-Forand, Rayleigh, Draine and Mie phase
functions (`closure/volume_*.h`: evaluation, sampling with `fast_inv_cbrtf`, the Draine sampler, the Fournier-Forand
Newton inversion, the Mie fit with the `fast_*` functions) render on the device. Compile envelope: each family has its
own bit (171 `PHASE_FOURNIER_FORAND`, 172 `PHASE_RAYLEIGH`, 173 `PHASE_DRAINE`, also set by Mie, 174 `PHASE_MIE`), so a
module keeps only the lobes its scenes use; the Mie fit runs its `fast_*` helpers through one call site
(`vp_fast_any` in one loop, each operation as in `phase_mie_fitted_parameters`); and with `VOLUME_PHASES` the indirect
phase scatter leaves `shade_volume` and `shade_volume_light` for `shade_volume_phase` (volume module, recorder entry
48), dispatched last in `DEVICE_KERNEL_INTEGRATOR_SHADE_VOLUME` from the per-input record (words 60 closure count, 64
pending, 68 sampled distance, 72 object). The shadow module is built without the family bits: shadow evaluations
allocate no closures (the CPU's `max_closures` is 0 there, `bsdf_alloc` returns null), so the closure setup is left out
(size guard). Without the split the Mie scene's `shade_volume` took 98,433 instructions / 1,673,384 B; now the worst
phase entry is 51,193 / 937,770 B (Mie). Implemented: the Volume Coefficients and Principled Volume nodes with Henyey-Greenstein (the latter
with emission and blackbody; a density, colour or temperature attribute is voxel data and is refused), and volume
emission (`volume_emission_integrate` over the homogeneous segment, `film_write_volume_emission`'s combined, adaptive
and guidance passes; refused with the emission or light group passes). The homogeneous density prepass takes the
larger of extinction and emission, as `kernel_volume_density_evaluate`.

**Gate:** `codebrix_cycles_volume_gate` cases 24-31 add a sphere and a disk point light and a sun light, the three
sampling methods and scene rays that end on a triangle or miss: every main path field and, for each input, the shadow
path in its reserved slot (ray, throughput, flags, bounces, volume stack) against the pinned CPU kernel; the
rejection cases name the refused combinations. **Oracle scenes** `native/oracle/scenes/volumes/`
(`author_volumes.py`): absorption only, scattering with a point light (MIS, distance, equiangular), a sun, a world
background light, a world volume, the Volume Coefficients and Principled Volume nodes, an emissive medium and the four phase functions
(`phase-rayleigh`, `phase-draine`, `phase-fournier-forand`, `phase-mie`, `phase-mie-small`). The medium box is kept clear of the floor: a box face in the floor
plane gives coplanar boundary hits, where the WGSL and CPU renders differ at one sample per pixel even without lights.

**Heterogeneous media** (bit 175 `VOLUME_HETEROGENEOUS`, a volume shader with `SD_HETEROGENEOUS_VOLUME`):
the density prepass of the octree build runs `kernel_volume_density_evaluate` on the device with 16 Sobol-Burley
positions per voxel (`sobol_burley_sample_3D`, blue-noise indexing, the voxel in world space through the object
transform unless it is applied), dispatched in chunks of at most `svm_stack_slots` voxels; the octree tables
(`volume_tree_nodes`, `volume_tree_roots`, `volume_tree_root_ids`) follow the IES table in the scene tables. Shader
evaluation in a volume reaches the Texture Coordinate node's generated output through `volume_normalized_position`.
`shade_volume_heterogeneous` (volume module, recorder entry 49, after `shade_volume`, which leaves these paths to it)
is `volume_integrate_heterogeneous`: the octree's hierarchical DDA (`wavefront_volume_octree.wgsl`, shared with the
shadow module), delta tracking with the reservoir of scatter candidates and the scatter probability guidance of primary
rays, the equiangular direct scatter with the telescoping transmittance estimator, every shader evaluation through one
call site (a state machine, compile envelope). The direct and indirect phases go to the second and
third thirds of the closure arena; record words 76 and 80 name them for `shade_volume_light` and `shade_volume_phase`.
Shadow paths through heterogeneous media run `volume_shadow_null_scattering` (`volume_octree_advance_shadow`,
`volume_transmittance<true>`): `shade_shadow_transparent` steps the media between the recorded hits and its hit
surfaces through one SVM evaluation site. A Light Path node in a volume shader: see "BSDF nodes, sampling patterns,
denoising features and light linking". **Biased ray marching** (bit 176 `VOLUME_RAY_MARCHING`, `KernelIntegrator::volume_ray_marching`):
`DEVICE_KERNEL_INTEGRATOR_SHADE_VOLUME_RAY_MARCHING` runs `shade_volume_ray_marching` (recorder entry 50:
`volume_integrate_ray_marching` with the per-object step sizes of `volume_step_size`, homogeneous media in one step)
in place of `shade_volume`, then the same light and phase stages; the volume kernel a path queues is chosen at run time
(modules compiled with every region keep both); shadows are `volume_shadow_ray_marching`. **Gates:**
`codebrix_cycles_volume_gate` cases 32-37 (a noise-density box: without direct light, MIS, distance, equiangular, sun,
camera rays entering from outside), 38-41 (ray marching), the density prepass against the pinned kernel and the
octree against the one the CPU device builds (structure identical, node extrema within the practical criterion).
**Oracle scenes** `volumes/heterogeneous-{point,point-distance,point-equiangular,sun,spot}` and `volumes/ray-marching-*`.
The density prepass's noise evaluations agree with the CPU's within the practical criterion but not bit for bit
(the octree extrema too); with the guidance's majorant scaled up, a primary ray can step through hundreds of null
collisions, and last-bit differences can then pick another reservoir candidate.

**Spot, area and mesh lights in volumes** (bit 177 `VOLUME_LIGHT_SHAPES`): `shade_volume_segment` samples the light from
the segment start as `light_sample<true>`: `vl_lamp_point` for point and spot lights (the visible part of the sphere,
never the spread cone; a zero spot attenuation does not end the sample), `vl_area_point` for area lights (a uniform point),
and a uniform point of an emissive triangle (Heitz's mapping). The valid ray segment follows
`volume_valid_direct_ray_segment`: the spot light's enclosing cone, the area light's slab or cylinder (no spread) or
its spread cone, then the positive side of its plane, and the emitting side of a one-sided triangle.
`shade_volume_light` samples again from the scatter position with the ordinary lamp sampler; a path whose light is a
triangle takes `shade_volume_light_triangle` first (surface module, recorder entry 52, compile envelope), which clears the
record's direct flag.

**Exact arithmetic in the volume direct light.** A last-bit difference of the scatter distance moves the light sample,
and two things magnify that past the practical bound: a rectangle sampled from near its plane (the solid angle sampler
at grazing angles) and a near-delta lobe (|g| = 0.999, where one unit in the last place of the cosine can change the phase by
several percent). So with `VOLUME_LIGHT`: `shade_volume`'s scatter distances use correctly rounded `expf` and `logf`
(`vl_expf`, `vl_logf`; the hardware's `log` near 1 was off by up to 90 units in the last place of the distance), its
quotients and products in the scatter probability are correctly rounded, and the lamp sampler's sphere branch and cone
(`light_cone`) round every product before its sum. The sphere branch reproduces `lightN /= d`, which is a multiplication by the
reciprocal on every host (`operator/=` with a float), unlike `float3 / float`. Modules without `VOLUME_LIGHT`
keep their earlier text. Gate cases 50-65 hold these with g = +-0.999 (MIS, distance, equiangular, heterogeneous, ray marching,
spot, area, emissive triangle, sun, disk) inside the practical bound (largest ratio to the bound 0.24).

**The light tree with volumes** (bit 178 `VOLUME_LIGHT_TREE`): `shade_volume_tree_select` (surface module, recorder entry
51, dispatched before `shade_volume_segment`) runs `light_tree_sample<true>` for the segment (start point, ray direction,
length) and stores the selection in the per-input record (words 96-124); `shade_volume_segment` and `shade_volume_light` read
it (`light_select_record`) and an invalid selection means no direct light. `light_tree_walk` takes the in-segment form
through `lt_segment`: importance `(theta_b - theta_a) / d` without a minimum, `theta_d` by `atan2f` or `fast_atan2f`,
`compute_v`, and the emitters' parameters at the ray's closest point; the walk keeps one call site. Forward pdfs of paths
scattered in a volume use `light_tree_pdf<true>` from the previous segment (`mis_origin_n` holds its direction times length,
`ray.previous_dt` its length, written at the phase scatter). The termination of constant lights does not run with the tree,
as `integrate_volume_direct_light`. **Gates:** volume gate cases 66-73; **scenes** `volumes/tree-*`.

**Light passes with volumes** (bit 179 `VOLUME_LIGHT_PASSES`, on with any light pass, the emission pass or light groups): the
volume direct and indirect passes in the shadow write, the lamp and surface emission writes and the background write
(`PATH_RAY_VOLUME_PASS`; direct is bounce 0 for shadows, bounce 1 for hits), and every light pass of volume emission
(`ve_emission_passes`, `film_write_volume_emission`; its light group comes from the last stack entry's object). **Scenes**
`volumes/passes-*`.

**The shadow catcher with volumes** (bit 180 `VOLUME_SHADOW_CATCHER`): a path whose volume segment ends on a catcher splits
there (`integrator_intersect_next_kernel_after_volume`): `vl_split_mark` records it in the catcher marks (push word 29), and
`split_shadow_catcher` runs after the volume dispatches. The copy shades the background first when the background pass is
wanted, then, when its volume stack is not empty, runs `intersect_volume_stack` with the catcher path's visibility and
without the world volume, then shades the surface. The direct light of the split's own segment precedes the split in the
pinned order, so `shade_volume_light` clears `PATH_RAY_SHADOW_CATCHER_HIT` for a pending mark. Volume emission goes through
`film_write_shadow_catcher`, the guidance pass is skipped for a handled contribution, and catcher paths skip the lamps and
mesh lights the pinned `light_sample` skips. The volume regions stay in a device's modules after a volume scene while a later scene without volumes has no stack
allocated, so the shadow path's stack copy, its first medium and the catcher continuation test `volume_enabled` at run
time. `shadow_catcher_gate` case 10 now renders the volume scene (it was the
refusal); **scenes** `volumes/catcher-*`.

**Not implemented (refused by name):** velocity-advected volumes (see "Motion blur" below), path guiding (permanent). A Light
Path node's Backfacing, Ray Length and ray depth outputs in a volume shader render with bit 77 (open item 173).
Shadow linking, MNEE and subsurface scattering render with volumes (see "Shadow linking", "Manifold next-event estimation (caustics)" and
"Subsurface scattering").

**BSDF nodes, sampling patterns, denoising features and light linking (2026-11-09, Linux).**
- The volume module's `NODE_CLOSURE_BSDF` is the pinned `svm_node_closure_bsdf_skip` (`svm_volume_source`, svm_layout.cpp):
  every SVM program of that module is a volume shader's, so the surface closure handler is not compiled into the volume
  entries. Intel envelope of the largest variant of each entry (maxEndIp, before and after): shade_volume 55,481 and
  40,702; shade_volume_heterogeneous 52,072 and 37,293; shade_volume_ray_marching 48,510 and 33,736;
  shader_eval_volume_density 12,687 and 12,049; shade_volume_phase 23,164 unchanged. The heterogeneous entry of
  `volumes/heterogeneous-point` compiles SIMD8 to 53,400 instructions and 1,091 spills (was 77,707 and 1,552). A BSDF node in a
  volume shader now renders as in Cycles (it was an error); scene `volumes/bsdf-in-volume`.
- Every sampling pattern: the volume integrators' random numbers (scatter distance, reservoir, phase, shading and step offsets,
  expansion order, light termination; the heterogeneous and ray-marched shadows) call `native_rng_pattern` with the pinned
  dimension count in `VOLUME_SAMPLING_PATTERN` regions (bit 220), whose fallback is the tabulated line as before. That bit is
  taken from the KernelData of each `shader_features()` call: `SF_SAMPLING_PATTERN` cannot serve, because scene
  preparation calls it on zero KernelData, which reads as Sobol-Burley (`SAMPLING_PATTERN_SOBOL_BURLEY` is 0), and the bit
  then stays set (it is or-ed in). `volume_gate` cases 75-78; scenes `volumes/sobol-burley-heterogeneous-point`,
  `blue-noise-first-scatter-point-equiangular`, `blue-noise-pure-ray-marching-heterogeneous-point`, `sobol-burley-tree-lamps`
  (Sobol-Burley in `tree-heterogeneous` is item 47's class and not committed).
- Ray marching computes `expf` and `logf` correctly rounded on every host (it was the driver's `exp` and `log` on SSE hosts):
  the seven ray-marching scenes are now bit-exact within strict (strict 0, `ray-marching-tree-catcher` 9), and
  `blue-noise-pure-ray-marching-heterogeneous-point` failed 3 practical with the driver's functions.
- Denoising features (`FILM_DENOISING`): `film_write_denoising_features_volume` with the albedo of each integrator (the
  homogeneous segment, the null-scattering accumulation and its reservoir candidates, the ray-marching accumulation).
  `volume_gate` cases 79-81 (the albedo and normal passes, checked non-zero); scenes `volumes/denoise-scatter-point`,
  `denoise-heterogeneous-point`, `denoise-ray-marching-heterogeneous-point` (Open Image Denoise on both films).
- Light linking (`LIGHT_LINKING`): the receiver of the segment's light sample is the first stack entry's object (the light
  tree's root and `light_link_object_match`), of the scatter position's sample the last entry's; a medium's emission is
  written only for a matching forward receiver; a volume scatter writes `mis_ray_object`. `volume_gate` cases 82-83 (light
  tree and flat distribution); scenes `volumes/linking-tree-lamps`, `linking-lamps`, `linking-emission` (the light-linked
  `tree-heterogeneous` is item 47's class and not committed).
- A Light Path node in a volume shader (bit 221 `VOLUME_LIGHT_PATH`, any volume shader with `SD_HAS_LIGHT_PATH_NODE`): the
  node's ray type outputs read the evaluation's visibility and flag as in a surface (they were error 2 in every volume
  evaluation; Backfacing, Ray Length and the ray depths come with bit 77, open item 173). In heterogeneous media the rays that are not camera rays
  estimate the extrema of every stack entry with the node from its own evaluations (`volume_object_get_extrema`,
  `volume_estimate_extrema`: four samples, one for a homogeneous entry, the maximum scaled by 1.5 with a floor of 0.5): the
  octree set-up and advance of `shade_volume_heterogeneous` (stages 15-18) and of the heterogeneous shadows (`vh_shadow_next`)
  are resumable, so each estimate evaluates its one entry through the existing evaluation site (no closures). `volume_gate`
  cases 84-86 (MIS, equiangular, and a homogeneous Light Path medium overlapping the heterogeneous one), 87 (biased ray marching
  through the Light Path medium: `volume_integrate_ray_marching` evaluates the whole stack at every step, `volume_shader_sample`,
  with no octree and so no estimate; `shade_volume_ray_marching` with the bit compiles to maxEndIp 38,614; with the estimate
  disabled by a diagnostic override case 84 fails with a `path.bounce` mismatch); scenes `volumes/light-path-heterogeneous-point`,
  `light-path-heterogeneous-equiangular`, `light-path-overlap`. A world medium did not stand in for the overlap: a heterogeneous
  object inside a world volume without a background light object faulted the CPU kernel (`volume_octree_setup<true>` in
  `volume_shadow_null_scattering`); resolved in the host since (item 138 of "Open device items"). Size: `shade_volume_heterogeneous` of
  `light-path-heterogeneous-point` 769,175 inlined bytes, envelope maxEndIp 38,276 (SIMD8 56,334 instructions, 1,204 spills);
  `shade_shadow_transparent` 741,004 bytes, maxEndIp 18,366. The estimate's step is the correctly rounded quotient and its
  positions uncontracted sums (with the driver's division two of the scenes failed practical).
- A heterogeneous medium lit only by the world (no medium emission) did not compile: `vh_write_emission` read the
  `VOLUME_EMISSION` layout outside its region; the function is now in that region (its callers already were). Scene
  `volumes/heterogeneous-world`.

**Motion blur (2026-11-10, Linux).** `KernelData.bvh.have_motion` is set by any moving or deforming object of the scene (camera
motion does not set it, so camera motion alone already rendered). With it the pinned stack initialization traverses
`bvh_intersect_volume_all_motion`: the instance push with the object's inverse motion transform at the ray's time
(`bvh_instance_motion_push`), motion triangles at that time, and `shader_setup_from_ray`'s boundary normal at that time; every
volume shader evaluation takes its stack entry's object motion transforms (`volume_shader_eval_entry`,
`shader_setup_object_transforms`; time 0.5 in the density prepass). These are `VOLUME_MOTION` regions (bit 223, taken from the
KernelData of each `shader_features()` call, on only for volumes in a scene with `have_motion`): `wavefront_volume_stack.wgsl`
(the motion traversal mirrors the transparent shadow traversal's: `native_triangle_vertices`, `motion_object`,
`motion_inverse`, the pinned instance push that pops objects without a volume), the volume module's three evaluation sites
and the shadow module's. Scenes without motion keep their modules byte for byte. `volume_boundary_gate` motion cases 24-32
(`CODEBRIX_VOLUME_BOUNDARY_MOTION=3`, driver phase `motion-state`): the stack initialization, the surface entry/exit and the
media integration at each path's time with static media beside a moving and a deforming surface box (24-26), moving media
boxes (27-29) and deforming media boxes (30-32); `volume_gate` cases 88-89: the moving heterogeneous box (its object-space
noise at each path's time) with MIS and with biased ray marching. Scenes (`author_volumes_motion.py`):
`volumes/motion-static-medium`, `motion-moving-heterogeneous`, `motion-moving-medium`, `motion-deforming-medium` (the camera
inside the medium except in the heterogeneous one). Refused by name: "WebGPU volume velocity motion blur not implemented"
(`SD_OBJECT_HAS_VOLUME_MOTION`: a volume velocity attribute, which the host API cannot create; `volume_shader_motion_blur`);
`volume_gate` rejections 1 and 2 (with and without curves) test it.

## Static curves (ribbons, thick curves, thick linear curves)

Scenes with curves (`data.bvh.have_curves`) render on the WebGPU device through the closest and the opaque shadow traversal,
with the closures the device has, curve attributes and the Hair Info node. Regions: `CURVES` (bits 186-188, one per shape in
the uploaded `KernelCurve` records) and `SVM_NODE_HAIR_INFO` (189). A scene without curves compiles the same text as before:
the tables are appended to the descriptor list only with curves (`CBC_CURVE_TABLES`, `scene_tables`), so its upload is
unchanged too.

**BVH2 nodes.** `scene/geometry_bvh.cpp` builds unaligned nodes when `have_curves` and `SceneParams::use_bvh_unaligned_nodes`,
whose pinned default is true. The host follows that default on every backend: the CPU reference and the Metal device without
hardware ray tracing build BVH2, and their stock kernels read both formats (`kernel/bvh/nodes.h bvh_node_intersect`); the
MetalRT and Embree layouts ignore the flag. An unaligned node is 7 `int4`: word 0 carries `visibility | PATH_RAY_VISIBILITY_NODE_UNALIGNED`
for each child and the child indices, then three rows of each child's space, which map its box to the unit cube.
Aligned nodes (4 `int4`) mix freely with them in `bvh_nodes`; the flag selects (`curve_node_hit`, in the curve regions).

**Arithmetic.** The pinned curve intersection is iterative, so every sum, difference and product of it passes the order word
(`cvb`, `wavefront_curve_math.wgsl`: XOR with header word 3, always 0, which no compiler sees through): nothing can fuse or
reassociate. Quotients and roots are correctly rounded (`rounded_divide`, `rounded_sqrt`), `float3 / float` follows the oracle
(`NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`), and `min`, `max` keep their NaN behaviour through `select`. There are no arrays: the
Adreno 730 miscompiles reassigned private arrays and dynamically indexed function-scope aggregates, so the four keys are
separate values and the subdivision stack is three vectors read through `select` chains. On Linux, in x64 arithmetic, every
curve hit's t, u and v and its ShaderData equal the CPU kernels bit for bit (`native/tools/curve_gate.py`). Differentials use the
same arithmetic for curve hits (`curve_differentials`), since a fused determinant moved a ribbon's du and dv far past the last
bit; in scenes with curves, so do the bump position offset and `svm_set_bump` (a bump height is a difference of noise values one
differential apart, which amplified a last-bit offset to 8 times the practical tolerance on ribbons).

**Pinned behaviour kept:** `box_max` is `max(min(c0,c1),max(c2,c3))`; a ray nearly parallel to a segment leaves the
pinned `u_outer0` and `u_outer1` uninitialized (`cylinder_intersect` returns true without setting them; WGSL holds zero).

**Refused by name:** nothing for curves (the curve sections below); point clouds and the hair closures: their own sections
below.

**Authoring.** `cbc_host_curves`, `cbc_host_curve_shape`, `cbc_host_curve_subdivisions` and the standard attributes `curve_intercept`,
`curve_length` and `curve_random` (`native/host/ABI.md`), the typed `HairNode` and `CyclesScene` methods, the `hair` scene entry.

## Curves B: motion

Object and deformation motion blur on every curve shape, the motion pass, and curve authoring for them. Region `CURVE_MOTION` (bit
194): uploaded curve records with `PRIMITIVE_MOTION`. A scene without it compiles the static text.

**Arithmetic.** `motion_curve_keys` (`curve_motion_key`, `wavefront_curve_math.wgsl`) uses the frames of `triangle_motion_time`, the same
step and centre-first order as `motion_curve_keys_for_step`, and each product and sum of `(1-t)*a+t*b` passes the order word. Hair Info's
thickness takes the same keys (`motion_curve_keys_linear`). With object motion, `curve_setup_from_ray` sets the shader data's motion
transforms first (`shader_setup_object_transforms`, region `MOTION_OBJECT`, off in every static scene).

**State gate** (`native/tools/curve_gate.py`, x64 arithmetic): deformation with 3 and 5 steps, radii per step, static curves beside
moving ones, object motion, both together, BVH2 unaligned nodes on and off; ray times 0, 1, 0.5, 0.25, 0.75 and at random. Curve hit
t, u, v and packed type and all curve ShaderData are bit-exact (ShaderData differences remain only on triangle hits, du[1] and dv[1]).

**BVH.** `bvh/unaligned.cpp` fits no unaligned box around deforming curves: a scene of deforming curves only has no unaligned nodes;
static curves in the same scene still do. Motion leaves bound the curve over all steps.

**`SceneParams::num_bvh_time_steps`.** FACT: its default is 0, which is what the WebGPU device supports, and no host path sets it. It only
splits BVH leaves by time (`prim_time`, `use_bvh_steps`): a build choice that trades memory for traversal speed. Refused by name, "WebGPU
curves with BVH time steps not implemented", for a caller that reaches `KernelData` without the host.

**Motion pass.** `curve_motion_data` (`primitive_motion_data_without_camera`): the linear centre position between the segment's keys, the
steps' `mix` of the segment's keys, the object inverse for a two-step attribute. Only `FILM_MOTION` modules with curves carry it.

**Authoring.** `cbc_host_curve_motion` (time-ordered keys, centre equal to the current keys, radii per step or null for the centre
radii), `HairNode.SetMotionKeys` and `ClearMotionKeys`, `CyclesHost.CurveMotion`, the `hair` entry's `motion` block in scenes and bundles.

## Curves B: transparent shadows

Transparent shadows through curves, as the pinned kernels do them: nothing recorded, the baked transparency multiplied in during the
traversal. Region `CURVE_SHADOW` (bit 195): curves and `integrator.transparent_shadows`. `trace_shadow_all`'s text without the bit is unchanged.

**Baking.** `DEVICE_KERNEL_SHADER_EVAL_CURVE_SHADOW_TRANSPARENCY` (`shader_eval_curve_shadow_transparency`, shadow module; `enqueue_curve_shadow_eval`,
`shadow.cpp`) runs for `Hair::update_shadow_transparency` before the BVH build. `shader_setup_from_curve`: the thick basis whatever the shape, the centre keys,
time 0.5. The kernel's feature mask leaves out the Light Path node's depths (zero; ray depth 1 for the shadow visibility) and the raytrace nodes.
`rgb_to_rgbe` runs exactly (`curve_rgbe`): half-away `roundf` for the overflow test, half-to-even for the channels (`_mm_round_ps` and `vrndnq_f32`). A word can read as
a NaN float: it is moved and read as bits. The curve tables are bound by `curve_records`, since `have_curves` is not yet reliable that early. The object flag table is
uploaded again first (open item 71).

**Traversal.** `bvh_shadow_all_anyhit_filter`: an opaque shader or the hit limit ends the ray; a curve hit multiplies `curve_shadow_transparency` (`intersection_find_attribute`,
`rgbe_to_rgb`, `(1-u)*f0+u*f1`) into the path's throughput and is not recorded; below 0.001 the ray is opaque. No attribute: opaque. In these modules the hit limit counts
`SD_HAS_ONLY_VOLUME` hits as the kernel does (not counted, as distinct from the recorded count).

**Entries.** With curves, transparent shadows intersect in their own entry, `intersect_shadow_all` (replay index 58): `intersect_shadow`
holding both traversals, each with a curve intersection, reached 1,099,682 inlined bytes against the 940,000 B size guard. Split, the
largest is 574,764 B (Intel: 30,133 instructions).

**State gate** (`codebrix_cycles_curve_shadow_gate`, in `native/tools/curve_gate.py`): baked words and shadow-all results bit-exact on every shape, with transparent triangles beside the curves, the limit, the
cutoff, the Light Path node and motion.

## Curves B: curves with the other features

Scenes that mix curves with caustics, subsurface scattering, volumes, the Ambient Occlusion, Bevel and Raycast nodes, true
displacement and shadow linking render as the pinned kernels do. Where a pinned traversal ignores curves, so does this device:

| Traversal (pinned) | Curves | Here |
| --- | --- | --- |
| `bvh/local.h` (subsurface walk, Bevel, AO and Raycast "only local") | unaligned nodes read, curve leaves passed over | `raytrace_traverse`, `ao_trace` (local) |
| `bvh/volume_all.h` (volume stack) | unaligned nodes read, curve leaves passed over | `volume_all_hits` |
| `scene_intersect_shadow` (AO node), `scene_intersect` (Raycast node) | curve hits, no per-primitive visibility | `ao_trace`, `raytrace_traverse` (global); Raycast hit data from `curve_setup_hit` |
| MNEE probe rays (`scene_intersect`) | curve hits; a curve caster rejects the path (`SHADER_EVAL_EMPTY`) | the MNEE copy of the closest traversal (it already had the curve regions) |
| shadow linking (`shadow_linking_pick_mesh_intersection`) | emissive curves are picked; no forward MIS on a curve; at Cycles v5.3.0 a picked curve or point whose emission is not constant is shaded at the picked hit (`shadow_isect[0]`), where before it had no hit to shade | `intersect_dedicated_light`, `shade_dedicated_light`, `dedicated_light_tree_pdf`; `prepare_light_nee` with `curve_setup_hit` or `point_setup_hit` |

The hit's shader is read from the curve record where a continuation reads it (`volume_after`; after a shadow catcher's background or
volume when the catcher is a hair object, region `CURVE_SHADOW_CATCHER`, bit 197). Regions: `CURVE_RAYTRACE` (bit 196, curves with the AO,
Bevel or Raycast node or subsurface scattering: unaligned nodes, curve leaves passed over, the AO node's curve hits), `CURVE_RAYCAST` (bit
198, curves with the Raycast node: its curve hits; kept apart so the subsurface walk, which only passes curves over, stays
inside the Intel envelope: with the curve intersection inlined `intersect_subsurface` reached 62,571 instructions), `CURVE_SETUP_HIT` (since the re-pin to
Cycles v5.3.0: the state-free `curve_setup_hit`, compiled with the Raycast node on curves or with shadow linking, whose light evaluation shades a picked curve) and `TRAVERSAL_HELPERS` (the
surface module's node tests and curve intersection, shared with MNEE: MNEE scenes keep their text). Displacement evaluates meshes only (hair has no true displacement), so it needed no change.

**Displacement.** A true displacement shader on curves renders (`scenes/curves-b/displacement-on-curves`). Method Both on a curve is refused by
name, "WebGPU curves with a Both displacement shader not implemented": `svm_node_enter_bump_eval` finds no undisplaced position (only meshes have
one), saves no differential, and `svm_node_set_bump` reads those stack entries uninitialized, so the pinned CPU result is undefined (open item
87 found the same for points; checked here with a Both shader on a tuft: the CPU renders, the WGSL stack check reports it). Since open item 87's
ruling the host refuses it first, on every backend, so a scene authored through the host never reaches this device refusal.

**Gates.** `native/tools/curve_mixed_gate.py` runs the AO, raytrace node, subsurface, volume boundary, MNEE and shadow linking state gates
with `CODEBRIX_CYCLES_GATE_CURVES=1`: tufts of every shape in their fixtures (`curve_gate_tuft.h`). Scenes: `scenes/curves-b/` (caustics,
subsurface, volumes, AO, Bevel, Raycast, displacement and shadow linking with curves).

## Point clouds

Scenes with points render on the WebGPU device through every traversal. Regions: `POINTS` (bit 206, any uploaded `points_shader` word),
`POINTS_MOTION` (207, an object of type `PRIMITIVE_MOTION_POINT`), `SVM_NODE_POINT_INFO` (208), `SVM_NODE_PARTICLE_INFO` (209), each reached
only by a scene that has them; `CURVES_OR_POINTS` covers what the kernel tests for a triangle or for "not a triangle" (`intersection_get_shader`
and the forward MIS and ray offset guards). A scene without them compiles the same text as before and uploads the same descriptors:
`CBC_POINT_TABLES` and `CBC_PARTICLE_TABLES` follow `CBC_CURVE_TABLES` in `scene_tables`, whose slots come along empty.

**What BVH2 builds.** One reference per point (`BVHBuild::add_reference_points`), `PRIMITIVE_POINT` or, with motion, `PRIMITIVE_MOTION_POINT`,
bounded by every motion step. `bvh2.cpp` packs a leaf as `lo, hi, visibility, prim_type[lo]`, in the 1-`int4` leaf format of triangles; leaves never
mix primitive types (`BVHBuild::create_leaf_node` splits by `PRIMITIVE_INDEX`), so a leaf's fourth word gives the type of all its points and the WGSL
reads no `prim_type` table. `prim_index` holds the global point index (`prim_offset` added) and `object.position_offset` is shifted by `-prim_offset`,
so `points[position_offset + prim]` is the point (`geometry_attributes.cpp`), and `desc.offset + prim` its attribute; both offsets can be negative.
`points_shader` is indexed by the global index. No per-point visibility test, as `traversal.h`. Only aligned BVH2 nodes unless curves are in the scene;
the unaligned curve nodes mix freely. `use_bvh_steps` (the `prim_time` table) is refused: `SceneParams::num_bvh_time_steps` is 0 on every host path.

**Traversals.** `traversal.h` and `shadow_all.h` treat points; `local.h`, `volume.h` and `volume_all.h` ignore them (`default: break`), so subsurface
scattering, Bevel and AO with only local skip point leaves, and volume stack entry skips them. A subsurface closure on a point walks, finds nothing in
its own object and ends the path. The Raycast node's scene traversal returns point hits. MNEE rejects a point caster (`mnee.h`), as a walk that ends.
True displacement evaluates mesh vertices only, so a point cloud keeps its positions under it.

**Arithmetic.** As the curves: every sum, difference and product in `wavefront_point.wgsl` and `wavefront_point_shader_data.wgsl` passes the order word,
quotients and roots are correctly rounded, `float3 / float` follows `NATIVE_FLOAT3_RECIPROCAL_NORMALIZE`. The SSE `dot` is `_mm_dp_ps(a, b, 0x7f)`, whose
`z + 0` decides the sign of a zero sum: a ray starting exactly at a point's centre gets `t = +0` on the oracle only with that sum; the scalar dot leaves it out. On
Linux, in x64 arithmetic, every point hit's t, u, v and its ShaderData equal the CPU kernels bit for bit, static and moving (`native/tools/point_gate.py`). At the
previous pinned revision a point's `dPdu` and `dPdv` were zero, so `du` and `dv` were signed zeros. At Cycles v5.3.0 a point has a tangent frame
(`make_orthonormals(sd->Ng, &sd->dPdu, &sd->dPdv)` in `point_intersect.h`, before the back-facing flip): `point_setup_hit` computes `dPdu = orthogonal(Ng)` and
`dPdv = cross(Ng, dPdu)`, so a Bump node works on points and `du` and `dv` are no longer zero. A hit exactly at a point's centre has a NaN normal; its frame is then the
oracle's NaN bit pattern in every component (`point_frame_nan`: 0xffc00000 on x86-64; the ARM64 pattern 0x7fc00000 is an inference, not run).

**Refused by name:** "WebGPU points with a Both displacement shader not implemented": `svm_node_enter_bump_eval` finds no `ATTR_STD_POSITION_UNDISPLACED` on a point,
saves no differential, and `svm_node_set_bump` then reads stack entries that nothing wrote (item 87; the host refuses it first, on every backend). "WebGPU BVH time steps not implemented". At the previous pinned
revision the Geometry node's Tangent output on a point reported error 16 (`primitive_tangent` was `normalize(0)` there, NaN on the oracle); at Cycles v5.3.0 it is
`normalize(dPdu)` of the frame above and renders (`svm_geometry_tangent`).

**Authoring.** `cbc_host_points`, `cbc_host_point_motion`, `cbc_host_particles` and the standard attribute `point_random` (`native/host/ABI.md`), the typed
`PointCloudNode`, `ParticleSystemNode` and `CyclesScene` methods, the `points` and `particles` scene entries.

## Principled Hair, Huang model

The Principled Hair BSDF's Huang model (`CLOSURE_BSDF_HAIR_HUANG_ID`, pinned `closure/bsdf_principled_hair_huang.h`) renders
on the WebGPU device on curves and on triangles (the pinned kernel accepts it there, with `dPdu` as the strand direction and
the frame aligned with the ray, whatever the aspect ratio), with all three colour parametrizations, elliptical cross-sections,
the near field (camera rays whose strand covers more than a pixel) and the far field, and in mixes with other closures.
Regions: `SVM_BSDF_HAIR_HUANG` (bit 204, also counted in `SF_BSDF_FAMILIES`, so the BSDF sample is its own entry as for the
other families); it carries its own copy of what the node's models share (the colour parametrizations, `bessel_I0` and
`longitudinal_scattering`).
A scene without the closure compiles the same text as before.

**Record.** `HuangHairBSDF` and `HuangHairExtra` share one closure record (`wavefront_hair_huang.wgsl` lists the fields); the
extra slot the CPU takes from the end of the closure array (`closure_alloc_extra`) is allocated the same way and holds the
closure's latest evaluation and sample. `extra->wi` is recomputed from the unchanged `sd.wi`, `extra->e2`
from the aspect ratio, and the interval the evaluation writes into `extra->h` is passed to the two integrals it feeds.

**Entries.** One evaluation is two Simpson integrals over the strand's width with up to 2,856 intervals at the closure's
roughness floor of 0.001, each interval sampling microfacets through two interfaces. Inlined into `connect_surface_light`
and `shade_surface` it compiled to 121,727 Intel backend instructions (and its sample into `shade_surface_sample` to 90,519),
twice the 60,000 envelope. The closure therefore has two entries of its own: `shade_surface_huang_eval` runs before
`connect_surface_light` for the sampled light's direction and again after `shade_surface_sample` for the other closures of
the MIS sum; `shade_surface_huang_sample` runs before `shade_surface_sample` for a picked Huang closure. They store their
results in the extra slot and the surface entries read them in the same places, so nothing else in those entries changes.
The evaluation before `connect_surface_light` is speculative: its results and the random number position it reached
(`sd->lcg_state`, kept in the stage record) are taken only where `connect_surface_light` reaches the closure. Inside the
entries, the two interfaces of the residual integral and the three of the sample share one body each (one microfacet
sampler, one arctangent pair, one absorption), and every helper runs its sums through one `rounded_add` body in a loop with
an opaque bound.

**Arithmetic.** Everything a branch or the random number position depends on is exact on every driver: directions,
visibility tests, the interval and the Simpson points. Products pass `rounded_add` before they are summed (no fused
multiply-add), quotients and roots are `rounded_divide` and `rounded_sqrt`, the arcs `trig_arc` and `trig_atan2_guarded`,
`fast_sincosf` is the pinned polynomial through the same adapters, `tanf`, `expf`, `logf` and the TRRT direction's `cosf`
are the double-float series rounded once, `lcg_step_float` is an integer conversion rounded to nearest even, and the energy
table walks its eight corners with scalars. Where the pinned code calls libm's `sinf` or `cosf` only for a value (the
absorption chords and `arc_length`), the device uses the `fast_sincosf` polynomial (within two units in the last place).
There are no arrays and no data-dependent loop bounds above the constant 2,856. On Linux, in x64 arithmetic, the closure's
setup, every evaluation and sample, its random number position, labels and the whole surface stage match the CPU kernels
(`native/tools/hair_huang_gate.py`).

**Pinned behaviour kept.** On total internal reflection `fresnel_dielectric` leaves the caller's `cos_theta_t` unset; every
use of it is behind `T > 0`, and the device holds 0. `make_float2(lcg_step_float(..), lcg_step_float(..))` takes its two
random numbers in the compiler's argument order: GCC, which builds the Linux CPU oracles (x64 and ARM64), evaluates the second
argument first, and the device follows it. A CPU kernel built by another compiler draws them the other way round (open item 82).

With caustics (feature bit 243 `MNEE_HUANG`): a path that MNEE sampled takes the direction of its MNEE slot (the receiver's
direction to the first manifold vertex, as `integrator_state_read_mnee` sets `ls.D`) in `shade_surface_huang_eval`, so the
closure's stored evaluation is the one `mnee_direct_light` reads (`mnee_gate` case 25: Huang hair curves as caustic receivers).
An elliptical
cross-section counts as transparent (`PrincipledHairBsdfNode::has_surface_transparent`): on curves with the shader's
transparent shadow on, the scene evaluates the curve shadow transparency and traces transparent shadows through curves
(open item 81).

**With the Chiang model in one module.** The two models' shared record names (`SZ_PrincipledHairBsdfData` and the common
`N_PrincipledHairBsdfData_*` fields) are emitted once: the Huang region leaves out, line by line, those that
`SVM_BSDF_HAIR_PRINCIPLED` already holds (`svm_layout.cpp`), so a module with the Huang model only keeps its text.

## Subsurface scattering

**Closures** (bit 168 `SUBSURFACE`, `wavefront_svm_closures.wgsl`): the Principled BSDF's subsurface lobe and the
Subsurface Scattering node with the random walk (`CLOSURE_BSSRDF_RANDOM_WALK_ID`), skin (`_SKIN_ID`) and legacy random
walk (`_LEGACY_ID`) methods, as `bssrdf_alloc` and `bssrdf_setup`: channels below `BSSRDF_MIN_RADIUS` become a diffuse
closure, the skin model's radius comes from the dipole albedo inversion (`bssrdf_dipole_compute_alpha_prime`, twelve
bisection steps with correctly rounded `expf`). The Bssrdf record reuses the closure record's fields: radius in
`multiscatter`, albedo in `T`, anisotropy in `a`, `ior`, alpha in `roughness`.

**Surface stages** (`wavefront_surface.wgsl`, `wavefront_subsurface.wgsl`): the closure pick includes BSSRDF closures
(`surface_shader_bsdf_bssrdf_pick`), and their sample weights count in every MIS sample-weight sum (the light stage and
the BSDF sample, as `_surface_shader_bsdf_eval_mis` with `CLOSURE_IS_BSDF_OR_BSSRDF`). A picked BSSRDF runs
`subsurface_bounce` in `shade_surface` (the weight of `surface_shader_bssrdf_sample_weight`, the refractive or, for the
skin model, half the time diffuse entry bounce) and queues `DEVICE_KERNEL_INTEGRATOR_INTERSECT_SUBSURFACE`. At the exit
point the shader is evaluated only for a bump-mapped BSSRDF normal (`SD_HAS_BSSRDF_BUMP`, `surface_shader_bssrdf_normal`),
one diffuse closure of weight 1 replaces the closures, and holdout, emission, termination and the data passes are skipped
(`subsurface_shader_data_setup`); the subsurface path flags are cleared before the exit point's direct light. [At Cycles
v5.3.0 the exit point's runtime flags lose only the closure flags (`runtime_flag &= ~SR_CLOSURE_FLAG`, where the previous
revision wrote 0), so `SR_BACKFACING` survives on the geometry record; `ss_exit` does the same.]

**The walk** (bit 169 `SUBSURFACE_ENTRY`, a module variant of the surface module; entry `intersect_subsurface`,
recorder entry 47, `native/cycles/subsurface.cpp`): `subsurface_random_walk` with the van de Hulst and the fitted albedo
mappings, the Dwivedi guided and the classic Henyey-Greenstein direction sampling with MIS over the channels, the
similarity relation after nine bounces and up to 256 bounces, each step a closest hit against the object's own BVH
(`raytrace_traverse` of the Bevel and Raycast nodes, local mode), then `subsurface_scatter` (the reversed ray, the hit
as the path's intersection, the sorted queue of the exit point's shader). `expf`, `logf` and `powf` are correctly
rounded double-float evaluations, `atanf` is the correctly rounded `trig_atan2`; products are rounded before their sums.

**The disk** (bit 216 `SUBSURFACE_DISK`, a scene feature set by a Burley closure of the Subsurface Scattering node or the
Principled BSDF; bit 217 `SUBSURFACE_DISK_ENTRY`, a module variant; entry `intersect_subsurface_disk`, recorder entry 61):
`subsurface_bounce` sets `PATH_RAY_SUBSURFACE_DISK` and keeps the geometric normal, with no entry bounce;
`enqueue_subsurface` dispatches the walk's entry, which passes disk paths over, then the disk entry, which passes walk
paths over (each path is one entry's; the queue and sort counters are atomic sums). The disk entry is `subsurface_disk`:
the axis and point of the disk (`bssrdf_sample`, `bssrdf_burley_root_find` with correctly rounded `expf`, `sinf` and
`cosf` of `trig_sincos_wide`), a probe ray through the object's own BVH (`raytrace_traverse` in its reservoir mode, the
Bevel node's: every hit recorded, duplicates by `t` dropped, at most `BSSRDF_MAX_HITS` kept by `lcg_step_uint` on the
path's `lcg_state_init(rng_pixel, rng_offset, sample, 0x68bc21eb)`), the hits sorted by `t`
(`sort_intersections_and_normals`), each hit's geometric normal turned as `subsurface_disk` turns it (backfacing,
negative scale applied, the inverse transform of an instanced object), the MIS weight over the three axes and the
Burley profile over its pdf, and one hit resampled in proportion to its weight; then `subsurface_scatter` as for the
walk. A Burley closure below a diffuse bounce becomes a diffuse closure (`bssrdf_setup`), as before.

**Gates:** `codebrix_cycles_subsurface_gate` (new) runs the pinned `integrator_intersect_subsurface` and the WebGPU
entry on 512 walks per case from points of a closed sphere (eight cases: the three random walk methods, anisotropies
from -0.3 to 0.6, radii from 0.004 to 7) and compares every path state field and the queue counters; six
Christensen-Burley cases add 512 disk paths each on the sphere, on the sphere with four concentric shells in the same
mesh (probes crossing more than four surfaces, so the reservoir chooses: the report counts them, `diskProbesOverMaxHits`,
from the pinned `scene_intersect_local`), on an instanced, rotated and non-uniformly scaled sphere and on a negatively
scaled one, the exit hit (object, prim, type, u, v, t) compared exactly;
`codebrix_cycles_principled_svm_gate` adds BSSRDF closure cases (the three methods at weights 1e-4, 0.5 and 1,
anisotropy outside the clamps, zero, negative and below-minimum radius channels, the skin model with a large IOR, a
linked base colour) and Christensen-Burley cases (weights 1e-4, 0.5 and 1, a zero radius channel, below a diffuse bounce).
**Oracle scenes** `native/oracle/scenes/subsurface/` (`author_subsurface.py`): Principled random
walk, skin, wax (forward anisotropy) and marble-like (half subsurface with a diffuse lobe, backward anisotropy, a zero
radius channel) spheres, and the Subsurface Scattering node with the random walk, legacy and skin methods;
(`author_subsurface_disk.py`) the Christensen-Burley method on the Principled BSDF (`principled-burley`, with a half
weight and a zero channel beside it), on the node beside a random walk node (`node-burley`), with the Sobol-Burley
pattern (`burley-sobol`), and with points in the scene and carrying a Burley closure (`burley-beside-points`).

**Thin wall** (bit 218 `SVM_BSDF_THIN_SUBSURFACE`, `wavefront_svm_microfacet.wgsl`, `wavefront_surface.wgsl`): a
thin-walled Principled BSDF with subsurface has no BSSRDF (`has_surface_bssrdf`); `bsdf_thin_subsurface_setup` makes
its subsurface lobe a diffuse reflection and a diffuse transmission, weighted by `saturate(0.5 (1 -+ anisotropy))`, before
the diffuse lobe: diffuse and translucent closures, or with a diffuse roughness Oren-Nayar and the rough translucent
closure (`CLOSURE_BSDF_ROUGH_TRANSLUCENT_ID`: one Oren-Nayar parameter set about the flipped normal, evaluated and sampled
on the mirrored incoming direction against the flipped geometric normal, a diffuse transmission). The census sets bit 218
for a constant or linked thin wall and the BSSRDF bits for a constant zero or linked thin wall. Gates:
`codebrix_cycles_principled_svm_gate` (the three former rejection cases and 36 more thin-wall cases: diffuse roughness 0
to 1 around the 1e-5 switch, anisotropy -1 to 1.5, with transmission, a coat, sheen and a linked base colour, the closure
capacity 1 to 3, a linked Thin Wall input with the random walk and the Christensen-Burley method); oracle scenes
`principled-thin-wall` and `principled-thin-wall-mixed` (`author_subsurface_thin.py`; transmission and a coat, and the
Christensen-Burley method selected on a thin wall).

**Combinations** (`native/cycles/subsurface.cpp` `validate_subsurface`; scenes `author_subsurface_combinations.py`, each
with a random walk and a Christensen-Burley sphere). Film passes: at the exit point `integrate_surface` writes no data
pass and no denoising feature, so `ss_exit` marks the stage record (`SS_SR_EXIT_POINT`, bit 31 of the record's runtime
flags, in modules with `FILM_PASSES_ANY`) and `shade_surface_passes` passes such records over; a bump-mapped exit point
evaluates the shader and its AOV outputs test `PATH_RAY_SINGLE_PASS_DONE` as `svm_node_aov_check` does. With AOV passes
as the only data passes, `connect_surface_light` runs the `PATH_RAY_SINGLE_PASS_DONE` bookkeeping of
`film_write_data_passes` (`aov_single_pass_done`, regions `SVM_NODE_AOV` without `FILM_DATA_PASSES` or `SHADOW_CATCHER`;
before this the device set no such flag there, so later AOV outputs of the path wrote again), skipped at the exit point.
Denoising (the denoising features and Open Image Denoise) renders as at any surface.

Light and shadow linking: the exit point selects and links lights as any surface does (its object is the receiver), and
`subsurface_bounce` schedules no dedicated light (`integrator_shade_surface` skips shadow linking for
`LABEL_SUBSURFACE_SCATTER`; `ss_bounce` queues the subsurface intersection only); the bounce after the exit point does.

Holdout objects: a camera path that hits a holdout object ends there or continues only through its transparent closures
(`surface_shader_apply_holdout` keeps no BSSRDF), and other paths have no holdout, so a render reaches no exit point on
a holdout; as `integrate_surface`, `connect_surface_light` applies no holdout at an exit point (bit 233
`SUBSURFACE_HOLDOUT`, a scene feature: subsurface with a holdout object; other modules keep their text). The shadow
catcher: the exit point leaves `PATH_RAY_SINGLE_PASS_DONE` as it is (the catcher's `sc_data_passes` is skipped there),
and the catcher split happens in the closest intersection only, as in the pinned kernels.

**Exit point gate:** `codebrix_cycles_subsurface_exit_gate` takes the exit points the pinned
`integrator_intersect_subsurface` queues (both methods) through one `integrator_shade_surface` step on both sides and
compares every path and shadow path field, the film and the queue counters: data, AOV, cryptomatte and denoising feature
passes on a bump-mapped BSSRDF, AOV passes alone, light linking, shadow linking, a holdout object, the shadow catcher
and a holdout closure mixed with a bump-mapped BSSRDF, each case on its own device (`--one-device` runs every case on
one device). `codebrix_cycles_subsurface_gate` adds both methods on a caustics receiver (exits queued for
`INTERSECT_MNEE`).

Motion blur: the walk and the disk probe traverse the object at the ray's time (`raytrace_traverse`: moving objects with
their motion transform, motion triangles at the time), and a disk hit normal of a moving object takes its motion
transform at the time (`object_fetch_transform_motion_test`). For compiler pressure the motion transform and its inverse
come from their own entry, `intersect_subsurface_motion` (recorder entry 64, dispatched before both entries when the
scene has object motion; with `motion_object` and `motion_inverse` inlined into its traversal `intersect_subsurface`
reached 984,020 B), which leaves them in the input's motion record (push word 13; word 31 is the samplers' opaque zero);
the two entries traverse with them as the shading object's transforms. `codebrix_cycles_subsurface_gate` adds both
methods on a moving object (five transforms) and on a deforming one (five steps) at ray times 0.35 to 0.65.

Volumes (bit 232 `SUBSURFACE_VOLUME`, a scene feature: `KERNEL_FEATURE_VOLUME` with subsurface; entry
`intersect_subsurface_volume_stack` of the volume stack module, recorder entry 63):
`integrator_volume_stack_update_for_subsurface`. The walk and disk entries leave each exit's entry point, exit point and
entry primitive in the input's traversal stack slot, and the new entry, dispatched after both when `use_volumes` is set,
traces the segment between them through the volume objects (`volume_all` with the segment's length and the entry
primitive as self, the hits by distance) and enters or leaves the path's volume stack at every boundary of another
object (`volume_stack_enter_exit`), for an exit object with `SD_OBJECT_INTERSECTS_VOLUME`.
`codebrix_cycles_subsurface_gate` adds both methods with a volume box across the sphere (every volume stack slot
compared).

MNEE caustics: with `use_caustics`, an exit point on a caustics receiver (`SD_OBJECT_CAUSTICS_RECEIVER`) goes to
`DEVICE_KERNEL_INTEGRATOR_INTERSECT_MNEE` unsorted (`integrator_path_next`) instead of the sorted surface queue, as
`subsurface_scatter` does; the MNEE entries then treat it as any receiver, for every light type the MNEE port renders.

**Not implemented (refused by name):** subsurface scattering with path guiding ("WebGPU subsurface scattering with path
guiding not implemented"), which is outside the target. Curves and points are not refused: the local traversals pass
curve and point leaves over (`bvh/local.h` has no curve or point case), so a walk or disk probe from a curve or point
finds no hit in its own object and ends the path, and exit and probe rays elsewhere ignore them, as in the pinned
kernels (scenes `curves-b/subsurface-beside`, `curves-b/subsurface-on-curves`, `points/beside-subsurface`,
`points/subsurface-on-points`, `subsurface/burley-beside-points`).

## Hair closures (Hair BSDF, Principled Hair Chiang)

The Hair BSDF node's reflection and transmission closures and the Principled Hair BSDF node's Chiang model, with its three
colour parametrizations, render on the WebGPU device, on curves and on triangles. Regions: `SVM_BSDF_HAIR` (bit 200),
`SVM_BSDF_HAIR_CHIANG` (201) and `SVM_BSDF_HAIR_PRINCIPLED` (what the Principled Hair node's models share in `svm/closure.h`:
the record, the colour parametrizations). Both bits are in `SF_BSDF_FAMILIES`, so the sample has its own entry
(`shade_surface_sample`). Code: `wavefront_svm_hair.wgsl`, `wavefront_hair.wgsl`. A scene with no hair closure compiles the same text.

**Records** (`surface_closure.h`, no widening): Hair: `T`, `alpha_x` = roughness1, `alpha_y` = roughness2, `a` = offset. Chiang:
`multiscatter` = sigma, `roughness` = v, `a` = s, `b` = alpha, `ior` = eta, `alpha_x` = m0_roughness, `alpha_y` = h.

**On triangles** the pinned kernel accepts both. The Hair BSDF takes `T` from `dPdv` and drops the offset; Chiang works from `dPdu`
and takes h from `Ng` as for a thick curve. The device does the same; `reflection-triangle`, `transmission-triangle` and
`chiang-*-triangle` hold it.

**Arithmetic.** The pinned arrays (`Ap`, `Ap_energy`, `angles`) are named fields, and its loops run through one body whose bound the
compiler cannot see (`rounded_steps`), so the Chiang model inlines one Bessel series, one `logf` and one `expf` per Mp, and the
colour parametrizations one `logf`. Sums pass the order word (`hair_add`, `chiang_add`: push word 31, always 0, as
`wavefront_curve_math.wgsl` does), so no product fuses into them; with `rounded_add` instead the light entries passed the size guard.
`expf`, `logf`, `atan2f` and `asinf` use the double-float adapters; `sinf` and `cosf` keep the reduced angle as a double-float pair
(`hair_sincos`): `trig_sincos_wide` rounds it first and is one ulp from glibc for about a tenth of the arguments in [-7.5, 7.5]. The state
gate counts each adapter against glibc 2.41 on 262,144 arguments (`libmCensus`): none is more than one ulp away. `tanf` is a double-float quotient rounded once: at a
grazing `theta_i` the density divides by a cosine near zero, so one ulp of the angle shows in the pdf. `sinhf` is a series below 1
and `0.5 (e - 1/e)` above; within two ulp of glibc's, it only scales Mp. With Chiang in the module the closure pick rounds
`pick - partial` once (`surf_sample`): Chiang reads the rescaled `rand.z` through a logarithm, and a contracted difference moved the
sampled direction by more than the tolerance; other scenes keep the old line.

**A zero colour channel** gives an infinite sigma, on the CPU too; the channel's transmittance is then zero (`chiang-black-lane`).
The state gates judge finite values only, so the fixture keeps its channels above zero.

**Not tested together:** a Transparent BSDF on a curve shader asks for the curve shadow transparency kernel, which this section does
not add, so hair closures with Transparent run on triangles only (`reflection-transparent-triangle`).

**Gates.** `native/tools/hair_gate.py`: `hair_state` (bsdf_eval of every closure in 24 directions per path, half of them on the
sampled lobes, and the pick, bsdf_sample and MIS for 24 random triples per path, on triangles and all three curve shapes, integers
exact), `hair_svm` (closure records, typed sweeps), `hair_bounce` (the surface kernel's path state, film, queue counters),
`hair_render` (stage-locked image), `hair_curve_render` (the curve image gate with these materials, with replays).

## Device checkpoint 1: baseline passes from c3783adfa, committed as 624ee1f0d (2026-11-07/08, incomplete)

The first full baseline pass of each reference device, on commit `c3783adfa91e0f8310f3cc766e0a55f492e21ee0` with one fix
applied during the pass (fix 001, `native/shaders/wavefront_hair_huang.wgsl`, open item 82), then fixes 007 and 009 (gate code,
see the status below); the result was committed as `624ee1f0d` on top of `1c666d599`. Every job's fingerprint (the WGSL
compiled, the scene data uploaded and the command sequence, computed on the device) is recorded in the same run as its verdict,
with the pipeline cache on. After fix 001 the fingerprints were collected again on all three devices: jobs whose fingerprint
changed, the failed jobs and the always-run set ran again on the fixed tree, and every other job keeps its verdict (it rendered
the same three inputs). Judging: practical `abs(a-e) <= 5e-5 + 2e-4*abs(e)` must pass, strict `1e-7 + 1e-7*abs(e)` is reported,
integers exact, NaN or Inf fail; verdicts come from each job's status file and the judge, never from an exit code. Linux and the
HP are judged against the Linux x64 CPU films of this commit; the tablet against ARM64 CPU films of this commit rendered on the
Linux machine under emulation (accepted for development, never committed as evidence; 51 of 51 trust scenes, 246 of 246 films,
bitwise equal to `linux-arm64-cpu-oracle-20261105`), with the x64 comparison reported beside it. Job names below are the
validation queue's. The Galaxy S20 FE: not run, device not attached. Evidence: `native/evidence/linux-x64-reference-20261107/`,
`native/evidence/linux-x64-ledger-20261107/`. Status (2026-11-08): **incomplete.** Session 3 was ended early by the
maintainer; the tablet and HP passes stopped before their last gates (below), so no device baseline was frozen. Fixes 007
(`native/cycles/svm_surface_gate.cpp`) and 009 (`native/cycles/environment_gate.cpp`), both gate code for the Android arm64 dump
pass, were applied during the pass; the tree is now `1c666d599` (Intel-on-Metal workarounds in `native/cycles/pipelines.cpp`, which
do not run on these devices) plus fixes 001, 007 and 009.

### linux-x64 (Intel UHD Graphics, ADL-S GT1; Mesa 25.0.7-2+deb13u1)

Identity: kernel `6.12.115+deb13.1-amd64`; Vulkan driver `Intel open-source Mesa driver`, Mesa 25.0.7-2+deb13u1; runtime
CodeBrix.WebGpu.Native.MitLicenseForever 1.0.300.210, `linux-x64` `libcodebrix_wgpu.so` SHA-256
`5a61096ef092ae3fb6638189f1ea9fe7a99350f21376f5ea1ce9b22afce35b2b`; host library SHA-256
`3bb001585009ab3984c2482f7adf8e95ee2d4fd452df2c999cc95da17f1e6e3f`; judge SHA-256
`7e24f209d80fe75f707063752c8deb22ef734fdd09c265b454aa297dcecd019d`; arithmetic `x64-sse4.2`. Queue end: 547 of 547 jobs perfect;
fingerprints of 583 jobs, 1 without (`atomic_film_gate`, which uses no WebGPU device; it is always run).

- Oracle corpus: **504 of 504 scene jobs perfect** (502 committed scene documents and the 2 bench bundle scenes) against the Linux
  x64 CPU films of this commit; 0 practical failures, 296,113 strict differences, largest difference 9.17e-05 (largest tolerance
  ratio 0.588, `assets/bench_01`); 401 scenes ran before fix 001 and kept their verdict by an identical fingerprint, 103 ran on the
  fixed tree. `passes/cryptomatte` perfect (open item 44 did not recur); no heterogeneous volume scene failed (open item 52: no
  rerun was needed).
- Gate jobs: **43 of 43 perfect** (table below), with the Linux halves of the attribute, image, file-image, normal, float, trig,
  native trig, packed state and microfacet gate drivers (9 of 9 pass, run with no device attached, before fix 001, which changes
  none of their sources), and the ambient-occlusion state and render gates and the environment gate run on the same build after the
  queue (their binaries have no driver in the queue).
- `dotnet build` and `dotnet test`, Release and Debug: 0 warnings, 274 of 274 tests each.
- Compile envelope (Intel, 60,000 backend instructions): every one of 5,747 distinct entries of the corpus dump is inside it
  (largest 57,339, `intersect_subsurface`), and the three Principled, glass and node superset groups too (largest 55,850). Size
  guard (940,000 B): 57 rows at or above it, 2 at or above 1,110,000 B; the densest entry at or above 100,000 B is
  `intersect_subsurface` at 14.48 instructions per 1,000 B (830,419 B, 57,339 instructions), so the ratio rule holds and the guard
  stands.
- Queue-tool faults, no product change: a gate that writes no status file was judged failed (rejudged by its summary), the
  queue's pipeline cache directory reached `dotnet test` (requeued without it), and the size guard's films-bit-identical check on
  the object-motion render was rejudged by the run-to-run rule for WGSL films on Linux (within practical; 0 practical, 0 strict).

| Job | Batch | Wall s | Result | Judged by |
| --- | --- | --- | --- | --- |
| `nodes_gate` | g01 | 1,845 | perfect | `status.json` |
| `curve_mixed_gate` | g02 | 1,158 | perfect (rejudged by its summary: it writes no `status.json`) | summary line + every `results.json` sub-verdict (no `status.json`) |
| `principled_gate` | g02 | 760 | perfect | `status.json` |
| `mnee_gate` | g02 | 488 | perfect | `status.json` |
| `hair_gate` | g03 | 496 | perfect | summary line + every `results.json` sub-verdict (no `status.json`) |
| `bsdf_gate` | g03 | 470 | perfect | `status.json` |
| `curve_gate` | g03 | 361 | perfect | summary line + every `results.json` sub-verdict (no `status.json`) |
| `volume_gate` | g03 | 390 | perfect (DEVICE.md 52 rerun-once armed; not needed) | `status.json` |
| `glass_gate` | g03 | 307 | perfect | `status.json` |
| `point_gate` | g03 | 329 | perfect | summary line + every `results.json` sub-verdict (no `status.json`) |
| `hair_huang_gate` | g04 | 164 | perfect | summary line + every `results.json` sub-verdict (no `status.json`) |
| `transparent_shadow_gate` | g04 | 185 | perfect | `status.json` |
| `scene_edit_gate` | g04 | 103 | perfect | `status.json` |
| `shadow_gate` | g04 | 49 | perfect | `status.json` |
| `tier_gate` | g04 | 13 | perfect | `status.json` |
| `bake_gate` | g04 | 1 | perfect | `status.json` |
| `light_tree_gate` | g04 | 343 | perfect | `status.json` |
| `shadow_catcher_gate` | g04 | 522 | perfect | `status.json` |
| `shadow_linking_gate` | g04 | 612 | perfect | `status.json` |
| `broad_lighting_gate` | g05 | 128 | perfect | `status.json` |
| `lighting_gate` | g05 | 192 | perfect | `status.json` |
| `lighting_mis_gate` | g05 | 161 | perfect | `status.json` |
| `feature_combination_gate` | g05 | 48 | perfect | `status.json` |
| `shadow_terminator_gate` | g06 | 151 | perfect | `status.json` |
| `triangle_lighting_gate` | g06 | 59 | perfect | `status.json` |
| `object_motion_gate` | g06 | 220 | perfect | `status.json` |
| `deforming_motion_gate` | g06 | 276 | perfect | `status.json` |
| `camera_motion_gate` | g07 | 221 | perfect | `status.json` |
| `volume_boundary_gate` | g07 | 332 | perfect (DEVICE.md 52 rerun-once armed; not needed) | `status.json` |
| `host_gate` | g07 | 176 | perfect | `status.json` |
| `pipeline_cache_gate` | g07 | 515 | perfect | `status.json` |
| `closest_queue_gate` | g07 | 26 | perfect | exit code + the gate report in its log (`run` action, no output folder) |
| `svm_surface_gate` | g07 | 84 | perfect | exit code + the gate report in its log (`run` action, no output folder) |
| `shader_data_gate` | g07 | 49 | perfect | exit code + the gate report in its log (`run` action, no output folder) |
| `camera_queue_gate` | g07 | 21 | perfect | exit code + the gate report in its log (`run` action, no output folder) |
| `background_queue_gate` | g07 | 29 | perfect | exit code + the gate report in its log (`run` action, no output folder) |
| `svm_world_gate` | g07 | 45 | perfect | exit code + the gate report in its log (`run` action, no output folder) |
| `device_gate` | g07 | 19 | perfect | exit code + the gate report in its log (`run` action, no output folder) |
| `render_gate_linux` | g07 | 32 | perfect | `status.json` |
| `oracle_replays_linux` | g08 | 183 | perfect | `status.json` |
| `dotnet_release` | g08 | 506 | perfect (requeued after the queue passed its pipeline cache into `dotnet test`) | `status.json` |
| `dotnet_debug` | g08 | 19 | perfect (requeued after the queue passed its pipeline cache into `dotnet test`) | `status.json` |
| `size_envelope` | m01 | 6,270 | perfect (rejudged: the size guard on `object_motion_render` was false only on "films bit-identical"; 23 of 24 films bit-identical, one value 5.96e-8 apart, 0 practical, 0 strict; WGSL films on Linux are judged within practical) | `status.json` |

### tablet (Samsung Galaxy Tab S8, SM-X700, Adreno 730)

Incomplete. Oracle corpus: 504 of 504 scene jobs perfect against the emulated ARM64 CPU films. Gate, replay, host and app jobs
(40): 18 perfect (prep-libm, prep-reference-export, prep-host-gate-references, prep-replay-captures, host-gate, gate-mnee,
gate-ao, gate-motion, gate-triangle, gate-emitter, gate-regression, gate-lighting, gate-transparent, gate-terminator,
gate-spec-refusal, gate-superset-refusal; gate-lighttree and gate-shadowcatcher before fix 002 only). Failed: `oracle-replays`
(the three scenes of item 98), `gate-materials` (`principled_svm` only, item 99; `nodes_svm` passes with fix 007). Interrupted:
`gate-environment` (the battery ran out at 07:10 on 2026-11-08; its `environment` render passed with fix 009 and replays 0-4
passed before the device was lost). Not run: gate-probes, gate-arm, gate-ggx, gate-volume, gate-bsdf, gate-raytrace,
gate-shadowlinking, gate-curves, gate-points, gate-hair, gate-hairhuang, gate-subsurface, gate-libm-check-product and the app
batch (prep-apk, prep-managed-export, app-cpu, app-webgpu, app-bundle-bench_01, app-bundle-bench_01-hdri). No soundness
sample was run.

### hp (HP 87FE, Android x64, Intel Xe)

Incomplete. Oracle corpus: 504 of 504 scene jobs perfect against the Linux x64 CPU films. Gate, replay, host and app jobs (39):
15 perfect (prep-libm, prep-reference-export, prep-host-gate-references, prep-replay-captures, host-gate, oracle-replays,
gate-mnee, gate-ao, gate-motion, gate-materials, gate-triangle, gate-emitter, gate-regression, gate-lighting,
gate-transparent), none failed. Stopped by the maintainer during `gate-terminator`. Not run: gate-terminator,
gate-spec-refusal, gate-superset-refusal, gate-environment, gate-lighttree, gate-shadowcatcher, gate-probes, gate-arm, gate-ggx,
gate-volume, gate-bsdf, gate-raytrace, gate-shadowlinking, gate-curves, gate-points, gate-hair, gate-hairhuang, gate-subsurface
and the app batch. No soundness sample was run.

## Background light portals, several background lights and the Ray Portal BSDF

- **Portals (`BACKGROUND_PORTAL`, feature bit 226).** An area light with `is_portal` is counted in `integrator.num_portals`
  and stored after the lamps of the light table (`portal_offset` = `num_lights`). `AreaLight::copy_to_kernel` returns before
  the shader, type and strength fields of a portal, so those bytes are whatever the allocation held: the device reads only a
  portal's position, area axes and lengths, the sign and size of its inverse area and its direction, and every host loop over
  the lamps stops at `num_lights` (`WebGPUDevice::lamp_records`). The background light's sample and pdf take the portal
  strategy from the shading point (light stage) or the ray origin (background hit): `background_portal_sample`,
  `background_portal_pdf`, `background_num_possible_portals` and the three-strategy `background_light_sample` and
  `background_light_pdf` of `light/background.h` (`wavefront_background_light.wgsl`): a rectangle by spherical rectangle
  sampling (`area_rectangle`), an ellipse uniformly over its area with the pinned area-to-solid-angle pdf at the portal's
  centre, the quad test of `ray_quad_intersect`, every sum, product before a sum, quotient and square root correctly rounded
  in the pinned order. A scene without portals compiles the same modules as before: the region and its call sites switch
  only with the bit, and the importance map's tables are unchanged. In a scene with portals the light stage's background
  sample runs in its own entry, `shade_surface_light_background` (as with sun guiding): with the portal strategy inline,
  `shade_surface_light` measured 70,635 to 78,250 Intel instructions; a render capture of such a scene records that module
  variant as `surface.wgsl` (`render_capture.h`; before, a capture of a sun-guiding scene recorded the module without
  `shade_surface_light_background`). Cycles enables the background light in a scene with a portal for any world. A portal of zero or underflowing extent is refused as a degenerate area light (item 105). With
  volume direct light the background light's sample runs in its own entry too, `shade_volume_light_background`, dispatched
  before `shade_volume_light`, whose module variant leaves a background lamp pending (item 106; record words 128 to 183).
- **Several background lights.** More than one `backgroundlight` object is enabled when each passes
  `LightManager::test_enabled_lights` (a portal in the scene, or `use_mis` with a direction-dependent world). Each is a lamp
  of its own: one more entry of the light distribution (`distribution_pdf_lights` shared) or one more distant emitter of the
  light tree, sampled as the world with its own strength; the importance map comes from the last enabled one's resolution,
  and a background hit's forward MIS takes one lamp's selection pdf, or the tree pdf of `background.object_index` (the last
  background light object), as the pinned kernel does. The device already treated every `LIGHT_BACKGROUND` lamp by its own
  record, so the host refusal was the only change (environment gate case 16, `world/two-background-lights*`).
- **The Ray Portal BSDF (`RAY_PORTAL`, feature bit 227).** The closure (`bsdf_ray_portal_setup`: the weight added to the
  transparency, the position (default the shading point) and the direction (-wi for a zero direction, then `safe_normalize`),
  kept in the closure record's `multiscatter` and `T`), its pick among the BSDF and BSSRDF closures and the portal bounce of
  `integrate_surface_ray_portal` in `shade_surface` (the ray from the portal's position, or offset from the hit when the position
  is the hit point; the object cleared when it moves; throughput times weight over the pick probability), `path_state_next`'s
  portal bounce (counted as a transparent bounce, MIS skipped, `portal_bounce` incremented), no evaluation in light sampling or
  MIS (zero pdf, its sample weight in the sums), the shadow rays a portal blocks (`integrate_transparent_surface_shadow`), the
  portal bounce of the path state (cleared at the camera) and of the shadow paths of surface and dedicated light, and the Light
  Path node's portal depth. The camera's refusal of `KERNEL_FEATURE_NODE_PORTAL` is gone (path guiding stays refused there). A
  shadow evaluation has no closure slots (`max_closures` 0), so there the closure adds its weight to the transparency and sets
  neither `SR_TRANSPARENT` nor `SR_RAY_PORTAL`, and `surface_shader_transparency` returns zero: the shadow stage counts the
  transparency only with `SR_TRANSPARENT` in `RAY_PORTAL` modules. A portal in a scene with volumes needs nothing of the volume
  modules (`world/ray-portal-volume`). INFERENCE: the pinned volume shadow paths do not copy the
  portal bounce, so a Light Path node's portal depth in a shadow evaluation reads what the slot held; the device reads the
  path's own count.
- **The lamp types are guarded, not refused.** A lamp record's type is its Light node's `light_type` socket, which the host
  accepts only as point, sun, background, area or spot; mesh emitters are triangle emitters and portals are not lamps, so
  no scene the host can build reaches another type. The two checks (the lamps and the light tree's lamp emitters) read
  "Invalid native light type". The degenerate area light stays refused (item 105).

## Re-pin to Cycles v5.3.0 (2026-11-12/13)

The pinned Cycles source (`third_party/cycles`) was replaced by the released Cycles v5.3.0, revision
`b3f6262640f1a2f2d10b55b6ffccbf310ce0f981` (191 upstream commits after the previous pinned revision,
`a456b761034dda42c32eef9f4aae0fa5a5c9f604`). The CPU device is the oracle, so its films changed with the pin: of the 706
corpus scenes rendered on the CPU at both revisions, 601 differ beyond the practical criterion, 11 differ within it and 94
are bit-identical. Every film, state record, fingerprint, replay capture and size table recorded before this section
(`native/evidence/` included) belongs to the previous revision. This section says what the release changed in the kernels
the device mirrors and what the device does now. Its paragraphs were written before a full gate and corpus pass on the new
pin: each statement of proof in them names the single scenes or gate cases it rests on (Linux x64, Intel UHD, against the
v5.3.0 CPU kernels). The first full pass on this pin (the whole corpus, every gate, the replays, the host gate and the
managed tests; Linux x64 only) is recorded at the end of this section, "First full pass on Cycles v5.3.0".

**Layouts and constants.**

- Integrator state. The release stores some state fields compressed on GPU devices (`util/types_gpu_compressed.h`:
  `FloatCompressedOnGPU` as a half float, `SpectrumCompressedOnGPU` as three half floats) and sizes every GPU device's
  state arrays from the stored type. The WebGPU device keeps full precision (the maintainer's ruling: half precision in
  `ray.time` and `ray.dD` cannot meet the practical criterion against the CPU oracle): the overlay adds, under
  `WITH_WEBGPU`, storage types of `float` and `PackedSpectrum` for the two wrappers, so those fields keep the 4 and 12
  byte elements they had. The host code takes every element size from the stored type
  (`sizeof(gpu_state_storage<type>::gpu_type)`), never from `sizeof(type)` (a compressed spectrum is 16 bytes on the host).
  The fields: `path.continuation_probability`, `pass_diffuse_weight`, `pass_glossy_weight`,
  `denoising_feature_throughput`; `ray.dD`, `ray.time`; `subsurface.albedo`, `anisotropy`; the five guiding
  probabilities; `shadow_path.pass_diffuse_weight`, `pass_glossy_weight`, `unlit_throughput`; `shadow_ray.time`, `dD`.
  No field was added or removed; `ray`, `shadow_ray` and `subsurface` were reordered, which needs no shader change (each
  field is its own array, addressed through its `offsetof` slot). Cycles' Metal device keeps the half-precision state,
  so Metal and WebGPU films can differ slightly from this alone (INFERENCE, not measured).
- `shadow_link.dedicated_light_weight` is a 16-bit count of hits (it was a float): written with `state_u16`, read with
  `state_half`, 2 bytes per path. The MNEE light sample's `eval_fac` lives in `shadow_isect[2].t` (it was in
  `shadow_ray.time`); `shadow_isect[0]` carries shadow linking's picked intersection (below).
- `KernelObject`: the mesh and volume fields (`num_prims`, `volume_density`, `volume_velocity_scale`, `normal_offset`) are a
  union with the Gaussian-splat fields and are written for mesh and volume objects only. Every WGSL read of the triangle
  count or the normal offset is inside triangle code, and the density is read only through `object_volume_density`, which
  returns 1 unless the object's primitive type has `PRIMITIVE_TRIANGLE` (the pinned guard).
- `KernelData.kernel_features` is 64 bits. The shaders read its low word, which holds every flag they test; the one
  feature above bit 31 (Gaussian splats, bit 32) is tested in C++.
- Visibility. `PATH_RAY_VISIBILITY_ALL` is 0x7F and the new `PATH_RAY_VISIBILITY_OBJECT_ALL` is 0xFF (it adds the
  Raycast-node bit). The local traversals (the AO node with only_local, Bevel, a Raycast node with only_local, both
  subsurface walks) use `OBJECT_ALL`, as `bvh/local.h` does; the volume stack uses `ALL`, so an object visible to Raycast
  rays alone no longer enters the volume stack.
- Shader runtime flags and primitive types were renumbered (`SR_CACHE_MISS` is bit 1, `PRIMITIVE_MOTION` bit 7,
  `PRIMITIVE_NUM_BITS` 8). Every use in the shaders is a named constant taken from the header, so they follow; numbers in
  records made before the re-pin are stale.
- SVM. The Vertex Color opcodes are gone: the node compiles to an Attribute node with Missing 0 and Missing Alpha 0, and
  the device's Vertex Color handler was removed (feature bit 6 stays unused, so no later bit moves). The Attribute and the
  three image records carry Missing and Missing Alpha: an attribute that is not found gives Missing (Missing Alpha on the
  Alpha output) where it gave zero, with zero derivatives; an image that is absent, or a UDIM tile out of range, gives
  them where it gave the fixed (1,0,1,1); both inputs can be linked. In a volume shader a missing attribute gives Missing
  before the Generated special case is considered, as the pinned volume function does. The Glass and Principled records
  grew (anisotropy, rotation and tangent; the two dispersion inputs). Every record field is read through its `offsetof`
  constant.
- Energy tables. `ggx_glass_E`, `ggx_glass_inv_E` and the two generalized-Schlick tables are 32 x 32 x 32 (they were
  16 x 16 x 16), their averages 32 x 32; the resolutions come from `kernel/constants.h`. On the cosine axis of `ggx_E`, the
  glass tables and the generalized-Schlick tables the index is `safe_sqrtf(mu)`; the sheen table, `ggx_Eavg` and the
  glass averages are indexed as before (`microfacet_mu_index`; the Huang hair energy scale the same).
- A sixth default shader, `default_gsplat` (an Attribute node into an Emission), is in every scene and is referenced.
  The attribute feature (`SVM_NODE_ATTR`) is therefore taken from the shaders the scene's own geometry, lights and world
  reference, as the Principled features already were, so scenes without attributes compile the modules they compiled
  before (confirmed by the maintainer). A shader evaluated outside those would report an unsupported opcode, never
  render differently.
- Scheduling. The release gives `DeviceQueue::num_concurrent_states` a base implementation that grows and shrinks the
  state count; the device keeps its own fixed count (the SVM value stack has 4,096 slots) and implements the two new
  pure virtuals (`concurrent_states_params`: baseline, minimum and maximum all 4,096; `get_memory_info` reports no
  memory, because the count does not follow free device memory). `num_concurrent_busy_states` no longer exists. The pinned scheduler now keeps at least a quarter of the
  maximum number of paths active (1,024; it was half, 2,048), limits new paths by the free shadow slots and forces a
  shadow compaction: the command stream of a render changes, so fingerprints and replay captures made before the
  re-pin do not apply; films should not change (INFERENCE; the render gates decide).
- Host-side data that moves films on every device: the XYZ to Rec.709 matrix (about 1e-4 relative in the film's colour
  constants), the built-in sRGB texture conversion for scene-linear spaces other than Rec.709, grey-and-alpha images
  with straight alpha (premultiplied on load now), and the triangle centroid in the light tree build (a different tree
  shape in some mesh-light scenes: different noise, the same expectation). The device reads all of these from the
  uploaded data.

**Closures (surface shaders).** Each mirrors the release's arithmetic operation for operation.

- Oren-Nayar: the multiple-scattering term uses the albedo once (`Ems = (1/pi) * albedo * (Eavg / (1 - Eavg)) / (1 -
  albedo * (1 - Eavg))`; the previous revision squared it). Every rough Diffuse closure changes.
- Principled layering: one rule for every layer, `clamp(weight - layer_albedo, 0, weight)`, with
  `layer_albedo = weight * reduce_max(albedo estimate)` for the specular lobe, the maximum component of the sheen weight
  for sheen, and for the coat `(1 - tint_at_angle * (1 - albedo)) * coat_weight`, the tint raised to
  `ior / sqrt(ior^2 - (1 - cosNI^2))`. The separate coat-tint step of the previous revision is gone.
- Emission under layers: a sheen or coat lobe is the stack-local closure only when no closure slot is left and the shader
  has emission (the previous test was the path flag), decided per lobe at allocation; local lobes set no runtime flags.
- Thin-wall transmission roughness: `saturate(alpha * 3.4 * (eta - 1) * sqr(eta - 0.5) / eta^3)`, without the square root.
- Anisotropic transmission: the glass and refraction setups keep `alpha_y`, the evaluation is anisotropic whenever the
  two alphas differ (transmission included), and the anisotropic sample builds its outgoing direction in the tangent
  frame from the sampled direction (`local_O = (dot(X, wo), dot(Y, wo), cos_NO)`), which also changes existing
  anisotropic reflection lobes. The Glass BSDF's Anisotropy, Rotation and Tangent and the Principled BSDF's Anisotropic
  input on its transmission lobe are ported, not refused, and so is the anisotropic branch of the caustics walk for an
  anisotropic caster.
- The reflectance/transmittance pair of the Fresnel functions is a refactor: no arithmetic changed.
- Proof (single runs): `starter/diffuse-triangle`, `bsdf/metallic`, `beckmann`, `glossy-filter`,
  `combinations/tree-principled`, `principled-receiver-transparent-lighting-5`, `subsurface/principled-thin-wall`,
  `points/anisotropic-tangent`, `curves/anisotropic-tangent-thick`, `hair/huang-absorption`, `chiang-absorption-linear`,
  `passes/aovs`, `linux-gates/textured-plane`, `mnee/area-caustic` and the new scenes `bsdf/glass-anisotropic`,
  `bsdf/principled-anisotropic-transmission` and `bsdf/principled-layers`: perfect. Gate programs `principled_svm` (295
  cases), `svm_surface` (26), `glass_svm` (119), `microfacet_bounce` (22), `principled_bounce` (29): passed. Largest
  entry seen: `prepare_surface` 869,084 bytes.

**Surface integrator, shadow linking, points.**

- Differential widening: the widened `dD` of a bounce, of a next-event shadow ray and of a volume scatter is
  `max(previous, differential_widen_scale * roughness term)`. The scale is `min(1, filter_glossy)`, and Filter Glossy 0
  means "off", so the scale is 0 there and the widening the previous revision always applied is off. The integrator's
  Filter Glossy default is 1.0 at this release (it was 0), which the host follows: a scene that does not set it renders
  with glossy filtering and the `SURFACE_FILTER_GLOSSY` variant. Proof: scratch scenes at Filter Glossy 0, 0.5 and 2 with
  a gentle Bump seen after a diffuse bounce, perfect (their CPU films differ from each other in over 2,200 components);
  `volume_gate` cases at scale 0, 0.37 and 1. The shadow ray's `dD` reaches no film value here; it is state the
  lighting gates compare. Item 184 is the strong-Bump remainder.
- `SR_BSDF` is cleared when the closure filter (the integrator's use_diffuse, use_glossy and the like) leaves no BSDF
  (`surf_prepare`), and only when a closure filter is set, as the pinned `surface_shader_prepare_closures` does it inside
  its `filter_closures` block. Without a filter the flag stays even over an empty closure list: a Metallic BSDF whose
  Fresnel record does not fit (`max_closures` 1) leaves `SR_BSDF` set with no closure, and the pinned pick samples the
  removed closure. The first port cleared the flag for every camera path and failed the BSDF bounce gate's
  closure-capacity case (case 13, 443 paths); with the filter test the gate passes (30 cases, 29,580 paths). No oracle
  scene sets a closure filter. The subsurface exit and the holdout keep the non-closure runtime flags (`SR_BACKFACING`).
- The Bump node's non-curve branch (`svm_set_bump`) follows the pinned operation order (`svm_node_set_bump`; the SSE
  cross and dot of `util/math_float3.h`) with every product fenced before its sum by ordering barriers, as its curve
  branch already did; before, the driver could contract those sums. With Filter Glossy 0 the differential is no longer
  widened after a bounce, so a last-bit residue in a bumped normal became visible: `surface-nodes/tangent-node-bump`
  had 6 practical failures at two pixels (one unit in the last place in the bump normal moved the next hit onto or off
  a degenerate Tangent frame, where the CPU's closure normal is NaN) and is perfect now, as are
  `surface-nodes/geometry-tangent-bump`, `displacement/bump`, `points/bump-on-points`, `subsurface/aov-cryptomatte-bump`
  and `curves/geometry-thick`. Each entry that runs the node grew by 3,150 bytes. Item 184 is what remains.
- Shadow linking with emitters whose emission is not constant (textured, or on curves or points): the dedicated light
  kernel stores the picked intersection in `shadow_isect[0]` and the light evaluation shades that hit; the linked
  triangle's uv comes from the traced hit. See the notes in "Shadow linking" and "Environment lighting and non-constant
  emitters". Proof: new scenes `shadow-linking/emissive-textured`, `curves-b/linking-emissive-textured`,
  `points/shadow-linking-emissive-textured`: perfect (the two last failed with 3,547 and 632 practical failures before).
- Points have a tangent frame (see "Point clouds"). Proof: `codebrix_cycles_point_gate`, all 8 cases, every point field
  bit-identical to the CPU.
- The three SVM node-skipping fixes of the release (a displacement output beside emission, transparency or a volume;
  Bump or Normal Map in a volume shader; the legacy random walk beside emission, a mix or a volume) are CPU-side: the
  device's interpreter takes every record's size from its size table before the dispatch. The one counterpart, the
  volume module's skip table, gained the legacy random walk id.

**Volumes, shadows, MNEE.**

- Phase sampling with more than one phase closure (a Mie phase function, or a stack that merges two media): the stored
  pdf is the combined pdf of all closures and the throughput is multiplied by evaluation / pdf, the picked closure
  first and the others in closure order (`volume_phase_mis`, `vl_phase_mis`). Proof: a two-lobe medium under a gradient
  world, 805 practical failures before, perfect after; `volumes/phase-mie` with Lambert surfaces, 80 before, perfect
  after; new scene `volumes/mixed-phase-world`.
- Octree set-up for null scattering (`volume_octree_setup_single`): the active stack entry is replaced by an empty local
  tracer where the previous revision skipped it (`vh_octree_skip`). Reachable only on shadow paths to a distant or
  background light through two stacked media; no film rendered so far can tell it from the previous code (the CPU films
  of the reproducers are bit-identical between the revisions).
- The transparent shadow loop was refactored upstream with no change of result; MNEE's kernel changed only in where
  `eval_fac` is stored. The MNEE state gate compares `shadow_isect[2].t` at the MNEE step, where it compared
  `shadow_ray.time`: the kernel no longer writes `shadow_ray.time` there, so after that step the field holds whatever
  the slot held before on either device; it is still compared after the surface stage, which writes it. 16 of the 18 `mnee` scenes have bit-identical CPU films at both revisions.
- The CPU crash of item 138 persists at this release; the host's protection stays.
- Item 183 (open volume meshes) was found here and is older than the re-pin.

**Film.**

- The Motion pass gets no background motion (the release removed that write).
- Denoising backward motion: written at the first hit only (`PATH_RAY_SINGLE_PASS_DONE` as it was before the data-pass
  stage), not through a transparent or portal surface below the pass alpha threshold, and at the background from
  `camera_motion_vector_direction(P, D)`, with an orthographic branch (`P + D * 1e4`). With that feature in the film and
  none of the surface stage's data passes, the single-pass bookkeeping runs in `shade_surface_passes`
  (`film_data_passes_bookkeeping`), after the flag is read.
- Denoising depth: the near-clip offset on the first segment, a finite background depth from the camera's clip length
  (accumulated; an infinite far clip overwrites as before), none for shadow-catcher-pass paths, and the volume-bounds
  segment (`film_write_denoising_features_surface_volume`), which the device did not write before (older than the
  re-pin; fixed here).
- The albedo passes: `bsdf_albedo` lost its weight and `closure_albedo` multiplies it once; the device's `fp_albedo`
  already did.
- Denoiser guide bits: BACKWARD_MOTION is 32 and SPECULAR_MOTION 64; there is no MOTION bit. The managed
  `DenoiserGuides.Motion` was removed, and the host refuses a `denoiser_passes` bit that is no guide at a denoising render.
- Proof (the named passes; the Combined film of most of these scenes moved with the closures): `passes/motion`,
  `motion-orthographic`, `denoising-motion` (1,511 practical failures before), `-deforming`, `-equirectangular`,
  `-orthographic`, `denoising-features`, `-features-weighted`, `holdout-transparent-film`, the `passes/with-*` scenes
  with a depth feature, `hair/chiang-denoising-features`, `hair/huang-denoising`, `curves/denoising-features` and the
  new scenes `passes/denoising-motion-transparent`, `-transparent-orthographic` and `volumes/denoising-depth-bounds`: 0
  practical failures in every motion and depth row. Strict differences in the depth rows are the order of the
  per-sample film adds (two repeats of one scene differ from each other as much as from the CPU).

**Accepted deviations at this release (the maintainer's rulings, 2026-11-13).** Three corpus scenes fail narrowly
against the v5.3.0 CPU films, each at one pixel, each with its cause established and none a missing port:
`passes/cryptomatte` (item 44), `hair/chiang-absorption-thick` (item 189) and
`combinations/cov-camera-motion-heterogeneous-linking-catcher` (item 190). No tolerance, scene or comparator changed
for them.

**Size-guard rows known above 940,000 bytes at this release: warning rows, not ruled on.** Measured in single runs,
before the first full pass on this pin (its size paragraph, below, is the measurement over the whole corpus);
every Intel instruction count given is under the 60,000 envelope.

- `shade_volume_light`: `volumes/linking-tree-lamps` 1,061,099 bytes (53,367 instructions); `volumes/mixed-phase-world`
  1,005,693 bytes (50,174 instructions).
- `mnee_contribute` with a Principled BSDF caster: 992,990 bytes (48,465 instructions), with or without anisotropy.
- `prepare_surface` of the BSDF gate fixture (`bsdf_bounce`): 1,006,459 bytes (instruction count not measured);
  1,019,198 bytes in its glossy-filter case.

**New in the release.** Items 186 and 187: Gaussian splats, the quaternion and spherical-harmonics attribute types and
dispersion, refused by name when this was written, are ported (items 273, 260 and 187); the dlss denoiser is not
available on any backend (by ruling). The Boolean Math, Integer Math and Get Vector Component nodes, refused by name when
this was written, are ported (item 185).

**The other platforms.** The recipes for Linux ARM64, Android, Windows and both macOS profiles read the same pinned
source and the same overlay and have not been built or run on it. Cycles' Metal device (osx-arm64) comes with the release
unchanged: half-precision integrator state, the generic `CYCLES_CONCURRENT_STATES_*` controls in place of the Metal-only
ones, a minimum of macOS 13.0, and dispersion compiled in from the same imported headers
([host/MACOS_ARM64.md](host/MACOS_ARM64.md)).

### First full pass on Cycles v5.3.0 (Linux x64, 2026-11-13/14)

The first full corpus and gate pass on this pin: Linux x64 only (Intel UHD Graphics 770, Mesa 25.0.7-2+deb13u1); no
other platform and no Android device was run. Evidence: `native/evidence/linux-x64-reference-20261114/`, which is the
current Linux x64 reference ("Linux x64 reference rule"). Job names below are the validation queue's. Judging as in
"Device checkpoint 1": practical `abs(a-e) <= 5e-5 + 2e-4*abs(e)` must pass, strict `1e-7 + 1e-7*abs(e)` is reported,
integers exact, NaN or Inf fail; every repeat of a scene is judged; verdicts come from each job's status file and the
judge, never from an exit code.

**The tree.** The binaries were built at commit `90f3bbdbc445806f2b0e5eb9b1b86d3cb1f6ed2b`. During the pass a commit that
changes documents only moved the head to `828f6c2f9ee2c57dd379d472a0252edaf3caa87a` (the binaries are the same), and one fix
was applied, uncommitted at the time: item 52's workgroup declaration of `shade_shadow_transparent` in a module with a
heterogeneous medium (`native/shaders/wavefront_shadow.wgsl`, `native/cycles/pipelines.cpp` and this file; `git diff
--binary` SHA-256 `1381e65fc781ae7907463bf3bfaaca7b814c683e62eb22705217d67d90e5eb18`). Every job's fingerprint (the WGSL
compiled, the scene data uploaded and the command sequence) was recorded in the same run as its verdict and collected
again after the fix: of the jobs already judged, 556 kept their verdict by an identical fingerprint and 62 ran again on
the fixed tree (the failed scene, the jobs whose modules changed, the always-run set and the CPU films); every job not
yet judged at that point, every gate job among them, ran on the fixed tree.

**Identity.** Kernel `6.12.117+deb13-amd64`; Vulkan driver `Intel open-source Mesa driver`, Mesa 25.0.7-2+deb13u1;
runtime CodeBrix.WebGpu.Native.MitLicenseForever 1.0.300.210, `linux-x64` `libcodebrix_wgpu.so` SHA-256
`5a61096ef092ae3fb6638189f1ea9fe7a99350f21376f5ea1ce9b22afce35b2b`; host library SHA-256
`78d8042e87f57e29f1ae1498bff2edc9b6fa3b62fb65407b36554ab6b71aa660` (the fixed tree); judge SHA-256
`4649232eee126ca8cac97a1e0dc67e1f3eecaa6cc04ad6e6781575ac65848239`; arithmetic `x64-sse4.2`; .NET SDK 11.0.100.

**Results.**

- CPU reference: this build's own CPU films, rendered twice: 726 of 726 scenes bitwise identical between the two renders,
  the wall-clock render-time pass of `passes/data-passes` excepted. No film of an earlier evidence folder was compared
  (they belong to the previous pinned revision). The fix did not move the oracle: rendered again on the fixed tree,
  4,322 of 4,324 CPU film files are bitwise the files rendered before it, and the two that differ are that wall-clock
  pass.
- Oracle corpus: 726 scene jobs (724 committed scene documents and the 2 bench bundle scenes) on the WGSL device against
  those CPU films: **722 perfect and the four expected results**, each exactly as expected and nothing else in those
  scenes: `passes/cryptomatte` (item 44), `hair/chiang-absorption-thick` (item 189, 1 practical failure) and
  `combinations/cov-camera-motion-heterogeneous-linking-catcher` (item 190, 3 practical failures), each at its one
  recorded pixel, and `bsdf/principled-dispersion`, refused by the WebGPU device with "WebGPU dispersion not implemented"
  (item 187). Among the 722 the largest tolerance ratio is 0.746 (`volumes/heterogeneous-in-heterogeneous-world`); the
  scene records sum to 31,065 strict differences, and 163 scene jobs have none.
- The one failure of the pass, fixed during it: `volumes/light-path-heterogeneous-equiangular` failed one repeat in each
  of two attempts (3 practical failures at one pixel, ratios 2.26 and 1.58, a different pixel each time): item 52's
  intermittent wrong path, at a high rate on this tree. Item 52's last point has the measurements and the change; after
  it the scene and `volumes/light-path-heterogeneous-point` are perfect in every repeat.
- Gate, replay, host and tool jobs: **53 of 53 judged jobs perfect** (table below): the 6 gates that execute the latest
  changes first, 41 further gate jobs (the WebGPU bake gate, the Linux halves of the attribute, image, file-image,
  normal and packed state gates, the Linux render gate, the pipeline cache gate and the two specialization
  checks among them), the oracle replays (21 of 21), the host gate (60 exports, 786 independent reference films, 3,147
  comparisons), the managed tests in Debug, the CPU films job, the size guard and compile envelope job and the unspecialized
  compile smoke.
- `dotnet build` and `dotnet test`, Debug, with the GPU test classes: 0 warnings, **332 of 332** tests. Release:
  recorded, not judged. It is pending the restage of the `linux-x64` payload against this pass's reference: until then
  the Release build carries the build's own warning that the staged payload is stale (it was staged at the previous
  pinned revision).
- Not run in this pass: the specialization check of the ambient-occlusion render gate (not queued); any other platform.

**Size guard and compile envelope at this pin.** Measured over the corpus dump of this pass (every module text the
device compiled for the 726 scenes: 1,661 distinct modules, 10,126 entry points, of which the device builds 5,503), with
`native/tools/intel_compile_envelope.py`, and over the three superset groups.
- Compile envelope (60,000 backend instructions): **every built entry is within it.** The largest built entry is
  `intersect_subsurface`, 847,144 inlined bytes, 58,006 instructions. Twelve rows measure above the limit (the largest
  `shade_surface_light`, 1,432,569 bytes, 81,937 instructions; also `shade_volume_light` 80,468 and
  `shade_volume_segment` 65,284); all twelve are entry points of module variants from which the device never builds
  that entry, so they do not count (the rule of "Step zero": the envelope counts the entries the device builds).
- Superset groups: within the limit throughout (principled_render 129 entries, largest `shade_surface_light` 950,736
  bytes, 55,850 instructions; glass_render 58 entries, largest `prepare_surface` 997,457 bytes, 46,983; nodes_render 83
  entries, largest `prepare_surface` 997,082 bytes, 46,322).
- Ratio rule: the densest entry at or above 100,000 bytes is `intersect_subsurface`, 830,426 bytes for 57,339
  instructions, 14.483 bytes per instruction; that is not below 14.34, so the 940,000-byte guard stands.
- Size guard (940,000 bytes, a warning): 37 built rows of the corpus are at or above it, 26 distinct by entry and
  size, 7 rows at or above 1,110,000 bytes. Each is measured and within the envelope; they are warning rows awaiting
  the maintainer's ruling under the standing rule. This table replaces the two tables of "Step zero: feature mask
  widened, pipeline size guard" and the single-run rows under "Size-guard rows known above 940,000 bytes" as the
  current record:

| Entry | Scenes | Inlined bytes | Backend instructions |
| --- | --- | --- | --- |
| `prepare_surface` | `displacement/stateful-nodes` | 1,323,265 | 49,124 |
| `prepare_surface_raytrace` | `curves-b/raycast-beside` | 1,280,079 | 50,805 |
| `prepare_surface` | `subsurface/aov-principled-bump` | 1,236,844 | 56,527 |
| `shade_background` | `displacement/stateful-nodes` | 1,166,645 | 14,081 |
| `shade_light_nee` | `bench_01-hdri` | 1,125,547 | 45,029 |
| `shade_background` | `light-motion/moving-lamps-object-shader` | 1,118,026 | 44,945 |
| `prepare_surface` | `bench_01`, `bench_01-hdri` | 1,070,938 | 49,188 |
| `shade_volume_light` | `volumes/sobol-burley-tree-lamps` | 1,062,357 | 53,544 |
| `shade_volume_light` | `volumes/linking-tree-lamps` | 1,061,099 | 53,367 |
| `shade_volume_light` | `volumes/linking-lamps` | 1,058,725 | 53,285 |
| `shade_volume_light` | `volumes/catcher-tree` | 1,056,954 | 53,261 |
| `shade_volume_light` | `shadow-linking/volume-light-tree` | 1,056,612 | 53,237 |
| `shade_volume_light` | `volumes/passes-tree`, `volumes/tree-lamps`, `volumes/tree-lamps-equiangular`, `volumes/tree-mesh` | 1,056,141 | 53,216 |
| `shade_volume_light` | `shadow-linking/volume-emission-passes`, `shadow-linking/volume-light-passes`, `shadow-linking/volume-spot-area` | 1,053,004 | 53,152 |
| `shade_volume_light` | `lamps/area-degenerate-volume` | 1,036,914 | 52,341 |
| `shade_volume_light` | `volumes/scatter-area`, `volumes/scatter-area-ellipse` | 1,033,531 | 52,294 |
| `prepare_surface` | `displacement/both`, `passes/with-displacement-both` | 1,031,824 | 42,701 |
| `shader_eval_displace` | `displacement/stateful-nodes` | 1,016,168 | 25,922 |
| `shade_volume_light` | `shadow-linking/volume` | 1,005,973 | 50,180 |
| `shade_volume_light` | `volumes/mixed-phase-world` | 1,005,693 | 50,174 |
| `mnee_contribute` | `mnee/anisotropic-principled-caustic` | 992,990 | 48,465 |
| `shade_light_forward` | `light-motion/moving-lamps-object-shader` | 991,845 | 44,484 |
| `mnee_solve` | `mnee/glass-sphere-moving-caster`, `mnee/glass-sphere-object-motion`, `passes/with-mnee-glass-sphere-object-motion` | 964,054 | 55,186 |
| `prepare_surface` | `hair/huang-mix-principled` | 957,292 | 44,590 |
| `shade_surface` | `subsurface/burley-sobol` | 942,076 | 52,062 |
| `prepare_light_nee` | `light-motion/moving-lamps-object-shader` | 940,603 | 54,520 |

- Since this pass (the maintainer's ruling: the rows above are accepted as they stand, and the three largest are
  restructured): the first three rows of the table are no longer built. `prepare_surface` of
  `displacement/stateful-nodes` and of `subsurface/aov-principled-bump` and `prepare_surface_raytrace` of
  `curves-b/raycast-beside` are built in three entries each (item 202 of "Open device items" has the method and
  every entry's bytes and instructions): the largest entries that replace them are 768,568 bytes and 24,342
  instructions, 846,313 and 42,619, and 890,137 and 33,179. The other rows of those scenes stand
  (`shade_background` and `shader_eval_displace` of `displacement/stateful-nodes`); the largest built row of
  `subsurface/aov-principled-bump` is now `shade_surface`, 935,860 bytes.
- Unspecialized compile smoke (every feature in one module, which the device never builds; it warns and never fails a
  gate): `prepare_surface` is 8,392,517 inlined bytes and its compile did not complete in 900 s; `shade_surface_light`
  is 1,695,359 bytes and compiled in 36.8 s. The module text for this step is taken from the device's module dump
  (`CODEBRIX_CYCLES_WGSL_DUMP`), which is written before the pipelines are compiled: a specialization-off render no
  longer reaches the point where it would write its own `surface.wgsl` within that time.

The judged jobs other than scenes, in the order the queue ran them:

| Job | Batch | Wall s | Result | Judged by |
| --- | --- | --- | --- | --- |
| `attribute_gate` | t01 | 51 | perfect | `status.json` |
| `normal_gate` | t01 | 58 | perfect | `status.json` |
| `mnee_gate` | t02 | 1,594 | perfect | `status.json` |
| `volume_boundary_gate` | t02 | 434 | perfect | `status.json` |
| `volume_gate` | t02 | 844 | perfect | `status.json` |
| `nodes_gate` | t03 | 2,462 | perfect | `status.json` |
| `background_queue_gate` | g01 | 32 | perfect | `status.json` |
| `bake_gate` | g01 | 63 | perfect | `status.json` |
| `bsdf_gate` | g01 | 473 | perfect | `status.json` |
| `camera_queue_gate` | g01 | 24 | perfect | `status.json` |
| `closest_queue_gate` | g01 | 30 | perfect | `status.json` |
| `curve_gate` | g01 | 451 | perfect | `results.json` |
| `device_gate` | g01 | 22 | perfect | `status.json` |
| `glass_gate` | g01 | 320 | perfect | `status.json` |
| `hair_gate` | g01 | 474 | perfect | `results.json` |
| `hair_huang_gate` | g01 | 211 | perfect | `results.json` |
| `point_gate` | g01 | 386 | perfect | `results.json` |
| `principled_gate` | g01 | 775 | perfect | `status.json` |
| `scene_edit_gate` | g01 | 92 | perfect | `status.json` |
| `shader_data_gate` | g01 | 72 | perfect | `status.json` |
| `shadow_gate` | g01 | 52 | perfect | `status.json` |
| `svm_surface_gate` | g01 | 63 | perfect | `status.json` |
| `svm_world_gate` | g01 | 45 | perfect | `status.json` |
| `tier_gate` | g01 | 25 | perfect | `status.json` |
| `transparent_shadow_gate` | g01 | 192 | perfect | `status.json` |
| `broad_lighting_gate` | g02 | 153 | perfect | `status.json` |
| `feature_combination_gate` | g02 | 33 | perfect | `status.json` |
| `light_tree_gate` | g02 | 372 | perfect | `status.json` |
| `lighting_gate` | g02 | 73 | perfect | `status.json` |
| `lighting_mis_gate` | g02 | 88 | perfect | `status.json` |
| `shadow_catcher_gate` | g02 | 600 | perfect | `status.json` |
| `shadow_linking_gate` | g02 | 952 | perfect | `status.json` |
| `shadow_terminator_gate` | g02 | 128 | perfect | `status.json` |
| `camera_motion_gate` | g03 | 198 | perfect | `status.json` |
| `deforming_motion_gate` | g03 | 201 | perfect | `status.json` |
| `object_motion_gate` | g03 | 219 | perfect | `status.json` |
| `triangle_lighting_gate` | g03 | 113 | perfect | `status.json` |
| `curve_mixed_gate` | g04 | 2,362 | perfect | `results.json` |
| `bake_gate_webgpu` | g05 | 223 | perfect | `status.json` |
| `image_file_gate` | g05 | 3 | perfect | `status.json` |
| `image_gate` | g05 | 58 | perfect | `status.json` |
| `microfacet_gate` | g05 | 104 | perfect | `status.json` |
| `packed_state_gate` | g05 | 2 | perfect | `status.json` |
| `pipeline_cache_gate` | g05 | 518 | perfect | `status.json` |
| `render_gate_linux` | g05 | 42 | perfect | `status.json` |
| `specialization_glass_render` | g05 | 215 | perfect | `status.json` |
| `specialization_principled_render` | g05 | 626 | perfect | `status.json` |
| `host_gate` | r01 | 204 | perfect | `status.json` |
| `oracle_replays_linux` | r01 | 914 | perfect | `status.json` |
| `dotnet_debug` | r01 | 476 | perfect | `status.json` |
| `cpu-films` | c01 | 53 | perfect | `status.json` |
| `size_envelope` | m01 | 8168 | perfect (second run: in the first, the four envelope shards ran out of their step time before finishing; the measurement was then split into eight shards, with the limit and the method unchanged) | `status.json` |
| `unspecialized_compile_smoke` | m01 | 970 | perfect; 2 warnings recorded as data (second run: the first waited for a module file that is no longer written in time; see the paragraph above) | `status.json` |
| `dotnet_release` | r01 | 31 | recorded, not judged (pending the restage) | `status.json` |
