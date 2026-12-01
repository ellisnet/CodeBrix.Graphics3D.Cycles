// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Runtime.InteropServices;
using System.Text;
using CodeBrix.Graphics3D.Cycles.Interop;
using Microsoft.Win32.SafeHandles;

namespace CodeBrix.Graphics3D.Cycles.Internal;

/// <summary>
/// The native handles and calls behind <see cref="Color.ColorConfiguration"/> and <see cref="Color.ColorProcessor"/>:
/// each handle is owned by a <see cref="SafeHandle"/> that releases it exactly once (on dispose or, for a leaked object,
/// on finalization), and every call keeps its handle referenced for its duration.
/// </summary>
internal static unsafe class ColorInterop
{
    internal delegate int JsonReader(ulong handle, byte* json, ulong capacity, out ulong required);

    /// <summary>Owns a <c>CBCColorConfig</c> handle.</summary>
    internal sealed class ConfigHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ConfigHandle(ulong value) : base(true)
        {
            SetHandle(unchecked((nint)value));
        }

        public ulong Value => unchecked((ulong)handle);

        protected override bool ReleaseHandle() => Native.ColorConfigRelease(Value) == 0;
    }

    /// <summary>Owns a <c>CBCColorProcessor</c> handle.</summary>
    internal sealed class ProcessorHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ProcessorHandle(ulong value) : base(true)
        {
            SetHandle(unchecked((nint)value));
        }

        public ulong Value => unchecked((ulong)handle);

        protected override bool ReleaseHandle() => Native.ColorProcessorRelease(Value) == 0;
    }

    private static volatile bool available;

    /// <summary>
    /// Loads the native host (with the platform-package guidance when it cannot be loaded) and checks once that it has
    /// the colour management functions.
    /// </summary>
    /// <exception cref="NotSupportedException">The loaded native host predates the colour management functions.</exception>
    internal static void EnsureLoaded()
    {
        CyclesHost.EnsureSupportedOperatingSystem();
        if (available) return;
        try
        {
            Native.ColorBuiltinConfigs(null, 0, out _);
            available = true;
        }
        catch (EntryPointNotFoundException exception)
        {
            throw new NotSupportedException("The loaded native Cycles host (" + Native.Library + ") has no colour management " +
                "functions: it was built before them. Use a native host built from the same sources as this library.", exception);
        }
    }

    /// <summary>Throws <see cref="NativeFailure"/> with the native error text for a failing status.</summary>
    internal static void Check(int status) => CyclesHost.Check(status);

    /// <summary>Reads a native JSON text through the size-query protocol, retrying when it grew in between.</summary>
    internal static string ReadJson(ulong handle, JsonReader reader)
    {
        int status = reader(handle, null, 0, out ulong required);
        if (status != (int)NativeStatus.SmallBuffer) Check(status);
        for (;;)
        {
            byte[] result = new byte[checked((int)required)];
            fixed (byte* data = result) status = reader(handle, data, (ulong)result.Length, out required);
            if (status == (int)NativeStatus.SmallBuffer) continue;
            Check(status);
            return Encoding.UTF8.GetString(result, 0, checked((int)required - 1));
        }
    }

    /// <summary>Runs a call with the handle referenced, so a concurrent dispose releases it only afterwards.</summary>
    internal static T WithHandle<T>(SafeHandle owner, object disposedObject, Func<ulong, T> call)
    {
        bool added = false;
        try
        {
            try
            {
                owner.DangerousAddRef(ref added);
            }
            catch (ObjectDisposedException)
            {
                throw new ObjectDisposedException(disposedObject.GetType().FullName);
            }
            return call(unchecked((ulong)owner.DangerousGetHandle()));
        }
        finally
        {
            if (added) owner.DangerousRelease();
        }
    }
}
