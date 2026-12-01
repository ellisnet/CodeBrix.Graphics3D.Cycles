// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace CodeBrix.Graphics3D.Cycles.Color;

/// <summary>
/// A view of a <see cref="ColorDisplay"/>: how scene-linear pixels are rendered for that display (for example Blender's
/// <c>AgX</c>, <c>Standard</c> or <c>Filmic</c>).
/// </summary>
public sealed class ColorView
{
    internal ColorView(string name, string viewTransform, string colorSpace, string looks, IReadOnlyList<string> offeredLooks)
    {
        Name = name;
        ViewTransform = viewTransform;
        ColorSpace = colorSpace;
        Looks = looks;
        OfferedLooks = offeredLooks;
    }

    /// <summary>Gets the view's name, the value to pass as a processor's view.</summary>
    public string Name { get; }

    /// <summary>Gets the configuration's view transform the view uses, or an empty string for a view defined by a colour space alone.</summary>
    public string ViewTransform { get; }

    /// <summary>Gets the view's colour space (the display colour space for a view with a view transform).</summary>
    public string ColorSpace { get; }

    /// <summary>
    /// Gets the looks the view itself applies (OpenColorIO's look list, for example <c>+half</c>), or an empty string. They
    /// apply when a processor is made without a look, and are skipped when a look is given.
    /// </summary>
    public string Looks { get; }

    /// <summary>
    /// Gets the looks Blender's Color Management panel offers for this view, besides None: the looks named after the view
    /// (<c>AgX - ...</c> for <c>AgX</c>) when the configuration has any, otherwise the looks that belong to no view. A
    /// processor accepts any look of the configuration; only these reproduce a choice Blender can make.
    /// </summary>
    public IReadOnlyList<string> OfferedLooks { get; }

    /// <inheritdoc/>
    public override string ToString() => Name;
}
