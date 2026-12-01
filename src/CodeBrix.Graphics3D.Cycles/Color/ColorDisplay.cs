// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace CodeBrix.Graphics3D.Cycles.Color;

/// <summary>
/// An active display of a <see cref="ColorConfiguration"/> (for example Blender's <c>sRGB</c> or <c>Display P3</c>) and
/// its active views.
/// </summary>
public sealed class ColorDisplay
{
    internal ColorDisplay(string name, string defaultView, IReadOnlyList<ColorView> views)
    {
        Name = name;
        DefaultView = defaultView;
        Views = views;
    }

    /// <summary>Gets the display's name, the value to pass as a processor's display.</summary>
    public string Name { get; }

    /// <summary>Gets the name of the view a processor uses when none is named.</summary>
    public string DefaultView { get; }

    /// <summary>Gets the display's active views, in the configuration's order.</summary>
    public IReadOnlyList<ColorView> Views { get; }

    /// <summary>
    /// Finds one of the display's views.
    /// </summary>
    /// <param name="name">The view name (exact, case-sensitive).</param>
    /// <param name="view">Receives the view, or <see langword="null"/>.</param>
    /// <returns>Whether the display has the view.</returns>
    public bool TryGetView(string name, out ColorView view)
    {
        foreach (ColorView candidate in Views)
        {
            if (candidate.Name == name)
            {
                view = candidate;
                return true;
            }
        }
        view = null;
        return false;
    }

    /// <inheritdoc/>
    public override string ToString() => Name;
}
