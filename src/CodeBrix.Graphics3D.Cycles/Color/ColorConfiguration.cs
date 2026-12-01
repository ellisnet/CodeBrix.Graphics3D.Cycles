// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text.Json;
using CodeBrix.Graphics3D.Cycles.Internal;
using CodeBrix.Graphics3D.Cycles.Interop;

namespace CodeBrix.Graphics3D.Cycles.Color;

/// <summary>
/// An OpenColorIO colour configuration held by the native library (provisional): its displays, views, looks and colour
/// spaces, and the factory of <see cref="ColorProcessor"/>s that turn scene-linear pixels (a film) into display pixels.
/// Open Blender's own <c>config.ocio</c> to reproduce its view transforms (AgX, Filmic, Standard, ...) exactly, or one of
/// OpenColorIO's built-in configurations.
/// </summary>
/// <remarks>
/// A configuration is independent of <see cref="CyclesHost.ConfigureColor"/> (the process-wide configuration Cycles uses
/// for texture colour spaces): opening, querying or using one never changes or reads that setting, and works whether or
/// not hosts exist or render. A configuration is immutable; its members are read once when it opens, and every member is
/// safe to use from several threads. Disposing it releases the native configuration; processors already made from it
/// keep working. Every native failure throws <see cref="NativeFailure"/> carrying the native message.
/// </remarks>
public sealed unsafe class ColorConfiguration : IDisposable
{
    private readonly ColorInterop.ConfigHandle handle;

    private ColorConfiguration(ulong value)
    {
        handle = new ColorInterop.ConfigHandle(value);
        try
        {
            Json = ColorInterop.ReadJson(value, Native.ColorConfigJson);
            Parse(Json);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens a configuration file. It finds its LUT files through its own search path, relative to the file's folder, so
    /// the whole configuration folder must stay together (for Blender: its <c>datafiles/colormanagement</c> folder).
    /// </summary>
    /// <param name="path">The path of a <c>config.ocio</c> file (or an <c>.ocioz</c> archive).</param>
    /// <returns>The open configuration; dispose it when done.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty.</exception>
    /// <exception cref="NativeFailure">The file does not exist (<see cref="NativeStatus.NotFound"/>), or OpenColorIO cannot read, parse or validate it (<see cref="NativeStatus.Failed"/>, with OpenColorIO's message).</exception>
    /// <exception cref="NotSupportedException">The loaded native host predates the colour management functions.</exception>
    public static ColorConfiguration Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ColorInterop.EnsureLoaded();
        ColorInterop.Check(Native.ColorConfigOpen(path, out ulong value));
        return new ColorConfiguration(value);
    }

    /// <summary>
    /// Opens one of OpenColorIO's built-in configurations (<see cref="GetBuiltinConfigurations"/>).
    /// </summary>
    /// <param name="name">A built-in configuration's name, with or without the <c>ocio://</c> prefix, or <c>default</c>, <c>cg-config-latest</c> or <c>studio-config-latest</c>.</param>
    /// <returns>The open configuration; dispose it when done.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or empty.</exception>
    /// <exception cref="NativeFailure">No built-in configuration has that name (<see cref="NativeStatus.NotFound"/>; the message lists the names).</exception>
    /// <exception cref="NotSupportedException">The loaded native host predates the colour management functions.</exception>
    public static ColorConfiguration OpenBuiltin(string name = "default")
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ColorInterop.EnsureLoaded();
        ColorInterop.Check(Native.ColorConfigBuiltin(name, out ulong value));
        return new ColorConfiguration(value);
    }

    /// <summary>
    /// Lists OpenColorIO's built-in configurations.
    /// </summary>
    /// <returns>Every built-in configuration, in OpenColorIO's order; exactly one has <see cref="BuiltinColorConfiguration.IsDefault"/>.</returns>
    public static IReadOnlyList<BuiltinColorConfiguration> GetBuiltinConfigurations()
    {
        using JsonDocument document = JsonDocument.Parse(BuiltinConfigurationsJson());
        string defaultName = document.RootElement.GetProperty("default").GetString();
        List<BuiltinColorConfiguration> list = [];
        foreach (JsonElement item in document.RootElement.GetProperty("configs").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString();
            list.Add(new BuiltinColorConfiguration(name, item.GetProperty("uiName").GetString(),
                item.GetProperty("recommended").GetBoolean(), name == defaultName));
        }
        return list;
    }

    /// <summary>
    /// Returns the native list of built-in configurations as JSON: <c>ocioVersion</c>, <c>default</c> (the name
    /// <c>default</c> stands for) and <c>configs</c> (each with <c>name</c>, <c>uiName</c> and <c>recommended</c>).
    /// </summary>
    /// <returns>The JSON text.</returns>
    public static string BuiltinConfigurationsJson()
    {
        ColorInterop.EnsureLoaded();
        return ColorInterop.ReadJson(0, static (ulong _, byte* json, ulong capacity, out ulong required) => Native.ColorBuiltinConfigs(json, capacity, out required));
    }

    /// <summary>Gets the version of the OpenColorIO library inside the native host (for capability reports).</summary>
    public static string OpenColorIOVersion
    {
        get
        {
            using JsonDocument document = JsonDocument.Parse(BuiltinConfigurationsJson());
            return document.RootElement.GetProperty("ocioVersion").GetString();
        }
    }

    /// <summary>Gets whether the configuration is one of OpenColorIO's built-in configurations (otherwise it came from a file).</summary>
    public bool IsBuiltin { get; private set; }

    /// <summary>Gets the configuration file's absolute path, or the built-in configuration's name (aliases resolved).</summary>
    public string Location { get; private set; }

    /// <summary>Gets the configuration's own name (may be empty).</summary>
    public string Name { get; private set; }

    /// <summary>Gets the configuration's description (may be empty).</summary>
    public string Description { get; private set; }

    /// <summary>Gets the configuration's OpenColorIO profile version, for example <c>2.5</c>.</summary>
    public string ProfileVersion { get; private set; }

    /// <summary>
    /// Gets the colour space of the configuration's <c>scene_linear</c> role, the default source of a processor (for
    /// Blender's configuration <c>Linear Rec.709</c>, the space of a Cycles film), or <see langword="null"/> when the
    /// configuration has no such role.
    /// </summary>
    public string SceneLinearColorSpace { get; private set; }

    /// <summary>Gets the display a processor uses when none is named.</summary>
    public string DefaultDisplay { get; private set; }

    /// <summary>Gets the active displays with their active views, in the configuration's order.</summary>
    public IReadOnlyList<ColorDisplay> Displays { get; private set; }

    /// <summary>Gets every look of the configuration, in its order.</summary>
    public IReadOnlyList<ColorLook> Looks { get; private set; }

    /// <summary>Gets the names of the active colour spaces, in the configuration's order.</summary>
    public IReadOnlyList<string> ColorSpaces { get; private set; }

    /// <summary>Gets the configuration's roles (for example <c>scene_linear</c>) and the colour space each names.</summary>
    public IReadOnlyDictionary<string, string> Roles { get; private set; }

    /// <summary>Gets the native JSON description the members above were read from (<c>cbc_host_color_config_json</c>).</summary>
    public string Json { get; }

    /// <summary>
    /// Finds an active display.
    /// </summary>
    /// <param name="name">The display name (exact, case-sensitive).</param>
    /// <param name="display">Receives the display, or <see langword="null"/>.</param>
    /// <returns>Whether the configuration has the display.</returns>
    public bool TryGetDisplay(string name, out ColorDisplay display)
    {
        foreach (ColorDisplay candidate in Displays)
        {
            if (candidate.Name == name)
            {
                display = candidate;
                return true;
            }
        }
        display = null;
        return false;
    }

    /// <summary>
    /// Finds a look.
    /// </summary>
    /// <param name="name">The look's full name (exact, case-sensitive).</param>
    /// <param name="look">Receives the look, or <see langword="null"/>.</param>
    /// <returns>Whether the configuration has the look.</returns>
    public bool TryGetLook(string name, out ColorLook look)
    {
        foreach (ColorLook candidate in Looks)
        {
            if (candidate.Name == name)
            {
                look = candidate;
                return true;
            }
        }
        look = null;
        return false;
    }

    /// <summary>
    /// Creates a processor from this configuration; see <see cref="ColorProcessor(ColorConfiguration, string, string, string, string)"/>.
    /// </summary>
    /// <param name="display">The display; null or empty for <see cref="DefaultDisplay"/>.</param>
    /// <param name="view">A view of that display; null or empty for the display's default view.</param>
    /// <param name="look">One look's full name; null, empty or <c>None</c> for no look.</param>
    /// <param name="sourceColorSpace">The colour space (or role) of the pixels; null or empty for <see cref="SceneLinearColorSpace"/>.</param>
    /// <returns>The processor; dispose it when done.</returns>
    /// <exception cref="ObjectDisposedException">The configuration was disposed.</exception>
    /// <exception cref="NativeFailure">A name does not exist (<see cref="NativeStatus.NotFound"/>; the message names it and lists the valid names), or OpenColorIO cannot build the transform (<see cref="NativeStatus.Failed"/>).</exception>
    public ColorProcessor CreateProcessor(string display, string view, string look = null, string sourceColorSpace = null) =>
        new(this, display, view, look, sourceColorSpace);

    /// <summary>
    /// Releases the native configuration. Processors made from it keep working. Calling it more than once has no further effect.
    /// </summary>
    public void Dispose() => handle.Dispose();

    /// <inheritdoc/>
    public override string ToString() => Location;

    // Creates a native processor with the configuration referenced for the duration of the call.
    internal ulong CreateNativeProcessor(string display, string view, string look, string sourceColorSpace) =>
        ColorInterop.WithHandle(handle, this, value =>
        {
            ColorInterop.Check((int)CyclesAbi.ColorProcessorCreate(value, sourceColorSpace, display, view, look, out ulong processor));
            return processor;
        });

    private void Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        IsBuiltin = root.GetProperty("origin").GetString() == "builtin";
        Location = root.GetProperty("location").GetString();
        Name = root.GetProperty("name").GetString();
        Description = root.GetProperty("description").GetString();
        ProfileVersion = root.GetProperty("profileVersion").GetString();
        JsonElement linear = root.GetProperty("sceneLinear");
        SceneLinearColorSpace = linear.ValueKind == JsonValueKind.Null ? null : linear.GetString();
        DefaultDisplay = root.GetProperty("defaultDisplay").GetString();
        List<ColorDisplay> displays = [];
        foreach (JsonElement display in root.GetProperty("displays").EnumerateArray())
        {
            List<ColorView> views = [];
            foreach (JsonElement view in display.GetProperty("views").EnumerateArray())
            {
                views.Add(new ColorView(view.GetProperty("name").GetString(), view.GetProperty("viewTransform").GetString(),
                    view.GetProperty("colorSpace").GetString(), view.GetProperty("looks").GetString(), Strings(view.GetProperty("offeredLooks"))));
            }
            displays.Add(new ColorDisplay(display.GetProperty("name").GetString(), display.GetProperty("defaultView").GetString(), views));
        }
        Displays = displays;
        List<ColorLook> looks = [];
        foreach (JsonElement look in root.GetProperty("looks").EnumerateArray())
        {
            JsonElement owner = look.GetProperty("view");
            looks.Add(new ColorLook(look.GetProperty("name").GetString(), look.GetProperty("processSpace").GetString(),
                owner.ValueKind == JsonValueKind.Null ? null : owner.GetString()));
        }
        Looks = looks;
        ColorSpaces = Strings(root.GetProperty("colorSpaces"));
        Dictionary<string, string> roles = new(StringComparer.Ordinal);
        foreach (JsonProperty role in root.GetProperty("roles").EnumerateObject()) roles[role.Name] = role.Value.GetString();
        Roles = roles;
    }

    private static IReadOnlyList<string> Strings(JsonElement array)
    {
        List<string> list = [];
        foreach (JsonElement item in array.EnumerateArray()) list.Add(item.GetString());
        return list;
    }
}
