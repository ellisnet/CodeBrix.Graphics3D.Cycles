// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

namespace CodeBrix.Graphics3D.Cycles.Color;

/// <summary>
/// A look of a <see cref="ColorConfiguration"/>: a creative grade applied in its own process space before the view
/// transform (for example Blender's <c>AgX - Punchy</c>).
/// </summary>
public sealed class ColorLook
{
    internal ColorLook(string name, string processSpace, string view)
    {
        Name = name;
        ProcessSpace = processSpace;
        View = view;
    }

    /// <summary>Gets the look's full name, the value to pass as a processor's look.</summary>
    public string Name { get; }

    /// <summary>Gets the colour space the look is applied in (empty when the configuration names none; such a look has no effect).</summary>
    public string ProcessSpace { get; }

    /// <summary>
    /// Gets the view the look belongs to by Blender's naming convention (the part of <see cref="Name"/> before the first
    /// <c>" - "</c>, as in <c>AgX - Punchy</c>), or <see langword="null"/> for a look that belongs to no particular view.
    /// </summary>
    public string View { get; }

    /// <inheritdoc/>
    public override string ToString() => Name;
}
