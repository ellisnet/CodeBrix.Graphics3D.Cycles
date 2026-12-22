// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;

namespace CodeBrix.Graphics3D.Cycles.Interop;

/// <summary>
/// The raw P/Invoke declarations of the native scene host C ABI (<c>native/host/cycles_host.h</c>),
/// one method per exported <c>cbc_host_*</c> function and one structure per ABI structure. This is
/// the lowest, stable managed tier: every call returns the native <see cref="NativeStatus"/> code as
/// an integer, handles are plain 64-bit integers, and nothing is validated, copied or converted
/// beyond UTF-8 string marshalling. Prefer <see cref="CyclesAbi"/> (spans and status enums) or the
/// typed <see cref="CyclesScene"/> unless you are writing your own binding.
/// </summary>
/// <remarks>
/// Structures carry their own <c>struct_size</c> (32 for most structures here; see each one) and, where present,
/// the <c>abi_version</c> the caller targets (<see cref="CyclesAbi.ExpectedAbiVersion"/>); reserved
/// fields must be zero. Getter functions follow one protocol: they set <c>required</c> even when the
/// destination is too small (status 6), leave the destination unchanged on any failure, and accept a
/// null pointer with capacity zero as a size query. The error text of the most recent failure on the
/// calling thread is read with <see cref="Error"/>.
/// </remarks>
public static unsafe class Native
{
    /// <summary>The native library name the declarations bind to (<c>libcodebrix_cycles_host.so</c> on Linux).</summary>
    public const string Library = "codebrix_cycles_host";

    /// <summary>
    /// The ABI structure <c>CBCHostConfig</c>, passed to <see cref="Create"/>: 40 bytes with the provisional trailing
    /// <see cref="Flags"/> and <see cref="Reserved4"/>; the native library also accepts the earlier 32 bytes (no flags).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct HostConfig
    {
        /// <summary>The structure size in bytes (40; 32 for a configuration without flags).</summary>
        public uint Size;
        /// <summary>The ABI version the caller targets (<c>CBC_HOST_ABI</c>).</summary>
        public uint Abi;
        /// <summary>The backend, a <see cref="Cycles.Backend"/> value.</summary>
        public uint Backend;
        /// <summary>The number of native worker threads (0 to 1024).</summary>
        public uint Threads;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>Reserved; must be zero.</summary>
        public uint R2;
        /// <summary>Reserved; must be zero.</summary>
        public uint R3;
        /// <summary>Provisional: the <see cref="HostFlags"/> of the host (<c>CBC_HOST_*</c> flags).</summary>
        public uint Flags;
        /// <summary>Provisional: reserved; must be zero.</summary>
        public uint Reserved4;
    }

    /// <summary>The ABI structure <c>CBCRenderConfig</c>, passed to <see cref="Render"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RenderConfig
    {
        /// <summary>The structure size in bytes (32).</summary>
        public uint Size;
        /// <summary>The image width in pixels.</summary>
        public uint Width;
        /// <summary>The image height in pixels.</summary>
        public uint Height;
        /// <summary>The number of samples per pixel.</summary>
        public uint Samples;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>Reserved; must be zero.</summary>
        public uint R2;
        /// <summary>Reserved; must be zero.</summary>
        public uint R3;
    }

    /// <summary>The ABI structure <c>CBCPropertyInfo</c>, filled by <see cref="GetProperty"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyInfo
    {
        /// <summary>The structure size in bytes (32); set it before the call.</summary>
        public uint Size;
        /// <summary>The value kind, a <see cref="ValueKind"/> value.</summary>
        public uint ValueType;
        /// <summary>The property flags, a <see cref="Cycles.PropertyFlags"/> combination.</summary>
        public uint Flags;
        /// <summary>The flattened component count per element.</summary>
        public uint Components;
        /// <summary>The current element count (zero when the socket is not readable).</summary>
        public ulong Count;
        /// <summary>Reserved.</summary>
        public ulong Reserved;
    }

    /// <summary>The ABI structure <c>CBCAttributeConfig</c>, passed to the attribute setters.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AttributeConfig
    {
        /// <summary>The structure size in bytes (32).</summary>
        public uint Size;
        /// <summary>The element value type, an <see cref="AttributeValue"/> value.</summary>
        public uint Value;
        /// <summary>The element domain, an <see cref="AttributeDomain"/> value.</summary>
        public uint Domain;
        /// <summary>The attribute flags, an <see cref="AttributeFlags"/> combination.</summary>
        public uint Flags;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>Reserved; must be zero.</summary>
        public uint R2;
        /// <summary>Reserved; must be zero.</summary>
        public uint R3;
    }

    /// <summary>The ABI structure <c>CBCImageConfig</c>, passed to <see cref="CreateImage"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ImageConfig
    {
        /// <summary>The structure size in bytes (32).</summary>
        public uint Size;
        /// <summary>The width in pixels.</summary>
        public uint Width;
        /// <summary>The height in pixels.</summary>
        public uint Height;
        /// <summary>The pixel layout, an <see cref="ImageFormat"/> value.</summary>
        public uint Format;
        /// <summary>Provisional: the tile side of a tiled image (<see cref="CreateTiledImage"/>; 0 for 64); 0 otherwise.</summary>
        public uint TileSize;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>Reserved; must be zero.</summary>
        public uint R2;
        /// <summary>Reserved; must be zero.</summary>
        public uint R3;
    }

    /// <summary>The ABI structure <c>CBCTierConfig</c>, passed to <see cref="ConfigureTiers"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TierConfig
    {
        /// <summary>The structure size in bytes (32).</summary>
        public uint Size;
        /// <summary>The ABI version the caller targets (<c>CBC_HOST_ABI</c>).</summary>
        public uint Abi;
        /// <summary>The requested tier, a <see cref="PipelineTier"/> value.</summary>
        public uint Tier;
        /// <summary>The record and canary options, a <see cref="PipelineTierFlags"/> combination.</summary>
        public uint Flags;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>Reserved; must be zero.</summary>
        public uint R2;
        /// <summary>Reserved; must be zero.</summary>
        public uint R3;
    }

    /// <summary>The ABI structure <c>CBCPipelineCacheConfig</c>, passed to <see cref="ConfigurePipelineCache"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineCacheConfig
    {
        /// <summary>The structure size in bytes (32).</summary>
        public uint Size;
        /// <summary>The ABI version the caller targets (<c>CBC_HOST_ABI</c>).</summary>
        public uint Abi;
        /// <summary>The switch, a <see cref="PipelineCacheMode"/> value.</summary>
        public uint Mode;
        /// <summary>Reserved; must be zero.</summary>
        public uint Flags;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>Reserved; must be zero.</summary>
        public uint R2;
        /// <summary>Reserved; must be zero.</summary>
        public uint R3;
    }

    /// <summary><c>cbc_host_abi_version</c>: the ABI version the loaded native library implements.</summary>
    /// <returns>The native <c>CBC_HOST_ABI</c> value.</returns>
    [DllImport(Library, EntryPoint="cbc_host_abi_version", CallingConvention=CallingConvention.Cdecl)] public static extern uint AbiVersion();

    /// <summary><c>cbc_host_color_config_path</c>: selects the process-wide OpenColorIO configuration.</summary>
    /// <param name="path">The UTF-8 configuration file path.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_config_path", CallingConvention=CallingConvention.Cdecl)] public static extern int ConfigureColor([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    /// <summary><c>cbc_host_tier_config</c>: configures WebGPU pipeline-tier selection for hosts created afterwards.</summary>
    /// <param name="config">The tier configuration.</param>
    /// <param name="directory">The app-writable record directory, or null to disable the record.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_tier_config", CallingConvention=CallingConvention.Cdecl)] public static extern int ConfigureTiers(ref TierConfig config, [MarshalAs(UnmanagedType.LPUTF8Str)] string directory);

    /// <summary><c>cbc_host_pipeline_cache_config</c>: configures the persistent pipeline cache for hosts created afterwards.</summary>
    /// <param name="config">The cache configuration.</param>
    /// <param name="directory">The app-writable cache directory, or null for the default.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_pipeline_cache_config", CallingConvention=CallingConvention.Cdecl)] public static extern int ConfigurePipelineCache(ref PipelineCacheConfig config, [MarshalAs(UnmanagedType.LPUTF8Str)] string directory);

    /// <summary><c>cbc_host_device_report_json</c>: copies the host's device capability report as UTF-8 JSON.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="json">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_device_report_json", CallingConvention=CallingConvention.Cdecl)] public static extern int DeviceReport(ulong host, byte* json, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_attribute_floats</c>: creates or replaces a float-based geometry attribute.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="geometry">The geometry node handle.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="config">The attribute configuration.</param>
    /// <param name="values">The flattened values.</param>
    /// <param name="count">The number of floats.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_attribute_floats", CallingConvention=CallingConvention.Cdecl)] public static extern int SetAttributeFloats(ulong host, ulong geometry, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref AttributeConfig config, float* values, ulong count);

    /// <summary><c>cbc_host_attribute_bytes</c>: creates or replaces a four-byte-per-element geometry attribute.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="geometry">The geometry node handle.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="config">The attribute configuration.</param>
    /// <param name="values">The bytes.</param>
    /// <param name="count">The number of bytes.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_attribute_bytes", CallingConvention=CallingConvention.Cdecl)] public static extern int SetAttributeBytes(ulong host, ulong geometry, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref AttributeConfig config, byte* values, ulong count);

    /// <summary><c>cbc_host_attribute_get_floats</c>: reads a float-based geometry attribute.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="geometry">The geometry node handle.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="flags">The attribute flags it was set with.</param>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in floats.</param>
    /// <param name="required">Receives the float count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_attribute_get_floats", CallingConvention=CallingConvention.Cdecl)] public static extern int GetAttributeFloats(ulong host, ulong geometry, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint flags, float* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_attribute_get_bytes</c>: reads a four-byte-per-element geometry attribute.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="geometry">The geometry node handle.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="flags">The attribute flags it was set with.</param>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_attribute_get_bytes", CallingConvention=CallingConvention.Cdecl)] public static extern int GetAttributeBytes(ulong host, ulong geometry, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint flags, byte* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_attribute_remove</c>: removes a geometry attribute.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="geometry">The geometry node handle.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="flags">The attribute flags it was set with.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_attribute_remove", CallingConvention=CallingConvention.Cdecl)] public static extern int RemoveAttribute(ulong host, ulong geometry, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint flags);

    /// <summary><c>cbc_host_image_create</c>: copies tightly packed raw pixels into a new immutable image.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="config">The image configuration.</param>
    /// <param name="pixels">The pixel bytes.</param>
    /// <param name="count">The pixel byte count.</param>
    /// <param name="image">Receives the image handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_image_create", CallingConvention=CallingConvention.Cdecl)] public static extern int CreateImage(ulong host, ref ImageConfig config, byte* pixels, ulong count, out ulong image);

    /// <summary><c>cbc_host_image_bind</c>: binds an image to an image or environment texture node (zero detaches).</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="texture">The texture node handle.</param>
    /// <param name="image">The image handle, or zero.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_image_bind", CallingConvention=CallingConvention.Cdecl)] public static extern int BindImage(ulong host, ulong texture, ulong image);

    /// <summary>
    /// <c>cbc_host_image_bind_tiles</c> (provisional): binds <paramref name="count"/> images to one image texture node as
    /// UDIM tiles, <paramref name="images"/>[i] at tile <paramref name="tiles"/>[i] (distinct, at least 1001, one format).
    /// </summary>
    /// <param name="host">The host handle.</param>
    /// <param name="texture">The image texture node handle.</param>
    /// <param name="tiles">The tile numbers.</param>
    /// <param name="images">The image handles, one per tile.</param>
    /// <param name="count">The number of tiles.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_image_bind_tiles", CallingConvention=CallingConvention.Cdecl)] public static extern int BindImageTiles(ulong host, ulong texture, uint* tiles, ulong* images, ulong count);

    /// <summary><c>cbc_host_image_release</c>: releases the caller's image handle; bindings keep the pixels.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="image">The image handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_image_release", CallingConvention=CallingConvention.Cdecl)] public static extern int ReleaseImage(ulong host, ulong image);

    /// <summary>
    /// <c>cbc_host_image_create_tiled</c> (provisional): a tiled image, whose tiles and mip levels Cycles' texture cache
    /// loads through <paramref name="read"/> while a render or bake runs. <paramref name="release"/> runs exactly once for
    /// every call, also when the call fails (then before it returns).
    /// </summary>
    /// <param name="host">The host handle.</param>
    /// <param name="config">The image configuration (width, height, format).</param>
    /// <param name="read">The <c>CBCImageTileReadCallback</c>: user data, level, x, y, width, height, pixels, row bytes; 0 for success.</param>
    /// <param name="release">The <c>CBCReleaseCallback</c>, or null.</param>
    /// <param name="userData">The value passed to both callbacks.</param>
    /// <param name="image">Receives the image handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_image_create_tiled", CallingConvention=CallingConvention.Cdecl)] public static extern int CreateTiledImage(ulong host, ref ImageConfig config, delegate* unmanaged[Cdecl]<nint, uint, uint, uint, uint, uint, void*, ulong, int> read, delegate* unmanaged[Cdecl]<nint, void> release, nint userData, out ulong image);

    /// <summary><c>cbc_host_property_info</c>: describes a socket.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="info">The description; set <see cref="PropertyInfo.Size"/> to 32 first.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_property_info", CallingConvention=CallingConvention.Cdecl)] public static extern int GetProperty(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, ref PropertyInfo info);

    /// <summary><c>cbc_host_get_floats</c>: reads a float-based socket as flattened components.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in floats.</param>
    /// <param name="required">Receives the float count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_get_floats", CallingConvention=CallingConvention.Cdecl)] public static extern int GetFloats(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, float* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_get_ints</c>: reads an integer, boolean, enum or unsigned socket as 64-bit integers.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in values.</param>
    /// <param name="required">Receives the value count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_get_ints", CallingConvention=CallingConvention.Cdecl)] public static extern int GetInts(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, long* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_get_uints</c>: reads a uint or uint64 scalar socket.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in values.</param>
    /// <param name="required">Receives the value count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_get_uints", CallingConvention=CallingConvention.Cdecl)] public static extern int GetUInts(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, ulong* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_set_uints</c>: sets a uint or uint64 scalar socket (exactly one value).</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The value.</param>
    /// <param name="count">The value count (1).</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_set_uints", CallingConvention=CallingConvention.Cdecl)] public static extern int SetUInts(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, ulong* values, ulong count);

    /// <summary><c>cbc_host_set_strings</c>: sets a string-array socket from NUL-terminated UTF-8 strings.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">Pointers to NUL-terminated UTF-8 strings (none null).</param>
    /// <param name="count">The string count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_set_strings", CallingConvention=CallingConvention.Cdecl)] public static extern int SetStrings(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, byte** values, ulong count);

    /// <summary><c>cbc_host_get_string</c>: reads one element of a string, enum or string-array socket as UTF-8.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="index">The element index (0 for scalar sockets).</param>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_get_string", CallingConvention=CallingConvention.Cdecl)] public static extern int GetString(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, ulong index, byte* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_get_nodes</c>: reads a node or node-array socket as node handles (zero for an empty reference).</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in handles.</param>
    /// <param name="required">Receives the handle count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_get_nodes", CallingConvention=CallingConvention.Cdecl)] public static extern int GetNodes(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, ulong* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_node_type</c>: copies a node's native registry type name as UTF-8.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="name">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_node_type", CallingConvention=CallingConvention.Cdecl)] public static extern int NodeType(ulong host, ulong node, byte* name, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_registry_json</c>: copies the native node and property registry as UTF-8 JSON.</summary>
    /// <param name="values">The destination, or null with zero capacity for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_registry_json", CallingConvention=CallingConvention.Cdecl)] public static extern int Registry(byte* values, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_error</c>: copies the calling thread's most recent native error text as UTF-8.</summary>
    /// <param name="data">The destination, or null with zero capacity for a size query.</param>
    /// <param name="size">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_error", CallingConvention=CallingConvention.Cdecl)] public static extern int Error(byte* data, ulong size, out ulong required);

    /// <summary><c>cbc_host_create</c>: creates a scene host.</summary>
    /// <param name="config">The host configuration.</param>
    /// <param name="host">Receives the host handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_create", CallingConvention=CallingConvention.Cdecl)] public static extern int Create(ref HostConfig config, out ulong host);

    /// <summary><c>cbc_host_gpus_json</c> (provisional): the GPUs a WebGPU host can render on, as UTF-8 JSON. It probes the hardware.</summary>
    /// <param name="json">The destination, or null with capacity zero for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the size needed, including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_gpus_json", CallingConvention=CallingConvention.Cdecl)] public static extern int Gpus(byte* json, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_create_on_gpus</c> (provisional): creates a scene host on the named GPU.</summary>
    /// <param name="config">The host configuration.</param>
    /// <param name="gpus">The NUL-terminated UTF-8 GPU address (a comma-separated list; one is supported today), or null for the automatic choice.</param>
    /// <param name="host">Receives the host handle.</param>
    /// <returns>The native status code (7 when no GPU has the address).</returns>
    [DllImport(Library, EntryPoint="cbc_host_create_on_gpus", CallingConvention=CallingConvention.Cdecl)] public static extern int CreateOnGpus(ref HostConfig config, byte* gpus, out ulong host);

    /// <summary><c>cbc_host_destroy</c>: removes the handle, cancels active work and waits for cleanup.</summary>
    /// <param name="host">The host handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_destroy", CallingConvention=CallingConvention.Cdecl)] public static extern int Destroy(ulong host);

    /// <summary><c>cbc_host_cancel</c>: cancels the active render (status 5 when nothing is rendering).</summary>
    /// <param name="host">The host handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_cancel", CallingConvention=CallingConvention.Cdecl)] public static extern int Cancel(ulong host);

    /// <summary><c>cbc_host_is_rendering</c>: reports whether a render is running.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="active">Receives 1 while a render runs, otherwise 0.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_is_rendering", CallingConvention=CallingConvention.Cdecl)] public static extern int IsRendering(ulong host, out uint active);

    /// <summary><c>cbc_host_scene_node</c>: gets a scene singleton (<c>camera</c>, <c>background</c>, <c>film</c>, <c>integrator</c>).</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="name">The singleton name.</param>
    /// <param name="node">Receives the node handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_scene_node", CallingConvention=CallingConvention.Cdecl)] public static extern int SceneNode(ulong host, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, out ulong node);

    /// <summary><c>cbc_host_create_node</c>: creates a scene node of a native type.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="type">The native type name.</param>
    /// <param name="node">Receives the node handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_create_node", CallingConvention=CallingConvention.Cdecl)] public static extern int CreateNode(ulong host, [MarshalAs(UnmanagedType.LPUTF8Str)] string type, out ulong node);

    /// <summary><c>cbc_host_shader_output</c>: gets a shader graph's output node.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="shader">The shader node handle.</param>
    /// <param name="node">Receives the output node handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_shader_output", CallingConvention=CallingConvention.Cdecl)] public static extern int ShaderOutput(ulong host, ulong shader, out ulong node);

    /// <summary><c>cbc_host_shader_node</c>: adds a shader node of a native type to a shader graph.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="shader">The shader node handle.</param>
    /// <param name="type">The native shader node type name.</param>
    /// <param name="node">Receives the node handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_shader_node", CallingConvention=CallingConvention.Cdecl)] public static extern int ShaderNode(ulong host, ulong shader, [MarshalAs(UnmanagedType.LPUTF8Str)] string type, out ulong node);

    /// <summary><c>cbc_host_connect</c>: links an output socket to an input socket in one shader graph (socket UI names).</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="from">The source node handle.</param>
    /// <param name="output">The source output socket name.</param>
    /// <param name="to">The destination node handle.</param>
    /// <param name="input">The destination input socket name.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_connect", CallingConvention=CallingConvention.Cdecl)] public static extern int Connect(ulong host, ulong from, [MarshalAs(UnmanagedType.LPUTF8Str)] string output, ulong to, [MarshalAs(UnmanagedType.LPUTF8Str)] string input);

    /// <summary><c>cbc_host_set_floats</c>: sets a float-based socket from flattened components.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The flattened values.</param>
    /// <param name="count">The float count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_set_floats", CallingConvention=CallingConvention.Cdecl)] public static extern int SetFloats(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, float* values, ulong count);

    /// <summary><c>cbc_host_set_ints</c>: sets an integer, boolean, enum or unsigned socket from 64-bit integers.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The values.</param>
    /// <param name="count">The value count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_set_ints", CallingConvention=CallingConvention.Cdecl)] public static extern int SetInts(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, long* values, ulong count);

    /// <summary><c>cbc_host_set_string</c>: sets a string socket, or an enum socket by item name.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="value">The UTF-8 value.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_set_string", CallingConvention=CallingConvention.Cdecl)] public static extern int SetString(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    /// <summary><c>cbc_host_set_nodes</c>: sets a node or node-array socket from node handles.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <param name="socket">The native socket name.</param>
    /// <param name="values">The referenced node handles (zero allowed for a single node socket).</param>
    /// <param name="count">The handle count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_set_nodes", CallingConvention=CallingConvention.Cdecl)] public static extern int SetNodes(ulong host, ulong node, [MarshalAs(UnmanagedType.LPUTF8Str)] string socket, ulong* values, ulong count);

    /// <summary><c>cbc_host_mesh</c>: replaces a mesh's triangle geometry.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="mesh">The mesh node handle.</param>
    /// <param name="xyz">The vertex positions as x, y, z triples.</param>
    /// <param name="vertices">The vertex count.</param>
    /// <param name="indices">The triangle vertex indices.</param>
    /// <param name="triangles">The triangle count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_mesh", CallingConvention=CallingConvention.Cdecl)] public static extern int Mesh(ulong host, ulong mesh, float* xyz, ulong vertices, uint* indices, ulong triangles);

    /// <summary><c>cbc_host_subd_mesh</c>: replaces a mesh's geometry with a subdivision cage of polygon faces.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="mesh">The mesh node handle.</param>
    /// <param name="xyz">The cage positions as x, y, z triples.</param>
    /// <param name="vertices">The vertex count.</param>
    /// <param name="faceCorners">The corner count of each face (at least three).</param>
    /// <param name="faces">The face count.</param>
    /// <param name="corners">Every face's vertex indices in order.</param>
    /// <param name="cornerCount">The corner count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_subd_mesh", CallingConvention=CallingConvention.Cdecl)] public static extern int SubdMesh(ulong host, ulong mesh, float* xyz, ulong vertices, uint* faceCorners, ulong faces, uint* corners, ulong cornerCount);

    /// <summary><c>cbc_host_render</c>: renders synchronously into scene-linear RGBA floats, lower-left origin.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="config">The render configuration.</param>
    /// <param name="pixels">The destination, at least width * height * 4 floats.</param>
    /// <param name="count">The destination capacity in floats.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_render", CallingConvention=CallingConvention.Cdecl)] public static extern int Render(ulong host, ref RenderConfig config, float* pixels, ulong count);

    // Phase D additions to ABI 1 (native/host/ABI.md).

    /// <summary>The ABI structure <c>CBCVersionInfo</c> (96 bytes), filled by <see cref="Version"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct VersionInfo
    {
        /// <summary>The structure size in bytes (96); set it before the call.</summary>
        public uint Size;
        /// <summary>The ABI version the library implements.</summary>
        public uint Abi;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>The NUL-terminated ASCII library version, <c>major.minor.yyyyMMdd.build</c>.</summary>
        public fixed byte LibraryVersion[32];
        /// <summary>The NUL-terminated ASCII pinned upstream Cycles revision.</summary>
        public fixed byte CyclesRevision[48];
    }

    /// <summary>The ABI structure <c>CBCEvent</c> (40 bytes), passed to the callback registered with <see cref="SetEventCallback"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        /// <summary>The structure size as built by the native library; read only fields that fit.</summary>
        public uint Size;
        /// <summary>The event kind, a <see cref="Rendering.RenderEventKind"/> value (<c>CBC_EVENT_*</c>).</summary>
        public uint Kind;
        /// <summary>The completed samples per pixel.</summary>
        public ulong SamplesDone;
        /// <summary>The requested samples per pixel.</summary>
        public ulong SamplesTotal;
        /// <summary>The seconds since the render started.</summary>
        public double ElapsedSeconds;
        /// <summary>The UTF-8 status or error text, valid only during the callback, or null.</summary>
        public byte* Message;
        /// <summary>
        /// Provisional, <see cref="Rendering.RenderEventKind.Film"/> only: <see cref="Width"/> * <see cref="Height"/> * 4
        /// floats of the Combined film so far (scene-linear RGBA, lower-left origin), valid only during the callback; null
        /// for the other kinds.
        /// </summary>
        public float* Film;
        /// <summary>Provisional, <see cref="Rendering.RenderEventKind.Film"/> only: the film width in pixels (0 otherwise).</summary>
        public uint Width;
        /// <summary>Provisional, <see cref="Rendering.RenderEventKind.Film"/> only: the film height in pixels (0 otherwise).</summary>
        public uint Height;
    }

    /// <summary><c>cbc_host_version</c>: fills the library version, ABI and Cycles revision. Callable at any time, including from an event callback.</summary>
    /// <param name="info">The structure to fill; set <see cref="VersionInfo.Size"/> to 96 first.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_version", CallingConvention=CallingConvention.Cdecl)] public static extern int Version(ref VersionInfo info);

    /// <summary><c>cbc_host_resolve_backend</c>: maps a requested backend (including <see cref="Cycles.Backend.Gpu"/>) to the concrete backend this binary creates, without probing hardware.</summary>
    /// <param name="requested">The requested backend.</param>
    /// <param name="resolved">Receives the concrete backend.</param>
    /// <returns>The native status code (2 when the backend is not compiled in).</returns>
    [DllImport(Library, EntryPoint="cbc_host_resolve_backend", CallingConvention=CallingConvention.Cdecl)] public static extern int ResolveBackend(uint requested, out uint resolved);

    /// <summary><c>cbc_host_backend</c>: the concrete backend of an existing host (never <see cref="Cycles.Backend.Gpu"/>).</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="backend">Receives the concrete backend.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_backend", CallingConvention=CallingConvention.Cdecl)] public static extern int GetBackend(ulong host, out uint backend);

    /// <summary><c>cbc_host_capabilities_json</c>: the capability report as UTF-8 JSON (host 0 for the binary-level report).</summary>
    /// <param name="host">The host handle, or zero for the binary-level report.</param>
    /// <param name="json">The destination, or null with capacity zero for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the size needed, including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_capabilities_json", CallingConvention=CallingConvention.Cdecl)] public static extern int Capabilities(ulong host, byte* json, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_delete_node</c>: deletes a node and invalidates its handle; a node another node still references is refused with status 1.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="node">The node handle.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_delete_node", CallingConvention=CallingConvention.Cdecl)] public static extern int DeleteNode(ulong host, ulong node);

    /// <summary><c>cbc_host_image_update</c>: replaces the pixels of a live image handle; textures still bound to it use them on the next render.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="image">The image handle.</param>
    /// <param name="config">The new size and format.</param>
    /// <param name="pixels">The tightly packed pixels.</param>
    /// <param name="count">The pixel byte count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_image_update", CallingConvention=CallingConvention.Cdecl)] public static extern int UpdateImage(ulong host, ulong image, ref ImageConfig config, byte* pixels, ulong count);

    /// <summary><c>cbc_host_curves</c>: replaces a hair geometry's curves.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="hair">The hair node handle.</param>
    /// <param name="xyz">The key positions as x, y, z triples.</param>
    /// <param name="radius">One radius per key.</param>
    /// <param name="keys">The key count.</param>
    /// <param name="firstKeys">The first key of each curve.</param>
    /// <param name="curves">The curve count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_curves", CallingConvention=CallingConvention.Cdecl)] public static extern int Curves(ulong host, ulong hair, float* xyz, float* radius, ulong keys, uint* firstKeys, ulong curves);

    /// <summary><c>cbc_host_curve_motion</c>: sets (or, with one step, removes) a hair geometry's deformation motion.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="hair">The hair node handle.</param>
    /// <param name="steps">The number of time steps.</param>
    /// <param name="xyz">The time-ordered key positions, steps * keys * 3 floats.</param>
    /// <param name="radius">The time-ordered radii, steps * keys floats, or null to keep the center radii.</param>
    /// <param name="count">The key count over all steps.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_curve_motion", CallingConvention=CallingConvention.Cdecl)] public static extern int CurveMotion(ulong host, ulong hair, uint steps, float* xyz, float* radius, ulong count);

    /// <summary><c>cbc_host_points</c>: replaces a point cloud's points.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="points">The point cloud node handle.</param>
    /// <param name="xyz">The positions as x, y, z triples.</param>
    /// <param name="radius">One radius per point.</param>
    /// <param name="count">The point count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_points", CallingConvention=CallingConvention.Cdecl)] public static extern int Points(ulong host, ulong points, float* xyz, float* radius, ulong count);

    /// <summary><c>cbc_host_point_motion</c>: sets a point cloud's deformation motion steps.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="points">The point cloud node handle.</param>
    /// <param name="steps">The motion step count: 1 removes motion, otherwise odd from 3 to 129.</param>
    /// <param name="xyz">The time-ordered positions as x, y, z triples.</param>
    /// <param name="radius">One time-ordered radius per position.</param>
    /// <param name="count">The position count: steps times the point count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_point_motion", CallingConvention=CallingConvention.Cdecl)] public static extern int PointMotion(ulong host, ulong points, uint steps, float* xyz, float* radius, ulong count);

    /// <summary><c>cbc_host_particles</c>: replaces a particle system's particles.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="system">The particle system node handle.</param>
    /// <param name="index">The index of each particle.</param>
    /// <param name="values">Sixteen floats per particle: age, lifetime, location, rotation, size, velocity, angular velocity.</param>
    /// <param name="count">The particle count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_particles", CallingConvention=CallingConvention.Cdecl)] public static extern int Particles(ulong host, ulong system, uint* index, float* values, ulong count);

    /// <summary><c>cbc_host_curve_shape</c>: sets how a hair geometry's curves are rendered.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="hair">The hair node handle.</param>
    /// <param name="shape">The <c>CBC_CURVE_*</c> shape.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_curve_shape", CallingConvention=CallingConvention.Cdecl)] public static extern int CurveShape(ulong host, ulong hair, uint shape);

    /// <summary><c>cbc_host_curve_subdivisions</c>: sets the scene-wide ribbon tessellation, 2^subdivisions sections per segment.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="subdivisions">0 to 4.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_curve_subdivisions", CallingConvention=CallingConvention.Cdecl)] public static extern int CurveSubdivisions(ulong host, uint subdivisions);

    /// <summary><c>cbc_host_motion_positions</c>: sets (odd steps 3 to 129) or removes (steps 1, count 0) a mesh's deformation motion, before or after the mesh's first render.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="mesh">The mesh node handle.</param>
    /// <param name="steps">The number of time steps.</param>
    /// <param name="xyz">The time-ordered position arrays, steps * vertices * 3 floats.</param>
    /// <param name="count">The float count.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_motion_positions", CallingConvention=CallingConvention.Cdecl)] public static extern int MotionPositions(ulong host, ulong mesh, uint steps, float* xyz, ulong count);

    /// <summary><c>cbc_host_set_event_callback</c>: registers (or with a null callback clears) the host's render event callback. The callback must not call the library except <see cref="Error"/> and <see cref="Version"/>; a nonzero return requests cancellation.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="callback">The callback, or null to clear it.</param>
    /// <param name="userData">The value passed back to the callback.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_set_event_callback", CallingConvention=CallingConvention.Cdecl)] public static extern int SetEventCallback(ulong host, delegate* unmanaged[Cdecl]<nint, Event*, int> callback, nint userData);

    /// <summary><c>cbc_host_pass_floats</c>: copies one pass captured by the most recent successful render (raw scene-linear float32, lower-left origin).</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="name">The pass name (<c>Combined</c> is always present).</param>
    /// <param name="values">The destination, or null with capacity zero for a size query.</param>
    /// <param name="capacity">The destination capacity in floats.</param>
    /// <param name="required">Receives the float count needed.</param>
    /// <param name="components">Receives the floats per pixel.</param>
    /// <returns>The native status code (5 before a successful render, 2 for a pass the device did not write).</returns>
    [DllImport(Library, EntryPoint="cbc_host_pass_floats", CallingConvention=CallingConvention.Cdecl)] public static extern int PassFloats(ulong host, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, float* values, ulong capacity, out ulong required, out uint components);

    /// <summary><c>cbc_host_render_passes_json</c>: the JSON list of passes captured by the most recent successful render.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="json">The destination, or null with capacity zero for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the size needed, including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_render_passes_json", CallingConvention=CallingConvention.Cdecl)] public static extern int RenderPasses(ulong host, byte* json, ulong capacity, out ulong required);

    /// <summary>The ABI structure <c>CBCBakeConfig</c> (64 bytes), passed to <see cref="Bake"/> and <see cref="BakeMap"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BakeConfig
    {
        /// <summary>The structure size in bytes (64).</summary>
        public uint Size;
        /// <summary>The output width in pixels.</summary>
        public uint Width;
        /// <summary>The output height in pixels.</summary>
        public uint Height;
        /// <summary>The samples per pixel.</summary>
        public uint Samples;
        /// <summary>The bake type, a <see cref="Rendering.BakeType"/> value.</summary>
        public uint Type;
        /// <summary>The options, <see cref="Rendering.BakeFlags"/> values.</summary>
        public uint Flags;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>The handle of the object to bake.</summary>
        public ulong Object;
        /// <summary>The NUL-terminated UTF-8 name of the UV attribute, or null for the standard one.</summary>
        public byte* UvAttribute;
        /// <summary>The NUL-terminated UTF-8 AOV pass name of an AOV bake, otherwise null.</summary>
        public byte* AovName;
        /// <summary>Reserved; must be zero.</summary>
        public ulong R2;
    }

    /// <summary><c>cbc_host_bake</c>: bakes one mesh's UV layout into raw float32, row 0 at v = 0.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="config">The bake.</param>
    /// <param name="values">The destination, or null with capacity zero for a size query that does not bake.</param>
    /// <param name="capacity">The destination capacity in floats.</param>
    /// <param name="required">Receives the float count needed.</param>
    /// <param name="components">Receives the floats per pixel.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_bake", CallingConvention=CallingConvention.Cdecl)] public static extern int Bake(ulong host, ref BakeConfig config, float* values, ulong capacity, out ulong required, out uint components);

    /// <summary><c>cbc_host_bake_map</c>: the map a bake with this configuration uses, without rendering, on any backend.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="config">The bake.</param>
    /// <param name="triangles">Receives one triangle index per pixel (-1 where uncovered), or null with capacity zero for a size query.</param>
    /// <param name="coordinates">Receives six floats per pixel (u, v, du/dx, du/dy, dv/dx, dv/dy), or null.</param>
    /// <param name="capacity">The capacity in pixels.</param>
    /// <param name="required">Receives the pixel count needed.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_bake_map", CallingConvention=CallingConvention.Cdecl)] public static extern int BakeMap(ulong host, ref BakeConfig config, int* triangles, float* coordinates, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_render_time_limit</c>: the wall-clock time limit of the host's later renders and bakes.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="seconds">The limit in seconds; 0 renders every sample.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_render_time_limit", CallingConvention=CallingConvention.Cdecl)] public static extern int RenderTimeLimit(ulong host, double seconds);

    /// <summary><c>cbc_host_gpu_lock</c>: whether the host's later renders and bakes keep the GPU to themselves among Cycles renders.</summary>
    /// <param name="host">The host handle.</param>
    /// <param name="use">0 on the GPUs that need it, 1 on every GPU, 2 on none.</param>
    /// <param name="whenBusy">0 waits for the other render, 1 returns <c>CBC_BUSY</c>.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_gpu_lock", CallingConvention=CallingConvention.Cdecl)] public static extern int GpuLock(ulong host, uint use, uint whenBusy);

    /// <summary>
    /// <c>cbc_host_texture_limit</c> (provisional): Cycles' texture limit, the larger side an image may have when it loads
    /// (larger images are halved on the host until it fits); fixed once a render or bake has loaded images.
    /// </summary>
    /// <param name="host">The host handle.</param>
    /// <param name="maxSize">0 (no limit) to <see cref="int.MaxValue"/> pixels.</param>
    /// <returns>The native status code (<c>CBC_NOT_READY</c> for a change after images loaded).</returns>
    [DllImport(Library, EntryPoint="cbc_host_texture_limit", CallingConvention=CallingConvention.Cdecl)] public static extern int TextureLimit(ulong host, uint maxSize);

    /// <summary>
    /// <c>cbc_host_bvh_spatial_split</c> (provisional): Cycles' BVH spatial splits; a change has every BVH built again at
    /// the next render or bake.
    /// </summary>
    /// <param name="host">The host handle.</param>
    /// <param name="enabled">0 (the default) or 1.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_bvh_spatial_split", CallingConvention=CallingConvention.Cdecl)] public static extern int BvhSpatialSplit(ulong host, uint enabled);

    /// <summary>
    /// <c>cbc_host_tile_size</c> (provisional): the tile size of the host's later renders and bakes (Cycles' tiled
    /// rendering; the finished tiles stay in memory and the whole film is returned).
    /// </summary>
    /// <param name="host">The host handle.</param>
    /// <param name="tileSize">0 (the default: one tile), 8 to 128, or a multiple of 128 up to 8192.</param>
    /// <returns>The native status code (<c>CBC_INVALID</c> for another size).</returns>
    [DllImport(Library, EntryPoint="cbc_host_tile_size", CallingConvention=CallingConvention.Cdecl)] public static extern int TileSize(ulong host, uint tileSize);

    /// <summary>
    /// The ABI structure <c>CBCColorProcessorConfig</c> (56 bytes, provisional), passed to <see cref="ColorProcessorCreate"/>:
    /// what a display/view processor converts. Every name is a NUL-terminated UTF-8 string or null.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ColorProcessorConfig
    {
        /// <summary>The structure size in bytes (56).</summary>
        public uint Size;
        /// <summary>Flags; must be zero.</summary>
        public uint Flags;
        /// <summary>Reserved; must be zero.</summary>
        public uint R0;
        /// <summary>Reserved; must be zero.</summary>
        public uint R1;
        /// <summary>The source colour space or role; null or empty for the configuration's <c>scene_linear</c> role.</summary>
        public byte* Source;
        /// <summary>The display; null or empty for the configuration's default display.</summary>
        public byte* Display;
        /// <summary>The view of that display; null or empty for the display's default view.</summary>
        public byte* View;
        /// <summary>One look; null, empty or <c>None</c> for no look (the view's own looks then apply).</summary>
        public byte* Look;
        /// <summary>Reserved; must be zero.</summary>
        public ulong R2;
    }

    /// <summary><c>cbc_host_color_config_open</c> (provisional): opens an OpenColorIO configuration file.</summary>
    /// <param name="path">The <c>config.ocio</c> (or <c>.ocioz</c>) path.</param>
    /// <param name="config">Receives the configuration handle (zero on failure).</param>
    /// <returns>The native status code (<c>CBC_NOT_FOUND</c> for a missing file, <c>CBC_FAILED</c> for one OpenColorIO rejects).</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_config_open", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorConfigOpen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out ulong config);

    /// <summary><c>cbc_host_color_config_builtin</c> (provisional): opens one of OpenColorIO's built-in configurations.</summary>
    /// <param name="name">The name, with or without <c>ocio://</c>, or <c>default</c>, <c>cg-config-latest</c> or <c>studio-config-latest</c>.</param>
    /// <param name="config">Receives the configuration handle (zero on failure).</param>
    /// <returns>The native status code (<c>CBC_NOT_FOUND</c> for an unknown name).</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_config_builtin", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorConfigBuiltin([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out ulong config);

    /// <summary><c>cbc_host_color_builtin_configs_json</c> (provisional): the built-in configurations as JSON.</summary>
    /// <param name="json">The destination, or null with capacity zero for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_builtin_configs_json", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorBuiltinConfigs(byte* json, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_color_config_json</c> (provisional): a configuration's displays, views, looks, roles and colour spaces as JSON.</summary>
    /// <param name="config">The configuration handle.</param>
    /// <param name="json">The destination, or null with capacity zero for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_config_json", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorConfigJson(ulong config, byte* json, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_color_config_release</c> (provisional): releases a configuration handle; its processors stay valid.</summary>
    /// <param name="config">The configuration handle.</param>
    /// <returns>The native status code (<c>CBC_INVALID</c> for a released or unknown handle).</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_config_release", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorConfigRelease(ulong config);

    /// <summary><c>cbc_host_color_processor_create</c> (provisional): creates a display/view processor with Blender's construction.</summary>
    /// <param name="config">The configuration handle.</param>
    /// <param name="settings">What the processor converts.</param>
    /// <param name="processor">Receives the processor handle (zero on failure).</param>
    /// <returns>The native status code (<c>CBC_NOT_FOUND</c> for an unknown colour space, display, view or look).</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_processor_create", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorProcessorCreate(ulong config, ref ColorProcessorConfig settings, out ulong processor);

    /// <summary><c>cbc_host_color_processor_json</c> (provisional): what a processor converts, as JSON.</summary>
    /// <param name="processor">The processor handle.</param>
    /// <param name="json">The destination, or null with capacity zero for a size query.</param>
    /// <param name="capacity">The destination capacity in bytes.</param>
    /// <param name="required">Receives the byte count including the trailing NUL.</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_processor_json", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorProcessorJson(ulong processor, byte* json, ulong capacity, out ulong required);

    /// <summary><c>cbc_host_color_processor_apply</c> (provisional): transforms float32 pixels in place; safe on several threads at once.</summary>
    /// <param name="processor">The processor handle.</param>
    /// <param name="pixels">The first pixel.</param>
    /// <param name="floatCount">The buffer size in floats; it must reach the last pixel.</param>
    /// <param name="width">The pixels per row (1 or more).</param>
    /// <param name="height">The rows (1 or more).</param>
    /// <param name="components">3 (RGB) or 4 (RGBA; the fourth float is never read or written).</param>
    /// <param name="rowStride">The distance between rows in floats (at least <paramref name="width"/> * <paramref name="components"/>).</param>
    /// <returns>The native status code.</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_processor_apply", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorProcessorApply(ulong processor, float* pixels, ulong floatCount, uint width, uint height, uint components, ulong rowStride);

    /// <summary><c>cbc_host_color_processor_release</c> (provisional): releases a processor handle.</summary>
    /// <param name="processor">The processor handle.</param>
    /// <returns>The native status code (<c>CBC_INVALID</c> for a released or unknown handle).</returns>
    [DllImport(Library, EntryPoint="cbc_host_color_processor_release", CallingConvention=CallingConvention.Cdecl)] public static extern int ColorProcessorRelease(ulong processor);
}
