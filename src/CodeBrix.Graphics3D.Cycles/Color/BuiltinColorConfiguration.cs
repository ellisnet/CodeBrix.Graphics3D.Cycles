// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

namespace CodeBrix.Graphics3D.Cycles.Color;

/// <summary>
/// One of the colour configurations built into the native library's OpenColorIO, as listed by
/// <see cref="ColorConfiguration.GetBuiltinConfigurations"/>; open it with <see cref="ColorConfiguration.OpenBuiltin"/>.
/// </summary>
public sealed class BuiltinColorConfiguration
{
    internal BuiltinColorConfiguration(string name, string displayName, bool isRecommended, bool isDefault)
    {
        Name = name;
        DisplayName = displayName;
        IsRecommended = isRecommended;
        IsDefault = isDefault;
    }

    /// <summary>Gets the name to open it by (for example <c>cg-config-v4.0.0_aces-v2.0_ocio-v2.5</c>).</summary>
    public string Name { get; }

    /// <summary>Gets OpenColorIO's descriptive name for user interfaces.</summary>
    public string DisplayName { get; }

    /// <summary>Gets whether OpenColorIO recommends it (superseded configurations stay available but are not recommended).</summary>
    public bool IsRecommended { get; }

    /// <summary>Gets whether it is the configuration the name <c>default</c> opens.</summary>
    public bool IsDefault { get; }

    /// <inheritdoc/>
    public override string ToString() => Name;
}
