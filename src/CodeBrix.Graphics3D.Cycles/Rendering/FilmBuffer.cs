// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using CodeBrix.Imaging.ViewTransforms.Film;

namespace CodeBrix.Graphics3D.Cycles.Rendering;

/// <summary>
/// A rendered film or pass: raw scene-linear float32, <see cref="Components"/> floats per pixel (four,
/// RGBA, for the combined pass), rows bottom to top (row 0 is the bottom of the image, the lower-left
/// origin of the native host). Values are unclamped and not display-encoded: <see cref="ToSceneLinearFilm"/>
/// wraps a colour film for a CodeBrix.Imaging view transform (built-in AgX, or OpenColorIO through
/// <see cref="ViewTransforms.OpenColorIOProvider"/>), which flips the rows, unpremultiplies and encodes it.
/// </summary>
/// <remarks>
/// The combined pass has premultiplied (associated) alpha, as Cycles writes it: red, green and blue are
/// already multiplied by alpha. Alpha is the pixel's coverage by the scene, 1 where the background is
/// opaque; with a transparent background (<c>BackgroundNode.Transparent</c>) it is below 1 at antialiased
/// edges, behind transparent and semi-transparent surfaces and where the background shows (there colour
/// and alpha are both 0), and the colour of such a pixel is the coverage-weighted colour. To get straight
/// colour, divide red, green and blue by alpha where alpha is neither 0 nor 1 (Blender does this before its
/// display transform and multiplies by alpha again afterwards).
/// </remarks>
public sealed class FilmBuffer
{
    /// <summary>The number of floats per pixel of the combined pass (red, green, blue, alpha).</summary>
    public const int Channels = 4;

    // Native pass types (RenderPassInfo.Type) whose values are data, not colour: a view transform would make no sense of them.
    private static readonly HashSet<string> DataPassTypes = new(StringComparer.Ordinal)
    {
        "adaptive_aux_buffer", "aov_value", "bake_differential", "bake_primitive", "bake_seed", "cryptomatte",
        "denoising_backward_motion", "denoising_depth", "denoising_normal", "denoising_previous", "denoising_roughness",
        "denoising_specular_motion", "depth", "material_id", "mist", "motion", "motion_weight", "normal", "object_id",
        "position", "render_time", "roughness", "sample_count", "shadow_catcher_sample_count", "uv", "volume_majorant",
        "volume_majorant_sample_count",
    };

    private readonly float[] pixels;
    private readonly string dataKind;

    internal FilmBuffer(uint width, uint height, float[] pixels, RenderPass pass)
        : this(width, height, pixels, pass, "Combined", Channels)
    {
    }

    internal FilmBuffer(uint width, uint height, float[] pixels, RenderPass pass, string passName, int components, string dataKind = null)
    {
        Width = checked((int)width);
        Height = checked((int)height);
        this.pixels = pixels;
        Pass = pass;
        PassName = passName;
        Components = components;
        this.dataKind = dataKind;
    }

    // The data kind of a native pass type (its name), or null for a colour pass.
    internal static string DataKindOfPassType(string nativeType) => nativeType != null && DataPassTypes.Contains(nativeType) ? nativeType : null;

    // The data kind of a bake type (its name), or null for a colour bake.
    internal static string DataKindOfBakeType(BakeType type) => type switch
    {
        BakeType.Position or BakeType.Normal or BakeType.Uv or BakeType.Roughness or BakeType.ObjectId or BakeType.MaterialId
            or BakeType.Depth or BakeType.Mist or BakeType.AovValue => type.ToString(),
        _ => null,
    };

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the floats per pixel: 4 for <see cref="RenderPass.Combined"/>, otherwise as the native pass reports (1, 3 or 4).</summary>
    public int Components { get; }

    /// <summary>Gets the row stride in floats (<c>Width * Components</c>; rows are tightly packed).</summary>
    public int Stride => Width * Components;

    /// <summary>Gets the kind of pass this film holds.</summary>
    public RenderPass Pass { get; }

    /// <summary>Gets the native pass name (<c>Combined</c> for the combined pass).</summary>
    public string PassName { get; }

    /// <summary>Gets all pixels, row 0 (the bottom row) first.</summary>
    public ReadOnlyMemory<float> Pixels => pixels;

    /// <summary>Gets all pixels as a span, row 0 (the bottom row) first.</summary>
    public ReadOnlySpan<float> Span => pixels;

    /// <summary>
    /// Gets one row of pixels.
    /// </summary>
    /// <param name="y">The row index, 0 being the bottom row.</param>
    /// <returns>The row's <see cref="Stride"/> floats.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="y"/> is outside the image.</exception>
    public ReadOnlySpan<float> GetRow(int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
        return pixels.AsSpan(y * Stride, Stride);
    }

    /// <summary>
    /// Copies the pixels into a caller-owned buffer.
    /// </summary>
    /// <param name="destination">At least <c>Width * Height * Components</c> floats.</param>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    public void CopyTo(Span<float> destination) => pixels.AsSpan().CopyTo(destination);

    /// <summary>
    /// Returns a copy of the pixels.
    /// </summary>
    /// <returns>A new array of <c>Width * Height * Components</c> floats.</returns>
    public float[] ToArray() => (float[])pixels.Clone();

    /// <summary>
    /// Wraps the film, without copying it, as a CodeBrix.Imaging <see cref="SceneLinearFilm"/> for a view transform
    /// (<c>ViewTransform.AgX</c> or <c>ViewTransform.Apply</c>): <see cref="Width"/> by <see cref="Height"/>,
    /// <see cref="Components"/> floats per pixel, rows bottom to top, premultiplied alpha (a 3-component pass has no
    /// alpha and is taken as opaque). The film shares this buffer's pixels, which never change.
    /// </summary>
    /// <returns>The film.</returns>
    /// <exception cref="InvalidOperationException">
    /// The film is not a colour film: it has 1 float per pixel (depth, mist, an AOV value, ...), or it is a pass or bake
    /// of data rather than colour (normal, position, UV, motion, roughness, object or material IDs, Cryptomatte,
    /// sample counts, ...). Wrap such data yourself if you really want to view it:
    /// <c>new SceneLinearFilm(film.Pixels, film.Width, film.Height, layout)</c>.
    /// </exception>
    public SceneLinearFilm ToSceneLinearFilm()
    {
        if (Components != 3 && Components != 4)
            throw new InvalidOperationException($"The film '{PassName}' has {Components} float{(Components == 1 ? "" : "s")} per pixel; " +
                "a view transform needs a colour film with 3 (RGB) or 4 (RGBA) floats per pixel.");
        if (dataKind != null)
            throw new InvalidOperationException($"The film '{PassName}' holds {dataKind} data, not colour; a view transform applies to colour films only.");
        SceneLinearFilmLayout layout = Components == 4 ? SceneLinearFilmLayout.Default : new SceneLinearFilmLayout { Components = 3 };
        return new SceneLinearFilm(pixels, Width, Height, layout);
    }
}
