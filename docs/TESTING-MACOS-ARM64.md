# Testing on macOS ARM64 (Apple Silicon, Metal)

> **STATUS AT THE CURRENT PIN.** The pinned Cycles source is the released
> Cycles v5.3.0 (revision `b3f6262640f1a2f2d10b55b6ffccbf310ce0f981`,
> `third_party/cycles-import.json`). This platform is built and validated on it
> (VALIDATED, 2026-11-15, commit `24b74e095f5f1f4526e095e7ac4ad6dfff62bb4c`, on an
> Apple Silicon Mac mini, M2 Pro, macOS 27.2.1, Xcode 27.2): a clean build with 0
> warnings in this repository's code, the macOS host gate (passed, 3,102 films
> compared), the managed build and tests (525 tests: 519 passed, the 6 WebGPU-only
> tests skipped) and the whole oracle corpus on `cpu-arm64-macos`, `metal-m2pro` and
> `metal-m2pro-metalrt` (793 scenes, no failure,
> `native/evidence/cycles-oracles-macos-20261115/`), with the records in
> `native/evidence/device-macos-arm64-20261115/`. That build is the payload staged
> in `native/binaries/osx-arm64/` (`provenance.json` `sourceCommit` `24b74e09...`),
> and the MacOSArm64 package is packed from it. The first build at this pin is
> recorded in `native/evidence/device-macos-arm64-20261113/` and
> `native/evidence/cycles-oracles-macos-20261113/`. The Metal reference films in
> `tests/CodeBrix.Graphics3D.Cycles.Tests/References/metal-osx-arm64` were recorded
> again from v5.3.0 builds (2026-11-14). Results, films, hashes and file counts
> recorded in this document before 2026-11-13 belong to the previous pinned revision
> (`a456b761034dda42c32eef9f4aae0fa5a5c9f604`) and are historical records, not
> evidence for the current source: films of the previous revision are never
> compared with the current source.

> **MANDATORY TEST RULES (from 2026-10-29; they apply to every run of this
> procedure and override anything below, including the historical records).**
>
> 1. **WebGPU binaries: ONLY from the `CodeBrix.WebGpu.Native.MitLicenseForever`
>    1.0.341.200 NuGet package.** Load the `codebrix_wgpu` binary from that
>    package's `runtimes/<rid>/native/` folder (restored into the NuGet cache)
>    and from nowhere else. **Do NOT** test with WebGPU binaries from any other
>    source (a local build, a committed payload, another package, Dawn, an
>    upstream wgpu-native release, a system library) or from any other version
>    of this package, earlier or later. Runs with other WebGPU binaries are not
>    evidence and must not be recorded as results. (The osx-arm64 Metal
>    profile loads no WebGPU binary; the rule applies to any WebGPU run made
>    on this machine.)
> 2. **.NET SDK: ONLY version 11.0.10x (11.0.100 or a later patch of it).** Every build, test and tool run of the
>    .NET libraries and tools in this repository uses the .NET 11 SDK
>    11.0.10x - **absolutely no earlier version**. Check with
>    `dotnet --version` (it must print `11.0.10x`, for example `11.0.101`) before starting and record
>    the output with the run. The projects themselves keep targeting
>    `net10.0`; only the SDK that builds, tests and runs them is 11.0.10x.
> 3. **Linux x64 reference: ONLY from the Linux x64 machine.** Linux x64 and
>    Android testing and validation are done on the dedicated Linux x64 machine
>    only. Every comparison against Linux x64 uses the newest
>    `native/evidence/linux-x64-reference-<date>/` set (now
>    `linux-x64-reference-20261114`, recorded on Cycles v5.3.0, for the oracle and bench films and the host gate.
>    Four further items are either supplied by 20261114 or have NOT been re-made on Cycles v5.3.0:
>    overlay hashes: supplied by 20261114; libm record: supplied by 20261114; host-gate reload rounds: supplied by 20261114 as a list of file hashes; managed reference films: NOT re-made.
>    Where an item is not re-made, its copy in `linux-x64-reference-20261101` is of the previous pinned Cycles
>    revision and is no reference for the current source); device-gate exchanges go through
>    `native/tools/reference_exchange_handoff.py` with that machine as the Linux
>    side. **Do NOT** produce Linux x64 references in Docker, WSL or any other
>    machine; `linux-x64-docker-reference-20261027` is history only.

Instructions for building, validating and recording the osx-arm64 product
binary on an Apple Silicon Mac, and for generating the CPU-arm64 and Metal
oracle films that the Linux machine compares against CPU-x64 and WGSL. The
recipe itself is described in [MACOS_ARM64.md](../native/host/MACOS_ARM64.md)
and the oracle runner in [native/oracle/README.md](../native/oracle/README.md);
this document is the ordered test procedure built on them.

Lines marked **MISSING** name a step for which the repository has no recipe or
tool yet. Do not work round them on the Mac; record what was done instead and
bring the output back.

## 1. Purpose and evidence produced

The osx-arm64 RID ships the pinned Cycles revision with its own Metal device
behind the same C API and managed API as every WGSL build. Every other RID,
osx-x64 included, uses the WGSL/WebGPU device (see
[TESTING-MACOS-X64.md](TESTING-MACOS-X64.md) for Intel Macs). A run of this
procedure produces:

- a build of the dependency snapshots, the Metal host and the oracle runner
  from the committed tree, with its build records;
- a passed (or failed, with the failure recorded) macOS host gate: export and
  load-closure review, minimum OS, ad-hoc signatures, the public-API contract
  checks, CPU lifecycle films bitwise against the native Session references,
  the thin .NET wrapper's CPU films, the memory-image reference and reload
  fixtures (native and managed) bitwise against an independent image
  reference, and the Metal lifecycle with MetalRT off and forced on, compared
  with the CPU references;
- an oracle run over the scene corpus in `native/oracle/scenes` (starter
  scenes, the exported Linux gate corpus and, where its generated bundle is
  present, the bench) on three backends:
  `cpu-arm64-macos`, `metal-m2pro` and `metal-m2pro-metalrt`, with pairwise
  comparisons;
- a verified oracle bundle (`.tar.zst` with `manifest.json`) for the
  Milestone 1 two-oracle comparator on the Linux machine;
- the managed build, test and pack results on macOS, including the managed
  GPU render tests on Cycles' Metal device, judged against the recorded Metal
  references (section 5);
- a restaged osx-arm64 payload under `native/binaries/osx-arm64` (only on the
  maintainer's decision; see step 9). The payload there was staged on 2026-11-15
  from the build of commit `24b74e09`.

## 2. Prerequisites and pins

Pins (the build scripts check them; do not change them):

- Cycles revision `b3f6262640f1a2f2d10b55b6ffccbf310ce0f981` (the released v5.3.0), the filtered
  snapshot in `third_party/cycles` (`third_party/cycles-import.json`).
- CodeBrix.WebGpu.Native.MitLicenseForever 1.0.341.200 is the shipped
  runtime of the WGSL RIDs. The osx-arm64 profile contains no WebGPU device and
  does not load it; it is not needed on this machine.
- Dependency sources only from the verified snapshots in `third_party/deps`
  (manifest `third_party/dependency-imports.json`). Nothing is fetched.

Machine and toolchain:

- An Apple Silicon Mac. The backend labels `metal-m2pro` and
  `metal-m2pro-metalrt` are fixed names in `render_oracles.py`; on another
  chip the films are still labelled that way, so record the real chip (section
  7). MetalRT is forced on only as a validation path; the shipped rule is
  MetalRT on M3 and later only.
- macOS 15.0 or later (the deployment target is macOS 15.0, the oldest macOS
  that .NET 10 supports; `cbc_host_create` returns `CBC_UNSUPPORTED` below it).
- Xcode command-line tools: Apple Clang, the Metal framework and its run-time
  compiler, the macOS SDK and libc++. The recorded build machine used Xcode
  27.0 and Apple Clang 21.0.0. Cycles compiles the Metal kernels at run time
  from the kernel sources staged beside the host library; no offline Metal
  compiler step exists.
- CMake 4.2 or newer (the recipes pass `CMAKE_POLICY_VERSION_MINIMUM=3.5` for
  the old snapshot minimums). The reproducible build (`native/host/MACOS_ARM64.md`,
  "Reproducible builds") names objects with CMake's `OBJECT_NAME`, which CMake 4.2
  added: without it the host library, the executables and the dSYM would differ
  with the checkout path, and the dSYM would lack the line tables of the objects
  whose file names repeat within one Cycles static library. So
  `inject_cycles_macos.cmake` refuses an older CMake when the host build is
  configured ("The osx-arm64 recipe requires CMake 4.2 or newer (this is CMake
  <version>) ..."), and nothing of the host is built.
- Python 3.
- zstd (`render_oracles.py --bundle` runs `zstd -19`).
- The .NET 11 SDK, **version 11.0.10x only** (no earlier version; `dotnet
  --version` must print `11.0.10x`) (the host gate builds `tools/hosttests/HostLifecycle`; the
  managed tests and package).
- Homebrew may be installed but must not leak into the build: the recipes
  ignore `/opt/homebrew` and `/usr/local` and fail if a configured cache or
  linked binary references them. Do not set `CC`, `CXX`, `CFLAGS`,
  `LDFLAGS`, `SDKROOT`, `MACOSX_DEPLOYMENT_TARGET` or `DYLD_*` in the shell;
  the recipes clear them anyway.
- The recipes name the SDK (`xcrun --sdk macosx`) and pass it as `SDKROOT` and
  `CMAKE_OSX_SYSROOT`. Without `--sdk`, xcrun takes the newest SDK it finds,
  which can be a Command Line Tools SDK that the selected Xcode cannot read:
  with Command Line Tools 27.2 installed beside Xcode 27.1 (macOS 27.0 SDK),
  `xcrun --show-sdk-version` failed and stopped the build (2026-10-31). Nothing
  needs to be uninstalled; the build records the SDK it used (`sdkPath`,
  `sdkVersion` in the dependency marker and `invocation.json`).

Checkout:

```sh
git clone https://github.com/ellisnet/CodeBrix.Graphics3D.Cycles
cd CodeBrix.Graphics3D.Cycles
git rev-parse HEAD
git status --porcelain
```

Record the commit. `git status --porcelain` must print nothing before the
build; the oracle `meta.json` records `repoWorkingTreeClean`.

## 3. Build commands

All commands run from the repository root.

```sh
python3 tools/build_macos.py --jobs 8
```

This runs `tools/dependencies/build_macos.py` (the dependency snapshots into
`native/work/macos/osx-arm64/dependencies`), then
`native/tools/build_cycles_macos.py` (the Metal host, the lifecycle and
reference executables, and the Metal kernel include closure staged beside the
library as `codebrix-cycles/source`), then the oracle runner. Outputs:

- host library: `native/work/macos/osx-arm64/host/build/lib/libcodebrix_cycles_host.dylib`
- oracle runner: `native/work/macos/osx-arm64/oracle-build/codebrix_cycles_oracle`
- build records: `native/work/macos/osx-arm64/host/status.json`,
  `native/work/macos/osx-arm64/host/invocation.json` and the dependency marker
  `native/work/macos/osx-arm64/dependencies/install/codebrix-osx-arm64-build.json`

`--skip-dependencies` reuses only a complete dependency prefix whose recipe,
toolchain and library hashes still match. Selected host targets can be rebuilt
with `python3 native/tools/build_cycles_macos.py --jobs 8 --target NAME`
(repeatable).

## 4. Ordered steps and budgets

Run the steps in this order. Each step writes to a NEW output directory; the
scripts refuse a non-empty one. Measure every step's wall time (for example
with `/usr/bin/time -p` in front of the command) and record it.

Budgets: macOS walls have not been measured for these steps. The only recorded
figures are the first Metal kernel compile with an empty Cycles cache (about
7.5 s) and single renders of the starter-scale scenes (about 1 s each at
640x480, 256 samples). Where a step shows "no measurement yet", record the
wall; the scripts' own per-call timeouts still apply (stated per step). Stop a
step that exceeds three times a stated budget and bring back its log.

| Step | Command | Budget |
| --- | --- | --- |
| 1 | identity record (section 7) | no measurement yet |
| 2 | `python3 tools/build_macos.py --jobs 8` | no measurement yet |
| 3 | macOS host gate | no measurement yet; script timeouts 900 s per call, 1,800 s per Metal run |
| 4 | oracle run, three backends, whole corpus | no measurement yet; first Metal compile about 7.5 s per backend |
| 5 | compare against the previous macOS oracle evidence | seconds |
| 6 | oracle bundle | no measurement yet |
| 7 | managed build, test, pack (Release, then Debug) | no measurement yet |
| 8 | licensing audit | no measurement yet |
| 9 | staging (only on the maintainer's decision) | no measurement yet |

### Step 3: macOS host gate

```sh
python3 native/tools/macos_host_gate.py --output native/work/macos-validation-<n>
```

It requires a complete, passed build (step 2) and checks, in order: every
pinned build artifact hash; the host's exports against `native/host/cycles_host.h`;
that every linked library is `@rpath/`, `/usr/lib/` or `/System/Library/`;
the Mach-O minimum OS; ad-hoc signatures (`codesign --verify`); that the Metal
framework is linked and no image codec library is in the load closure; the
public-API contract (`CBC_HOST_WEBGPU` and texture `filename` sockets
rejected with `CBC_UNSUPPORTED`; UDIM tiles refused by name on an Environment
Texture node, below tile 1001, repeated and across image formats, then bound
and rendered on the CPU; the texture limit refused above `INT_MAX`, accepted
before that render and, after it, accepted unchanged and refused when changed
with `CBC_NOT_READY`; BVH spatial splits accepted as 0 and 1 and refused as 2,
then rendered on the CPU with them; a tiled image without a reader refused and
released at once, then created, bound and released once by the destroy, and
its tile sizes 32, 96, 2048 and 65536 refused and 128 and 1024 accepted on the
CPU host; render tile sizes Cycles would change refused, then a render in four tiles of 8 whose device
report counts the four tiles kept in memory and the frame read back; on a CPU
host of its own, a linear subdivision cage whose bake map and bake are refused
with pixel-space dicing, whose map covers texels with indices into Cycles'
tessellation and whose Combined bake is finite in object space, whose bake is
refused (and bake map not) beside a second cage diced in pixel space, and whose
Catmull-Clark bake map is refused); the
native Session references (`session` and
`session64`, CPU); the C lifecycle and process-exit consumers, bitwise
against those references, and the lifecycle consumer on hosts created with
progressive results (`--progressive`: film events, the last film equal to the
returned one, the films bitwise against the same references) and in tiles
(`--tiles`: tiles of 8, 12 per film, kept in memory; sizes Cycles would change
refused by name; the device report's tile counts after every render, none held
after a cancel; the films bitwise against the same references, and no tile file
written); the tiled-image consumer (`--tiled`: a tiled image served by a C reader renders the film of the
same pixels bound plainly bit for bit, a failing read fails the render by name and
is read again by the next render, a call into the library from the reader and an
update of the tiled image are refused, release runs once per image) and its
process-exit case (`--tiled-exit`: the release callback runs once from the exit
hook); the thin .NET wrapper (`HostLifecycle`, built with
`dotnet build`), bitwise against the same references; and the Metal lifecycle
(`codebrix_host_gpu_test`) with shipped settings, with `CYCLES_METALRT=1`, with
progressive results and in tiles (`--tiles`), compared with the CPU references by
the practical criterion. It then runs the
image fixtures in their memory-only form, because this profile reads no image
files: the independent image reference (`codebrix_host_image_reference`, three
runs of 256 memory-image cases), the C reload test (six rounds, bitwise against
that reference), and the managed `tools/hosttests/ImageModes` and
`tools/hosttests/ColorReload` fixtures (built into `managed-bin/`, bitwise
against the same reference), plus the guarded-concurrency films. The four file
and rebind cases per round apply only to builds that read files; here the
fixtures verify that texture filenames are rejected instead, and `status.json`
lists them under `notApplicable`. Result: `status.json` (`passed`), `results.json`,
`comparisons.json`, `binary-review.json`, `commands.json` and one
`.stdout.txt`/`.stderr.txt` pair per call.

### Step 4: oracle run

Pass the three macOS backends explicitly. Without `--backend`,
`render_oracles.py` runs every backend it knows, including the Linux labels
`cpu-x64-linux` and `wgsl-linux-intel`, which on a Mac would produce
mislabelled CPU films and a recorded WebGPU failure.

```sh
python3 native/oracle/render_oracles.py --output native/work/oracles/<run> \
  --runner native/work/macos/osx-arm64/oracle-build/codebrix_cycles_oracle \
  --host-library native/work/macos/osx-arm64/host/build/lib/libcodebrix_cycles_host.dylib \
  --backend cpu-arm64-macos --backend metal-m2pro --backend metal-m2pro-metalrt
```

Without `--scene` it renders every scene under `native/oracle/scenes`
(`assets`, `linux-gates` and `starter`; `manifest.json` files are skipped).
The two `assets/` bench scenes read raw files that
`native/oracle/scenes/make_bench_bundle.py` generates from the committed bench
asset; the raw files are not committed (native/oracle/README.md, "Bench oracle
scene"), so the documents under `scenes/assets/` cannot render in place. Each
Metal backend's kernel-compiling warm-up renders the first scene, which would
be one of them, so generate the bundle first (section 6) and pass the scenes
explicitly, the bench documents from the generated bundle directory (in zsh,
build the `--scene` list as an array; an unquoted string stays one argument):

```sh
bash -c 'scenes=(); for f in $(find native/oracle/scenes/starter native/oracle/scenes/linux-gates -name "*.json" ! -name manifest.json | sort) native/work/oracle-assets/bench_01/bench_01.json native/work/oracle-assets/bench_01/bench_01-hdri.json; do scenes+=(--scene "$f"); done
python3 native/oracle/render_oracles.py --output native/work/oracles/<run> \
  --runner native/work/macos/osx-arm64/oracle-build/codebrix_cycles_oracle \
  --host-library native/work/macos/osx-arm64/host/build/lib/libcodebrix_cycles_host.dylib \
  --backend cpu-arm64-macos --backend metal-m2pro --backend metal-m2pro-metalrt "${scenes[@]}"'
```

Without the generated bundle, leave the two bench documents out of the list and
record that the bench was not rendered. `--threads`
defaults to 4; keep the default so CPU films are comparable with earlier runs.
Each Metal backend gets a fresh Cycles kernel cache inside the run directory,
and its first render is recorded as `kernelCompileSeconds`. A backend that
rejects a scene is recorded under `failures` in `run.json` and the run
continues; such a scene is compared only among the backends that rendered it.
After rendering, the script runs `compare.py` for every scene and writes
`comparisons/<scene>.json` and `comparisonsPassed` in `run.json`.

`--previews TOOL` writes `film-0.png` previews with an external converter;
the repository has no such tool, so omit the option. Previews are never used
for comparison.

### Step 5: compare with the previous macOS evidence

The previous macOS oracle evidence lives under
`native/evidence/cycles-oracles-macos-<date>/`. Compare each starter scene's
films from this run against it, per backend, reference first:

```sh
python3 native/oracle/compare.py \
  native/evidence/cycles-oracles-macos-<date>/oracle/starter/diffuse-triangle/cpu-arm64-macos \
  native/work/oracles/<run>/oracle/starter/diffuse-triangle/cpu-arm64-macos \
  --json native/work/oracles/<run>/previous-evidence-diffuse-triangle-cpu.json
```

Repeat for every starter scene and for `metal-m2pro` and
`metal-m2pro-metalrt`. A CPU film that is no longer bitwise identical to the
earlier one, or any practical failure, is a finding to record; nothing is
adjusted.

### Step 6: oracle bundle

```sh
python3 native/oracle/render_oracles.py --bundle native/work/oracles/<run>
```

It writes `manifest.json` (SHA-256 of every file), packs
`bundle/cycles-oracles-macos-<date>.tar.zst`, verifies a fresh extraction
against the manifest, and publishes that extraction as a NEW directory
`native/evidence/cycles-oracles-macos-<date>/`, adding a numeric suffix rather
than touching an existing one. It prints the bundle path, its SHA-256 and the
evidence directory; save that output.

### Step 7: managed build, tests and package

```sh
dotnet restore CodeBrix.Graphics3D.Cycles.slnx
dotnet build --configuration Release CodeBrix.Graphics3D.Cycles.slnx
dotnet test --solution CodeBrix.Graphics3D.Cycles.slnx --configuration Release --no-build
dotnet pack --configuration Release --no-build CodeBrix.Graphics3D.Cycles.slnx
dotnet build --configuration Debug CodeBrix.Graphics3D.Cycles.slnx
dotnet test --solution CodeBrix.Graphics3D.Cycles.slnx --configuration Debug --no-build
```

The build must report 0 warnings. The test project's `NativeHostLibrary`
loads the in-tree host of the platform: on macOS arm64
`native/work/macos/osx-arm64/host/build/lib/libcodebrix_cycles_host.dylib`
(with `codebrix-cycles/source` beside it), on Linux x64 the Linux build. The
tests that need it skip only when it has not been built (the skip reason names
`python3 tools/build_macos.py --jobs 8`). Every test runs on macOS, including
`GpuRenderTests`, where `CyclesBackend.Gpu` resolves to Cycles' Metal device:
the validation scenes and glTF samples, progress and cancellation, device-error
recovery, object edits after a render, passes, and the capability and device
reports. Their films are judged by the reference policy in section 5. Record
the passed, skipped and failed counts, and any skip reasons.

A Release build of the solution also runs the pack driver (MAINTAINER-README.txt,
PACKAGING). It packs the MacOSArm64 package only when
`native/binaries/osx-arm64/provenance.json` exists (it does since the stage of
2026-11-15), so it packs Core, LinuxX64 and MacOSArm64; without that payload it
packs Core and LinuxX64 alone. Delete the `nugets/Release/<version>/`
folders it writes.

**Consumer test of the MacOSArm64 package.** Stage the build of steps 3 and 4 into
a scratch folder (git-ignored; never approved) and pack the family from it:

```sh
python3 native/tools/stage_macos_binaries.py --gate native/work/macos-validation-<n> \
  --oracles native/work/oracles/<run> --output native/work/staging/osx-arm64-<n>
dotnet build build/CodeBrix.Graphics3D.Cycles.Build.csproj -c Release \
  -p:MacOSArm64Payload=native/work/staging/osx-arm64-<n>
```

`package_check.py` must pass and must report the MacOSArm64 package as NOT
APPROVED, NOT PUBLISHABLE. Then make a scratch console app under `native/work/` that
references `CodeBrix.Graphics3D.Cycles.MacOSArm64.ApacheLicenseForever` at the packed
version from a local folder feed (a NuGet.Config with `<clear />` and that folder;
`NUGET_PACKAGES` inside `native/work/`, so the user's package cache is untouched).
It renders a small scene with `CyclesBackend.CpuReference` and with
`CyclesBackend.Gpu` (Metal), and checks that the films are finite and plausible.
Run it for each of:

```sh
dotnet build -c Release && dotnet bin/Release/net10.0/<app>.dll
dotnet run -c Release
dotnet publish -c Release
dotnet publish -c Release -r osx-arm64 --self-contained false
dotnet publish -c Release -r osx-arm64 --self-contained
```

Each with a fresh copy of the app and a fresh `XDG_CACHE_HOME`. In every output
`codebrix-cycles/source/` must sit beside `libcodebrix_cycles_host.dylib`, its files
equal to the stage's `runtime/codebrix-cycles/source`: under
`runtimes/osx-arm64/native/` without a runtime identifier, at the output root with
`-r osx-arm64`; no kernel header may be flattened beside the library. The package's
buildTransitive targets copy the tree there. The self-contained publish needs the
`Microsoft.NETCore.App.Runtime.osx-arm64` runtime pack from nuget.org: record its
version and SHA-512 from the NuGet cache. By default the SDK also fetches the
ASP.NET Core runtime pack for a self-contained app; for a console app,
`-p:DisableTransitiveFrameworkReferenceDownloads=true` avoids that. As a negative
control, remove `codebrix-cycles/` from a copy of one output: Metal must then fail
("Metal kernel sources are missing beside the native library") and the CPU must
still render. Never set `CYCLES_KERNEL_PATH` for this test. Record the layout and
the render results per mode, and delete the `nugets/Release/<version>/` folder.

**Recording the Metal references.** `tests/CodeBrix.Graphics3D.Cycles.Tests/References/metal-osx-arm64/`
holds one reviewed Metal film per GPU test scene (`<name>.rgba.f32`) and
`manifest.json` (SHA-256, length, recording OS and device, library version and
the film's CPU comparison). The recording variable has two settings:

- `CODEBRIX_CYCLES_RECORD_METAL_REFERENCES=1` writes only the names that have
  **no** reference yet. A name that already has one is left alone, film and
  manifest entry, and is judged against it as in a run without the variable.
  This is the setting for a visit that adds scenes or tests:

  ```sh
  CODEBRIX_CYCLES_RECORD_METAL_REFERENCES=1 dotnet test --project tests/CodeBrix.Graphics3D.Cycles.Tests \
    --configuration Release --no-build --filter-class "*GpuRenderTests"
  ```

- `CODEBRIX_CYCLES_RECORD_METAL_REFERENCES=all` re-records every name. Use it
  only when the Cycles revision or the toolchain changes (a new pin), with the
  same command.

Any other value of the variable fails the test rather than being read as off.
To re-record one name (its scene or render settings changed), remove that
name's entry from `manifest.json` and record with `=1`. After either setting,
review every new or changed film and its recorded CPU comparison (`git diff`
of `manifest.json`; with `=1` the diff must show added entries only; a CPU
comparison that grew is a finding to explain before the films are accepted)
and run the tests again without the variable. A test whose film no longer
matches its manifest length fails with a request to record that name again; a
missing reference fails, never skips.

### Step 8: licensing audit

```sh
python3 tools/licensing/audit.py
```

It must pass with the new evidence directory from step 6 in place.

### Step 9: staging (only on the maintainer's decision)

A real stage needs a build made from a clean commit: run steps 2 to 4 on a clean
checkout of that commit, then stage.

```sh
python3 native/tools/stage_macos_binaries.py --gate native/work/macos-validation-<n> --oracles native/work/oracles/<run>
python3 tools/licensing/audit.py
```

The stager never rebuilds: it stages the files the gate and the oracle run
validated. `native/tools/build_cycles_macos.py`
records the commit it built from and the git status of the Cycles-with-Metal
sources (`tools/licensing/metal_sources.py`) in `host/invocation.json` when it
starts and in `host/status.json` when it completes (a `--target` build records no
commit). The stager refuses unless both records name one commit with a clean
status, HEAD descends from that commit with no Cycles-with-Metal source change
since, and the working tree has none. It also refuses while
`native/binaries/osx-arm64/` already holds a payload ("review and remove it
first"); it holds the payload staged on 2026-11-15, which a new stage replaces only after that review. A
committed payload is a reviewed deliverable: replace it only when the maintainer
decides to, after reviewing what changed. When it runs, it copies the host and its
dependency closure (OIDN's core and its CPU and Metal device modules included) into
`runtime/`, `unstripped/` and `symbols/`, removes build-tree rpaths, strips and
ad-hoc signs the runtime copies, writes the dSYM, copies the Metal kernel sources
into `runtime/codebrix-cycles/source`, refuses any file whose name starts with `.`
(such as `.DS_Store`), renders from a temporary copy of `runtime/` alone on CPU and
Metal (the CPU film must equal the oracle run's) and records `provenance.json`,
with that commit as `sourceCommit`. With `--output <git-ignored folder>` it makes
the scratch stage of step 7 instead, which is never approved.

Once `native/binaries/osx-arm64/provenance.json` is present, every pack of the
family includes the MacOSArm64 package. When `package_check.py` reports the
osx-arm64 payload as STALE (a Cycles-with-Metal source changed since its
`sourceCommit`), steps 2 to 4 and this step are run again on a commit that
contains the change.

#### Comparing a fresh build with the committed payload

A build of the same Cycles-with-Metal sources with the same toolchain (CMake 4.2
or newer, section 2) is byte-identical at any checkout path (`native/host/MACOS_ARM64.md`, "Reproducible
builds"), so a committed payload can be checked against its sources by hash,
without restaging:

1. In a clean checkout at any path, check out a commit at which
   `tools/licensing/package_check.py` reports the osx-arm64 payload current (no
   Cycles-with-Metal source changed since its `sourceCommit`). The toolchain must
   be the one `native/binaries/osx-arm64/provenance.json` records under
   `toolchain` (Xcode, SDK, Apple Clang and CMake versions and hashes, and the
   SDK's path, which the dSYM names); another compiler gives other bytes. Leave
   `SOURCE_DATE_EPOCH` unset: the recipe takes it from the newest commit that
   changed a Cycles-with-Metal source, which dates the host library's version.
2. Run steps 2 to 4. The stager needs a passed gate and an oracle run of this
   build; the run may be limited to the scene its standalone render checks
   (`--backend cpu-arm64-macos --scene native/oracle/scenes/starter/diffuse-triangle.json`).
3. Make a scratch stage of the build:

   ```sh
   python3 native/tools/stage_macos_binaries.py --gate native/work/macos-validation-<n> \
     --oracles native/work/oracles/<run> --output native/work/staging/osx-arm64-check
   ```

4. Compare every staged file with the approved payload:

   ```sh
   python3 - <<'EOF'
   import json
   fresh = json.load(open('native/work/staging/osx-arm64-check/provenance.json'))['payloadFiles']
   committed = json.load(open('native/binaries/osx-arm64/provenance.json'))['approvedPayload']
   differ = sorted(n for n in set(fresh) | set(committed) if fresh.get(n) != committed.get(n))
   print(len(committed), 'approved files,', len(differ), 'differ')
   print('\n'.join(differ))
   EOF
   ```

Every file must be identical: the stripped and unstripped libraries, the dSYM
and the kernel sources. Record the output. A difference with the recorded
toolchain is a finding: compare the two files' Mach-O sections and load commands
(`otool -l`) and keep both copies for the record.

## 5. Reference policy and tolerances

- The CPU kernels are the oracle. On this machine the CPU-arm64 films
  (`cpu-arm64-macos`, Apple Clang, plain C++ kernels without sse2neon) are the
  local CPU oracle; on the Linux machine CPU-x64 is the other.
- Both are built at the fixed baseline (native/DEVICE.md, "Fixed-baseline CPU
  oracle"): no FMA contraction (Apple Clang's arm64 default is on; the CMake
  injection passes `-ffp-contract=off`), no reciprocal math, the architecture's
  base level (no `-mcpu`). The build recipe refuses a CPU kernel compile line
  that is not at the baseline, and each oracle `meta.json` records the line
  (`cpuKernelCompile`). The macOS CPU evidence recorded before this rule
  (`native/evidence/cycles-oracles-macos-20261019`) used contraction, so its
  CPU films are not expected to match new ones bit for bit.
- Practical criterion, must pass for every component:
  `abs(a - b) <= 5e-5 + 2e-4 * abs(b)`, with `b` the reference (the earlier
  directory given to `compare.py`).
- Strict diagnostic, reported, never required:
  `abs(a - b) <= 1e-7 + 1e-7 * abs(b)`.
- NaN or Inf, shape or scene mismatches, and films whose bytes differ from
  their recorded SHA-256 always fail.
- Same-host CPU films in the host gate must be bitwise identical to the native
  Session references; Metal films use the practical criterion against them.
- Metal repeat renders are not bitwise identical (film accumulation uses
  atomics); record `repeatMaxAbsDifference`.
- Texture filtering: Metal's hardware bilinear filtering is not bit-exact with
  Cycles' CPU interpolation and can exceed the practical criterion on textured
  scenes (`starter/textured-plane`). The CPU kernels and the Metal backend are
  both gold standards (native/DEVICE.md, "Validation reference policy"): record
  the Metal-versus-CPU numbers per scene as information, never as a failure,
  and never change Metal's sampling to hide them.
- Which film is the authority depends on the device under test. The CPU is the
  authority for the CodeBrix WGSL/WebGPU device, which this repository builds.
  Cycles' own Metal device (osx-arm64) is upstream's validated implementation:
  the managed GPU tests judge a Metal film against the reviewed Metal reference
  recorded for it (`References/metal-osx-arm64`, step 7) with the practical
  criterion, and compare and report the CPU film without requiring a match. A
  Metal render is therefore never failed only for differing from the CPU; a
  Metal film that drifts from its own recorded reference is.
- A scene where two reference backends disagree beyond the practical
  criterion is a finding for the maintainer, never something to resolve by changing
  settings, thresholds or scenes on the Mac.
- Tolerances are never relaxed.
- The glibc device-scene reference flow of the Android and Linux ARM64 WebGPU
  devices does not apply here: this profile has no WGSL kernels.

## 6. Oracle bundle to bring back

Layout of a run directory (and of the bundle and the published evidence
directory), per the oracle output contract:

```
manifest.json                         SHA-256 of every file (written by --bundle)
run.json                              backends, scenes, render seconds, failures,
                                      kernelCompileSeconds, comparisonsPassed
oracle/<scene id>/<backend>/
  film-0.f32, film-1.f32, ...         scene-linear RGBA float32, little-endian,
                                      width*height*4 values, lower-left origin
  meta.json                           scene and film SHA-256, repeat statistics,
                                      render seconds, host library and runner
                                      SHA-256, repository commit and cleanliness,
                                      OS, CPU, GPU, compiler, Xcode, CMake,
                                      CPU kernel compile flags, Metal settings
oracle/<scene id>/<backend>.output.txt   the runner's output
warmup/<backend>/                     the first (kernel-compiling) Metal render
comparisons/<scene id with / as __>.json pairwise compare.py reports
bundle/cycles-oracles-macos-<date>.tar.zst
```

Scenes are `cbcOracleScene` JSON files under `native/oracle/scenes/<family>/`
(`starter/`, `linux-gates/` with its `manifest.json` of scene and pixel-file
hashes). Backend names are `cpu-arm64-macos`, `metal-m2pro` and
`metal-m2pro-metalrt` here, `cpu-x64-linux` and `wgsl-linux-intel` on the
Linux machine.

Bring back:

1. `bundle/cycles-oracles-macos-<date>.tar.zst` and the SHA-256 printed by
   step 6.
2. The published evidence directory `native/evidence/cycles-oracles-macos-<date>/`
   (or its suffixed name) created by step 6.
3. The host gate directory `native/work/macos-validation-<n>/` minus
   `managed-bin/` (built executables are not evidence; record their SHA-256
   from `commands.json` and `results.json` instead).
4. The build records listed in section 3, plus
   `native/work/macos/osx-arm64/host/platform.patch` and the configure and
   build logs under `native/work/macos/osx-arm64/host/`. The repository
   ignores `*.log`; copy each log as `<name>.output.txt` and list the
   renames in the record.
5. The managed build and test output (section 4, step 7).
6. The identity record and the walls (section 7).

Where it goes: the oracle evidence directory from step 6 is already a new
directory. Put items 3 to 6 in ONE new directory, for example
`native/evidence/device-macos-arm64-<date>/`, never inside an existing
`native/evidence/*` checkpoint. Never copy executables or libraries into
evidence; record their SHA-256.

On the Linux machine, the films are compared with CPU-x64 and WGSL films of
the same scenes, rendered there with:

```sh
python3 native/oracle/render_oracles.py --output native/work/oracles/<linux run> \
  --runner native/work/cycles-build/bin/codebrix_cycles_oracle \
  --host-library native/work/cycles-build/lib/libcodebrix_cycles_host.so \
  --backend cpu-x64-linux --backend wgsl-linux-intel
python3 native/oracle/compare.py \
  native/work/oracles/<linux run>/oracle/<scene id>/cpu-x64-linux \
  native/evidence/cycles-oracles-macos-<date>/oracle/<scene id>/cpu-arm64-macos \
  native/evidence/cycles-oracles-macos-<date>/oracle/<scene id>/metal-m2pro \
  native/work/oracles/<linux run>/oracle/<scene id>/wgsl-linux-intel \
  --json native/work/oracles/<linux run>/four-way-<scene>.json
```

The Milestone 1 bench scenes are `native/oracle/scenes/assets/bench_01.json`
and `bench_01-hdri.json`, and the asset they are built from is in the repository
(`native/oracle/scenes/assets/ForestVillage/`, CC0, see its `PROVENANCE.txt`).
Generate the bundle on the Mac with
`python3 native/oracle/scenes/make_bench_bundle.py --output native/work/oracle-assets/bench_01`
(needs .NET and the glTF example tool; the script fails if any generated raw file
differs from `scenes/assets/manifest.json`, in which case copy the verified Linux
bundle directory instead of re-decoding, as `native/oracle/README.md` says) and
render both documents with `--scene` on both machines. No comparator ingests two
whole bundles and produces the four-way table for every scene at once;
`compare.py` works one scene's directories at a time.

## 7. What to record

Identity (save the output in the record directory):

```sh
sw_vers
uname -a
sysctl -n machdep.cpu.brand_string hw.memsize hw.ncpu
system_profiler SPHardwareDataType SPDisplaysDataType
xcodebuild -version
xcode-select -p
xcrun --show-sdk-version
clang --version
cmake --version
python3 --version
zstd --version
dotnet --info
git rev-parse HEAD
git status --porcelain
```

Per step: the exact command, start time, wall seconds, exit status and the
output directory. For the oracle run also `kernelCompileSeconds` per Metal
backend from `run.json`.

Failures: the failing step, the last lines of its `.stderr.txt`, the
`status.json` `error` field, and a reproducer (the exact command and
environment, including any `CYCLES_*` variables). For an oracle scene
failure, the scene id, backend and `<backend>.output.txt`. For a comparison
failure, the `compare.py` JSON (worst pixel, maximum error, practical and
strict counts).

Metal kernel compile diagnostics appear in each `meta.json` `warnings`;
bring them back verbatim.

## 8. Standing rules

- Never add evidence to a frozen checkpoint: every existing
  `native/evidence/*` directory is immutable. New output goes to new
  directories only.
- Never relax a tolerance, edit a film, rerun until a comparison passes, or
  change scenes or Metal settings to make backends agree.
- Never modify the shipped CodeBrix.WebGpu.Native runtime or the pinned
  snapshots under `third_party/`.
- Review the complete list of new and changed paths (`git status --porcelain`)
  after every run; build output under `native/work/` is git-ignored.
- Record every MISSING step that blocked or limited the run.

## 9. Metal comparison: Velvet subnormal paths and Radial Tiling with two sides

This comparison checked two WebGPU-device behaviours against the Apple Silicon Metal build: the Velvet subnormal
rule and the refusal of Radial Tiling with two sides and `0 < roundness < 1` (both settled by its first run, recorded in
`native/evidence/cycles-oracles-macos-metal-comparison-20261031/`; native/DEVICE.md open items 29 and 30). Repeat it when either behaviour changes. Inputs and the
Linux x64 references are frozen in `native/evidence/metal-comparison-linux-x64-<date>/` (its README explains both
questions). Build first as in sections 3 and 4 (steps 1-2) at the checked-out commit.

1. Render the comparison scenes with the three macOS backends (zsh: build the `--scene` list as an array):

   ```sh
   bash -c 'E=native/evidence/metal-comparison-linux-x64-<date>; scenes=(); for f in $E/scenes/*.json native/oracle/scenes/bsdf/velvet.json; do scenes+=(--scene "$f"); done
   python3 native/oracle/render_oracles.py --output native/work/oracles/metal-comparison-<run> \
     --runner native/work/macos/osx-arm64/oracle-build/codebrix_cycles_oracle \
     --host-library native/work/macos/osx-arm64/host/build/lib/libcodebrix_cycles_host.dylib \
     --backend cpu-arm64-macos --backend metal-m2pro --backend metal-m2pro-metalrt "${scenes[@]}"'
   ```

2. Velvet (`velvet-subnormal`, `bsdf/velvet`):
   - Compare each Metal film with `cpu-x64-linux/` and `cpu-x64-linux-ftz/` of the evidence folder and with
     `cpu-arm64-macos`: `python3 native/oracle/compare.py <reference backend dir> <candidate backend dir> --json <out>`;
     record practical failures, strict differences and maxima.
   - The decisive observation is kernel-level: does Metal flush subnormal floats in the velvet chain? With the
     inputs of `probes/velvet_chain.c` (sigma 0.3), does `expf(-87.1811905)` come out as 1.37306174e-38 on Metal, and
     is the BSDF value 9.97e-37 (CPU-like) or 0 (flushed)? Answer it with a small Metal compute probe compiled with
     `fastMathEnabled = YES`, the option pinned Cycles uses, and once with fast math off. Record both results, the
     Metal Shading Language version and the `MTLCompileOptions` the Cycles build passes.
3. Radial Tiling (`radial-sides2-*`, control `radial-sides3-r0.5`):
   - Record whether the Metal build renders or refuses each scene (only the WebGPU device has the refusal).
   - For each rendered scene compare the Metal films with `cpu-x64-linux/` and with `cpu-arm64-macos`: practical
     failures, strict differences, maxima, and any NaN or Inf values. The WebGPU device on Linux renders roundness 0
     and 1 and refuses 0.3, 0.5 and 0.75 (`wgsl-linux-intel/` in the evidence folder).
4. Add the run as a new folder `native/evidence/cycles-oracles-macos-metal-comparison-<date>/` (the oracle films,
   `run.json`, the comparison JSON files, the probe source and its output, and a README with the observations of
   steps 2 and 3). Never write into the frozen input folder.
