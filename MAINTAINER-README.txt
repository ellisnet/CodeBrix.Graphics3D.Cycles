================================================================================
MAINTAINER-README: CodeBrix.Graphics3D.Cycles
Notes for people and agents MAINTAINING this repository - not for package
consumers
================================================================================

If you are CONSUMING the NuGet package, stop reading and open AGENT-README.txt
instead. Everything below is about the repository itself: its standing
instructions, how it is laid out, how the native host and the .NET library
build, how they are tested, how the package is produced, and the conventions
the source follows.


********************************************************************************
*** IMPORTANT - WINDOWS AND MACOS BUILD HOSTS: READ BEFORE YOUR NEXT BUILD ***
********************************************************************************
OpenImageDenoise (OIDN) is now part of every RID's build. On every Windows
(win-x64, win-arm64) and macOS (osx-x64, osx-arm64) build host, before the
next build:

  1. Get ISPC 1.30.0 for THAT host (the official release archive from
     github.com/ispc/ispc/releases; build-time only, never shipped) and set
     CODEBRIX_ISPC to its ispc executable, or put ispc on PATH. The build
     refuses any other ISPC version. See "ISPC 1.30.0" under BUILDING.
  2. DELETE any old copied Cycles source folder left from an earlier build:
       native/work/windows/<rid>/host/cycles-source
       native/work/macos/osx-arm64/host/cycles-source
       native/work/macos/osx-x64/host/cycles-source
     The osx-arm64 recipe replaces a copy that predates the pinned import, and
     the others no longer read one; deleting them only frees the disk.
  3. Do a FULL dependency rebuild for that host (the dependency prefixes from
     earlier builds are stale), then build Cycles as usual.

THE PINNED CYCLES SOURCE IS NOW THE RELEASED CYCLES v5.3.0 (revision
b3f6262640f1a2f2d10b55b6ffccbf310ce0f981). On every Windows and macOS build
host, and for the Linux ARM64 and Android builds, before the next build:

  4. Nothing of an earlier host build may be reused: delete
       native/work/windows/<rid>/host/
       native/work/macos/osx-arm64/host/
       native/work/macos/osx-x64/host/
       native/work/linux/linux-arm64/host/
       native/work/android/<rid>/host/
     (build trees, generated overlays and any copied Cycles source). The
     dependency snapshots (third_party/deps) did not change with the re-pin, so
     a dependency prefix built after step 3 above stays valid.
  5. The payloads native/binaries/osx-x64, win-x64 and win-arm64 were
     REMOVED: they were built from the previous pinned revision. linux-x64 is
     present, and osx-arm64 is present again: restaged on 2026-11-15 from the
     v5.3.0 build of commit 24b74e095f5f1f4526e095e7ac4ad6dfff62bb4c, validated on
     an Apple Silicon Mac (native/evidence/device-macos-arm64-20261115/). A
     platform's payload comes back when that platform has been rebuilt,
     validated and restaged on its own machine (native/binaries/README.md;
     PACKAGING, "Adding a platform").
  6. Built and validated on v5.3.0: Linux x64, osx-arm64 (2026-11-13 and
     2026-11-15: host gate, managed tests, oracle corpus on CPU-arm64, Metal and
     MetalRT; native/evidence/device-macos-arm64-20261115/ and
     cycles-oracles-macos-20261115/) and the Linux ARM64 CPU oracle (Debian arm64
     container; native/evidence/linux-arm64-cpu-oracle-20261113/ and -20261115/).
     The Metal reference films of the managed tests
     (tests/CodeBrix.Graphics3D.Cycles.Tests/References/metal-osx-arm64) were
     recorded again from v5.3.0 builds. None of the other recipes has been built
     or run on v5.3.0: every film, reference, hash and result recorded for those
     platforms belongs to the previous revision and is void as evidence, and
     their oracle films under native/evidence/ and device-gate exchange records
     are recorded again as part of their first run. The CPU oracle's films
     changed with the pin, so old and new films must never be compared.
  7. osx-arm64 only: the overlay now holds one header that is also in the
     Metal kernel include closure (util/types_gpu_compressed.h). The recipe
     accepts it only after proving that it is the pinned text plus one
     recorded addition that is inert in this profile (native/host/MACOS_ARM64.md, "Overlay files in the Metal kernel
     closure"); the Metal kernels are still compiled from the pinned files.
     Built and validated on a Mac (2026-11-13 and 2026-11-15): kernel-sources.json
     lists exactly that header under overlaidInClosure.
********************************************************************************


STANDING INSTRUCTIONS
=====================
These apply to every person and agent changing this repository. Read them
before anything else.

- Use exactly `Copyright (c) 2026 Jeremy Ellis and contributors` for original
  contributions; preserve required third-party copyright and license notices.
- Never import code or dependencies incompatible with the repository's Apache 2.0
  license. Verify compatibility and required attribution before importing any new
  source; availability or a passing build is not license clearance.
- Maintain the root `THIRD-PARTY-NOTICES.txt` when adding or upgrading imported
  code or dependencies. Record origins, pinned revisions, license/notices and
  how the code is used. Tell the maintainer immediately about licensing that
  conflicts with, or is not established as compatible with, the intended Apache
  2.0 release.
- Independent replacements for excluded atomic headers and build helpers are
  explicitly authorized by the maintainer. Implement from required APIs and behavior, never
  by editing, translating or paraphrasing excluded implementation bodies.
  Preserve the existing rendering functionality and immutable historical evidence.
- All renderer, dependency and WGSL translation implementation sources needed
  for a build must be pinned, license-reviewed snapshots in this repository.
  Compilers, platform SDKs/toolchains and the unchanged shipped
  CodeBrix.WebGpu.Native package are agreed external inputs. Do not make builds
  depend on personal ClaudeHome checkouts or fetch source during configuration.
  Verify a fresh-checkout build and preserve the full nine-RID objective.
- When native RID deliverables are produced for .NET 10 assemblies/NuGet,
  preserve the intentional platform binaries in Git, including applicable
  unstripped binaries and debug symbols. Use `native/binaries/<rid>/` with
  runtime, unstripped and symbols subdirectories and reviewed provenance/hashes.
  Ordinary build intermediates remain ignored.
  Exception for now: native/binaries/linux-x64/unstripped/ is git-ignored while the
  library is a work in progress, and is added with the final payload.
- Build and test only with the package versions the project files name, and keep
  those at the newest published release (never a preview). An old version stays
  only in records of past runs. See "UPDATING A NUGET PACKAGE".


PURPOSE AND SCOPE
=================
This repository produces a family of NuGet packages at one version:

    PackageId:  CodeBrix.Graphics3D.Cycles.Core.ApacheLicenseForever
                (the managed assembly, no native binaries)
    PackageId:  CodeBrix.Graphics3D.Cycles.<Platform>.ApacheLicenseForever
                (one platform's native binaries; see PACKAGING)
    Assembly:   CodeBrix.Graphics3D.Cycles
    Namespace:  CodeBrix.Graphics3D.Cycles (sub-namespaces Rendering,
                Diagnostics, Nodes, Generated.*, Interop, Color)
    Project:    src/CodeBrix.Graphics3D.Cycles/CodeBrix.Graphics3D.Cycles.csproj
    License:    Apache-2.0
    Consumer documentation: AGENT-README.txt (repo root)

The Core package is a .NET 10 ownership, marshalling and typing layer over the
native Cycles scene host built from this repository (native/host): a typed
facade (CyclesScene), an object model generated from the native registry, and
a public low-level interop tier (CyclesHost, Interop.CyclesAbi, Interop.Native). The native host
renders with a new WebGPU backend, using the unchanged binaries shipped by
CodeBrix.WebGpu.Native, or with the explicit CPU reference backend; the
osx-arm64 profile uses the native Metal device. The GPU backend is fixed per RID:

    macOS on Apple Silicon (osx-arm64)     Cycles' own Metal device
    macOS on Intel (osx-x64)               WGSL on WebGPU
    win-x64/arm64, linux-x64/arm64/riscv64,
    android-arm64/x64                      WGSL on WebGPU

The goal is full Cycles parity on all nine RIDs: through the WGSL device on the
eight WebGPU RIDs, and through Cycles' unchanged Metal device on osx-arm64. The
target is stock Cycles-with-Metal as in Blender, minus OSL, OpenVDB/NanoVDB,
OpenSubdiv and USD/Alembic/Hydra (docs/PARITY.md). How far the WGSL device has
come: docs/PARITY.md "Parity estimate" (implementation coverage of the target,
by family); what the device and the host still refuse, each by name:
AGENT-README.txt "RENDER-TIME REJECTIONS", which the capability report states
in the same words (CapabilityReportTests compares them), and native/DEVICE.md
"Open device items" for every refusal that is not permanent. Linux x64 is the
platform validated in full (native/evidence); the other RIDs are built from the
same source and are not being validated at present.
Neither the native host nor the package is a production release yet.

The library handles raw pixel buffers only. All image file encoding and
decoding belongs to CodeBrix.Imaging; never add image codecs here. The library
references CodeBrix.Imaging for its view-transform types only
(FilmBuffer.ToSceneLinearFilm and the OpenColorIO colour-management provider in
src/CodeBrix.Graphics3D.Cycles/ViewTransforms/); the provider stays
self-contained there, beside the Color/ wrapper it is built on, so a later
split into a separate package is a move.


REPOSITORY LAYOUT
=================
This repository holds both the .NET packages and the native renderer they drive.
Only the first two folders below are .NET family-standard; everything else is
the native source, its build and licensing tooling, and the evidence and
research that back it.

    build/                                the pack driver, the pack shim, the
                                          platform nuspecs and the MacOSArm64
                                          package's buildTransitive targets (nuget/)
    nugets/                               ignored pack output
    src/CodeBrix.Graphics3D.Cycles/       the library project (the Core package)
      CyclesScene.cs                      the typed facade entry point
      CyclesHost.cs                       the by-name host (low-level tier)
      CyclesException.cs, NativeFailure.cs  the exception types
      CyclesImage.cs, CyclesVersion.cs,   facade value types and enums
      CyclesBackend.cs, Transform3x4.cs,
      NativeStatus.cs, ValueKind.cs,
      PropertyFlags.cs
      Backend.cs, Node.cs, Image.cs,      the original public value types and
      PropertyInfo.cs, AttributeValue.cs, enums, one per file, in the root
      AttributeDomain.cs,                 namespace (the host-gate fixtures
      AttributeFlags.cs, ImageFormat.cs,  bind to them; keep them in place)
      PipelineTier.cs,
      PipelineTierFlags.cs
      Rendering/                          RenderSettings, FilmBuffer,
                                          RenderProgress, RenderStage,
                                          RenderPass
      Diagnostics/                        ICapabilityReport, CapabilityReport
      Color/                              ColorConfiguration, ColorProcessor and
                                          their value types (display/view
                                          transforms over the native host's
                                          OpenColorIO; provisional)
      Nodes/                              hand-written bases of the generated
                                          model (CyclesNode, ShaderGraphNode),
                                          ShaderInput/ShaderOutput and the
                                          catalogue record types
      Generated/                          GENERATED - never edit by hand (see
                                          GENERATED OBJECT MODEL): registry.json
                                          (the generator input), NodeType.cs
                                          and Scene/, Geometry/, Lights/,
                                          Shaders/ (one class per node type)
      Interop/Native.cs                   the public raw P/Invoke declarations
                                          and ABI structures
      Interop/CyclesAbi.cs                the public status-code layer, one
                                          method per C function
      InternalsVisibleTo.cs               grants the .Tests project access

    tests/CodeBrix.Graphics3D.Cycles.Tests/
                                          the xUnit v3 tests (see TESTING)

    native/                               the native renderer. host/ is the
                                          maintained C scene host
                                          (cycles_host.h is the ABI the managed
                                          wrapper binds to); cycles/, src/,
                                          include/ and shaders/ hold the WebGPU
                                          device, the WGSL kernels and their
                                          gates; oracle/ the independent
                                          reference-render runner; tests/ the
                                          native test drivers and host fixtures;
                                          tools/ every build and validation gate
                                          script; manylinux/ the Linux x64 build
                                          container (BUILDING); binaries/<rid>/ the reviewed,
                                          intentionally versioned RID payloads;
                                          evidence/ immutable gate records;
                                          work/ ignored build output.
    third_party/                          pinned, license-reviewed source
                                          snapshots (the filtered Cycles
                                          snapshot and every native dependency),
                                          their manifests, hashes and license
                                          texts. Never edit by hand.
    tools/                                the native build and licensing
                                          tooling: build.py (Linux x64),
                                          build_android.py,
                                          build_linux_arm64.py,
                                          build_windows (dependencies/
                                          build_windows.py with
                                          windows_toolchain.py,
                                          windows_sources.py and
                                          windows_dxc.py; Windows-only
                                          build helpers in
                                          dependencies/windows/),
                                          build_macos.py, the source verifiers
                                          (cycles_source.py,
                                          arm_math_source.py,
                                          native_dependencies.py), dependencies/
                                          (dependency build recipes), licensing/
                                          (audit, notices generator, import and
                                          binary audits), compatibility/ (the
                                          compatibility inventory generator and
                                          its guard tests), managed/ (the typed
                                          model generator, generate_model.py)
      tools/hosttests/                    the host-gate fixture applications
                                          (see HOST-GATE FIXTURES)
      tools/gltf/CycleGltfRender/         the glTF example client
                                          (CodeBrix.Graphics3D.Cycles.GltfRender,
                                          in the solution's Tools folder, not
                                          packable; see EXTRAS-README.txt)
    compatibility/                        the machine-readable Cycles
                                          compatibility inventory (JSON)
    parity/, prototype/, research/        the parity harness, the original
                                          scene-to-image prototype and the
                                          feasibility research, each with its
                                          own retained evidence
    docs/                                 maintainer documents that are not
                                          part of the family root set:
                                          PARITY.md (the parity ledger),
                                          RELEASE-LICENSE-PLAN.md (publication
                                          and license readiness) and the
                                          per-platform test procedures
                                          TESTING-MACOS-ARM64.md,
                                          TESTING-MACOS-X64.md,
                                          TESTING-LINUX-ARM64.md,
                                          TESTING-LINUX-ARM64-ORACLE.md and
                                          TESTING-WINDOWS-X64.md

    NOTICE                                generated Apache-2.0 NOTICE file
    THIRD-PARTY-NOTICES.txt               generated by
                                          tools/licensing/notices.py from
                                          third_party/dependencies.json;
                                          never hand-edit it (regenerate, then
                                          run the --check form)
    global.json                           selects the Microsoft.Testing.Platform
                                          test runner; pins no SDK
    CodeBrix.Graphics3D.Cycles.slnx       the solution. Its Solution Items
                                          folder carries .gitignore,
                                          AGENT-README.txt, EXTRAS-README.txt,
                                          global.json, icon-codebrix-128.png,
                                          LICENSE,
                                          MAINTAINER-README.txt,
                                          README-INDEX.txt, README.md and
                                          THIRD-PARTY-NOTICES.txt; its Tests
                                          folder holds the test project

The 8 AI-agent pointer files (AGENTS.md, CLAUDE.md, .clinerules, .cursorrules,
.cursor/rules/agent-readme.mdc, .windsurfrules, .github/copilot-instructions.md,
.junie/guidelines.md) are byte-for-byte copies of the family canonical set and
point at README-INDEX.txt. Do not customize them; repository-specific standing
instructions live in this file.


MAP OF THE NATIVE DOCUMENTATION
===============================
    native/host/README.md         the maintained scene host, its C ABI, the
                                  Linux build and the host gate
    native/host/LINUX_ARM64.md    the Linux ARM64 cross-build and validation
    native/host/MACOS_ARM64.md    the osx-arm64 Metal product profile
    native/README.md              the batched native WebGPU backend and the
                                  current integrated support and limits
    native/DEVICE.md              the registered Cycles device and wavefront
                                  scheduler: camera entry, closest
                                  intersection and shader queues, background
                                  and film, SVM world and surface shaders,
                                  surface shader data, the complete native
                                  scheduler render, resident and file images,
                                  normal maps and tangents, device tiers
    native/oracle/README.md       the oracle reference-render runner
    native/binaries/README.md     the versioned RID deliverables
    docs/PARITY.md                the parity ledger and remaining work
    docs/RELEASE-LICENSE-PLAN.md  publication and license readiness
    docs/TESTING-MACOS-ARM64.md   test procedure for Apple Silicon Macs: the
                                  Metal product binary, the macOS host gate
                                  and the CPU-arm64 and Metal oracle bundle
    docs/TESTING-MACOS-X64.md     test procedure for Intel Macs: WGSL on the
                                  shipped runtime's Metal route
    native/host/WINDOWS_X64.md    the win-x64 and win-arm64 recipes and
                                  decisions (Direct3D 12 with DXC, Vulkan
                                  opt-in, clang-cl, hybrid C runtime)
    docs/TESTING-WINDOWS-X64.md   test procedure for Windows x64 and ARM64:
                                  WGSL on Direct3D 12 and Vulkan
    docs/TESTING-WINDOWS-ARM64.md the win-arm64 device run from the staged
                                  payload
    docs/TESTING-LINUX-ARM64.md   test procedure for the Raspberry Pi 5: WGSL
                                  on the V3D GPU and the glibc ARM64 reference
    docs/TESTING-LINUX-ARM64-ORACLE.md
                                  the Linux ARM64 CPU oracle corpus in a
                                  Debian arm64 container on an Apple Silicon Mac
    compatibility/README.md       the compatibility inventory and its checks
    prototype/README.md           the native scene-to-image prototype
    parity/README.md              material tests, real-model renders, multi-
                                  bounce, camera/sampling and finite-light work
    parity/ASSETS.md              the real-model corpus
    research/FEASIBILITY.md       kernel research and feasibility findings
    tools/licensing/ATOMIC-CONTRACT.md
                                  the independent atomic replacement contract

Evidence READMEs under native/evidence/, parity/evidence/, prototype/evidence/
and research/evidence/ are immutable records. Some of them link to PARITY.md and
RELEASE-LICENSE-PLAN.md at the repository root, where those files lived when
the evidence was captured; they are deliberately not rewritten (the files are
now under docs/). The per-folder THIRD-PARTY-NOTICES.txt files under native/,
parity/ and research/ (and therefore the generated root notices) still name
"../RELEASE-LICENSE-PLAN.md" in plain text; they are hash-pinned license texts
and change only through the license review that updates their pinned hashes.


BUILDING
========
The Linux x64 native build is the container build: it runs in the digest-pinned
manylinux build container of native/manylinux/ (Containerfile.x86_64, pins.env,
build.sh, container-build.sh), on the Linux x64 machine, from the repository
root:

    native/manylinux/build.sh all --jobs 12

The first run makes the derived image codebrix-cycles-build-x86_64: the
quay.io/pypa/manylinux_2_28_x86_64 base at the digest in pins.env, labelled,
with nothing installed (AlmaLinux 8.10, GCC 14.2.1 from gcc-toolset-14, binutils
2.41, glibc 2.28, CMake 4.4.0, GNU Make 4.2.1, Python 3.12; the image build
checks these versions). Making the image is the only step that may use the
network (pulling the base image when it is not local). The script then generates
the WGSL overlay on this machine (below) and runs the build in the container
with --network none: the checkout mounted read-write at the fixed path /src, the
unchanged CodeBrix.WebGpu.Native package mounted read-only at its own NuGet cache
path, ISPC taken from native/work/tools/ispc (pinned by SHA-256 in pins.env). It
builds the pinned dependency snapshots in third_party/deps
(tools/dependencies/build.py), then the Cycles host, the oracle runner and every
gate and test program (native/tools/build_cycles.py --target all). The build
trees land in native/work/ as before (dependencies/, cycles-build/,
cycles-overlay/, cycles-registration.patch, cycles-build.json), owned by the
calling user. The host library lands at
native/work/cycles-build/lib/libcodebrix_cycles_host.so. glibc 2.28 is the floor
of everything the build links (Debian 10, Ubuntu 20.04, RHEL 8 or newer; not
validated there); the staging step measures and records it.

`python3 native/tools/build_cycles.py --jobs 6 [--target T ...]` and
`python3 tools/dependencies/build.py --jobs 6`, run on this machine, hand the
same build to the container (build.sh cycles / build.sh dependencies), so every
tool that builds (the gates without --skip-build, host_gate.py, the staging
step) builds there. `--target all` builds every gate and test program. An
up-to-date tree rebuilds nothing. A gate run with --skip-build builds nothing:
the gates that run the replay tool stop at once when a program they need was
never built in the checkout, naming each one and the command that builds it
(require_built in native/tools/device_gate.py; mnee_gate.py has its own copy).
The CMake build tree names /src, so
`cmake --build native/work/cycles-build` works only in the container
(`native/manylinux/build.sh run cmake --build native/work/cycles-build ...`);
use build_cycles.py.

The WGSL overlay (native/work/cycles-overlay, the shader text compiled into the
host) needs Clang for its AST translation, so it is generated on this machine
(`python3 native/tools/build_cycles.py --overlay-only`, which build.sh and a
host-side build_cycles.py run first) and handed in. The build tree runs
`build_cycles.py --overlay-check` in the container before every build: it
regenerates the overlay into a scratch folder from its own cached translation,
compares it file by file with the handed-in overlay and refuses to build when it
is stale, so a build never compiles shader text older than native/shaders. The
overlay holds no checkout path, so it is the same in every checkout.

The build trees run on this machine directly, with no /src: their run paths are
$ORIGIN-relative within native/work/ plus the WebGPU runtime package's own path,
so the gates, render_oracles.py, host_gate.py, the oracle runner and the managed
tests use native/work/... as before. Compiled-in source paths (__FILE__ in
diagnostics) name /src/...; nothing reads them at run time. tools/build.py also
builds the prototype parity programs (prototype/work/cycles-build) and the early
standalone WebGPU backend (native/work/linux-x64) with this machine's own
toolchain; they are development programs, not product binaries, and the
validation tools do not use them.

The CPU device in that library is the oracle every GPU result is judged
against, so it is built at a FIXED arithmetic baseline, never tuned to the build
machine: Cycles' SSE4.2 kernels only (WITH_CYCLES_NATIVE_ONLY off, Cycles' AVX2
and F16C probes recorded as absent, so no -march=native and no AVX2/FMA kernel),
and no floating-point contraction or reciprocal math (native/tools/
inject_cycles.cmake passes -ffp-contract=off -fno-reciprocal-math after Cycles'
own -ffp-contract=on -freciprocal-math, for every Cycles and CodeBrix
translation unit). Reasons: the Macs and the Raspberry Pi compare against this
oracle, so it must not depend on the machine that built it, and it must be the
arithmetic the WGSL device and the gates' reference programs model (the WGSL
reproduces the SSE4.2 grouping with contraction-proof sums). The pinned source
is not edited. build_cycles.py refuses a CPU kernel compile line that is not at
the baseline and records it in native/work/cycles-build.json
("cpuKernelCompile"); native/cycles/cpu_arithmetic.cpp, compiled with the
kernels' flags, refuses an x86-64 build with AVX/FMA or reciprocal math and
states the arithmetic in the capability report; oracle runs record the compile
line in meta.json. The Linux ARM64 and macOS recipes apply the same rule (ARM64:
the architecture's base level, no -march/-mcpu; macOS: UNTESTED). Android's
on-device CPU is a diagnostic, but its builds use the same no-contraction,
no-reciprocal-math rule, because the same code prepares the scene its GPU
renders. Films made before the
fixed baseline (frozen evidence) came from -march=native builds with contraction
and are not comparable bit for bit (native/DEVICE.md, "Fixed-baseline CPU
oracle"). Build outputs stay in
ignored work directories. Python 3, CMake, Make, a C/C++20 toolchain and Clang
(for the AST translation) are external build tools, as is ISPC (below); NASM is optional (JPEG SIMD;
the verified build uses the scalar fallback). The unchanged
CodeBrix.WebGpu.Native.MitLicenseForever package (the exact version the project
files pin; "UPDATING A NUGET PACKAGE") must be in the normal NuGet cache or at
CODEBRIX_WEBGPU_PACKAGE, including its original archive for integrity
verification. Source fetches and sibling implementation checkouts are never
build inputs.

Every Cycles feature the WebGPU (WGSL) build turns on is turned on for every
RID that build targets, without exception; a feature is never enabled for only
some RIDs. The backend choice is not a feature: osx-arm64 builds Cycles' Metal
device, every other RID the WebGPU device. Build scripts must therefore carry
identical WITH_CYCLES_* feature switches, apart from the device switches.

Open Image Denoise (third_party/deps/oidn, a reviewed source snapshot of the
release archive) is built with the other dependencies on every RID, under the
OIDN build conditions of docs/RELEASE-LICENSE-PLAN.md: its CPU device
everywhere, its Metal device on osx-arm64 only, the CUDA, HIP and SYCL devices
explicitly off, no apps, no bundled dependencies (oneTBB is the reviewed
snapshot). Every Cycles build script sets WITH_CYCLES_OPENIMAGEDENOISE ON and
WITH_CYCLES_PATH_GUIDING OFF explicitly. The weights of OIDN's RT filter (the
only filter Cycles creates, baking included) are compiled into its core
library (about 44 MB); OIDN_FILTER_RTLIGHTMAP is OFF on every RID, so the
lightmap weights are not built (they stay in the reviewed snapshot). The
core library loads its device modules (libOpenImageDenoise_device_cpu, plus
_metal on osx-arm64) at run time from its own directory, so they are not in the
host's link closure: every staging step must copy them beside the core library.
Android builds use unversioned file names (libOpenImageDenoise.so, _core.so,
_device_cpu.so).

Embree (third_party/deps/embree, a reviewed source snapshot of the 4.4.1
release archive) is built with the other dependencies on every RID, under the
Embree build conditions of docs/RELEASE-LICENSE-PLAN.md: a static library
(libembree4 plus its SSE4.2/AVX/AVX2 kernel libraries on x86-64, NEON on ARM64,
and its lexers/math/simd/sys/tasking libraries) with oneTBB as its tasking
system, SYCL, ISPC and tutorials explicitly off. Every Cycles build script sets
WITH_CYCLES_EMBREE ON with EMBREE_ROOT_DIR at the dependency prefix; Embree is
linked into the native host, so there is no extra library to stage. Upstream
Embree configures headers into its source tree; the snapshot's recorded
CMakeLists.txt adaptation writes them to the build tree, so a dependency build
leaves third_party/deps/embree unchanged (dependency_sources.py verify). The CPU
reference backend and the CPU oracle keep Cycles' BVH2 (the host sets it); the
Embree CPU backend (CBC_HOST_CPU) leaves the layout to Cycles; the two do not
agree bit for bit, a documented deviation (native/DEVICE.md, open item 46).
Android is not officially supported upstream: the android-arm64 and android-x64
hosts build with it on the pinned NDK, and so does the linux-arm64 cross build;
the macOS and Windows recipes are wired and not yet compiled. A source copy made
before a change to the pinned Cycles import (native/work/linux/linux-arm64/host/
cycles-source, native/work/android/<rid>/host/cycles-source) is removed by its
recipe, which says so and makes a new one.

ISPC 1.30.0 (Intel's Implicit SPMD Program Compiler, BSD-3-Clause) is a
build-time prerequisite on every build host: it compiles OIDN's CPU kernels and
is never shipped. Use the official release archive of that version for the
build host from github.com/ispc/ispc/releases (Linux x86_64:
ispc-v1.30.0-linux.tar.gz, which also compiles for aarch64, so it serves the
Linux ARM64 and Android ARM64 cross builds; the macOS and Windows archives of the
same release on those hosts; a native Linux ARM64 build, on the Raspberry Pi 5 or
in the Debian arm64 container of docs/TESTING-LINUX-ARM64-ORACLE.md, runs ISPC on
aarch64 and needs ispc-v1.30.0-linux.aarch64.tar.gz). Set CODEBRIX_ISPC to its bin/ispc executable, or
put ispc on PATH; tools/dependencies/build.py refuses any other version. Windows (win-x64 and win-arm64, both built on an x64 Windows
machine with Visual Studio's clang-cl) is described in native/host/WINDOWS_X64.md:
`python -I -X utf8 tools/dependencies/build_windows.py --rid <rid>`, then
`python -I -X utf8 native/tools/build_cycles_windows.py --rid <rid>`.
The Windows and osx-x64 payloads are NOT in native/binaries/ at present: they
were built from the previous pinned Cycles revision and were removed with the
re-pin to Cycles v5.3.0 (see the note at the top of this file). The osx-arm64
payload is staged again (2026-11-15, from the validated v5.3.0 build of commit
24b74e09; native/host/MACOS_ARM64.md).
The rest of this paragraph is each platform's last validated state at the
previous revision, and what its payload looks like once it is staged again.
Both reviewed Windows payloads are staged in native/binaries/<rid>/ with the
same layout (runtime/, symbols/, tests/, provenance.json). win-x64 is
validated (host gate on Direct3D 12 and Vulkan, managed tests, oracle corpus);
on Intel GPUs with Direct3D 12 it relies on the driver workaround
intel-d3d12-shader-cache (native/host/WINDOWS_X64.md, "Driver workarounds";
docs/TESTING-WINDOWS-X64.md, W1).
The osx-x64 payload (built and validated on an Intel Mac, 2026-10-26: host gate
with driver coverage, managed tests, oracle corpus) is staged in
native/binaries/osx-x64/ (runtime/, unstripped/, symbols/, provenance.json); on
Intel GPUs through Metal it relies on the driver workaround
intel-metal-surface-workgroup (docs/TESTING-MACOS-X64.md, M2), and the host
turns on the runtime's IEEE floating point for Metal (M1; runtime 1.0.300.210).
The Intel Mac mini (2018) is a REFERENCE DEVICE (native/DEVICE.md, "Reference
devices and the publish rule"): every host-gate step, device gate, oracle and
bench scene and managed test must pass there, judged against the Linux x64 glibc
reference, or its platform package is not ready to publish. The Apple Silicon Mac mini
(M2 Pro) is the Metal comparison device, not a WGSL reference device.
LINUX X64 REFERENCE: the Linux x64 binaries are built in the manylinux
container (native/manylinux, above), and rendered and judged only on the
dedicated Linux x64 machine; Linux x64 and Android testing and validation are
done on that machine ONLY, and every Linux x64 reference other platforms compare
against comes from it:
the newest native/evidence/linux-x64-reference-<date>/ (now
linux-x64-reference-20261114, recorded by the first full pass on Cycles v5.3.0
(native/DEVICE.md, "First full pass on Cycles v5.3.0"): the oracle and bench
films and the host gate. Four further items are either supplied by 20261114
or have NOT been re-made on Cycles v5.3.0:
overlay hashes: supplied by 20261114; libm record: supplied by 20261114; host-gate reload rounds: supplied by 20261114 as a list of file hashes; managed reference films: NOT re-made.
Where an item is not re-made, its copy in linux-x64-reference-20261101 is of
the previous pinned Cycles revision and is no reference for the current
source). linux-x64-reference-20261107 and linux-x64-reference-20261101 were
recorded at the previous pinned Cycles revision: the CPU oracle's films
changed with the re-pin to Cycles v5.3.0, so they are records of that revision
and must never be compared with films of the current source. Device-gate exchanges of the
devices without a Linux x64 side (Windows, the Intel Mac, the Raspberry Pi) run
as the two-visit hand-off of native/tools/reference_exchange_handoff.py
(docs/TESTING-WINDOWS-ARM64.md, "Device-gate exchange with the Linux x64
machine"). The Docker route (native/evidence/linux-x64-docker-reference-20261027/,
native/tools/macos_x64_reference_exchange.py, native/tools/linux_reference/) is
the 2026-10-27 record and is not used for new evidence.
win-arm64 is cross-compiled and NOT YET VALIDATED: its provenance.json records
validation.status "pending-device". The first device run (Qualcomm Adreno 680,
Direct3D 12) passed the host gate but found driver problems in some scenes
(docs/TESTING-WINDOWS-ARM64.md, F1, F3, F4); the next device run uses the
opt-in diagnostics described in native/host/WINDOWS_X64.md ("Diagnostics for
driver problems"), which gates never accept as validation.
Android, Linux ARM64 and osx-arm64 recipes are described in
native/host/README.md, LINUX_ARM64.md and MACOS_ARM64.md.

Copying container-built trees into another checkout (native/work/dependencies,
cycles-build, cycles-overlay, cycles-registration.patch, cycles-build.json and
tools/ispc) needs no re-rooting: every checkout is /src in its own container,
and the run paths are relative. Copy them with their modification times
(cp -a); a no-op build then compiles nothing, and the next build checks the
overlay against the new checkout's sources. The re-rooting below is for trees
configured at a different checkout root (built outside the container).

Reusing a copied build tree (lane worktrees seeded with another checkout's
native/work/cycles-build, prototype/work/cycles-build or
native/work/android/<rid>/host/build, together with the generated overlay and
dependency prefix next to them): pass --rebase-build-tree to tools/build.py,
native/tools/build_cycles.py, prototype/tools/build_host.py or
native/tools/build_cycles_android.py (tools/rebase_build_tree.py does the work).
It reads the old checkout root from CMakeCache.txt, moves the object folders
CMake names after absolute source paths, rewrites the old root in every text
file of the tree and in the referenced generated inputs under work/ (keeping
their modification times), gives every referenced source, header, CMake file
and library the modification time of the same file in the old checkout when
the two are byte-identical (the old checkout must still exist; it is read
only), then configures and builds as usual and checks that no build file still
names the old root and that every compiled source is under this checkout.
Files that differ from the old checkout rebuild, with everything that depends
on them; an unchanged tree rebuilds nothing and produces byte-identical
binaries. A copy that was already stale in the old checkout (objects older than
their inputs there) rebuilds exactly what the old checkout would have rebuilt.
Relinked binaries never match the old checkout byte for byte: CMake's build
RUNPATH names the dependency prefix of the checkout that linked them. The
overlay generator writes generated includes only when their content changes.

The .NET solution:

    dotnet restore CodeBrix.Graphics3D.Cycles.slnx
    dotnet build   --configuration Release CodeBrix.Graphics3D.Cycles.slnx

Target framework net10.0 only. The build must stay at 0 warnings / 0 errors;
TreatWarningsAsErrors is on in the library project. GenerateDocumentationFile
is on, so CS1591 is fixed by writing the doc comment, never with NoWarn.
AllowUnsafeBlocks is on because the wrapper pins spans for the P/Invokes.


TESTING
=======
    tests/CodeBrix.Graphics3D.Cycles.Tests - xUnit v3,
    xunit.runner.visualstudio, Microsoft.NET.Test.Sdk and SilverAssertions.
    No coverage collector is referenced.

The test runner IS Microsoft.Testing.Platform, selected by the root global.json.
Do not delete that file: without it `dotnet test` falls back to the VSTest
bridge, which fails on the .NET 10 SDK.

    dotnet test --solution CodeBrix.Graphics3D.Cycles.slnx

If `dotnet test` ever reports zero tests, run the built test assembly directly
and quote its counts:

    dotnet build tests/CodeBrix.Graphics3D.Cycles.Tests -c Release
    dotnet tests/CodeBrix.Graphics3D.Cycles.Tests/bin/Release/net10.0/CodeBrix.Graphics3D.Cycles.Tests.dll

What the tests need:
  - NativeHeaderConstantMatching parses native/host/cycles_host.h from the
    working tree and checks every managed enum value against its CBC_*
    constant. It needs only the source tree.
  - CyclesHostTests exercise the wrapper against the native host built in this
    working tree (native/work/cycles-build/lib/libcodebrix_cycles_host.so) on
    the CPU reference backend; NativeHostLibrary registers a
    DllImport resolver that loads that file. When it is absent, or the host is
    not Linux x64 (or macOS arm64 or x64 with the host built in
    native/work/macos/<rid>/host/build/lib, or Windows with the host built in
    native/work/windows/<rid>/host/build/bin or staged in
    native/binaries/<rid>/runtime), those tests SKIP with the reason (they never fail for a
    missing native build). Build the native host first to run them.
  - CyclesSceneTests, CyclesAbiTests, CyclesImageTests, CyclesVersionTests,
    CapabilityReportTests and NodeTypeTests use the same native host and skip
    the same way (CapabilityReportTests' bare-device-report parse runs without
    it). They cover the ABI 1 additions on the CPU reference backend: native
    progress events, cancellation through the event callback's return value,
    node deletion and its reference check, image re-upload, pass readback,
    edits after a render (bit-identical to a scene built with them), the
    version structure and the capability report. The test
    project sets AllowUnsafeBlocks for the raw callback test in CyclesAbiTests; NodeTypeTests' generator check runs
    `python3 tools/managed/generate_model.py --check` and skips when python3
    is not available.
  - GpuRenderTests render the shared validation scenes
    (tools/hosttests/WebGpuScenes/WebGpuValidationScenes.cs: glass sphere,
    diffuse with a sun, textured plane through image upload) and the procedural
    glTF sample on CyclesBackend.Gpu and on CyclesBackend.CpuReference, require
    the practical criterion against the backend's authority and print the
    maximum error and strict differences (test output; `-showLiveOutput` when
    running the test assembly directly), check progress events, cancellation
    and reuse on the GPU backend, passes, and the capability and device
    reports. CyclesBackend.Gpu is the CodeBrix WGSL device on WebGPU everywhere
    except macOS arm64, where it is Cycles' Metal device. On WebGPU the CPU
    film is the authority; on Metal the authority is the reviewed Metal film
    recorded in tests/CodeBrix.Graphics3D.Cycles.Tests/References/metal-osx-arm64
    and the CPU comparison is reported only (GpuReferences.cs;
    docs/TESTING-MACOS-ARM64.md, step 7, records how to re-record them). They
    skip with a reason when the GPU device is not available. They also recover
    a scene after a rejected render (a custom camera on WebGPU, an image larger
    than Metal's 16384-pixel texture limit on Metal) and move an object after a
    render (Phase E3 semantics). On WebGPU, run them once with a cold scratch
    MESA_SHADER_CACHE_DIR after changing GPU code (the whole class takes about
    a minute cold on the Intel UHD laptop).
  - GltfSceneConverterTests drive the glTF example client
    (tools/gltf/CycleGltfRender, referenced by the test project; it brings the
    CodeBrix.Graphics3D.Gltf2.MitLicenseForever package into the tool and tests
    only, and decodes with CodeBrix.Imaging) on the CPU reference
    backend with procedural sample models: the closure mapping, and the Blender
    mapping on the textured-plane control (synthetic 64x64 textures generated in
    C#; GpuRenderTests renders it on the GPU too). No glTF asset or external
    texture is stored in or required by the tests.
  - OracleSceneBundleTests cover the scene-bundle loader (header, inline and
    raw-file geometry, save/load, typed-facade bit identity, refusals).
  - ColorConfigurationTests and ColorProcessorTests cover the colour
    management wrapper (provisional) with OpenColorIO's built-in
    configurations and native/tests/host/configs/display/config.ocio, a
    CodeBrix test configuration with known transforms (its LUT,
    luts/curve.spi1d, is found through its search_path); they need no
    Blender files. FilmBufferTests pins the film contract (the Combined pass
    has premultiplied alpha) and FilmBuffer.ToSceneLinearFilm (no copy,
    refusals, a real render through the provider to a 16-bit image).
    OpenColorIOProviderTests and OpenColorIOTransformTests cover the
    CodeBrix.Imaging provider with the same configurations: availability,
    explicit registration, request mapping and refusals, the PreferExternal
    fallback tag and RequireExternal, the output-encoding rule, caching
    (including a changed configuration file, copied to a temporary folder) and
    concurrency. They register the shared provider (process-wide, idempotent)
    and never unregister it.
  - The tests never call ConfigureColor or ConfigureTiers, which are
    process-wide; the host gate covers those.

The native validation is separate from `dotnet test`. The maintained Linux host
gate rebuilds the native targets, generates 786 independent CPU reference films,
and runs the C and managed lifecycle, color-reload, concurrency and GPU
lifecycle checks, plus the ABI test (abi_consumer.c, CPU and WebGPU), the
ABI.md example (example.c) and the colour management test (color_consumer.c:
configurations, processors, concurrent applies, lifetimes and independence
from the process-wide configuration), and checks that the library exports exactly the
functions cycles_host.h declares (the gates hard-code their number too: a new
export updates every platform's export list, native/host/exports.*, and every
*host_gate.py):

    python3 native/tools/host_gate.py --output native/work/<new-folder>

Use a new output folder for each run (allow about 10 minutes on a quiet
machine). Texture baking has
its own gate, CPU bakes of small scenes against values derived by hand or computed
independently of the library, seconds to run:

    python3 native/tools/bake_gate.py --output native/work/<new-folder>

The other gates
in native/tools/ are documented in the native documents listed above. The SVM
probe gates compile scene-specialized modules, like the renderer. The
specialization on/off film check uses the superset mode
(CODEBRIX_CYCLES_SHADER_SPECIALIZATION=superset:G, size-bounded groups):
glass_gate.py, principled_gate.py and nodes_gate.py (nodes_world and
nodes_render) run every group by default: CPU films and other files must be
bit-identical, every WebGPU film within the practical criterion of the CPU film
of its run, and the WebGPU films' bit identity is reported (WebGPU films differ
between repeats in the last bits) (--off-mode unspecialized selects the whole unspecialized module, a diagnostic
that exceeds the Intel Mesa 25.0.7 16-bit instruction/register range;
--off-mode none skips the check). native/tools/unspecialized_compile_smoke.py
records the unspecialized module size and cold compile time as warnings only.
Fingerprints of validation jobs (native/tools/fingerprint.py; what is hashed and
why: the first comment of native/cycles/fingerprint.h). CODEBRIX_CYCLES_FINGERPRINT=FILE
makes the oracle runner prepare the scene as a render does, on that device with its
own arithmetic, and write a hash of (1) the text every pipeline the scene can use
would compile, (2) everything uploaded up to the first integrator dispatch, and (3)
the commands the real scheduler and enqueue code emit in a walk that executes
nothing, driven by a fixed synthetic readback script. Only the scene-preparation
kernels (background map, displacement, volume density) really compile and run: their
output is scene data and decides later specialization, so it cannot be known otherwise.
Gate binaries take CODEBRIX_CYCLES_FINGERPRINT_KIND=prefix (their steps depend on what
they read back): they stop at the first pipeline after the control module, and the job's
hash adds the production WGSL sources and the gate's own source closure, so any WGSL
source change reruns every gate. A replay's fingerprint is the hash of its capture's files.
A fingerprint says nothing about host code at work sizes the walk does not visit
(fingerprint.py host-code lists those files), and a run with the variable set renders
nothing (zero films, reported as diagnostic) and neither reads nor writes a pipeline cache.
Two gates have no fingerprint and always run: bake_gate.py (hosts it builds through the C ABI,
CPU and WebGPU, no fixed scene to fingerprint) and pipeline_cache_gate.py (a sequence of processes over a cache directory,
which fingerprint mode does not use). Replay of an oracle scene:
native/tools/oracle_replay.py (capture on Linux, replay on any platform).
Tiled images (Cycles' texture cache) on the WGSL device:
native/tools/image_tile_gate.py (Linux; tile and mip level selection, the tiles
requested and used, the restart after a request, the dual-number sphere, tube
and environment projections and the lcg states of volume evaluations, against
the pinned CPU kernel). CODEBRIX_CYCLES_TILE_LOG=1 prints one line to stderr for every kernel
the device ran again after loading tiles. Under a command capture the device
puts a kernel's writes back through uploads, so the captured stream replays the
run that missed, its undoing, the tile uploads and the run that counts.
After a WGSL change, dump the modules a gate compiles
(CODEBRIX_CYCLES_WGSL_DUMP=DIR) and run native/tools/intel_compile_envelope.py
on them: every entry point must stay below 60,000 backend instructions and
registers (native/DEVICE.md, "Linux reference fixes on the updated Mesa").
Any change to WGSL that every device compiles also runs the Samsung Galaxy S20
FE (Adreno 650) principled_svm and transparent_shadow jobs as standard
regression jobs whenever that phone is attached (about 7 minutes together):
its shader compiler has miscompiled repeated inlined integer-arithmetic bodies
in shared code (native/DEVICE.md, "Adreno 650 lane 2").
The product carries the same limit as a warning: every pipeline build measures
the inlined WGSL size of each entry point it compiles (pipelines.h, size guard)
and warns at 940,000 bytes: 65,535 backend instructions (the Mesa limit) at
the densest measured ratio of 14.4 bytes per instruction, rounded down from
943,987, and about 47,000 at the central density of 20 (14.4 to 24.8 among the
entries above 40,000 instructions, measured on Mesa 25.0.7 over the oracle
corpus and the superset groups). Entries that measure safe can warn (the corpus'
displacement/both prepare_surface is 1,006,721 bytes and 42,348 instructions); a false
warning is accepted, a missed one would be a driver crash. The warning goes to stderr before the compile, into the device
report's "warnings" (so ICapabilityReport.Warnings) with a "sizeGuard" object
(threshold, largest entry, estimate), and into the process report of the gates.
It never changes the variant, the tier or the "degraded" flag.
CODEBRIX_CYCLES_PIPELINE_SIZE_WARN_BYTES overrides the threshold (0 disables).
native/tools/pipeline_size_guard_check.py is its Linux gate check (a render gate
run at the default and at a lowered threshold; both runs must build the same
pipelines from byte-identical modules, CPU films stay bit-identical and every
WebGPU film is within the practical criterion of its CPU film; the WebGPU films'
bit identity is reported).
The specialization feature mask (pipelines.h ShaderFeatures) is a fixed array of
64-bit words (256 bits); bit numbers keep their meaning once assigned (the
bits in use are the `ShaderFeatures::bit(` lines of pipelines.h: list them
before taking one; a retired bit stays unused and is
never reassigned: bit 6 was the Vertex Color handler, which Cycles v5.3.0
removed); reports and logs carry feature
names, never the numeric mask, so widening it changes no persisted format.

Testing on other machines follows the per-platform procedures in docs/:
TESTING-MACOS-ARM64.md (Apple Silicon, Metal), TESTING-MACOS-X64.md (Intel
Mac, WebGPU), TESTING-LINUX-ARM64.md (Raspberry Pi 5, WebGPU) and
TESTING-WINDOWS-X64.md (Windows x64 and ARM64, WebGPU). Each lists
the build commands, the ordered gates with budgets, the reference policy, what
to record and the evidence to bring back.

Licensing and source checks:

When to run them: only when external code or content enters the repository (a
new or updated third-party dependency or source snapshot, vendored code, a new
binary package or runtime, a new asset or test file from outside the project).
Porting or changing code that is already in the repository (the pinned Cycles
sources, the overlay, the WGSL, the host and managed code) and adding renders,
evidence or documents does not need them: that code has been checked. The
licence steps in the per-platform TESTING documents follow the same rule.

    python3 tools/licensing/audit.py
    python3 tools/licensing/notices.py --check
    (cd tools/compatibility && python3 -m unittest test_inventory -q)
    (cd tools/licensing/tests && python3 -m unittest test_guards -q)

audit.py requires every active code file (outside evidence/ and third_party/),
including every .cs file, to carry an SPDX-License-Identifier line and the
original-contribution copyright line. That is why the .cs files in src/ and
tests/ start with the two-line header described under CODING CONVENTIONS.


GLTF EXAMPLE TOOL, SCENE BUNDLES AND THE BENCH ORACLE SCENE
===========================================================
    dotnet run --project tools/gltf/CycleGltfRender -c Release -- MODEL.gltf \
      --material-mapping blender --compare --output native/work/<run>/film.bin \
      [--write-bundle native/work/<run>/bundle]

renders a glTF file on the CPU reference and WebGPU backends with the Blender
importer's node graph (textures decoded with CodeBrix.Imaging, license-review
hashes in third_party/bench-texture-license-review.json checked) and prints the
practical/strict comparison; `--write-bundle` also saves the scene as a
cbcOracleScene bundle with bundle-manifest.json (decoder identity, source and
file hashes). `--bundle SCENE.json` renders a saved bundle through the library's
loader. `--write-sample PATH --sample-textured` writes the textured-plane control
(and its synthetic textures, PATH.textures, read with `--textures DIR`). The
recorded control bundle is reproduced only with its scene id, which is not the
default (gltf/<file name>):

    CodeBrix.Graphics3D.Cycles.GltfRender plane.glb --material-mapping blender \
      --textures plane.glb.textures --width 64 --height 48 --samples 16 \
      --bundle-id gltf/textured-plane --compare --output plane.film.bin \
      --write-bundle control

Decoded pixels depend on the JPEG decoder: a bundle is the portable artifact, so
copy bundles between machines rather than decoding again elsewhere.
native/oracle/scenes/make_bench_bundle.py generates and verifies the bench
oracle bundle (native/oracle/README.md, "Bench oracle scene") from the bench
asset in the repository (native/oracle/scenes/assets/ForestVillage/, CC0, with
its PROVENANCE.txt); the generated raw files stay outside the repository. native/oracle/compare.py is the multi-backend comparator.

Gold standards and candidates: the pinned Cycles CPU kernels (cpu-* backends)
and the pinned Cycles Metal backend (metal-*, the osx-arm64 product device) are
both reference renderers ("gold standards"); the WGSL backends (wgsl-*) are the
candidates. compare.py judges every candidate against the CPU gold standard of
its own ISA family (gating pairs: practical criterion required, strict
recorded). The family of a WGSL film is the arithmetic its meta.json records
(wgslArithmetic, from the device report): arm64-scalar, the Android ARM64
product default, gates against the Linux ARM64 CPU oracle (cpu-arm64-linux),
x64-sse4.2 (Linux x64, Android x64, and Android ARM64 with
CODEBRIX_CYCLES_REFERENCE_ORACLE=linux-x64-sse4.2) against cpu-x64-linux; an
Android film without the field is judged as x64 and flagged. To check the
Android ARM64 arithmetic on a desktop GPU, render with
CODEBRIX_CYCLES_WGSL_ARITHMETIC=arm64-scalar (a test hook: the device then
generates the scalar ARM64 adapters and reports wgslArithmetic arm64-scalar;
unset, nothing changes) and judge the films against
native/evidence/linux-arm64-cpu-oracle-<date>/ (scene preparation stays the
host's, so scenes whose prepared tables depend on the ISA, such as object
transforms, can still differ) and reports the
cross-ISA, candidate-versus-Metal and CPU-versus-Metal pairs without judging them; Metal
films are never failed against CPU films. Its verdict is "perfect" when every
gating pair passes, and a run without a CPU backend is invalid input.

Android: build the validation app as below, then render a bundle on a device
through the managed loader and judge the GPU film against the Linux CPU film
of the same bundle (codebrix_cycles_oracle --backend cpu, film-0.f32):

    python3 native/tools/android_app_gate.py --mode bundle \
      --bundle native/work/<run>/bundle [--bundle-scene bench_01.json] \
      --reference-film native/work/<run>/oracle/<scene>/cpu-x64-linux/film-0.f32 \
      --result-timeout 2400 --uninstall \
      --build-output native/work/android-app/<build> \
      --output native/work/android-app/<new-run> \
      --device tablet,android-arm64,DEVICE_SERIAL

--bundle-scene names the scene document when the directory holds more than one
(the bench bundle: bench_01.json and bench_01-hdri.json); by default the gate
takes scene.json, else the directory's only cbcOracleScene document. The chosen
document is copied to the app as scene.json (the name the app loads); the other
scene documents stay behind. The gate passes (exit 0, "passed": true) only when
every GPU repeat meets the practical criterion against the reference film (the
Linux film, or the in-app CPU film without --reference-film); a run that
completes with practical failures fails the device and the gate, and the reasons
are listed under "failures" in its status.json and comparisons.json.
The bundle is pushed to /data/local/tmp/codebrix-<application-id suffix>-bundle,
copied into the app's private storage with run-as, verified by SHA-256 and the
staging folder is removed before the app starts. With --reference-film the app
selects the Linux x64 oracle's arithmetic adapters (as the native gates do on
reference import) and the in-app CPU film is a diagnostic. The device films are
also written in the oracle output layout (oracle/wgsl-android-<label>,
oracle/cpu-<arch>-android-<label>) for compare.py; the GPU film's meta.json
records rid and wgslArithmetic (from the device report), so compare.py gates it
against the CPU gold standard of the arithmetic it was rendered with.


GENERATED OBJECT MODEL
======================
src/CodeBrix.Graphics3D.Cycles/Generated/ is produced by
tools/managed/generate_model.py from Generated/registry.json, a formatted
snapshot of cbc_host_registry_json (CyclesHost.RegistryJson()) taken from the
native host built in this tree. The generator is deterministic, needs only
Python 3 and runs offline; its output is checked in.

    python3 tools/managed/generate_model.py            # regenerate from the snapshot
    python3 tools/managed/generate_model.py --check    # fail when out of date

After a native change that alters the registry, rebuild the host, capture the
registry and regenerate:

    python3 native/tools/build_cycles.py --jobs 6
    (capture CyclesHost.RegistryJson() to native/work/<folder>/registry.json with
     a small program that registers a DllImport resolver for the built host)
    python3 tools/managed/generate_model.py --registry native/work/<folder>/registry.json --update-registry

then build (0 warnings) and run the tests; NodeTypeTests compares the catalogue
with the snapshot and the live registry, checks --check, and round-trips every
generated property through the native host.

Generation rules: one class per node type, named <PascalCase native name>Node
(a small rename table in the script covers the light, point-cloud and
geometry-base names); folders and namespaces by category (Scene, Geometry,
Lights, Shaders); one property per readable, writable, non-internal input,
typed from the registry socket type; one enum per enum socket; ShaderInput /
ShaderOutput accessors (named after the socket UI names, which the native link
call uses) for shader graph nodes; NodeType.cs carries every type and socket
with its factory. The few hand-maintained members (shader graph Output, Add and
Connect, geometry attributes, mesh triangles and deformation motion, texture
Bind and Unbind) are the
EXTRAS table in the script and delegate to CyclesScene. SINGLETONS in the script
names the cbc_host_scene_node types (they get NodeCreation.Singleton), and
FLAG_ENUMS the enum sockets that hold a bit set (generated with [Flags]). Typed
flag views of integer sockets (ObjectNode.RayVisibility, BackgroundNode
.RayVisibility, IntegratorNode.DenoiserGuides) are hand-written partial classes
under src/CodeBrix.Graphics3D.Cycles/Nodes/; NodeTypeTests' TypedViews table
names them for the round trip. Generated files carry
the two-line copyright/SPDX header and an <auto-generated> banner; every
public member has an XML doc comment generated from the registry (native
name, UI name, socket type), so CS1591 stays satisfied without suppression.


HOST-GATE FIXTURES
==================
    tools/hosttests/HostLifecycle/   managed lifecycle, property, registry,
                                     tier, cancellation and disposal checks
    tools/hosttests/ImageModes/      managed image-mode film checks
    tools/hosttests/ColorReload/     six A/B/C/A/B/C color configuration rounds,
                                     with colour management handles kept open
                                     across them
    tools/hosttests/AndroidHost/     the Android validation-app template
    tools/hosttests/WebGpuScenes/    WebGpuValidationScenes.cs: the WebGPU
                                     validation scenes, compiled into the test
                                     project and the Android app
    tools/hosttests/NuGet.Config     clears every package source for fixture
                                     builds

These are console/app fixtures driven by the gate scripts, not family tests and
not in the solution. native/tools/host_gate.py builds HostLifecycle, ImageModes
and ColorReload with tools/hosttests/NuGet.Config and runs them;
native/tools/macos_host_gate.py builds HostLifecycle. They keep their own
project settings (they are fixtures, not shipped code).

ANDROID VALIDATION APP
----------------------
AndroidHost is a template, not a standalone build:
native/tools/build_android_app.py copies it, generates callable checks from
HostLifecycle/Program.cs and ImageModes/Program.cs, and builds a diagnostic APK
that consumes the wrapper and native host on Android ARM64 and x64. It targets
net11.0-android37.1 (minimum API 33). By default the app runs the explicit CPU reference suite below. Launched
with the intent extra `mode=webgpu` (android_app_gate.py --mode webgpu) it
instead renders the three WebGPU validation scenes (glass sphere, diffuse with a
sun, textured plane through image upload; WebGpuValidationScenes.cs, shared with
the Linux tests) on CyclesBackend.Gpu and on CyclesBackend.CpuReference inside
the app, compares the films with the repository criteria, checks progress
events and cancellation-then-reuse on the GPU backend, and records the
capability report (pipeline tier decision, compile budget, warnings). The
builder copies WebGpuChecks.cs and the shared scenes file with the template.

From the repository root, first build both Android RIDs with
`python3 tools/build_android.py --rid android-arm64` and
`python3 tools/build_android.py --rid android-x64`. Generate independent Linux
references with `python3 native/tools/host_gate.py --output
native/work/host-validation`. A failed reference-validation run must be
investigated; the app builder requires a passed reference record and verifies
its pinned outputs. Existing validated reference directories may be reused
while their fixture inputs still match. Build and inspect a new APK with:

    python3 native/tools/build_android_app.py \
      --output native/work/android-app/validation-v1 \
      --references native/work/host-validation

The builder audits the current native inputs when --native-review is omitted.
An existing matching review directory can be supplied explicitly. The recipe
requires the installed Linux x64 build tools, the pinned NDK, ISPC (on PATH or
named by CODEBRIX_ISPC), the .NET runtime packs for Android already restored
into the NuGet cache (building any net11.0-android37.1 app restores them), the .NET
SDK/Android workload and runtime-pack versions recorded in the script, Java and
the Android build-tools recorded there. NuGet feeds are cleared for this test
build. No renderer or dependency implementation source is fetched.

Run on an explicitly selected attached device after other native tests on that
device have completed:

    python3 native/tools/android_app_gate.py \
      --build-output native/work/android-app/validation-v1 \
      --output native/work/android-app/device-v1 \
      --device tablet,android-arm64,DEVICE_SERIAL

Repeat --device LABEL,RID,SERIAL for additional devices. Use a new output
directory for each build/run. The runner refuses to replace an
already-installed validation app and force-stops its own installation after
collecting output. To leave an installed validation app untouched, build with
`build_android_app.py --application-id com.codebrix.cycles.hostvalidation.<suffix>`
(the runner reads the id from the build status) and pass `--uninstall` to the
runner to remove its own installation after the evidence is extracted.

The WebGPU mode, with a result timeout matching the declared device budget:

    python3 native/tools/android_app_gate.py --mode webgpu \
      --result-timeout 2400 --uninstall \
      --build-output native/work/android-app/validation-v1 \
      --output native/work/android-app/device-webgpu-v1 \
      --device tablet,android-arm64,DEVICE_SERIAL

It recomputes every GPU-versus-CPU comparison from the extracted film bytes,
requires practical agreement for all three scenes and for the re-render after
cancellation, records strict differences, and saves the capability report as
capability-report.json per device. The source-tree pins of the native build,
the app build and both gates must match: do not edit pinned sources between the
Android native build and the device runs.

Validation reference policy (native/DEVICE.md): add `--linux-reference DIR` to
judge each device GPU film against the Linux x64 (glibc) CPU film of the same
scene; the in-app CPU film (Android's bionic C library) is then recorded as a
diagnostic. Produce DIR on Linux with

    CODEBRIX_CYCLES_REFERENCE_EXPORT=$PWD/native/work/managed-reference \
      dotnet test --project tests/CodeBrix.Graphics3D.Cycles.Tests/CodeBrix.Graphics3D.Cycles.Tests.csproj \
      -c Release --filter-method "*gpu_film_matches_the_cpu_reference_with_the_practical_criterion*"

The native device gates follow the same policy through
native/tools/android_reference.py (Linux export, device-scene reference and
host-side comparison) and the CODEBRIX_CYCLES_REFERENCE_* and
CODEBRIX_CYCLES_SCENE_* variables documented in
native/cycles/reference_policy.h; native/tools/libm_probe.py measures a device
C library against correctly rounded results. The render gates' per-stage
lockstep checks follow it through a stage-state exchange: the device run writes
PREFIX.stages.bin and `android_reference.py stage-judge` judges it with the
Linux x64 gate binary on the device's dumped scene (native/cycles/render_gate.cpp,
native/DEVICE.md "Validation reference policy"). A device job passes only when
the device run and the stage judge both pass.

The app tests registry and property readback, cancellation/reuse, disposal
during rendering, three lifecycle films and six A/B/C/A/B/C configuration
rounds totaling 1,560 image films. Cross-platform films retain
`5e-5 + 2e-4*abs(reference)` practical acceptance and
`1e-7 + 1e-7*abs(reference)` strict diagnostics. Lifecycle films also require
strict agreement. Same-process CPU repeat assertions remain bitwise. The runner
independently compares the saved film bytes and verifies installed native
hashes and app-private loading. Comparison of a serialized maximum-error
diagnostic alone allows one double ULP for Mono JSON formatting; that allowance
does not change either film threshold. Reports retain strict image differences.
Only staged copies lose native debug information; the shipped WebGPU binaries
are unchanged. APK inspection verifies native payloads, reference and notice
assets, runtime-pack provenance, minimum API and ELF segment alignment. These
are local diagnostic APKs, not release packages or proof of 16-KiB-page
execution.


PACKAGING
=========
Packages:

    CodeBrix.Graphics3D.Cycles.Core.ApacheLicenseForever
        The assembly, its XML documentation, and the documents below. No native
        binaries. Exactly one NuGet dependency: CodeBrix.Imaging.ApacheLicenseForever
        at the exact version the library project pins (pure managed, no
        dependencies of its own). The project also keeps a build-time reference
        to CodeBrix.WebGpu.Native for the test project, the host tools and the
        Android validation app; the driver packs Core with
        -p:CodeBrixCorePack=true, which makes that reference private, so it stays
        out of the package. package_check.py reads both pins from the library
        project and requires exactly the CodeBrix.Imaging dependency on Core.
        Moving to another CodeBrix.Imaging version: change its pin in the
        library project (and the glTF tool's reference), then the "imaging"
        component of third_party/dependencies.json (version, and its package
        notices copied unchanged into
        third_party/licenses/CodeBrix.Imaging-THIRD-PARTY-NOTICES.txt with the
        new noticeSha256), notices.py, and the re-pinned review exceptions
        audit.py reports, as for any dependency.
    CodeBrix.Graphics3D.Cycles.<Platform>.ApacheLicenseForever
        native/binaries/<rid>/runtime/ as runtimes/<rid>/native/, and the documents
        below. Depends on Core at exactly its own version and, unless the platform's
        GPU backend does not use it, on the exact CodeBrix.WebGpu.Native version.
    CodeBrix.Graphics3D.Cycles.MacOSArm64.ApacheLicenseForever
        The osx-arm64 platform package: Cycles' own Metal device, so it depends on
        Core only. The dylibs of native/binaries/osx-arm64/runtime/ are
        runtimes/osx-arm64/native/. The Metal kernel sources
        (runtime/codebrix-cycles/source) are at the package root as
        codebrix-cycles/source, and buildTransitive/<package id>.targets
        (build/nuget/CodeBrix.Graphics3D.Cycles.MacOSArm64.ApacheLicenseForever.targets)
        copies them beside the host library in the consumer's output, for build,
        run and publish: under runtimes/osx-arm64/native/ without a runtime
        identifier, beside the application for osx-arm64. The host compiles its
        Metal kernels at run time from that folder and nowhere else. They are not
        native assets because NuGet keeps native-asset subfolders only without a
        runtime identifier: with one it flattens them into the output folder, and
        `dotnet publish -r osx-arm64` fails with NETSDK1152 because kernel header
        names repeat. package_check.py checks the kernel files against the approved
        payload like the dylibs, and the .targets file against the repository file.

Every package carries icon-codebrix-128.png, README.md, AGENT-README.txt,
THIRD-PARTY-NOTICES.txt, LICENSE and NOTICE.

The driver is build/CodeBrix.Graphics3D.Cycles.Build.csproj. It computes the
family's canonical date-stamped version (1.<years since 2026>.<UTC day of
year>.<UTC minute of day>) once per run, packs Core and every nuspec in its _Nuspec
list through build/nuget-pack-shim/ at that version, and runs
tools/licensing/package_check.py, which fails the run unless each package holds
exactly the reviewed contents and dependencies and passes the
tools/licensing/audit.py package audit. Output: nugets/Release/<version>/.
A run in the minute 00:00 UTC has a version whose fourth part is 0; NuGet packs
it in its normalized three-part form (1.0.321 for 1.0.321.0: the package names,
their versions and the exact Core dependency), in the folder named by the
four-part version, and the check compares normalized versions.

    dotnet build build/CodeBrix.Graphics3D.Cycles.Build.csproj -c Release

The driver is part of the solution, so ANY Release build or test of the solution
is a full pack that writes a new version folder under nugets/Release/. Build Debug
when you only want binaries, and delete unwanted version folders (git-ignored). The
library csproj also keeps its own GeneratePackageOnBuild, so a build of it writes a
Core .nupkg under its bin/ folder; that one is not part of a family set.

Only validated platforms are in the _Nuspec list. Every pack writes the whole family
at one new version, with any newly validated platform added.

The MacOSArm64 line of the _Nuspec list is conditional on its payload: it is packed
when native/binaries/osx-arm64/provenance.json exists (the committed payload) or
when MacOSArm64Payload names a scratch stage. A pack therefore works before that
payload is present, and packs MacOSArm64 with the rest of the family as soon as it
is.

Adding a platform: stage and review its payload in native/binaries/<rid>/, add
build/nuget/CodeBrix.Graphics3D.Cycles.<Platform>.nuspec, add it to the driver's
_Nuspec list and to PLATFORMS in tools/licensing/package_check.py. Windows hosts skip
the driver's packing, so pack from a Linux or macOS checkout that holds the payload.

Linux x64 payload: python3 native/tools/stage_linux_binaries.py. It builds the host
at the current commit in the manylinux build container (BUILDING), refuses a build
tree that was not built there and uncommitted native source changes, rewrites each
library's run path to $ORIGIN, renders a scene from the staged files alone (its CPU
film must equal the newest Linux x64 reference film) and records the container's
toolchain, the system library floor (minimumSystemVersions) and every system symbol
version the payload references (systemSymbolVersions) in provenance.json. Remove the
old payload first; a payload is only replaced on purpose. package_check.py warns
when native sources changed after the payload's commit: such a payload is not
publishable until it is restaged and validated on the commit it is staged from.

macOS ARM64 payload: staged on the Apple Silicon Mac from the build that a passed
host gate and an oracle run validated (native/host/MACOS_ARM64.md;
docs/TESTING-MACOS-ARM64.md, step 9):

    python3 native/tools/stage_macos_binaries.py --gate native/work/macos-validation-<n> --oracles native/work/oracles/<run>

It never rebuilds: it stages exactly the files the gate and the oracle run
validated. A rebuild of the same Cycles-with-Metal sources with the same toolchain
gives the same bytes at any checkout path (native/host/MACOS_ARM64.md,
"Reproducible builds"), so a fresh build can be checked against a committed payload
by hash (docs/TESTING-MACOS-ARM64.md, step 9). That needs CMake 4.2 or newer for the
osx-arm64 recipe (OBJECT_NAME), and inject_cycles_macos.cmake refuses an older CMake
when it configures the host build: the host library, its executables and its dSYM
would otherwise differ with the checkout path, and the dSYM would lack the line
tables of objects whose file names repeat within a Cycles static library. To tie a build to a commit, native/tools/build_cycles_macos.py
records the commit it builds from and the git status of the Cycles-with-Metal
sources when it starts and when it completes (sourceCommit and metalSourceStatus in
host/invocation.json, sourceAtEnd in host/status.json; a --target build records
none). The stager refuses unless both records name one commit with a clean status,
HEAD descends from that commit with no Cycles-with-Metal source change since, and the
working tree has none. The build is therefore made from a clean commit, and the order
on the Mac is: build (python3 tools/build_macos.py), gate, render the oracles, stage,
review. provenance.json records that commit as sourceCommit (and HEAD as
stagedAtCommit), the notices of every library (OIDN's core and its CPU and Metal
device modules included; Embree is linked statically into the host), and the render
of a copy of runtime/ alone on CPU and Metal, whose CPU film must equal the oracle
run's. It refuses an existing payload (remove it first) and any file or folder whose
name starts with '.' (Finder's .DS_Store: git ignores it, so it could never be
committed with its approval). runtime/, unstripped/ and symbols/ are committed in
full.

Payload staleness is judged per build profile: package_check.py reports a payload
as STALE when a source of its profile changed after the payload's sourceCommit.

    Cycles-with-Metal (osx-arm64)        METAL_SOURCES in tools/licensing/metal_sources.py:
                                         what the macOS recipe reads (native/host,
                                         native/cycles/cpu_arithmetic.cpp, the macOS
                                         recipes and the dependency tools they import,
                                         third_party/cycles, third_party/deps and their
                                         manifests, and the oracle runner with its
                                         json.h, sha256.h and CMakeLists.txt)
    Cycles-with-WGSL (every other RID)   NATIVE_SOURCES in package_check.py (also in
                                         stage_linux_binaries.py)

A WGSL-only change (native/shaders, native/manylinux) leaves the osx-arm64 payload
current; a change to a source both lists share (native/host, third_party/cycles)
makes both payloads stale. A stale payload can be packed but is not publishable. When
osx-arm64 is stale, native/binaries/osx-arm64/ is rebuilt, validated and restaged on
the Apple Silicon Mac at a commit that contains the change.

Scratch staging (for checks of a payload that is not staged in native/binaries/):

    python3 native/tools/stage_linux_binaries.py --output native/work/staging/linux-x64
    dotnet build build/CodeBrix.Graphics3D.Cycles.Build.csproj -c Release -p:LinuxX64Payload=native/work/staging/linux-x64

    python3 native/tools/stage_macos_binaries.py --gate native/work/macos-validation-<n> \
        --oracles native/work/oracles/<run> --output native/work/staging/osx-arm64
    dotnet build build/CodeBrix.Graphics3D.Cycles.Build.csproj -c Release -p:MacOSArm64Payload=native/work/staging/osx-arm64

The scratch folder must be outside the tracked tree (git-ignored, or outside the
checkout); native/binaries/ is not touched. A scratch stage may be made with
uncommitted native changes: it records the SHA-256 of `git diff --binary` and the
changed paths, and it is never approved ("approved": false, an empty
approvedPayload, the staged files in payloadFiles). A macOS scratch stage may also
be made from a build that a real stage refuses (for example one that recorded no
commit); provenance.json lists the reasons under buildSource. The pack driver then
packs .LinuxX64 or .MacOSArm64 (or both, given both properties) from those folders,
and package_check.py (--payload linux-x64=<folder>, --payload osx-arm64=<folder>)
checks each package against its stage and reports it as NOT PUBLISHABLE. Delete
the nugets/Release/<version>/ folder such a run writes.


CODING CONVENTIONS
==================
- Every .cs file: the two-line header
      // Copyright (c) 2026 Jeremy Ellis and contributors
      // SPDX-License-Identifier: Apache-2.0
  (required by tools/licensing/audit.py), one blank line, the using block
  (System.* first, then others, alphabetical, no blank lines inside, no global
  usings), one blank line, the file-scoped namespace, one blank line, the type.
- No nullable reference annotations: NRT is off; never write `?` on a
  reference type (string, object, classes) and never use the `!`
  null-forgiveness operator. Value-type nullables (int?, enum?) are fine.
- No <Nullable>, <ImplicitUsings>, <NoWarn> or <LangVersion> in the library
  csproj.
- XML doc comments on every public type and member, including every enum
  value.
- Entry points and shared value types stay in the root namespace
  CodeBrix.Graphics3D.Cycles; sub-folders are sub-namespaces (Rendering,
  Diagnostics, Nodes, Generated.*, Interop). Interop.Native and
  Interop.CyclesAbi are public and mirror the C ABI one to one: add members for
  new exports, never change existing signatures.
- Managed enum values are the C ABI constants; NativeHeaderConstantMatching
  fails when they drift. Change native/host/cycles_host.h and the enum
  together.
- Tests: <ClassUnderTest>Tests.cs, method names Member_snake_case or pure
  snake_case, //Arrange //Act //Assert comments, expression-bodied
  single-statement tests, SilverAssertions fluent assertions, and
  TestContext.Current.CancellationToken on any cancellable call.


PROVENANCE AND VENDORED SOURCES
===============================
The managed code in src/ and tests/ is original. The native renderer
incorporates a filtered, pinned Cycles source snapshot and pinned native
dependency snapshots under third_party/, with independent Apache-2.0
replacements for excluded upstream files. Every origin, pinned revision,
license, modification and exclusion is recorded in the third_party/ manifests;
THIRD-PARTY-NOTICES.txt and NOTICE are generated from them by
tools/licensing/notices.py. Never hand-edit the generated files.

A component of third_party/dependencies.json normally gives its notice as
fields (name, version, source, license, use, attribution, ...), which the
generator words into an entry. A component whose notice text is fixed word for
word gives instead "verbatimNotice", the lines of its whole entry, and
"verbatimNoticeSha256", the SHA-256 of those lines each followed by a line
feed. The generator copies the lines directly into both generated files,
unchanged; it refuses such a component if it also carries a worded field, if
the lines differ from the hash, or if a "Notices:" line among them names
other files than the component's "notices". Its license texts are included
in full like any other component's.

UPDATING A DEPENDENCY SNAPSHOT
------------------------------
A snapshot in third_party/deps taken from an upstream git revision moves to a
newer revision as a reviewed replacement, never by editing the snapshot or the
manifests by hand (tools/licensing/dependency_sources.py):
1. Check the new revision's own requirements first (the minimum versions of the
   dependencies it builds against, CMake, the compiler) against third_party/deps
   and native/manylinux/pins.env. A dependency that must move too is replaced
   first, the same way; a change of the build image pins is the maintainer's.
2. Make a clean checkout of the release tag outside the repository
   (git clone --depth 1 --branch <tag> <url>) and record the component's source,
   revision, version, import filter (includes; selected() applies the rest) and
   review file under REPLACEMENTS in dependency_sources.py.
3. python3 tools/licensing/dependency_sources.py candidate --component <id> \
       --upstream <checkout> --candidate <folder outside the repository>
   writes the files the import filter takes, and <folder>.json with their hashes.
4. Scan the candidate with ScanCode (--license --license-text
   --unknown-licenses) and write the per-file review
   third_party/<id>-license-review.json: approved, revision, and for every
   candidate file its sha256, license and basis (the expression the scanner
   detected, or the component license where it detected none; explicit
   decisions keep the detected expression beside the selected one). A file
   under a license the review does not admit is excluded by the import filter
   when the build does not need it; when the build needs it, it goes to the
   maintainer.
5. python3 tools/licensing/dependency_sources.py replace --component <id> \
       --upstream <checkout>
   checks the checkout's revision and that the selected files are exactly the
   reviewed ones, replaces third_party/deps/<id>, rewrites the component's entry
   in third_party/dependency-imports.json (with reviewSha256 and the new
   importer hash) and moves the component out of the summary of the initial
   review (third_party/dependency-license-review.json, replacedComponents).
6. Update third_party/dependencies.json (version, revision, sonames,
   conditions, embeddedLicenseForms, sourcePins and every entry that names the
   old version) and the component's row of compatibility/dependencies.json;
   run python3 tools/licensing/collect_attributions.py, refresh the changed
   noticeSha256 values and run python3 tools/licensing/notices.py. Re-pin the
   hash of each reviewed exception that audit.py then reports as stale
   (third_party/license-review-exceptions.json), after checking that its
   restricted wording is unchanged; finish with audit.py and notices.py --check.
7. Rebuild the dependencies and the host and restage the payloads: a change
   under third_party/deps makes every payload stale, osx-arm64 included
   (PACKAGING).

UPDATING A NUGET PACKAGE
------------------------
The project files decide the version of every package. For the WebGPU runtime
the library's own project file does, and tools/webgpu_package.py gives that
version to every Python tool, so no tool spells it out. The files that cannot
ask it are changed by hand:
1. The project files (src/, tests/, tools/, parity/, research/).
2. For CodeBrix.WebGpu.Native: native/manylinux/pins.env (version and the
   linux-x64 library's hash), build/nuget/*.nuspec, compatibility/baseline.json,
   the runtime hashes in native/tools/build_cycles_windows.py,
   build_cycles_macos_x64.py and stage_macos_x64_binaries.py, and the version in
   the test rules and instructions of docs/TESTING-*.md.
3. third_party/dependencies.json (version, packageSha256 where it has one, and
   the hash of the copied notices), the package's notices copied into
   third_party/licenses/, then tools/licensing/notices.py and the reviewed
   hashes audit.py reports as stale.
4. python3 tools/webgpu_package.py --check names every place left behind.
The same check runs in the licence audit and before every container build, which
refuse to go on. A package folder of another version (CODEBRIX_WEBGPU_PACKAGE
too) and programs built with another version are refused by the build tools, the
gates and the managed tests: build again after an update. When the runtime's
libraries change, every earlier render result is a result of the old runtime.

THE CYCLES PIN
--------------
third_party/cycles is the filtered import of the standalone Cycles repository
(https://github.com/blender/cycles) at the released tag v5.3.0, revision
b3f6262640f1a2f2d10b55b6ffccbf310ce0f981. third_party/cycles-import.json is its
manifest: the revision and tag, the importer's own SHA-256, and for every
imported file its upstream hash, its imported hash, its licenses and whether
the importer modified it; every upstream path that was not copied is listed
with the reason. The revision is written in three places that must agree:
tools/licensing/import_cycles.py (REVISION), tools/cycles_source.py (REVISION;
every build calls its verify(), which checks the importer hash, the file set
and every file hash against the manifest) and native/tools/build.py. Nothing
under third_party/cycles is ever edited by hand: a change to pinned Cycles code
is either an importer transform (below; it is part of the import and of the
manifest) or an overlay edit (further below; it leaves the snapshot unchanged).

What the importer does to the upstream tree (tools/licensing/import_cycles.py):
- It copies src/, third_party/sky, third_party/libc_compat,
  third_party/mikktspace and the root CMakeLists.txt, LICENSE, AUTHORS and
  README.md; it does not copy upstream's atomic implementation, its
  dependency setup (not under a license this repository accepts), maintenance
  helpers, submodules, examples, cuew or hipew.
  Every copied file must carry an allowed SPDX identifier (Apache-2.0,
  BSD-3-Clause, MIT, Zlib) or be on the reviewed inherited-license list;
  anything else stops the import.
- Five files are modified, each recorded as modified in the manifest with a
  modification notice in the file:
    CMakeLists.txt                        the build goes through the reviewed
                                          dependency adapter
                                          (tools/licensing/replacements/
                                          codebrix_dependencies.cmake)
    src/CMakeLists.txt                    the excluded atomic include roots
                                          and the standalone application
                                          build are removed
    src/util/atomic.h                     the independent Apache-2.0 atomics
                                          (replacements/atomic_ops_codebrix.h,
                                          ATOMIC-CONTRACT.md)
    src/util/stats.h                      atomic return and load for the
                                          concurrent memory accounting
    src/kernel/tables.h                   the comment of the colour matching
                                          table records that table's
                                          public-domain origin
- Dispersion renders on the CPU device, on Cycles' Metal device and on
  the WebGPU device (native/DEVICE.md, item 187).
- The Ceres notice. src/util/math_float3x3.h marks two quaternion functions
  "Adopted from Ceres-solver" (BSD-3-Clause) and carries only its Apache-2.0
  header. The importer records both licenses for that file (PORTED_NOTICES)
  and refuses the import when the marker or the file's SPDX line changes; the
  notice text is third_party/licenses/CeresSolver-BSD-3-Clause.txt, named in
  third_party/dependencies.json and third_party/additional-license-origins.json.
- The Gaussian-splat files (src/kernel/geom/gsplat*.h and the scene code) are
  imported as they are (the maintainer's ruling, after a review of what they
  cite). Every backend renders splats; the WGSL device's port is
  native/shaders/wavefront_gsplat.wgsl (native/DEVICE.md, item 186).

Beside the import:
- The WITH_EMBREE guard. The Cycles build files test WITH_EMBREE, which the
  imported external_libs.cmake sets from WITH_CYCLES_EMBREE. The dependency
  adapter stops the configuration when WITH_CYCLES_EMBREE is on and WITH_EMBREE
  is not, because that build would silently put the CPU device on BVH2.
- The overlay (native/tools/cycles_overlay.py; generated into the build's
  cycles-overlay folder, first on the include path of every Cycles
  translation unit; each edit is an exact string that must match the pinned
  file exactly once, so a pin whose text moved stops the build):
    device/device.h, device/device.cpp    the WebGPU device type and its
                                          registration
    integrator/path_trace.cpp             render scheduling and maintainer-tool
                                          additions; the IN-MEMORY TILE STORE
                                          of tiled rendering: PathTrace's three
                                          calls into Cycles' tile file
                                          (TileManager::write_tile,
                                          finish_write_tiles and
                                          read_full_buffer_from_disk, which
                                          need an OpenImageIO EXR writer) keep
                                          the finished tiles in memory
                                          instead, with what that file would
                                          hold, on every platform;
                                          codebrix_memory_tiles is the host's
                                          bookkeeping call. The DELIVERED FILM:
                                          during an output driver write,
                                          codebrix_delivered_buffer_params
                                          gives the host the parameters the
                                          passes are read with (the full
                                          frame, or the effective big tile the
                                          resolution divider scales), for its
                                          check of the film's size
                                          (PROVISIONAL). session/tile.cpp
                                          is not overlaid (no injection swaps
                                          it), and none of this is in the
                                          Metal kernel closure.
    util/types_gpu_compressed.h           FULL-PRECISION INTEGRATOR STATE: under
                                          WITH_WEBGPU the fields Cycles stores
                                          as half floats on GPU devices are
                                          stored as float and PackedSpectrum,
                                          so the WGSL device matches the CPU
                                          oracle (the maintainer's ruling).
                                          Without WITH_WEBGPU (osx-arm64) the
                                          text is the pinned text.
    util/colorspace.cpp                   handed through UNCHANGED. The earlier
                                          colour-cache correction is gone (the
                                          pinned source now invalidates its
                                          caches when the OpenColorIO
                                          configuration object changes). The
                                          file stays in the overlay because
                                          every platform's inject_cycles*.cmake
                                          and the five host gates' link-map
                                          checks still take it from there;
                                          removing that wiring is a change to
                                          all of them at once and waits for a
                                          session that can build every platform.

Moving the pin (a re-pin) is a reviewed upgrade, never a routine step:
1. Read the license and the provenance of everything the new revision adds
   (new files, new data tables, text that says it comes from elsewhere) BEFORE
   importing; bring anything not established as Apache-2.0-compatible to the
   maintainer.
2. Set REVISION in the three places above, remove third_party/cycles and
   third_party/cycles-import.json (the importer refuses to overwrite an
   import), and run
       python3 tools/licensing/import_cycles.py --upstream <clean checkout of the revision>
   Every importer anchor must match exactly once; a failed assertion means the
   upstream text moved and the transform is reviewed again.
3. Update the notices: python3 tools/licensing/collect_attributions.py, the
   Cycles component of third_party/dependencies.json (version, revision,
   notices, noticeSha256), python3 tools/licensing/notices.py, the hash-pinned
   entries of third_party/license-review-exceptions.json for files that
   changed, and native/THIRD-PARTY-NOTICES.txt where it names files that moved
   or went; then python3 tools/licensing/audit.py and notices.py --check.
4. Rebuild; fix the overlay anchors; bring native/cycles, native/host and
   native/shaders to the new kernels, with the CPU device as the oracle
   (native/DEVICE.md, "Re-pin to Cycles v5.3.0", is the record of the last one).
5. Payloads built from the old revision are removed (a payload always matches
   the pinned source of the commit that carries it); references and evidence
   recorded at the old revision are void and are recorded again;
   compatibility/*.json is recorded again
   (tools/compatibility/inventory.py).


PIPELINE CACHE
==============
Driver shader compilation dominates first-render time and gate wall time. The
WGSL device keeps a persistent pipeline cache through the runtime's exports
(wgpuCodebrixDeviceCreatePipelineCache, wgpuCodebrixAdapterGetPipelineCacheKey,
wgpuCodebrixPipelineCacheGetData/Release, chained into pipeline descriptors with
WGPUCodebrixPipelineDescriptorExtras; contract v4 of CodeBrix.WebGpu.Native).
Code: native/cycles/pipeline_cache.{h,cpp}, cbc::Device in native/src. Consumer
contract: native/host/ABI.md "Pipeline cache". Format, save policy, limits and
measurements: native/DEVICE.md "Pipeline cache". Gate:
native/tools/pipeline_cache_gate.py.

Which platforms benefit: only Vulkan adapters are offered a cache by the runtime,
so Linux (x64 and ARM64) and Android. macOS on Intel (Metal) and Windows
(Direct3D 12) have the same API, reported "not-offered". Cycles' Metal device on
Apple Silicon has its own kernel cache; the ABI call does nothing there and the
report says "backend". Wired on every platform; the Windows and macOS builds
compile pending on the maintainer's machines.

Where it goes: a consumer's directory, else the record directory of
cbc_host_tier_config, else on Linux the user's cache directory. That default was
ruled by the maintainer: Linux caches as the Metal build does. The location is the
one pinned Cycles uses for the Metal kernels (util/path.cpp, path_cache_get:
$XDG_CACHE_HOME, else $HOME/.cache, then cycles/), with webgpu-pipelines under it;
this code also follows the XDG rule that an empty or relative XDG_CACHE_HOME means
~/.cache, which path_cache_get does not. Android has no such directory, so an app
passes one and is uncached without it. The host sets no environment variable.

Tests and gates keep a known cache state; no test reads a user's real cache:
- Gate programs (native/cycles/*_gate.cpp) link the device without the host, and
  only cbc_host_create allows the default, so they compile cold unless a run sets
  CODEBRIX_CYCLES_PIPELINE_CACHE_DIR.
- The oracle runner (native/oracle/runner.cpp) and the GPU C consumers
  (native/tests/host: gpu, tier, abi, scene_edit) call the ABI with
  CBC_PIPELINE_CACHE_OFF, which CODEBRIX_CYCLES_PIPELINE_CACHE_DIR overrides.
- host_gate.py and linux_arm64_host_gate.py set CODEBRIX_CYCLES_PIPELINE_CACHE=off
  for the example consumer and the managed fixtures.
- The managed tests turn it off where they load the native host
  (NativeHostLibrary.EnsureLoaded); the one test that wants a cache sets a
  temporary directory and turns it off again.
A run that wants the cache sets CODEBRIX_CYCLES_PIPELINE_CACHE_DIR for the process,
one directory per device per checkpoint: each distinct module then compiles once.

Driver caches below this one (measured, not configured by this repository):
- Linux, Intel Mesa 25.0.7: Mesa's on-disk cache also covers our pipelines; default
  $XDG_CACHE_HOME/mesa_shader_cache_db (else ~/.cache/mesa_shader_cache_db),
  overridable with MESA_SHADER_CACHE_DIR, MESA_SHADER_CACHE_MAX_SIZE (Mesa default
  1 GB), MESA_SHADER_CACHE_DISABLE. The gate runners use a fresh scratch
  MESA_SHADER_CACHE_DIR per run, so walls in merge reports are cold.
- HP (Android 13 x64, Bliss OS, Intel Mesa 24.0.8): no driver cache (this
  repository's cache does work there; native/DEVICE.md "Pipeline cache"). Neither
  MESA_SHADER_CACHE_DIR nor XDG_CACHE_HOME makes the driver write anything, and the
  driver binary does not contain the MESA_SHADER_CACHE_DISABLE check. INFERENCE:
  Mesa's disk cache returns "disabled" on Android builds.
- Samsung tablet (Adreno 730): no effective implicit cache observed.
- macOS (Metal) and Windows (D3D12): not measured here; the system and driver shader
  caches of those platforms are outside our control.


NOTES
=====
- The CPU reference backend is the oracle for the WebGPU backend. Feature
  coverage against the target: docs/PARITY.md; refusals: AGENT-README.txt
  "RENDER-TIME REJECTIONS" and native/DEVICE.md.
- A socket a consumer can set must have an effect or be refused, never be
  silently lost: the host refuses a changing set of sockets each render owns
  or that never reach the film (fixed_socket in cycles_host.cpp; committed
  scene documents set only their default values), keeps a
  caller's camera viewplane, takes the integrator's sample subset into the
  session, renders a camera border's region (BufferParams full_x/full_y,
  HostOutput placing the region in the film), keeps the dicing camera equal
  to the render camera when subdivision faces exist, and refuses Catmull-Clark
  subdivision at render and bake and pixel-space dicing in bakes (a bake has no
  render camera; host_bake.inc).
  When a new socket turns out to be inert, extend that rule and its tests
  (SceneSettingsTests, abi_consumer.c "apiReach").
- Color configuration and pipeline-tier configuration are process-wide in the
  native layer; keep tests that touch them out of the parallel xUnit suite. The
  pipeline cache's configuration is process-wide too, but it cannot change a film:
  a host another test creates meanwhile only compiles through a temporary cache.
- Keep the public signatures of CyclesHost and the root value types stable:
  the host-gate fixtures and the Android validation app compile against them.
- Every facade behaviour maps onto an existing native export; nothing is
  simulated in managed code. The ABI 1 additions (native/host/ABI.md) are
  wired as follows: cbc_host_version -> CyclesVersion; CBC_HOST_GPU,
  cbc_host_resolve_backend and cbc_host_backend -> Backend.Gpu,
  CyclesScene.ResolveBackend and CyclesScene.Backend; cbc_host_capabilities_json
  -> CapabilityReport (device fields from its host.deviceReport object);
  cbc_host_delete_node -> CyclesScene.Remove (CBC_INVALID becomes
  InvalidOperationException; the wrapper and, for a shader, its graph nodes
  are marked removed); cbc_host_image_update -> CyclesImage.Update;
  cbc_host_image_bind_tiles (provisional) -> ImageTextureNode.BindTiles
  (CyclesHost.BindImageTiles, UdimTile); CBCHostConfig.flags with
  CBC_HOST_PROGRESSIVE_RESULTS and CBC_EVENT_FILM (provisional) -> HostFlags,
  the CyclesScene and CyclesHost constructors that take it, and
  CyclesScene.IntermediateFilmReceived (IntermediateFilm);
  cbc_host_motion_positions -> MeshNode.SetMotionPositions (CBC_NOT_READY, a
  refused edit of a baked volume, becomes InvalidOperationException);
  cbc_host_set_event_callback -> CyclesScene.RenderEventReceived and
  RenderAsync progress/cancellation; cbc_host_pass_floats and
  cbc_host_render_passes_json -> AddPass, GetRenderedPasses, ReadPass;
  cbc_host_render_time_limit -> CyclesScene.RenderTimeLimit;
  cbc_host_gpu_lock (provisional) -> CyclesScene.GpuLock and
  FailWhenGpuIsBusy (CyclesHost.SetGpuLock, GpuLockUse);
  cbc_host_texture_limit (provisional) -> CyclesScene.TextureLimit
  (CyclesHost.SetTextureLimit; CBC_NOT_READY, a change after a render loaded
  images, becomes InvalidOperationException);
  cbc_host_bvh_spatial_split (provisional) -> CyclesScene.UseBvhSpatialSplit
  (CyclesHost.SetBvhSpatialSplit);
  cbc_host_tile_size (provisional) -> CyclesScene.TileSize
  (CyclesHost.SetTileSize; the facade refuses a size Cycles would change with
  ArgumentOutOfRangeException before the native call);
  cbc_host_image_create_tiled (provisional) -> CyclesScene.CreateTiledImage
  with an ITiledImageReader (CyclesHost.CreateTiledImage, CyclesAbi.CreateTiledImage,
  TiledImage, CyclesImage.IsTiled);
  cbc_host_subd_mesh -> MeshNode.SetSubdivisionCage (CyclesHost.SubdivisionMesh); the
  scene_attributes singleton -> CyclesScene.SceneAttributes.
- Render event callback design: every render (sync and async) takes a
  per-scene render lock, registers one [UnmanagedCallersOnly] static callback
  with a GCHandle to a per-render listener, renders, clears the callback and
  frees the handle. The native host never invokes a callback after
  cbc_host_render returns or after a clear/destroy returns, so freeing the
  handle there is safe. The callback returns nonzero when the render's token
  is cancelled or a handler threw (the exception is rethrown after the render).
  RenderAsync still re-sends cbc_host_cancel every ProgressInterval while the
  token is cancelled, for the window before the first native event.
- Tiled image reader design (provisional): CyclesScene.CreateTiledImage
  allocates a GCHandle to a per-image state (the reader, its format and the
  scene's failure box, never the scene itself, so an undisposed scene stays
  collectable) and passes two static [UnmanagedCallersOnly] functions. The
  native release callback frees the handle exactly once, also when the create
  call fails. A reader exception is kept in the box, the read returns nonzero,
  the native host fails the render by name, and RenderCore/BakeCore throw a
  CyclesException (Failed) with the reader's exception as InnerException.
  IsFaulted does not change for any failed tile read (its native message starts
  "Tiled image N:"), since no device failed.
- Device errors (ABI.md "Device errors"): the next render recovers a WebGPU
  device that is intact and re-uploads the scene; CyclesScene sets IsFaulted on
  a CBC_FAILED render and clears it on a successful one. Edits after a render
  (ABI.md "Edits after a render", native/host/host_edits.inc) restore baked
  geometry's authored attributes; native/tools/scene_edit_gate.py covers them.


================================================================================
END OF MAINTAINER-README
