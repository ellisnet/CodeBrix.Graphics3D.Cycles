// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using CodeBrix.Graphics3D.Cycles.Color;
using CodeBrix.Imaging.ViewTransforms;

namespace CodeBrix.Graphics3D.Cycles.ViewTransforms;

/// <summary>
/// A CodeBrix.Imaging view transform (<see cref="IColorTransform"/>) backed by an OpenColorIO
/// <see cref="ColorProcessor"/> of the native host: one display, view and optional look of a colour configuration, for
/// example Blender's <c>config.ocio</c> with display <c>sRGB</c> and view <c>AgX</c>. Made by
/// <see cref="OpenColorIOProvider"/> (cached, through <c>ColorManagement</c> or directly) or by <see cref="Create"/>.
/// </summary>
/// <remarks>
/// <see cref="Apply"/> receives what every CodeBrix.Imaging view transform receives (scene-linear Rec.709 RGBA with
/// straight alpha, exposure applied, sanitized) and hands it to <see cref="ColorProcessor.Apply(Span{float}, int, int, int, int)"/>
/// with 4 components: colour is replaced by the display-encoded result and alpha is never read or written. It is
/// thread-safe, so the CodeBrix.Imaging pipeline applies it to row bands in parallel. The transform keeps its processor
/// alive; the processor does not need its configuration any more.
/// </remarks>
public sealed class OpenColorIOTransform : IColorTransform
{
    /// <summary>
    /// Wraps a processor the caller owns (and disposes when it no longer uses the transform).
    /// </summary>
    /// <param name="processor">The processor; its source colour space must be scene-linear Rec.709, the space of a Cycles film.</param>
    /// <param name="outputEncoding">The display encoding of the processor's output (see <see cref="OpenColorIOProvider.GetOutputEncoding(string)"/>).</param>
    /// <param name="configurationName">A short name of the configuration for <see cref="Name"/> (a file name or a built-in name); null or empty to leave it out.</param>
    /// <exception cref="ArgumentNullException"><paramref name="processor"/> is null.</exception>
    public OpenColorIOTransform(ColorProcessor processor, DisplayEncoding outputEncoding, string configurationName = null)
        : this(processor, outputEncoding, configurationName, ColorConfiguration.OpenColorIOVersion)
    {
    }

    internal OpenColorIOTransform(ColorProcessor processor, DisplayEncoding outputEncoding, string configurationName, string openColorIOVersion)
    {
        ArgumentNullException.ThrowIfNull(processor);
        Processor = processor;
        OutputEncoding = outputEncoding;
        ConfigurationName = string.IsNullOrEmpty(configurationName) ? null : configurationName;
        string look = processor.IsLookApplied ? $", look {processor.Look}" : string.IsNullOrEmpty(processor.Look) ? "" : $", look {processor.Look} (no effect)";
        Name = $"OpenColorIO {openColorIOVersion}: " + (ConfigurationName == null ? "" : ConfigurationName + ", ") +
            $"display {processor.Display}, view {processor.View}{look}, source {processor.SourceColorSpace}";
    }

    /// <summary>
    /// Creates a transform from an open configuration without the provider's cache. The transform owns a new processor:
    /// it is released when the transform is no longer reachable, or dispose <see cref="Processor"/> when done.
    /// </summary>
    /// <param name="configuration">The configuration; it may be disposed afterwards.</param>
    /// <param name="display">The display; null or empty for the configuration's default display.</param>
    /// <param name="view">A view of that display; null or empty for the display's default view.</param>
    /// <param name="look">A look's full name (for example <c>AgX - Punchy</c>); null, empty or <c>None</c> for no look.</param>
    /// <param name="sourceColorSpace">
    /// The colour space of the film: null or empty for the default, the <c>Linear Rec.709 (sRGB)</c> colour space of
    /// OpenColorIO's built-in configurations and the <c>scene_linear</c> role of any other configuration.
    /// </param>
    /// <returns>The transform; its <see cref="OutputEncoding"/> follows <see cref="OpenColorIOProvider.GetOutputEncoding(string)"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is null.</exception>
    /// <exception cref="NativeFailure">A name does not exist (<see cref="NativeStatus.NotFound"/>; the message lists the valid names).</exception>
    public static OpenColorIOTransform Create(ColorConfiguration configuration, string display = null, string view = null, string look = null, string sourceColorSpace = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ColorProcessor processor = configuration.CreateProcessor(display, view, look, OpenColorIOProvider.DefaultSourceColorSpace(configuration, sourceColorSpace));
        try
        {
            return new OpenColorIOTransform(processor, OpenColorIOProvider.GetOutputEncoding(configuration, processor.Display, processor.View),
                ConfigurationLabel(configuration), ColorConfiguration.OpenColorIOVersion);
        }
        catch
        {
            processor.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public string ProviderId => OpenColorIOProvider.ProviderId;

    /// <summary>
    /// Gets the description recorded in the tag of every image the transform produces: the OpenColorIO version, the
    /// configuration's file or built-in name, the display, the view, the look and the source colour space.
    /// </summary>
    public string Name { get; }

    /// <inheritdoc/>
    public DisplayEncoding OutputEncoding { get; }

    /// <summary>Gets the configuration's file name or built-in name, or null when none was given.</summary>
    public string ConfigurationName { get; }

    /// <summary>
    /// Gets the processor that does the work. A transform from <see cref="OpenColorIOProvider"/> shares it with every
    /// equal request: never dispose it. Its <see cref="ColorProcessor.CacheId"/> identifies the transform exactly.
    /// </summary>
    public ColorProcessor Processor { get; }

    /// <summary>
    /// Transforms a block of straight-alpha RGBA pixels in place: colour to display-encoded values, alpha untouched.
    /// </summary>
    /// <param name="pixels">The pixels: <paramref name="height"/> rows of <paramref name="width"/> RGBA pixels.</param>
    /// <param name="width">The pixels per row.</param>
    /// <param name="height">The rows.</param>
    /// <param name="stride">The distance between the starts of two rows, in floats (at least <c>width * 4</c>).</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is out of range.</exception>
    /// <exception cref="ArgumentException"><paramref name="pixels"/> is too small.</exception>
    /// <exception cref="ObjectDisposedException">The processor was disposed.</exception>
    public void Apply(Span<float> pixels, int width, int height, int stride) => Processor.Apply(pixels, width, height, 4, stride);

    /// <inheritdoc/>
    public override string ToString() => Name;

    internal static string ConfigurationLabel(ColorConfiguration configuration) =>
        configuration.IsBuiltin ? "ocio://" + configuration.Location : Path.GetFileName(configuration.Location);
}
