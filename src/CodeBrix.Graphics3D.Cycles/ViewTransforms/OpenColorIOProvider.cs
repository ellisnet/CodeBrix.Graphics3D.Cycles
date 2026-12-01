// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeBrix.Graphics3D.Cycles.Color;
using CodeBrix.Graphics3D.Cycles.Internal;
using CodeBrix.Graphics3D.Cycles.Interop;
using CodeBrix.Imaging.ViewTransforms;
using CodeBrix.Imaging.ViewTransforms.Providers;

namespace CodeBrix.Graphics3D.Cycles.ViewTransforms;

/// <summary>
/// The CodeBrix.Imaging colour-management provider backed by the OpenColorIO of the native Cycles host: view
/// transforms from a colour configuration file (for example Blender's own <c>config.ocio</c>, for Blender's exact AgX,
/// Filmic, Standard, ... looks) or one of OpenColorIO's built-in configurations, selected by display, view and look name.
/// </summary>
/// <remarks>
/// <para>
/// Register it explicitly, once, with <see cref="Register"/> (or construct one and pass it to
/// <c>ColorManagement.Register</c>); nothing is registered by loading this assembly. Then ask for it with
/// <c>ColorTransformRequest.ProviderId = OpenColorIOProvider.ProviderId</c>. It can also be used without the registry:
/// <see cref="CreateTransform(string, string, string, string, string)"/>, or <see cref="OpenColorIOTransform.Create"/>
/// with an open <see cref="ColorConfiguration"/>.
/// </para>
/// <para>
/// Request mapping (<see cref="CreateTransform(ColorTransformRequest)"/>):
/// <c>Source</c> is the path of a <c>config.ocio</c> (or <c>.ocioz</c>) file, or <c>ocio://</c> followed by a built-in
/// configuration name (<c>ocio://default</c>, <c>ocio://cg-config-latest</c>, ...); null or empty means
/// <see cref="DefaultSource"/>. A configuration file finds its LUTs through its own search path, relative to its
/// folder, so keep the whole configuration folder (for Blender: <c>datafiles/colormanagement</c>) together.
/// <c>Display</c> and <c>View</c> are names; null or empty selects the configuration's default display and that
/// display's default view. <c>Look</c> is a look's full name (<c>AgX - Punchy</c>); null, empty or <c>None</c> means no
/// look, and a short name (<c>Punchy</c>) that is not itself a look stands for <c>&lt;view&gt; - &lt;name&gt;</c>, the way
/// Blender's panel shows its looks. <c>Settings</c> may hold <see cref="SourceColorSpaceSetting"/>,
/// <see cref="OfferedLooksOnlySetting"/> and <see cref="OutputEncodingSetting"/>; any other key is refused. An unknown
/// file, configuration, display, view, look or colour space throws (a <see cref="NativeFailure"/> whose message lists
/// the valid names), so <c>ColorManagement.Resolve</c> falls back visibly under <c>PreferExternal</c> or throws under
/// <c>RequireExternal</c>.
/// </para>
/// <para>
/// Transforms are cached: equal requests for an unchanged configuration file return the same
/// <see cref="OpenColorIOTransform"/> (one parsed configuration and one processor), so a request per frame costs a
/// dictionary lookup and a file time and size check. A configuration file whose last write time or size changed is
/// read again. The cache checks the configuration file itself, not the LUT files it names: after changing a LUT, call
/// <see cref="ClearCache"/>. Every member is thread-safe.
/// </para>
/// </remarks>
public sealed class OpenColorIOProvider : IColorManagementProvider
{
    /// <summary>The provider's identifier, for <c>ColorTransformRequest.ProviderId</c>: <c>codebrix.cycles.ocio</c>.</summary>
    public const string ProviderId = "codebrix.cycles.ocio";

    /// <summary>The configuration used when a request names none: OpenColorIO's default built-in configuration, <c>ocio://default</c>.</summary>
    public const string DefaultSource = "ocio://default";

    /// <summary>
    /// The <c>Settings</c> key naming the colour space of the film. Without it: the <c>Linear Rec.709 (sRGB)</c> colour
    /// space of OpenColorIO's built-in configurations (whose <c>scene_linear</c> role is ACEScg), and the
    /// <c>scene_linear</c> role of any other configuration (Blender's: <c>Linear Rec.709</c>). CodeBrix.Imaging hands a
    /// transform scene-linear Rec.709, the colour space of a Cycles film.
    /// </summary>
    public const string SourceColorSpaceSetting = "sourceColorSpace";

    /// <summary>
    /// The <c>Settings</c> key that, set to <c>true</c>, accepts only a look Blender's Color Management panel offers for
    /// the view (<see cref="ColorView.OfferedLooks"/>, for example the <c>AgX - ...</c> looks for <c>AgX</c>), so the
    /// result is always a choice Blender can make. The default, <c>false</c>, accepts any look of the configuration.
    /// </summary>
    public const string OfferedLooksOnlySetting = "offeredLooksOnly";

    /// <summary>
    /// The <c>Settings</c> key that overrides the <see cref="IColorTransform.OutputEncoding"/> worked out by
    /// <see cref="GetOutputEncoding(string)"/>: <c>Srgb</c>, <c>DisplayP3</c> or <c>Other</c> (case-insensitive), for a
    /// configuration whose display colour spaces have other names.
    /// </summary>
    public const string OutputEncodingSetting = "outputEncoding";

    private const string BuiltinPrefix = "ocio://";
    private const string BuiltinRec709 = "Linear Rec.709 (sRGB)";
    private const string UseDisplayName = "<USE_DISPLAY_NAME>";
    private static readonly string[] SettingKeys = [SourceColorSpaceSetting, OfferedLooksOnlySetting, OutputEncodingSetting];
    private static readonly object RegistrationGate = new();
    private static OpenColorIOProvider shared;
    private static string openColorIOVersion;

    private readonly object gate = new();
    private readonly Dictionary<string, CachedConfiguration> configurations = new(StringComparer.Ordinal);
    private readonly Dictionary<TransformKey, OpenColorIOTransform> transforms = new();

    /// <summary>
    /// Creates a provider with its own cache. Most applications use the one <see cref="Register"/> registers.
    /// </summary>
    public OpenColorIOProvider()
    {
    }

    /// <summary>
    /// Registers the shared provider with CodeBrix.Imaging's <c>ColorManagement</c> (idempotent: calling it again, or
    /// after an <see cref="OpenColorIOProvider"/> was registered by hand, registers nothing new).
    /// </summary>
    /// <returns>The registered provider.</returns>
    /// <exception cref="InvalidOperationException">Another kind of provider is registered with the identifier <see cref="ProviderId"/>.</exception>
    public static OpenColorIOProvider Register()
    {
        lock (RegistrationGate)
        {
            if (ColorManagement.TryGetProvider(ProviderId, out IColorManagementProvider existing))
            {
                return existing as OpenColorIOProvider ?? throw new InvalidOperationException(
                    $"Another colour-management provider ({existing.GetType().FullName}) is registered with the identifier '{ProviderId}'.");
            }
            shared ??= new OpenColorIOProvider();
            ColorManagement.Register(shared);
            return shared;
        }
    }

    /// <inheritdoc/>
    public string Id => ProviderId;

    /// <inheritdoc/>
    public string Name => "OpenColorIO (CodeBrix.Graphics3D.Cycles native host)";

    /// <summary>
    /// Gets whether the native Cycles host can be loaded and has the colour management functions. Never throws.
    /// </summary>
    public bool IsAvailable => Probe(out _);

    /// <summary>
    /// Gets the OpenColorIO version of the native host (for example <c>OpenColorIO 2.5.2 in codebrix_cycles_host</c>), or
    /// why the provider is unavailable (no native host on this platform, or one built before the colour functions): the
    /// first line of the load error. Never throws.
    /// </summary>
    public string Detail
    {
        get
        {
            Probe(out string detail);
            return detail;
        }
    }

    /// <summary>
    /// Creates (or returns the cached) transform for a request; see the remarks on the class for the mapping.
    /// <c>ColorTransformRequest.ProviderId</c> is not checked.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>An <see cref="OpenColorIOTransform"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="ArgumentException">A setting is unknown or has an invalid value, or <see cref="OfferedLooksOnlySetting"/> is on and the look is not offered for the view (the message lists the offered looks).</exception>
    /// <exception cref="NativeFailure">The file or a name does not exist (<see cref="NativeStatus.NotFound"/>; the message lists the valid names), or OpenColorIO cannot read the configuration or build the transform.</exception>
    /// <exception cref="NotSupportedException">The loaded native host predates the colour management functions.</exception>
    /// <exception cref="DllNotFoundException">The native host cannot be loaded.</exception>
    public IColorTransform CreateTransform(ColorTransformRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string sourceColorSpace = null;
        bool offeredOnly = false;
        DisplayEncoding? encoding = null;
        if (request.Settings != null)
        {
            foreach (KeyValuePair<string, string> setting in request.Settings)
            {
                if (setting.Key == SourceColorSpaceSetting) sourceColorSpace = setting.Value;
                else if (setting.Key == OfferedLooksOnlySetting) offeredOnly = ParseBool(setting.Value);
                else if (setting.Key == OutputEncodingSetting) encoding = ParseEncoding(setting.Value);
                else throw new ArgumentException($"Unknown setting '{setting.Key}' for the OpenColorIO provider; its settings are {string.Join(", ", SettingKeys)}.", nameof(request));
            }
        }
        return GetTransform(request.Source, request.Display, request.View, request.Look, sourceColorSpace, offeredOnly, encoding);
    }

    /// <summary>
    /// Creates (or returns the cached) transform without the registry; the arguments mean what the request members of
    /// <see cref="CreateTransform(ColorTransformRequest)"/> mean.
    /// </summary>
    /// <param name="source">A configuration file path or <c>ocio://</c> built-in name; null or empty for <see cref="DefaultSource"/>.</param>
    /// <param name="display">The display; null or empty for the default.</param>
    /// <param name="view">The view; null or empty for the display's default.</param>
    /// <param name="look">The look; null, empty or <c>None</c> for none.</param>
    /// <param name="sourceColorSpace">The film's colour space; null or empty for the default (<see cref="SourceColorSpaceSetting"/>).</param>
    /// <returns>The transform, shared with equal requests.</returns>
    /// <exception cref="NativeFailure">The file or a name does not exist, or OpenColorIO cannot read the configuration or build the transform.</exception>
    /// <exception cref="NotSupportedException">The loaded native host predates the colour management functions.</exception>
    /// <exception cref="DllNotFoundException">The native host cannot be loaded.</exception>
    public OpenColorIOTransform CreateTransform(string source, string display = null, string view = null, string look = null, string sourceColorSpace = null) =>
        GetTransform(source, display, view, look, sourceColorSpace, false, null);

    /// <summary>
    /// Empties the cache: cached configurations are disposed and cached transforms forgotten. Transforms already handed
    /// out keep working (each keeps its processor, which is released once no transform uses it).
    /// </summary>
    public void ClearCache()
    {
        lock (gate)
        {
            foreach (CachedConfiguration cached in configurations.Values) cached.Configuration.Dispose();
            configurations.Clear();
            transforms.Clear();
        }
    }

    /// <summary>
    /// Works out the display encoding of a display colour space by its name: <see cref="DisplayEncoding.Srgb"/> for
    /// <c>sRGB</c> (Blender) and <c>sRGB - Display</c> (OpenColorIO's built-in configurations),
    /// <see cref="DisplayEncoding.DisplayP3"/> for <c>Display P3</c> and <c>Display P3 - Display</c>, both with the
    /// piecewise sRGB curve, and <see cref="DisplayEncoding.Other"/> for every other name (Rec.1886, Rec.2020, HDR
    /// displays, a log or data view such as <c>Filmic Log</c> or <c>Raw</c>, and any name this list does not know).
    /// Names are compared exactly. Override it per request with <see cref="OutputEncodingSetting"/>.
    /// </summary>
    /// <param name="displayColorSpace">The colour space a view writes (<see cref="ColorView.ColorSpace"/>).</param>
    /// <returns>The encoding.</returns>
    public static DisplayEncoding GetOutputEncoding(string displayColorSpace) => displayColorSpace switch
    {
        "sRGB" or "sRGB - Display" => DisplayEncoding.Srgb,
        "Display P3" or "Display P3 - Display" => DisplayEncoding.DisplayP3,
        _ => DisplayEncoding.Other,
    };

    /// <summary>
    /// Works out the display encoding of a display and view of a configuration: <see cref="GetOutputEncoding(string)"/>
    /// of the view's colour space, or of the display's name for a shared view whose colour space is OpenColorIO's
    /// <c>&lt;USE_DISPLAY_NAME&gt;</c> (as in OpenColorIO's built-in configurations).
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="display">The display; null or empty for the default.</param>
    /// <param name="view">The view; null or empty for the display's default.</param>
    /// <returns>The encoding; <see cref="DisplayEncoding.Other"/> when the display or view does not exist.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is null.</exception>
    public static DisplayEncoding GetOutputEncoding(ColorConfiguration configuration, string display, string view)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!TryGetView(configuration, display, view, out ColorView found)) return DisplayEncoding.Other;
        return GetOutputEncoding(found.ColorSpace == UseDisplayName ? (string.IsNullOrEmpty(display) ? configuration.DefaultDisplay : display) : found.ColorSpace);
    }

    // The number of cached configurations and transforms (tests).
    internal (int Configurations, int Transforms) CacheCounts
    {
        get
        {
            lock (gate) return (configurations.Count, transforms.Count);
        }
    }

    // The source colour space a processor gets: the caller's, else Rec.709 linear in a built-in configuration, else null
    // (the configuration's scene_linear role).
    internal static string DefaultSourceColorSpace(ColorConfiguration configuration, string requested)
    {
        if (!string.IsNullOrEmpty(requested)) return requested;
        return configuration.IsBuiltin && configuration.ColorSpaces.Contains(BuiltinRec709) ? BuiltinRec709 : null;
    }

    private static bool TryGetView(ColorConfiguration configuration, string display, string view, out ColorView found)
    {
        found = null;
        return configuration.TryGetDisplay(string.IsNullOrEmpty(display) ? configuration.DefaultDisplay : display, out ColorDisplay d)
            && d.TryGetView(string.IsNullOrEmpty(view) ? d.DefaultView : view, out found);
    }

    private static bool Probe(out string detail)
    {
        try
        {
            ColorInterop.EnsureLoaded();
            detail = $"OpenColorIO {OpenColorIOVersion} in {Native.Library}";
            return true;
        }
        catch (Exception exception)
        {
            string message = exception.Message ?? exception.GetType().Name;
            int end = message.IndexOfAny(['\r', '\n']);
            detail = end < 0 ? message : message[..end];
            return false;
        }
    }

    private static string OpenColorIOVersion => openColorIOVersion ??= ColorConfiguration.OpenColorIOVersion;

    private OpenColorIOTransform GetTransform(string source, string display, string view, string look, string sourceColorSpace, bool offeredOnly, DisplayEncoding? encoding)
    {
        ColorInterop.EnsureLoaded();
        if (string.IsNullOrEmpty(source)) source = DefaultSource;
        lock (gate)
        {
            CachedConfiguration cached = GetConfiguration(source);
            ColorConfiguration configuration = cached.Configuration;
            string lookName = ResolveLook(configuration, display, view, look, offeredOnly);
            TransformKey key = new(cached.Identity, display ?? "", view ?? "", lookName ?? "", sourceColorSpace ?? "", encoding);
            if (transforms.TryGetValue(key, out OpenColorIOTransform transform)) return transform;
            ColorProcessor processor = configuration.CreateProcessor(display, view, lookName, DefaultSourceColorSpace(configuration, sourceColorSpace));
            try
            {
                transform = new OpenColorIOTransform(processor, encoding ?? GetOutputEncoding(configuration, processor.Display, processor.View),
                    OpenColorIOTransform.ConfigurationLabel(configuration), OpenColorIOVersion);
            }
            catch
            {
                processor.Dispose();
                throw;
            }
            transforms.Add(key, transform);
            return transform;
        }
    }

    // The cached configuration for a source, opened again when its file changed (callers hold the gate).
    private CachedConfiguration GetConfiguration(string source)
    {
        string location, identity;
        bool builtin = source.StartsWith(BuiltinPrefix, StringComparison.Ordinal);
        if (builtin)
        {
            location = source;
            identity = source;
        }
        else
        {
            location = Path.GetFullPath(source);
            FileInfo file = new(location);
            identity = file.Exists ? $"{location}|{file.LastWriteTimeUtc.Ticks}|{file.Length}" : null;
        }
        if (configurations.TryGetValue(location, out CachedConfiguration cached))
        {
            if (identity != null && cached.Identity == identity) return cached;
            Forget(location, cached);
        }
        ColorConfiguration configuration = builtin ? ColorConfiguration.OpenBuiltin(source) : ColorConfiguration.Open(location);
        cached = new CachedConfiguration(configuration, identity ?? location);
        configurations.Add(location, cached);
        return cached;
    }

    private void Forget(string location, CachedConfiguration cached)
    {
        configurations.Remove(location);
        foreach (TransformKey key in transforms.Keys.Where(key => key.Configuration == cached.Identity).ToList()) transforms.Remove(key);
        cached.Configuration.Dispose();
    }

    // The look to apply: null for none; the name as given when the configuration has it; "<view> - <name>" for a short
    // name of a view's look; otherwise the name as given, so the native call reports it with the valid looks.
    private static string ResolveLook(ColorConfiguration configuration, string display, string view, string look, bool offeredOnly)
    {
        if (string.IsNullOrEmpty(look) || (look == "None" && !configuration.TryGetLook("None", out _))) return null;
        bool found = TryGetView(configuration, display, view, out ColorView colorView);
        string resolved = look;
        if (!configuration.TryGetLook(look, out _) && found && configuration.TryGetLook(colorView.Name + " - " + look, out _))
            resolved = colorView.Name + " - " + look;
        if (offeredOnly && found && configuration.TryGetLook(resolved, out _) && !colorView.OfferedLooks.Contains(resolved))
            throw new ArgumentException($"The look \"{resolved}\" is not offered for the view \"{colorView.Name}\"; " +
                $"its looks are None{string.Concat(colorView.OfferedLooks.Select(name => ", \"" + name + "\""))}.");
        return resolved;
    }

    private static bool ParseBool(string value) => bool.TryParse(value, out bool result) ? result
        : throw new ArgumentException($"The setting '{OfferedLooksOnlySetting}' must be true or false, not '{value}'.");

    private static DisplayEncoding ParseEncoding(string value) =>
        Enum.TryParse(value?.Replace(" ", ""), true, out DisplayEncoding result) && Enum.IsDefined(result) && !int.TryParse(value, out _) ? result
            : throw new ArgumentException($"The setting '{OutputEncodingSetting}' must be Srgb, DisplayP3 or Other, not '{value}'.");

    private sealed record CachedConfiguration(ColorConfiguration Configuration, string Identity);

    private readonly record struct TransformKey(string Configuration, string Display, string View, string Look, string Source, DisplayEncoding? Encoding);
}
