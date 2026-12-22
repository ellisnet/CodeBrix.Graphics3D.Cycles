// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using CodeBrix.Graphics3D.Cycles.Internal;
using CodeBrix.Graphics3D.Cycles.Interop;
using CodeBrix.Graphics3D.Cycles.Rendering;
using Microsoft.Win32.SafeHandles;

namespace CodeBrix.Graphics3D.Cycles;

/// <summary>
/// Owns one native Cycles scene host: its scene graph, images and render session. This is an
/// experimental thin ownership and marshalling layer; scene compilation, BVH construction, image
/// handling, color management, scheduling and rendering all stay in the native library.
/// </summary>
/// <remarks>
/// Inputs (arrays, strings, image pixels) are copied by the native call before it returns. All
/// edits serialize with rendering. <see cref="Cancel"/> and <see cref="Dispose"/> may run
/// concurrently with a render; <see cref="Dispose"/> cancels and waits for active native work.
/// Every failing native call throws <see cref="NativeFailure"/>.
/// </remarks>
public sealed unsafe class CyclesHost : IDisposable
{
    private sealed class Lifetime : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Lifetime(ulong value) : base(true)
        {
            SetHandle(unchecked((nint)value));
        }
        protected override bool ReleaseHandle() => Native.Destroy(unchecked((ulong)handle)) == 0;
    }

    private readonly Lifetime lifetime;
    private ulong Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(lifetime.IsClosed, this);
            return unchecked((ulong)lifetime.DangerousGetHandle());
        }
    }

    /// <summary>
    /// Creates a native scene host that renders with the given backend.
    /// </summary>
    /// <param name="backend">The device the host renders with.</param>
    /// <param name="threads">The number of native worker threads (CPU reference backend).</param>
    /// <exception cref="PlatformNotSupportedException">The process is not 64-bit, or the operating system is older than the native library supports.</exception>
    /// <exception cref="NativeFailure">The native host could not be created (for example an unsupported backend for this build).</exception>
    public CyclesHost(Backend backend, uint threads = 1) : this(backend, threads, HostFlags.None)
    {
    }

    /// <summary>
    /// Creates a native scene host with options fixed for its lifetime (provisional): with
    /// <see cref="HostFlags.ProgressiveResults"/> its renders send intermediate films to the event callback
    /// (<c>CBC_EVENT_FILM</c>; <see cref="CyclesScene.IntermediateFilmReceived"/> in the typed facade).
    /// </summary>
    /// <param name="backend">The device the host renders with.</param>
    /// <param name="threads">The number of native worker threads (CPU reference backend).</param>
    /// <param name="flags">The host options.</param>
    /// <exception cref="PlatformNotSupportedException">The process is not 64-bit, or the operating system is older than the native library supports.</exception>
    /// <exception cref="NativeFailure">The native host could not be created, or a flag is unknown (status 1).</exception>
    public CyclesHost(Backend backend, uint threads, HostFlags flags) : this(backend, threads, flags, null)
    {
    }

    /// <summary>
    /// Creates a native scene host on the GPU of the caller's choice (provisional), whether or not that GPU drives a
    /// display. Without one, the host keeps off a GPU that drives a display when another of its kind does not.
    /// </summary>
    /// <param name="backend">The device the host renders with; a GPU can be named only for the WebGPU backend.</param>
    /// <param name="threads">The number of native worker threads (CPU reference backend).</param>
    /// <param name="flags">The host options.</param>
    /// <param name="gpus">
    /// The <see cref="CyclesGpu.Address"/> of the GPU; <see langword="null"/> or empty for the automatic choice. It is a
    /// list so that one scene can be rendered on several GPUs later: more than one is refused today. To use two GPUs now,
    /// create one host for each.
    /// </param>
    /// <exception cref="PlatformNotSupportedException">The process is not 64-bit, or the operating system is older than the native library supports.</exception>
    /// <exception cref="NativeFailure">The native host could not be created, a flag is unknown (status 1), more than one GPU is named (status 2), or no GPU has the address (status 7).</exception>
    public CyclesHost(Backend backend, uint threads, HostFlags flags, IReadOnlyList<string> gpus)
    {
        if (IntPtr.Size != 8) throw new PlatformNotSupportedException("This experimental build requires a 64-bit process.");
        EnsureSupportedOperatingSystem();
        Native.HostConfig config = new() { Size = (uint)sizeof(Native.HostConfig), Abi = 1, Backend = (uint)backend, Threads = threads, Flags = (uint)flags };
        ulong value;
        if (gpus == null || gpus.Count == 0) Check(Native.Create(ref config, out value));
        else fixed (byte* names = Encoding.UTF8.GetBytes(string.Join(',', gpus) + '\0')) Check(Native.CreateOnGpus(ref config, names, out value));
        lifetime = new Lifetime(value);
    }

    /// <summary>
    /// Destroys the native host: removes its handle, cancels active work and waits for cleanup.
    /// Calling it more than once has no further effect.
    /// </summary>
    public void Dispose() => lifetime.Dispose();

    // Native Cycles shares OCIO process-wide. Configure only when no hosts or
    // in-flight calls remain; the native layer serializes against host creation.
    /// <summary>
    /// Selects the process-wide OpenColorIO configuration file. Call it before creating any host or
    /// after every host and its in-flight calls have finished; a failed load keeps the previous
    /// configuration.
    /// </summary>
    /// <param name="path">The path of the color configuration file.</param>
    /// <exception cref="NativeFailure">The configuration could not be loaded, or a host still exists (status 5).</exception>
    public static void ConfigureColor(string path)
    {
        EnsureSupportedOperatingSystem();
        Check(Native.ConfigureColor(path));
    }

    // The macOS loader does not enforce the native library's minimum OS, so
    // refuse before the first P/Invoke loads it. The native host checks again.
    internal static void EnsureSupportedOperatingSystem()
    {
        if (OperatingSystem.IsMacOS() && !OperatingSystem.IsMacOSVersionAtLeast(15))
            throw new PlatformNotSupportedException("CodeBrix.Graphics3D.Cycles requires macOS 15.0 or later.");
        NativeHostLoadDiagnostics.EnsureLoaded();
    }

    internal static void Check(int status)
    {
        if (status == 0) return;
        byte[] bytes = new byte[2048];
        fixed (byte* data = bytes)
        {
            int copied = Native.Error(data, (ulong)bytes.Length, out ulong required);
            string error = copied == 0 ? Encoding.UTF8.GetString(bytes, 0, checked((int)required - 1)) : "Native operation failed";
            throw new NativeFailure(status, error);
        }
    }

    // IDs are validated by the native registry, which retains the context while
    // calls run. KeepAlive prevents finalization; explicit concurrent Dispose is
    // deliberately allowed to enter native destruction and cancel that work.
    private void Finish(int status) { GC.KeepAlive(lifetime); Check(status); }

    /// <summary>
    /// Gets one of the scene's existing singleton nodes.
    /// </summary>
    /// <param name="name">The singleton name: <c>camera</c>, <c>background</c>, <c>film</c> or <c>integrator</c>.</param>
    /// <returns>The singleton node.</returns>
    public Node SceneNode(string name) { int s = Native.SceneNode(Handle, name, out ulong n); Finish(s); return new(n); }

    /// <summary>
    /// Creates a scene node of a native registered type (for example <c>object</c>, <c>mesh</c>, <c>light</c> or <c>shader</c>).
    /// </summary>
    /// <param name="type">The native node type name.</param>
    /// <returns>The new node.</returns>
    public Node CreateNode(string type) { int s = Native.CreateNode(Handle, type, out ulong n); Finish(s); return new(n); }

    /// <summary>
    /// Gets the output node of a shader graph, whose <c>Surface</c>, <c>Volume</c> and <c>Displacement</c> inputs receive the graph's closures.
    /// </summary>
    /// <param name="shader">A node created with type <c>shader</c>.</param>
    /// <returns>The graph's output node.</returns>
    public Node ShaderOutput(Node shader) { int s = Native.ShaderOutput(Handle, shader.Value, out ulong n); Finish(s); return new(n); }

    /// <summary>
    /// Adds a shader node of a native registered type (for example <c>diffuse_bsdf</c> or <c>image_texture</c>) to a shader graph.
    /// </summary>
    /// <param name="shader">A node created with type <c>shader</c>.</param>
    /// <param name="type">The native shader node type name.</param>
    /// <returns>The new shader node.</returns>
    public Node ShaderNode(Node shader, string type) { int s = Native.ShaderNode(Handle, shader.Value, type, out ulong n); Finish(s); return new(n); }

    /// <summary>
    /// Links an output socket of one shader node to an input socket of another in the same graph.
    /// </summary>
    /// <param name="from">The source shader node.</param>
    /// <param name="output">The source output socket name (for example <c>BSDF</c> or <c>Color</c>).</param>
    /// <param name="to">The destination shader node.</param>
    /// <param name="input">The destination input socket name (for example <c>Surface</c>).</param>
    public void Connect(Node from, string output, Node to, string input) => Finish(Native.Connect(Handle, from.Value, output, to.Value, input));

    /// <summary>
    /// Sets a string or enum socket.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="value">The UTF-8 value (for enum sockets, the enum item name).</param>
    public void SetString(Node node, string socket, string value) => Finish(Native.SetString(Handle, node.Value, socket, value));

    /// <summary>
    /// Sets a float-based socket from flattened components (float2 = 2, float3 = 3, row-major transform = 12 per element).
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The flattened values; copied before the call returns.</param>
    public void SetFloats(Node node, string socket, ReadOnlySpan<float> values)
    {
        fixed (float* data = values) Finish(Native.SetFloats(Handle, node.Value, socket, data, (ulong)values.Length));
    }

    /// <summary>
    /// Sets an integer or boolean socket (booleans are 0 or 1).
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The values; copied before the call returns.</param>
    public void SetInts(Node node, string socket, ReadOnlySpan<long> values)
    {
        fixed (long* data = values) Finish(Native.SetInts(Handle, node.Value, socket, data, (ulong)values.Length));
    }

    /// <summary>
    /// Describes a socket: its value kind, flags, component count and current element count.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <returns>The socket description.</returns>
    public PropertyInfo Property(Node node, string socket)
    {
        Native.PropertyInfo value = new() { Size = 32 };
        Finish(Native.GetProperty(Handle, node.Value, socket, ref value));
        return new(value.ValueType, value.Flags, value.Components, value.Count);
    }

    // Span overloads let callers manage query/copy races explicitly. A return of
    // false means the destination was left unchanged and required is its new size.
    /// <summary>
    /// Reads a float-based socket as flattened components. Pass an empty span to query the size.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The destination; left unchanged when it is too small.</param>
    /// <param name="required">Receives the number of floats the socket holds.</param>
    /// <returns><see langword="true"/> when the values were copied; <see langword="false"/> when <paramref name="values"/> is too small.</returns>
    public bool GetFloats(Node node, string socket, Span<float> values, out ulong required)
    {
        int status;
        fixed (float* data = values) status = Native.GetFloats(Handle, node.Value, socket, data, (ulong)values.Length, out required);
        GC.KeepAlive(lifetime); if (status == 6) return false; Check(status); return true;
    }

    /// <summary>
    /// Reads an integer, boolean or enum socket. Pass an empty span to query the size.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The destination; left unchanged when it is too small.</param>
    /// <param name="required">Receives the number of values the socket holds.</param>
    /// <returns><see langword="true"/> when the values were copied; <see langword="false"/> when <paramref name="values"/> is too small.</returns>
    public bool GetInts(Node node, string socket, Span<long> values, out ulong required)
    {
        int status;
        fixed (long* data = values) status = Native.GetInts(Handle, node.Value, socket, data, (ulong)values.Length, out required);
        GC.KeepAlive(lifetime); if (status == 6) return false; Check(status); return true;
    }

    /// <summary>
    /// Sets an unsigned (uint or uint64) scalar socket.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="value">The value.</param>
    public void SetUInt(Node node, string socket, ulong value) => Finish(Native.SetUInts(Handle, node.Value, socket, &value, 1));

    /// <summary>
    /// Reads an unsigned (uint or uint64) scalar socket.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The socket does not hold exactly one value.</exception>
    public ulong GetUInt(Node node, string socket)
    {
        ulong value = 0;
        Finish(Native.GetUInts(Handle, node.Value, socket, &value, 1, out ulong required));
        if (required != 1) throw new InvalidOperationException("Unexpected unsigned property size");
        return value;
    }

    /// <summary>
    /// Reads one string element of a string or enum socket as UTF-8 bytes including the trailing NUL.
    /// Pass an empty span to query the size.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="index">The element index (0 for a scalar string socket).</param>
    /// <param name="values">The destination; left unchanged when it is too small.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns><see langword="true"/> when the bytes were copied; <see langword="false"/> when <paramref name="values"/> is too small.</returns>
    public bool GetUtf8(Node node, string socket, ulong index, Span<byte> values, out ulong required)
    {
        int status;
        fixed (byte* data = values) status = Native.GetString(Handle, node.Value, socket, index, data, (ulong)values.Length, out required);
        GC.KeepAlive(lifetime); if (status == 6) return false; Check(status); return true;
    }

    /// <summary>
    /// Reads a node or node-array socket as native node identifiers. Pass an empty span to query the size.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The destination; left unchanged when it is too small.</param>
    /// <param name="required">Receives the number of node identifiers.</param>
    /// <returns><see langword="true"/> when the identifiers were copied; <see langword="false"/> when <paramref name="values"/> is too small.</returns>
    public bool GetNodes(Node node, string socket, Span<ulong> values, out ulong required)
    {
        int status;
        fixed (ulong* data = values) status = Native.GetNodes(Handle, node.Value, socket, data, (ulong)values.Length, out required);
        GC.KeepAlive(lifetime); if (status == 6) return false; Check(status); return true;
    }

    // Process-wide; applies to WebGPU hosts created afterwards. recordDirectory
    // is an app-writable folder for the persisted device-identity record (null
    // disables it).
    /// <summary>
    /// Configures WebGPU pipeline-tier selection for the whole process. It applies to WebGPU hosts
    /// created after the call.
    /// </summary>
    /// <param name="tier">The requested tier.</param>
    /// <param name="recordDirectory">An app-writable directory for the persisted device-identity record (created if missing); <see langword="null"/> or empty disables the record.</param>
    /// <param name="flags">Record and canary options.</param>
    public static void ConfigureTiers(PipelineTier tier, string recordDirectory, PipelineTierFlags flags = PipelineTierFlags.None)
    {
        EnsureSupportedOperatingSystem();
        Native.TierConfig config = new() { Size = 32, Abi = 1, Tier = (uint)tier, Flags = (uint)flags };
        Check(Native.ConfigureTiers(ref config, recordDirectory));
    }

    /// <summary>
    /// Configures the persistent GPU pipeline cache for the whole process. It applies to WebGPU hosts
    /// created after the call. The cache only saves compile time: a cache that is missing, damaged,
    /// outdated or from another adapter is ignored and rebuilt, and films do not change. Where the
    /// GPU runtime offers no cache (see the device report), the call succeeds and nothing is cached.
    /// </summary>
    /// <param name="mode">Whether to cache.</param>
    /// <param name="directory">An app-writable directory for the cache (created if missing); <see langword="null"/> or empty means the record directory of <see cref="ConfigureTiers"/>, else the user's cache directory on Linux, else no cache.</param>
    public static void ConfigurePipelineCache(PipelineCacheMode mode, string directory = null)
    {
        EnsureSupportedOperatingSystem();
        Native.PipelineCacheConfig config = new() { Size = 32, Abi = 1, Mode = (uint)mode };
        Check(Native.ConfigurePipelineCache(ref config, directory));
    }

    // Capability report JSON: backend, adapter, chosen tier and reason, record,
    // canary, compile budget, warnings and compiled pipelines.
    /// <summary>
    /// Returns the host's device capability report as JSON: backend, adapter, chosen tier and the
    /// reason for it, record path and status, canary result, compile budget, warnings, compiled
    /// pipelines and the pipeline cache's state.
    /// </summary>
    /// <returns>The JSON report.</returns>
    public string DeviceReportJson()
    {
        int status = Native.DeviceReport(Handle, null, 0, out ulong required);
        GC.KeepAlive(lifetime);
        if (status != 6) Check(status);
        for (;;)
        {
            byte[] result = new byte[checked((int)required)];
            fixed (byte* data = result) status = Native.DeviceReport(Handle, data, (ulong)result.Length, out required);
            GC.KeepAlive(lifetime);
            if (status == 6) continue;
            Check(status);
            return Encoding.UTF8.GetString(result, 0, checked((int)required - 1));
        }
    }

    /// <summary>
    /// Returns the native node and property registration metadata as JSON. It describes native
    /// properties only; it does not state which features a GPU backend implements.
    /// </summary>
    /// <returns>The JSON registry.</returns>
    public static string RegistryJson()
    {
        EnsureSupportedOperatingSystem();
        int status = Native.Registry(null, 0, out ulong required);
        if (status != 6) Check(status);
        byte[] result = new byte[checked((int)required)];
        fixed (byte* data = result) Check(Native.Registry(data, (ulong)result.Length, out required));
        return Encoding.UTF8.GetString(result, 0, checked((int)required - 1));
    }

    /// <summary>
    /// Sets a string-array socket. Every element is copied before the call returns.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The strings; none may be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">An element is <see langword="null"/>.</exception>
    public void SetStrings(Node node, string socket, ReadOnlySpan<string> values)
    {
        byte[][] utf8 = new byte[values.Length][];
        int total = 0;
        for (int i = 0; i < values.Length; ++i)
        {
            if (values[i] == null) throw new ArgumentNullException(nameof(values), "String array elements cannot be null.");
            utf8[i] = Encoding.UTF8.GetBytes(values[i]);
            total += utf8[i].Length + 1;
        }
        byte[] storage = new byte[Math.Max(total, 1)];
        int[] offsets = new int[values.Length];
        for (int i = 0, offset = 0; i < utf8.Length; ++i)
        {
            offsets[i] = offset;
            utf8[i].CopyTo(storage, offset);
            offset += utf8[i].Length + 1;
        }
        byte*[] pointers = new byte*[values.Length];
        fixed (byte* data = storage)
        {
            for (int i = 0; i < pointers.Length; ++i) pointers[i] = data + offsets[i];
            fixed (byte** list = pointers) Finish(Native.SetStrings(Handle, node.Value, socket, list, (ulong)pointers.Length));
        }
    }

    /// <summary>
    /// Returns a node's native registry type name (for example <c>mesh</c> or <c>diffuse_bsdf</c>).
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The native type name.</returns>
    public string NodeTypeName(Node node)
    {
        int status = Native.NodeType(Handle, node.Value, null, 0, out ulong required);
        GC.KeepAlive(lifetime);
        if (status != 6) Check(status);
        for (;;)
        {
            byte[] result = new byte[checked((int)required)];
            fixed (byte* data = result) status = Native.NodeType(Handle, node.Value, data, (ulong)result.Length, out required);
            GC.KeepAlive(lifetime);
            if (status == 6) continue;
            Check(status);
            return Encoding.UTF8.GetString(result, 0, checked((int)required - 1));
        }
    }

    /// <summary>
    /// Sets a node or node-array socket (for example an object's <c>geometry</c> or a mesh's <c>used_shaders</c>).
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The referenced nodes.</param>
    public void SetNodes(Node node, string socket, ReadOnlySpan<Node> values)
    {
        // Marshal explicit integer IDs without relying on the managed Node layout.
        ulong[] ids = new ulong[values.Length];
        for (int i = 0; i < ids.Length; ++i) ids[i] = values[i].Value;
        fixed (ulong* data = ids) Finish(Native.SetNodes(Handle, node.Value, socket, data, (ulong)ids.Length));
    }

    /// <summary>
    /// Replaces a mesh's triangle geometry. Every face initially uses material 0.
    /// </summary>
    /// <param name="node">A node created with type <c>mesh</c>.</param>
    /// <param name="positions">Vertex positions as x, y, z triples.</param>
    /// <param name="indices">Triangle vertex indices, three per triangle.</param>
    /// <exception cref="ArgumentException">Either span length is not a multiple of three.</exception>
    public void Mesh(Node node, ReadOnlySpan<float> positions, ReadOnlySpan<uint> indices)
    {
        if (positions.Length % 3 != 0 || indices.Length % 3 != 0) throw new ArgumentException("Complete vertices and triangles are required.");
        fixed (float* xyz = positions)
        fixed (uint* triangles = indices)
            Finish(Native.Mesh(Handle, node.Value, xyz, (ulong)(positions.Length / 3), triangles, (ulong)(indices.Length / 3)));
    }

    /// <summary>
    /// Replaces a mesh's geometry with a subdivision cage: polygon faces that each render tessellates with Cycles'
    /// adaptive dicing when the mesh's <c>subdivision_type</c> is linear, and each bake (provisional; object space only).
    /// Every face starts on material 0, flat.
    /// </summary>
    /// <param name="node">A node created with type <c>mesh</c>.</param>
    /// <param name="positions">Cage positions as x, y, z triples.</param>
    /// <param name="faceCorners">The corner count of each face (at least three).</param>
    /// <param name="corners">Every face's vertex indices in order; as many as the face corner counts add up to.</param>
    /// <exception cref="ArgumentException">The positions are not triples.</exception>
    public void SubdivisionMesh(Node node, ReadOnlySpan<float> positions, ReadOnlySpan<uint> faceCorners, ReadOnlySpan<uint> corners)
    {
        if (positions.Length % 3 != 0) throw new ArgumentException("Complete vertices are required.");
        fixed (float* xyz = positions)
        fixed (uint* counts = faceCorners)
        fixed (uint* indices = corners)
            Finish(Native.SubdMesh(Handle, node.Value, xyz, (ulong)(positions.Length / 3), counts, (ulong)faceCorners.Length, indices, (ulong)corners.Length));
    }

    /// <summary>
    /// Replaces a hair geometry's curves. Every curve starts on material 0. Further curve attributes
    /// follow this call, because their element counts derive from the curves.
    /// </summary>
    /// <param name="node">A node created with type <c>hair</c>.</param>
    /// <param name="positions">Key positions as x, y, z triples.</param>
    /// <param name="radii">One radius per key.</param>
    /// <param name="firstKeys">The first key of each curve: the first is 0 and they strictly increase.</param>
    /// <exception cref="ArgumentException">The positions are not triples or the radius count differs from the key count.</exception>
    public void Curves(Node node, ReadOnlySpan<float> positions, ReadOnlySpan<float> radii, ReadOnlySpan<uint> firstKeys)
    {
        if (positions.Length % 3 != 0 || positions.Length / 3 != radii.Length) throw new ArgumentException("Complete keys with one radius each are required.");
        fixed (float* xyz = positions)
        fixed (float* radius = radii)
        fixed (uint* first = firstKeys)
            Finish(Native.Curves(Handle, node.Value, xyz, radius, (ulong)radii.Length, first, (ulong)firstKeys.Length));
    }

    /// <summary>
    /// Sets (or, with one step and no keys, removes) a hair geometry's deformation motion: time-ordered keys whose center
    /// step equals the current keys bit for bit.
    /// </summary>
    /// <param name="node">A node created with type <c>hair</c>.</param>
    /// <param name="steps">The odd number of time steps (3 to 129), or 1 to remove.</param>
    /// <param name="positions">The flattened key positions, <c>steps * keys * 3</c> floats.</param>
    /// <param name="radii">The flattened radii, <c>steps * keys</c> floats, or empty to keep the center radii at every step.</param>
    /// <exception cref="ArgumentException">The positions are not triples or the radius count differs from the key count.</exception>
    /// <exception cref="NativeFailure">The input is malformed (status 1) or the host refused the edit (status 5).</exception>
    public void CurveMotion(Node node, uint steps, ReadOnlySpan<float> positions, ReadOnlySpan<float> radii)
    {
        if (positions.Length % 3 != 0 || (!radii.IsEmpty && positions.Length / 3 != radii.Length)) throw new ArgumentException("Complete keys with one radius each, or no radii, are required.");
        fixed (float* xyz = positions)
        fixed (float* radius = radii)
            Finish(Native.CurveMotion(Handle, node.Value, steps, xyz, radii.IsEmpty ? null : radius, (ulong)(positions.Length / 3)));
    }

    /// <summary>
    /// Replaces a point cloud's points and removes its motion. Every point starts on material 0. Further point
    /// attributes follow this call, because their element counts derive from the points.
    /// </summary>
    /// <param name="node">A node created with type <c>pointcloud</c>.</param>
    /// <param name="positions">Positions as x, y, z triples.</param>
    /// <param name="radii">One radius per point.</param>
    /// <exception cref="ArgumentException">The positions are not triples or the radius count differs from the point count.</exception>
    public void Points(Node node, ReadOnlySpan<float> positions, ReadOnlySpan<float> radii)
    {
        if (positions.Length % 3 != 0 || positions.Length / 3 != radii.Length) throw new ArgumentException("Complete positions with one radius each are required.");
        fixed (float* xyz = positions)
        fixed (float* radius = radii)
            Finish(Native.Points(Handle, node.Value, xyz, radius, (ulong)radii.Length));
    }

    /// <summary>
    /// Sets a point cloud's deformation motion: <paramref name="steps"/> time-ordered sets of positions and radii,
    /// the center set equal to the points bit for bit. One step with empty arrays removes the motion.
    /// </summary>
    /// <param name="node">A node created with type <c>pointcloud</c>.</param>
    /// <param name="steps">The motion step count: 1 removes motion, otherwise odd from 3 to 129.</param>
    /// <param name="positions">Time-ordered positions as x, y, z triples.</param>
    /// <param name="radii">One time-ordered radius per position.</param>
    /// <exception cref="ArgumentException">The positions are not triples or the radius count differs from the position count.</exception>
    public void PointMotion(Node node, uint steps, ReadOnlySpan<float> positions, ReadOnlySpan<float> radii)
    {
        if (positions.Length % 3 != 0 || positions.Length / 3 != radii.Length) throw new ArgumentException("Complete positions with one radius each are required.");
        fixed (float* xyz = positions)
        fixed (float* radius = radii)
            Finish(Native.PointMotion(Handle, node.Value, steps, xyz, radius, (ulong)radii.Length));
    }

    /// <summary>
    /// Replaces a particle system's particles, which the Particle Info shader node reads through an object's
    /// <c>particle_system</c> and <c>particle_index</c> sockets.
    /// </summary>
    /// <param name="node">A node created with type <c>particle_system</c>.</param>
    /// <param name="particles">The particles.</param>
    public void Particles(Node node, ReadOnlySpan<Particle> particles)
    {
        uint[] indices = new uint[particles.Length];
        float[] values = new float[particles.Length * Particle.FloatCount];
        for (int i = 0; i < particles.Length; i++)
        {
            indices[i] = particles[i].Index;
            particles[i].CopyValuesTo(values.AsSpan(i * Particle.FloatCount, Particle.FloatCount));
        }
        fixed (uint* index = indices)
        fixed (float* value = values)
            Finish(Native.Particles(Handle, node.Value, index, value, (ulong)indices.Length));
    }

    /// <summary>
    /// Sets how a hair geometry's curves are rendered.
    /// </summary>
    /// <param name="node">A node created with type <c>hair</c>.</param>
    /// <param name="shape">The curve shape.</param>
    public void SetCurveShape(Node node, CurveShape shape) => Finish(Native.CurveShape(Handle, node.Value, (uint)shape));

    /// <summary>
    /// Sets the scene-wide ribbon tessellation: 2^<paramref name="subdivisions"/> sections per curve segment.
    /// </summary>
    /// <param name="subdivisions">0 to 4; the default is 3.</param>
    public void SetCurveSubdivisions(uint subdivisions) => Finish(Native.CurveSubdivisions(Handle, subdivisions));

    /// <summary>
    /// Sets the wall-clock time limit of this host's later renders and bakes (Cycles' render time limit). A render
    /// with a limit stops once the limit has passed, after its first batch of samples, and returns the samples done
    /// by then, so its film is not reproducible.
    /// </summary>
    /// <param name="seconds">The limit in seconds; 0 (the default) renders every sample.</param>
    public void SetRenderTimeLimit(double seconds) => Finish(Native.RenderTimeLimit(Handle, seconds));

    /// <summary>
    /// Sets on which GPUs this host's later renders and bakes keep the GPU to themselves among all Cycles renders of this
    /// computer that do the same (provisional), and what they do when another render has it.
    /// </summary>
    /// <param name="use">On which GPUs; <see cref="GpuLockUse.Automatic"/> is the default.</param>
    /// <param name="failWhenBusy"><see langword="true"/>: fail at once with <see cref="NativeStatus.Busy"/>; <see langword="false"/>, the default: wait, which <see cref="Cancel"/> ends.</param>
    public void SetGpuLock(GpuLockUse use, bool failWhenBusy = false) => Finish(Native.GpuLock(Handle, (uint)use, failWhenBusy ? 1u : 0u));

    /// <summary>
    /// Sets Cycles' texture limit (provisional): an image whose larger side exceeds <paramref name="maxSize"/> is reduced
    /// when a render or bake loads it, on the host and before any device sees it, by halving until that side fits (a box
    /// filter). It applies to caller images and to Cycles' own (the Sky Texture's), and brings an image within Metal's
    /// 16384-pixel texture limit. The same value is always accepted; a different one fails with
    /// <see cref="NativeStatus.NotReady"/> once a render or bake has loaded images, because Cycles does not load an image
    /// again. Every backend renders with it.
    /// </summary>
    /// <param name="maxSize">0 (the default: images keep their size) to <see cref="int.MaxValue"/> pixels.</param>
    public void SetTextureLimit(uint maxSize) => Finish(Native.TextureLimit(Handle, maxSize));

    /// <summary>
    /// Switches Cycles' BVH spatial splits (provisional): the BVH2 builder splits primitives between nodes in the BVH of
    /// each geometry Cycles keeps in object space (one that several objects use, or one with true displacement, subsurface
    /// scattering or subdivision; never in the scene's top level, for curves or for geometry with motion blur), and
    /// <see cref="Backend.Cpu"/> builds at Embree's high quality; MetalRT ignores it, as in Cycles. A speed setting that
    /// by design changes no film. A change has every BVH built again at the next render or bake. Every backend renders
    /// with it.
    /// </summary>
    /// <param name="enabled"><see langword="true"/> to use spatial splits; <see langword="false"/> is the default.</param>
    public void SetBvhSpatialSplit(bool enabled) => Finish(Native.BvhSpatialSplit(Handle, enabled ? 1u : 0u));

    /// <summary>
    /// Sets the tile size of the host's later renders and bakes (provisional; Cycles' tiled rendering): tiles of
    /// <paramref name="tileSize"/> pixels square, rendered one after another; the native library keeps the finished tiles
    /// in system memory (no file is written) and returns the whole film, every pass included, as an untiled render does.
    /// With tiles the render time limit applies to each tile. Every backend renders with tiles.
    /// </summary>
    /// <param name="tileSize">0 (the default: one tile), 8 to 128, or a multiple of 128 up to 8192; anything else fails
    /// with <see cref="NativeStatus.Invalid"/>.</param>
    public void SetTileSize(uint tileSize) => Finish(Native.TileSize(Handle, tileSize));

    /// <summary>
    /// Creates or replaces a float-based geometry attribute. The element count derives from the
    /// current geometry, so establish the topology first.
    /// </summary>
    /// <param name="geometry">The geometry node.</param>
    /// <param name="name">The attribute name (a standard name with <see cref="AttributeFlags.Standard"/>, otherwise a custom name).</param>
    /// <param name="value">The element type.</param>
    /// <param name="domain">The element domain.</param>
    /// <param name="flags">Standard and subdivision options.</param>
    /// <param name="values">The flattened values; copied before the call returns.</param>
    public void SetAttribute(Node geometry, string name, AttributeValue value, AttributeDomain domain, AttributeFlags flags, ReadOnlySpan<float> values)
    {
        Native.AttributeConfig config = new() { Size = 32, Value = (uint)value, Domain = (uint)domain, Flags = (uint)flags };
        fixed (float* data = values) Finish(Native.SetAttributeFloats(Handle, geometry.Value, name, ref config, data, (ulong)values.Length));
    }

    /// <summary>
    /// Creates or replaces a four-byte-per-element geometry attribute.
    /// </summary>
    /// <param name="geometry">The geometry node.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="domain">The element domain.</param>
    /// <param name="flags">Standard and subdivision options.</param>
    /// <param name="values">The bytes, four per element; copied before the call returns.</param>
    public void SetAttributeBytes(Node geometry, string name, AttributeDomain domain, AttributeFlags flags, ReadOnlySpan<byte> values)
    {
        Native.AttributeConfig config = new() { Size = 32, Value = (uint)AttributeValue.Byte4, Domain = (uint)domain, Flags = (uint)flags };
        fixed (byte* data = values) Finish(Native.SetAttributeBytes(Handle, geometry.Value, name, ref config, data, (ulong)values.Length));
    }

    /// <summary>
    /// Reads a float-based geometry attribute. Normal domains return decoded directions. Pass an empty span to query the size.
    /// </summary>
    /// <param name="geometry">The geometry node.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="flags">Standard and subdivision options used when the attribute was set.</param>
    /// <param name="values">The destination; left unchanged when it is too small.</param>
    /// <param name="required">Receives the number of floats.</param>
    /// <returns><see langword="true"/> when the values were copied; <see langword="false"/> when <paramref name="values"/> is too small.</returns>
    public bool GetAttribute(Node geometry, string name, AttributeFlags flags, Span<float> values, out ulong required)
    {
        int status;
        fixed (float* data = values) status = Native.GetAttributeFloats(Handle, geometry.Value, name, (uint)flags, data, (ulong)values.Length, out required);
        GC.KeepAlive(lifetime); if (status == 6) return false; Check(status); return true;
    }

    /// <summary>
    /// Reads a four-byte-per-element geometry attribute. Pass an empty span to query the size.
    /// </summary>
    /// <param name="geometry">The geometry node.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="flags">Standard and subdivision options used when the attribute was set.</param>
    /// <param name="values">The destination; left unchanged when it is too small.</param>
    /// <param name="required">Receives the number of bytes.</param>
    /// <returns><see langword="true"/> when the bytes were copied; <see langword="false"/> when <paramref name="values"/> is too small.</returns>
    public bool GetAttributeBytes(Node geometry, string name, AttributeFlags flags, Span<byte> values, out ulong required)
    {
        int status;
        fixed (byte* data = values) status = Native.GetAttributeBytes(Handle, geometry.Value, name, (uint)flags, data, (ulong)values.Length, out required);
        GC.KeepAlive(lifetime); if (status == 6) return false; Check(status); return true;
    }

    /// <summary>
    /// Removes a geometry attribute.
    /// </summary>
    /// <param name="geometry">The geometry node.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="flags">Standard and subdivision options used when the attribute was set.</param>
    public void RemoveAttribute(Node geometry, string name, AttributeFlags flags = AttributeFlags.None) => Finish(Native.RemoveAttribute(Handle, geometry.Value, name, (uint)flags));

    // Image bytes are copied by the native call. ReleaseImage drops the caller's
    // ID; graph bindings retain their own native ownership until replaced/destroyed.
    /// <summary>
    /// Creates an immutable in-memory image from tightly packed raw pixels, row zero at v = 0. The
    /// bytes are copied. Sampling, alpha and colorspace come from the node the image is bound to.
    /// </summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="format">The pixel layout.</param>
    /// <param name="pixels">The raw pixel bytes.</param>
    /// <returns>The image identifier.</returns>
    public Image CreateImage(uint width, uint height, ImageFormat format, ReadOnlySpan<byte> pixels)
    {
        Native.ImageConfig config = new() { Size = 32, Width = width, Height = height, Format = (uint)format };
        ulong image;
        fixed (byte* data = pixels) Finish(Native.CreateImage(Handle, ref config, data, (ulong)pixels.Length, out image));
        return new(image);
    }

    /// <summary>
    /// Binds an image to an image or environment texture node. Binding <c>new Image(0)</c> detaches
    /// the in-memory input.
    /// </summary>
    /// <param name="texture">The texture node.</param>
    /// <param name="image">The image to bind.</param>
    public void BindImage(Node texture, Image image) => Finish(Native.BindImage(Handle, texture.Value, image.Value));

    /// <summary>
    /// Binds images to an image texture node as UDIM tiles (provisional; <c>cbc_host_image_bind_tiles</c>):
    /// <paramref name="images"/>[i] at tile <paramref name="tiles"/>[i], the tile covering UV [u, u + 1) x [v, v + 1)
    /// being 1001 + 10 * v + u (u 0 to 9). The tiles are distinct and at least 1001, and every image has the same format.
    /// Replaces any earlier binding of the node; <see cref="BindImage"/> with <c>new Image(0)</c> removes it.
    /// </summary>
    /// <param name="texture">The image texture node (an environment texture node is refused, status 2).</param>
    /// <param name="tiles">The tile numbers.</param>
    /// <param name="images">The images, one per tile.</param>
    /// <exception cref="ArgumentException">The two spans differ in length.</exception>
    /// <exception cref="NativeFailure">A tile number, image or the node is refused (status 1 or 2); nothing changed.</exception>
    public void BindImageTiles(Node texture, ReadOnlySpan<uint> tiles, ReadOnlySpan<Image> images)
    {
        if (tiles.Length != images.Length) throw new ArgumentException("One image per tile number is required.");
        fixed (uint* tileData = tiles)
        fixed (Image* imageData = images)
            Finish(Native.BindImageTiles(Handle, texture.Value, tileData, (ulong*)imageData, (ulong)tiles.Length));
    }

    /// <summary>
    /// Releases the caller's image identifier. Existing graph bindings keep their own ownership until
    /// they are replaced or the host is destroyed.
    /// </summary>
    /// <param name="image">The image to release.</param>
    public void ReleaseImage(Image image) => Finish(Native.ReleaseImage(Handle, image.Value));

    /// <summary>
    /// Creates a tiled image (provisional; <c>cbc_host_image_create_tiled</c>, Cycles' texture cache): a render or bake
    /// loads only the tiles (<paramref name="tileSize"/> pixels square) and mip levels it samples, through
    /// <paramref name="read"/>, which writes one rectangle
    /// of one level (user data, level, x, y, width, height, pixels, row bytes; rows bottom first, in
    /// <paramref name="format"/>) and returns 0, or nonzero to fail the render. The native host calls it on native
    /// threads, only during <see cref="Render"/> and <see cref="Bake"/>, one call at a time per host;
    /// <paramref name="release"/> runs exactly once when the library no longer uses <paramref name="userData"/>, also when
    /// this call fails (then before it returns, here too when the host was disposed). Bind it with <see cref="BindImage"/>
    /// or as UDIM tiles of tiled images; <see cref="UpdateImage"/> refuses it. <see cref="CyclesScene.CreateTiledImage"/>
    /// wraps an <see cref="ITiledImageReader"/>.
    /// </summary>
    /// <param name="width">The width of level 0 in pixels.</param>
    /// <param name="height">The height of level 0 in pixels.</param>
    /// <param name="format">The pixel layout the reader writes.</param>
    /// <param name="read">The unmanaged read callback.</param>
    /// <param name="release">The unmanaged release callback, or null.</param>
    /// <param name="userData">The value passed to both callbacks.</param>
    /// <param name="tileSize">Provisional: the tile side, 0 (64, the default) or a power of two from 64 to 128 on the Metal
    /// backend and to 1024 on the others (<see cref="TiledImage"/>).</param>
    /// <returns>The image identifier.</returns>
    /// <exception cref="ObjectDisposedException">The host was disposed (<paramref name="release"/> has run).</exception>
    /// <exception cref="NativeFailure">The size, format or tile size is invalid, or <paramref name="read"/> is null (status 1).</exception>
    public Image CreateTiledImage(uint width, uint height, ImageFormat format, delegate* unmanaged[Cdecl]<nint, uint, uint, uint, uint, uint, void*, ulong, int> read,
        delegate* unmanaged[Cdecl]<nint, void> release, nint userData, uint tileSize = 0)
    {
        ulong host;
        try
        {
            host = Handle;
        }
        catch (ObjectDisposedException)
        {
            // The native call is never made, so its rule (release runs once, also on failure) is kept here.
            if (release != null) release(userData);
            throw;
        }
        Native.ImageConfig config = new() { Size = 32, Width = width, Height = height, Format = (uint)format, TileSize = tileSize };
        Finish(Native.CreateTiledImage(host, ref config, read, release, userData, out ulong image));
        return new(image);
    }

    /// <summary>
    /// Renders the scene synchronously into scene-linear RGBA floats with a lower-left origin. The
    /// output changes only on success; a failed or cancelled render leaves it untouched.
    /// </summary>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="samples">The number of samples per pixel.</param>
    /// <param name="pixels">The destination, at least <c>width * height * 4</c> floats.</param>
    /// <exception cref="NativeFailure">The render failed or was cancelled (status 4).</exception>
    public void Render(uint width, uint height, uint samples, Span<float> pixels)
    {
        Native.RenderConfig config = new() { Size = 32, Width = width, Height = height, Samples = samples };
        fixed (float* data = pixels) Finish(Native.Render(Handle, ref config, data, (ulong)pixels.Length));
    }

    /// <summary>
    /// Gets a value indicating whether a render is currently running on this host.
    /// </summary>
    public bool IsRendering { get { int s = Native.IsRendering(Handle, out uint active); Finish(s); return active != 0; } }

    /// <summary>
    /// Requests cancellation of the active render. It may be called from another thread.
    /// </summary>
    /// <returns><see langword="true"/> when a render was cancelled; <see langword="false"/> when no render was running.</returns>
    public bool Cancel()
    {
        int status = Native.Cancel(Handle); GC.KeepAlive(lifetime);
        if (status == 5) return false;
        Check(status); return true;
    }

    /// <summary>
    /// Maps a requested backend (including <see cref="Backend.Gpu"/>) to the concrete backend this
    /// native binary creates for it, without probing hardware: Metal for <see cref="Backend.Gpu"/> in
    /// the osx-arm64 (Apple Silicon) build, WebGPU in every other build, osx-x64 (Intel macOS) included.
    /// </summary>
    /// <param name="requested">The requested backend.</param>
    /// <returns>The concrete backend.</returns>
    /// <exception cref="NativeFailure">The backend is not compiled into this binary (status 2).</exception>
    public static Backend ResolveBackend(Backend requested)
    {
        EnsureSupportedOperatingSystem();
        Check(Native.ResolveBackend((uint)requested, out uint resolved));
        return (Backend)resolved;
    }

    /// <summary>
    /// Returns the concrete backend this host renders with (never <see cref="Backend.Gpu"/>). It may be
    /// called while a render runs.
    /// </summary>
    /// <returns>The concrete backend.</returns>
    public Backend GetBackend()
    {
        int status = Native.GetBackend(Handle, out uint backend);
        Finish(status);
        return (Backend)backend;
    }

    /// <summary>
    /// Returns the binary-level capability report as JSON: version, compiled backends, image formats,
    /// pass types, limits and the determinism reference (<c>native/host/ABI.md</c>).
    /// </summary>
    /// <returns>The JSON report.</returns>
    public static string CapabilitiesJson()
    {
        EnsureSupportedOperatingSystem();
        return ReadJson(0, Native.Capabilities, null);
    }

    /// <summary>
    /// Returns this host's capability report as JSON: the binary-level report plus a <c>host</c> object
    /// with the concrete backend, device identity and the device report of <see cref="DeviceReportJson"/>.
    /// </summary>
    /// <returns>The JSON report.</returns>
    public string HostCapabilitiesJson() => ReadJson(Handle, Native.Capabilities, lifetime);

    /// <summary>
    /// Returns the JSON list of the passes captured by the most recent successful render (name, type,
    /// components, written).
    /// </summary>
    /// <returns>The JSON list.</returns>
    /// <exception cref="NativeFailure">No render has succeeded since the last render started (status 5).</exception>
    public string RenderPassesJson() => ReadJson(Handle, Native.RenderPasses, lifetime);

    // The GPUs a WebGPU host can render on (cbc_host_gpus_json); CyclesGpu.GetGpus parses it.
    internal static string GpusJson()
    {
        EnsureSupportedOperatingSystem();
        return ReadJson(0, static (ulong _, byte* json, ulong capacity, out ulong required) => Native.Gpus(json, capacity, out required), null);
    }

    private delegate int JsonReader(ulong host, byte* json, ulong capacity, out ulong required);

    private static string ReadJson(ulong host, JsonReader reader, SafeHandle keepAlive)
    {
        int status = reader(host, null, 0, out ulong required);
        GC.KeepAlive(keepAlive);
        if (status != 6) Check(status);
        for (;;)
        {
            byte[] result = new byte[checked((int)required)];
            fixed (byte* data = result) status = reader(host, data, (ulong)result.Length, out required);
            GC.KeepAlive(keepAlive);
            if (status == 6) continue;
            Check(status);
            return Encoding.UTF8.GetString(result, 0, checked((int)required - 1));
        }
    }

    /// <summary>
    /// Deletes a node and invalidates its identifier: objects, geometry, lights, particle systems,
    /// passes and shaders created with <see cref="CreateNode"/>, and shader graph nodes (their links are
    /// removed). Deleting a shader also invalidates its graph nodes. Singletons and shader output nodes
    /// cannot be deleted.
    /// </summary>
    /// <param name="node">The node to delete.</param>
    /// <exception cref="NativeFailure">Another node still references the node, or the node cannot be deleted (status 1).</exception>
    public void DeleteNode(Node node) => Finish(Native.DeleteNode(Handle, node.Value));

    /// <summary>
    /// Replaces the pixels behind a live image identifier (size and format may change). Every texture
    /// still bound to it uses the new pixels on the next render; bindings made before
    /// <see cref="ReleaseImage"/> keep the pixels they had.
    /// </summary>
    /// <param name="image">The image identifier.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="format">The pixel layout.</param>
    /// <param name="pixels">The tightly packed raw pixel bytes; copied before the call returns.</param>
    /// <exception cref="NativeFailure">The identifier was released, or the size, byte count or values are invalid (status 1).</exception>
    public void UpdateImage(Image image, uint width, uint height, ImageFormat format, ReadOnlySpan<byte> pixels)
    {
        Native.ImageConfig config = new() { Size = 32, Width = width, Height = height, Format = (uint)format };
        fixed (byte* data = pixels) Finish(Native.UpdateImage(Handle, image.Value, ref config, data, (ulong)pixels.Length));
    }

    /// <summary>
    /// Sets a mesh's deformation motion: <paramref name="steps"/> (odd, 3 to 129) time-ordered arrays of
    /// x, y, z vertex positions whose center step equals the current positions bit for bit. Pass
    /// <paramref name="steps"/> 1 with no positions to remove it. Configure it before the mesh's first
    /// render: the native host refuses it afterwards (status 5).
    /// </summary>
    /// <param name="mesh">The mesh node.</param>
    /// <param name="steps">The number of time steps.</param>
    /// <param name="positions">The flattened positions, <c>steps * vertices * 3</c> floats.</param>
    /// <exception cref="NativeFailure">The input is malformed (status 1) or the mesh was already rendered (status 5).</exception>
    public void MotionPositions(Node mesh, uint steps, ReadOnlySpan<float> positions)
    {
        fixed (float* xyz = positions) Finish(Native.MotionPositions(Handle, mesh.Value, steps, xyz, (ulong)positions.Length));
    }

    /// <summary>
    /// Registers (or, with a null callback, clears) the host's native render event callback. The
    /// callback runs on a native render thread or the rendering thread, only while a render runs, and
    /// must not call the native library except <c>cbc_host_error</c> and <c>cbc_host_version</c>;
    /// returning nonzero requests cancellation. After this returns the previous callback is never
    /// invoked again. <see cref="CyclesScene"/> manages this callback itself while it renders.
    /// </summary>
    /// <param name="callback">The unmanaged callback, or null.</param>
    /// <param name="userData">The value passed back to the callback.</param>
    public void SetEventCallback(delegate* unmanaged[Cdecl]<nint, Native.Event*, int> callback, nint userData)
        => Finish(Native.SetEventCallback(Handle, callback, userData));

    /// <summary>
    /// Copies one pass captured by the most recent successful render: raw scene-linear float32, lower-left
    /// origin, <paramref name="components"/> floats per pixel. An empty destination is a size query.
    /// </summary>
    /// <param name="name">The pass name (<c>Combined</c> is always present).</param>
    /// <param name="values">The destination.</param>
    /// <param name="required">Receives the float count the pass holds.</param>
    /// <param name="components">Receives the floats per pixel.</param>
    /// <returns><see langword="true"/> when the values were copied; <see langword="false"/> when the destination is too small.</returns>
    /// <exception cref="NativeFailure">No render has succeeded (status 5), the pass is unknown (status 1) or the device did not write it (status 2).</exception>
    public bool PassFloats(string name, Span<float> values, out ulong required, out uint components)
    {
        int status;
        fixed (float* data = values) status = Native.PassFloats(Handle, name, data, (ulong)values.Length, out required, out components);
        GC.KeepAlive(lifetime);
        if (status == 6) return false;
        Check(status);
        return true;
    }

    /// <summary>
    /// Bakes one mesh's UV layout into raw float32, row 0 at v = 0. An empty destination is a size query
    /// that does not bake.
    /// </summary>
    /// <param name="node">The object to bake.</param>
    /// <param name="settings">The size, samples, type and options.</param>
    /// <param name="values">The destination, changed only on success.</param>
    /// <param name="required">Receives the float count the bake writes.</param>
    /// <param name="components">Receives the floats per pixel.</param>
    /// <returns><see langword="true"/> when the bake ran; <see langword="false"/> when the destination is too small.</returns>
    /// <exception cref="NativeFailure">The bake was rejected (status 1), the device does not bake (status 2), failed (status 3) or was cancelled (status 4).</exception>
    public bool Bake(Node node, in BakeSettings settings, Span<float> values, out ulong required, out uint components)
    {
        NativeStatus status = CyclesAbi.Bake(Handle, node.Value, settings, values, out required, out components);
        GC.KeepAlive(lifetime);
        if (status == NativeStatus.SmallBuffer) return false;
        Check((int)status);
        return true;
    }

    /// <summary>
    /// Reads the map a bake with these settings uses, without rendering, on any backend. An empty
    /// <paramref name="triangles"/> is a size query.
    /// </summary>
    /// <param name="node">The object to bake.</param>
    /// <param name="settings">The size, type and options.</param>
    /// <param name="triangles">Receives one triangle index per pixel (-1 where uncovered).</param>
    /// <param name="coordinates">Receives six floats per pixel (u, v, du/dx, du/dy, dv/dx, dv/dy), or empty.</param>
    /// <param name="required">Receives the pixel count.</param>
    /// <returns><see langword="true"/> when the map was copied; <see langword="false"/> when the destination is too small.</returns>
    /// <exception cref="NativeFailure">The settings or the object were rejected (status 1).</exception>
    public bool BakeMap(Node node, in BakeSettings settings, Span<int> triangles, Span<float> coordinates, out ulong required)
    {
        NativeStatus status = CyclesAbi.BakeMap(Handle, node.Value, settings, triangles, coordinates, out required);
        GC.KeepAlive(lifetime);
        if (status == NativeStatus.SmallBuffer) return false;
        Check((int)status);
        return true;
    }
}
