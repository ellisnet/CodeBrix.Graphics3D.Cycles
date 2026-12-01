# Native scene host and thin .NET interop

Copyright (c) 2026 Jeremy Ellis and contributors

This maintained implementation exposes native Cycles scene authoring and Session
control through the C functions of [cycles_host.h](cycles_host.h); the consumer
reference (every export, struct, enum, error code, threading and ownership rule,
the additive-only rule and the determinism statement) is [ABI.md](ABI.md). The .NET 10
wrapper is in [src/CodeBrix.Graphics3D.Cycles](../../src/CodeBrix.Graphics3D.Cycles).
The ABI remains experimental. These sources are part of the full nine-RID effort;
they are not a released NuGet package or a claim of full GPU feature coverage.

Build on the current Linux x64 development host with CMake 3.24 or newer, the
reviewed dependency prefix built by `tools/dependencies/build.py`, and the pinned,
unchanged CodeBrix.WebGpu.Native package:

```sh
python3 native/tools/build_cycles.py --jobs 6
dotnet build src/CodeBrix.Graphics3D.Cycles/CodeBrix.Graphics3D.Cycles.csproj -c Release
```

The native host is `native/work/cycles-build/lib/libcodebrix_cycles_host.so`.
Repeated `--target NAME` options select specific CMake targets; the default builds
the host, its reference/test executables and the existing kernel/render gates.

Maintained Android cross-build recipes use NDK `29.0.14206865`, API 33 and
`c++_shared`, with 16-KiB ELF segment alignment:

```sh
python3 tools/build_android.py --rid android-arm64 --jobs 4
python3 tools/build_android.py --rid android-x64 --jobs 4
```

The default NDK location is `~/Android/Sdk/ndk/29.0.14206865`;
`CODEBRIX_ANDROID_NDK` may select another installation of that same reviewed
toolchain revision. Each RID has a separate `native/work/android/<rid>/` tree.
The dependency recipe builds verified local snapshots, records installed library
hashes, and confines installation to that RID's prefix. `--skip-dependencies`
reuses only a matching verified prefix. The Cycles copy applies the existing
cross-architecture detection, Android libc and ARM NEON include adaptations;
the pinned snapshot is unchanged. WGSL generation is local to each target, and
the maintained CMake injection selects that RID's unchanged shipped WebGPU
binary. These commands do not install an application or establish device support.

The osx-arm64 product profile uses Cycles' own Metal device instead of WebGPU,
selected with `CBC_HOST_METAL`, and contains no image file readers. Its recipe,
validation and decisions are in [MACOS_ARM64.md](MACOS_ARM64.md).

The .NET project contains only ownership and marshalling code and has no glTF
dependency. Its package build carries no native runtime assets.
Scene compilation, BVH construction, image handling, color management, scheduling
and rendering remain native. The optional glTF/GLB client uses
CodeBrix.Graphics3D.Gltf2 and converts its data into this format-neutral API.

The C and .NET callers select the platform's GPU backend (`CBC_HOST_GPU`:
Cycles' Metal device on osx-arm64, the WGSL device on WebGPU on every other RID,
osx-x64 included), name WebGPU or Metal explicitly, or select the explicit CPU
reference backend. A requested GPU render never falls back to CPU shading. Native node/property
registry visibility does not mean a corresponding GPU kernel is implemented.
Current GPU feature boundaries remain documented in [DEVICE.md](../DEVICE.md).

Hosts own opaque integer handles. Input arrays and image pixels are copied;
rendering returns scene-linear RGBA with a lower-left origin. Failed or cancelled
renders preserve the caller's output. Destruction and managed `Dispose` cancel
active work and wait for cleanup. Color configuration is process-wide: select an
OCIO configuration before creating hosts or after all host lifetimes and in-flight
calls finish. The pinned Cycles invalidates its derived color caches when the
OpenColorIO configuration object changes, also when the new configuration keeps
the scene-linear name of the old one; the overlay hands `util/colorspace.cpp`
through unchanged, and the host gate's reload rounds check it. The pinned
third-party snapshot remains unchanged.

Colour management for callers (**PROVISIONAL**, ABI.md "Colour management") is a
separate module, `color_processor.cpp`: OpenColorIO configurations (a file or a
built-in configuration) and display/view processors built as Blender builds its
display transform, applied in place to float32 RGB or RGBA buffers from any
number of threads. Its only seam with the scene host is `host_errors.h` (the
thread-local error of `cbc_host_error`); it keeps its own handles, never touches
OpenColorIO's process-wide current configuration and never looks at hosts, so it
can move into a library of its own unchanged. `native/tests/host/color_consumer.c`
(`codebrix_host_color_test`, run by the host gate) covers it with
`native/tests/host/configs/display/` (a CodeBrix test configuration with known
transforms and a LUT found through its `search_path`) and OpenColorIO's built-in
configurations.

## Phase D ABI additions (maintainer notes)

The P14 gaps were closed additively in ABI 1 (`host_api.inc`, included at the
end of `cycles_host.cpp`). Where the native registry already covers a setting,
it stays on the generic socket layer; new exports exist only for lifetime,
buffers, callbacks and queries.

| P14 gap | Resolution |
| --- | --- |
| Version | `cbc_host_version` (`CBCVersionInfo`); `targets.cmake` stamps `CBC_HOST_LIBRARY_VERSION` (`1.0.<UTC yyyyMMdd>.<CODEBRIX_HOST_BUILD_NUMBER>`) and reads `CBC_HOST_CYCLES_REVISION` from `third_party/cycles-import.json`; the symbol-version marker and `cbc_host_abi_version` are unchanged |
| Backend-neutral selection | `CBC_HOST_GPU` (Metal in `WITH_METAL` builds, which are osx-arm64 only; else WebGPU), `cbc_host_resolve_backend`, `cbc_host_backend` |
| Capability queries | `cbc_host_capabilities_json` (binary and host level; embeds `device_report()`, the C3 tier report) |
| Lights | generic layer: the five light node types `cbc_host_create_node` already accepted, their sockets and an object holder; no new export |
| Cameras, integrator, film | generic layer on the singletons (projection types, panorama type, `motion`, `shuttertime`, exposure, filters, bounces) |
| Object/camera motion | generic `motion` transform-array sockets |
| Deformation motion | `cbc_host_motion_positions` (position attribute motion steps; Cycles regenerates motion normals); refuses meshes already baked by the static BVH (`transform_applied`) |
| Curve deformation motion | `cbc_host_curve_motion` (position and optional radius attribute motion steps) |
| Deletion | `cbc_host_delete_node` with a reference scan over every scene node's node sockets; shader deletion drops its graph handles (Cycles keeps the shader allocated, as `Scene::delete_node(Shader)` does) |
| Image updates | `cbc_host_image_update` swaps the `MemoryImageData` behind a handle and clears every bound slot's `ImageHandle`, so the next render re-adds the image |
| Tiled images (PROVISIONAL) | `cbc_host_image_create_tiled`: a `MemoryImageData` whose `TiledImageSource` holds the caller's read and release callbacks; `prepare_graphs` gives Cycles a `TiledImageLoader` (`host_scene_types.inc`), whose `load_pixels_tile` answers Cycles' texture cache (tiles of `TiledImageSource::tile_size`, 64 by default and checked per backend by `tiled_image_tile_size` in `host_scene.inc`; `use_texture_cache` on for every host). `TiledReads` serializes the callbacks per host (a busy flag and a condition variable; a cancel request stops further reads); a failed read cancels the render, which fails with its message; a read that did not deliver bumps the source's generation so the next render loads the image anew. The source's destructor runs release, in the same slot |
| Tiled rendering (PROVISIONAL) | `cbc_host_tile_size`: `SessionParams::use_auto_tile` and `tile_size` per render and bake. The overlay of `integrator/path_trace.cpp` keeps the finished tiles in memory in place of Cycles' tile file (`codebrix_memory_*`, `native/tools/cycles_overlay.py`); `Session::full_buffer_written_cb` records the frame's name (`Host::tile_frame`), `Host::read_back_tiles` calls `Session::process_full_buffer_from_disk` after `session.wait()` on the calling thread, and `DropTiles` drops what a cancelled or failed render left (`codebrix_memory_tiles(path tracer, true)`). `HostOutput::read_render_tile` copies a bake tile's region of the bake map; `Host::film_update` places a progressive tile in `tiled_film`. The device report's `tiledRendering` counts the tiles kept and frames read back |
| Delivered film (PROVISIONAL) | `HostOutput::delivered_layout` and `read_pass`: the tile, the render buffer parameters the passes are read with (`codebrix_delivered_buffer_params`, the overlay of `integrator/path_trace.cpp`, set around `PathTrace::tile_buffer_write`'s call of the output driver) and every component of every pass read (`unwritten_marker`) must match the render or bake requested; otherwise `Result::delivered_error` fails it (`CBC_FAILED`) |
| Callbacks | `cbc_host_set_event_callback`; `Progress::set_update_callback` drives status/progress events under a per-host event mutex; a thread-local name of the running callback (an event callback, a tiled image's read or release callback) makes `boundary()` refuse reentry by that name. A nonzero return, `cbc_host_cancel`, destroy and a failed tile read call `Host::request_cancel`, which sets the flag the session's cancel callback polls between batches and wakes the render's `CancelWatch` thread: it stops the running batch with `PathTrace::cancel` (`HostSession::cancel_path_trace`; never `Session::cancel`, which also cancels the device, and on Metal its pending kernel compilations) and repeats that every 5 ms until the session has finished. After a request the progress count stops advancing (Cycles counts a batch when it schedules it) |
| Passes/AOVs | `HostOutput` copies every named caller pass from the same complete tile as Combined; `cbc_host_pass_floats`, `cbc_host_render_passes_json` |

Known limits found while closing them (see ABI.md): the WebGPU device writes
only Combined, AO and the shadow catcher passes, only supports the perspective camera and needs the integrator's
denoising, adaptive sampling and guiding switched off (since lifted: the film passes, the orthographic and panoramic
cameras and adaptive sampling render; denoising and guiding stay off, ABI.md).

Phase E3 closed three of the original limits. Edits after a render apply as for
a scene built with them (`host_edits.inc`: the host keeps the authored
attributes of geometry the static BVH path may bake and restores them before a
geometry edit or a render whose bake would differ; baked volumes are refused with
`CBC_NOT_READY`; for a mesh with true displacement it keeps the authored attributes
from the render that displaced it and restores them before Cycles displaces it again,
`reconcile_displacement`, PROVISIONAL). A render after a device error recovers an intact WebGPU device
(`recover_device` in `cycles_host.cpp`, `WebGPUDevice::recover`); a device that
cannot recover keeps the host faulted ("Host faulted"). The Intel Mesa 25.0.7
compiler crash while creating `shade_surface_light` when a scene adds lights in
one device lifetime is the known intermittent `brw_opt_combine_constants`
driver bug (an out-of-bounds read with a garbage register number), not a WGSL
error. Spot after point never recompiles (no specialization bit), and the GPU
ABI test now renders point, spot and sun lights. Adding an area light recompiles
`shade_surface_light` with `LIGHT_AREA`; running the area light's four arcsine
series as one loop (`wavefront_emitters.wgsl`) took that compile from 3 of 4
crashes to 0 of 7 in cold runs, but a later recompile in the same device
lifetime (object motion after an area light) still crashed 2 of 4 times, so the
GPU ABI test keeps the area light on the CPU and area lights stay covered by the
broad- and transparent-lighting gates (phaseE3 report).

`native/tests/host/scene_edit_consumer.c` (`codebrix_host_scene_edit_test`) and
`native/tools/scene_edit_gate.py` check the edits (14 scenarios, CPU bit for bit
against a fresh host, WebGPU with the practical criterion, each sequence replayed
in a new host) and the recovery after a rejected volume majorant pass and custom (OSL)
camera:

```sh
python3 native/tools/scene_edit_gate.py --output native/work/scene-edit-v1
```

`native/tests/host/abi_consumer.c` (`codebrix_host_abi_test`) exercises every
addition, malformed input, lifetime and struct-size rejection on the CPU
reference and through `CBC_HOST_GPU`; `native/tests/host/example.c`
(`codebrix_host_example_test`) is the ABI.md example. `targets.cmake` also builds
the oracle runner as `codebrix_cycles_oracle` for native (non-cross) builds.

Run the maintained Linux validation from the repository root:

```sh
python3 native/tools/host_gate.py --output native/work/host-validation-v1
```

Use a new output directory for each run. The command rebuilds the targets,
generates 786 native CPU reference films in fresh processes, checks exact exports
and retained registry metadata, exercises C and managed lifetimes, runs six color
configuration rounds through both APIs, stresses concurrent native lifetimes,
executes the additional C WebGPU lifecycle test, runs the ABI test on both
backends (comparing its GPU films with the CPU films) and runs the example and the colour management test. Reference executables compile
the original upstream colorspace implementation directly; link maps verify that
the corrected archive implementation is not used by those oracles. No fixture
assets or implementation sources are downloaded.

Practical comparisons use `5e-5 + 2e-4 * abs(reference)`; strict diagnostics use
`1e-7 + 1e-7 * abs(reference)`. This particular Linux host corpus requires both,
and CPU/API comparisons additionally require bit identity. GPU repeat differences
are reported separately. The original native Session bitwise acceptance failure
remains preserved in prior evidence; this additional lifecycle test does not
change that assertion or establish deterministic GPU accumulation.

The report records source, runtime, executable, library and reference hashes.
Fresh-checkout verification, Android device/application validation of these
maintained builds, the other RIDs, release payload review and intentional binary/symbol
retention remain required before shipping. Experimental outputs under `work/`
are ordinary build products, not the intentional RID deliverables described in
the repository's standing instructions.
