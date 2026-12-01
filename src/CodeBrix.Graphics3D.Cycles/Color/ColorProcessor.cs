// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text.Json;
using CodeBrix.Graphics3D.Cycles.Internal;
using CodeBrix.Graphics3D.Cycles.Interop;

namespace CodeBrix.Graphics3D.Cycles.Color;

/// <summary>
/// A display/view transform made from a <see cref="ColorConfiguration"/> (provisional): converts pixels from a source
/// colour space (by default the configuration's <c>scene_linear</c> role, the space of a Cycles film) to a display, through
/// a view and optionally a look, in place, with the native library's OpenColorIO.
/// </summary>
/// <remarks>
/// <para>
/// The transform is built as Blender builds its display transform for the same display, view and look at exposure 0,
/// gamma 1 and no white balance or curves: a look is applied from the source to the look's process space and the
/// display/view transform then skips the view's own looks; without a look the view's own looks apply. With Blender's
/// <c>config.ocio</c> the output matches Blender's for the same selection in its Color Management panel (choose a look
/// from <see cref="ColorView.OfferedLooks"/>; Blender never applies another look with a view).
/// </para>
/// <para>
/// <see cref="Apply(Span{float}, int, int, int, int)"/> is safe to call from several threads at once on separate buffers,
/// or on separate row bands of one buffer; the result does not depend on how an image is split. The processor keeps
/// everything it needs: disposing its configuration does not affect it. Disposing the processor while an
/// <see cref="Apply(Span{float}, int, int, int, int)"/> runs on another thread lets that call finish; later calls throw
/// <see cref="ObjectDisposedException"/>.
/// </para>
/// </remarks>
public sealed unsafe class ColorProcessor : IDisposable
{
    private readonly ColorInterop.ProcessorHandle handle;

    /// <summary>
    /// Creates a processor.
    /// </summary>
    /// <param name="configuration">The configuration the names belong to.</param>
    /// <param name="display">An active display (<see cref="ColorConfiguration.Displays"/>), for example <c>sRGB</c>; null or empty for the default display.</param>
    /// <param name="view">An active view of that display, for example <c>AgX</c>; null or empty for the display's default view.</param>
    /// <param name="look">One look's full name (<see cref="ColorConfiguration.Looks"/>), for example <c>AgX - Punchy</c>; null, empty or <c>None</c> (unless the configuration has a look of that name) for no look.</param>
    /// <param name="sourceColorSpace">The colour space or role of the pixels to convert; null or empty for the configuration's <c>scene_linear</c> role.</param>
    /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is null.</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="configuration"/> was disposed.</exception>
    /// <exception cref="NativeFailure">A name does not exist (<see cref="NativeStatus.NotFound"/>; the message names it and lists the valid names), or OpenColorIO cannot build the transform (<see cref="NativeStatus.Failed"/>).</exception>
    public ColorProcessor(ColorConfiguration configuration, string display, string view, string look = null, string sourceColorSpace = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        handle = new ColorInterop.ProcessorHandle(configuration.CreateNativeProcessor(display, view, look, sourceColorSpace));
        try
        {
            Json = ColorInterop.ReadJson(handle.Value, Native.ColorProcessorJson);
            using JsonDocument document = JsonDocument.Parse(Json);
            JsonElement root = document.RootElement;
            SourceColorSpace = root.GetProperty("source").GetString();
            Display = root.GetProperty("display").GetString();
            View = root.GetProperty("view").GetString();
            Look = root.GetProperty("look").GetString();
            IsLookApplied = root.GetProperty("lookApplied").GetBoolean();
            LookProcessSpace = root.GetProperty("lookProcessSpace").GetString();
            ViewLooks = root.GetProperty("viewLooks").GetString();
            IsNoOp = root.GetProperty("isNoOp").GetBoolean();
            CacheId = root.GetProperty("cacheId").GetString();
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Gets the source colour space (the <c>scene_linear</c> role resolved to its colour space when none was named).</summary>
    public string SourceColorSpace { get; }

    /// <summary>Gets the display (the default display resolved when none was named).</summary>
    public string Display { get; }

    /// <summary>Gets the view (the display's default view resolved when none was named).</summary>
    public string View { get; }

    /// <summary>Gets the look that was requested, or an empty string for none (<c>None</c> reads as empty).</summary>
    public string Look { get; }

    /// <summary>
    /// Gets whether <see cref="Look"/> is applied. A look whose process space is empty has no effect, as in Blender; the
    /// view's own looks (<see cref="ViewLooks"/>) then apply as without a look.
    /// </summary>
    public bool IsLookApplied { get; }

    /// <summary>Gets the colour space the look is applied in, or an empty string when no look is applied.</summary>
    public string LookProcessSpace { get; }

    /// <summary>Gets the view's own looks (applied when <see cref="IsLookApplied"/> is false), or an empty string.</summary>
    public string ViewLooks { get; }

    /// <summary>Gets whether the processor leaves pixels unchanged (for example a <c>Raw</c> view).</summary>
    public bool IsNoOp { get; }

    /// <summary>
    /// Gets OpenColorIO's cache identifier of the processor's operations: two processors with the same identifier transform
    /// pixels identically. Suitable for tagging output with the transform that produced it.
    /// </summary>
    public string CacheId { get; }

    /// <summary>Gets the native JSON description the members above were read from (<c>cbc_host_color_processor_json</c>).</summary>
    public string Json { get; }

    /// <summary>
    /// Transforms tightly packed pixels in place (<c>stride</c> = <paramref name="width"/> * <paramref name="components"/>).
    /// </summary>
    /// <param name="pixels">The pixels, rows one after another; at least <paramref name="width"/> * <paramref name="height"/> * <paramref name="components"/> floats.</param>
    /// <param name="width">The pixels per row (1 or more).</param>
    /// <param name="height">The rows (1 or more).</param>
    /// <param name="components">3 (RGB) or 4 (RGBA, straight alpha; the alpha float is never read or written).</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is out of range.</exception>
    /// <exception cref="ArgumentException"><paramref name="pixels"/> is too small.</exception>
    /// <exception cref="ObjectDisposedException">The processor was disposed.</exception>
    public void Apply(Span<float> pixels, int width, int height, int components) =>
        Apply(pixels, width, height, components, checked(width * components));

    /// <summary>
    /// Transforms pixels in place. With 4 components the fourth float of every pixel (alpha) is never read or written:
    /// pass straight (unassociated) colour; nothing is premultiplied or unpremultiplied here. A Cycles film is
    /// premultiplied (see <see cref="Rendering.FilmBuffer"/>), so divide its colour by alpha first where alpha is neither 0
    /// nor 1 if the transform must see the colour of the surface rather than its coverage-weighted colour. Values are not
    /// clamped or sanitized beyond what the transform itself does. Thread-safe (see the remarks on the class).
    /// </summary>
    /// <param name="pixels">The pixels; row <c>y</c> starts at <c>y * stride</c>. It must reach the last pixel: at least <c>(height - 1) * stride + width * components</c> floats.</param>
    /// <param name="width">The pixels per row (1 or more).</param>
    /// <param name="height">The rows (1 or more).</param>
    /// <param name="components">3 (RGB) or 4 (RGBA).</param>
    /// <param name="stride">The distance between the starts of two rows, in floats (at least <paramref name="width"/> * <paramref name="components"/>).</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is out of range.</exception>
    /// <exception cref="ArgumentException"><paramref name="pixels"/> is too small.</exception>
    /// <exception cref="ObjectDisposedException">The processor was disposed.</exception>
    /// <exception cref="NativeFailure">The native call failed.</exception>
    public void Apply(Span<float> pixels, int width, int height, int components, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (components != 3 && components != 4)
            throw new ArgumentOutOfRangeException(nameof(components), components, "components must be 3 (RGB) or 4 (RGBA).");
        long row = (long)width * components;
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, row);
        long needed = (long)(height - 1) * stride + row;
        if (pixels.Length < needed)
            throw new ArgumentException($"The buffer holds {pixels.Length} floats; the image needs {needed} ((height - 1) * stride + width * components).", nameof(pixels));
        bool added = false;
        try
        {
            try
            {
                handle.DangerousAddRef(ref added);
            }
            catch (ObjectDisposedException)
            {
                throw new ObjectDisposedException(GetType().FullName);
            }
            NativeStatus status = CyclesAbi.ColorProcessorApply(handle.Value, pixels, (uint)width, (uint)height, (uint)components, (ulong)stride);
            ColorInterop.Check((int)status);
        }
        finally
        {
            if (added) handle.DangerousRelease();
        }
    }

    /// <summary>
    /// Releases the native processor. An <see cref="Apply(Span{float}, int, int, int, int)"/> running on another thread
    /// finishes first. Calling it more than once has no further effect.
    /// </summary>
    public void Dispose() => handle.Dispose();

    /// <inheritdoc/>
    public override string ToString() => string.IsNullOrEmpty(Look) ? $"{Display} / {View}" : $"{Display} / {View} / {Look}";
}
