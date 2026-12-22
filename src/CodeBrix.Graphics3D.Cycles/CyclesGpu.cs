// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CodeBrix.Graphics3D.Cycles;

/// <summary>
/// A GPU of this machine that a scene can render on (provisional), from <see cref="GetGpus"/>. Pass its
/// <see cref="Address"/> to a <see cref="CyclesScene"/> or <see cref="CyclesHost"/> constructor to render on it.
/// </summary>
public sealed class CyclesGpu
{
    private CyclesGpu()
    {
    }

    /// <summary>
    /// The name to choose the GPU by: its PCI address (<c>0000:02:00.0</c>) on Linux and Windows. Two cards of the same
    /// model differ only in this. <see langword="null"/> where the platform gives none (a phone, a Raspberry Pi, a Mac
    /// with Apple Silicon); such a machine has one GPU.
    /// </summary>
    public string Address { get; private init; }

    /// <summary>The GPU's name, as its driver reports it.</summary>
    public string Name { get; private init; }

    /// <summary>The driver, as it describes itself.</summary>
    public string Driver { get; private init; }

    /// <summary>Whether the GPU is a discrete card (<see langword="false"/>: it is part of the processor).</summary>
    public bool IsDiscrete { get; private init; }

    /// <summary>
    /// Whether a connected display runs on the GPU; <see langword="null"/> when that could not be read. A long render on
    /// such a GPU makes the desktop slow to respond.
    /// </summary>
    public bool? DrivesDisplay { get; private init; }

    /// <summary>The connected displays, by the platform's names (for example <c>DP-1</c>).</summary>
    public IReadOnlyList<string> Displays { get; private init; }

    /// <summary>
    /// Whether this is the GPU a scene renders on when none is named: a discrete GPU before an integrated one, then one
    /// that drives no display before one that does.
    /// </summary>
    public bool IsAutomaticChoice { get; private init; }

    /// <summary>
    /// Lists the GPUs the GPU backend can render on. It asks the GPU driver, so call it once, not for every scene.
    /// </summary>
    /// <returns>The GPUs; empty when the machine has none that can be used.</returns>
    /// <exception cref="NativeFailure">The GPU runtime could not be used.</exception>
    public static IReadOnlyList<CyclesGpu> GetGpus() => Parse(CyclesHost.GpusJson());

    /// <inheritdoc/>
    public override string ToString() => Address == null ? Name : $"{Address} ({Name})";

    internal static IReadOnlyList<CyclesGpu> Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("gpus").EnumerateArray().Select(gpu => new CyclesGpu
        {
            Address = gpu.GetProperty("address").GetString(),
            Name = gpu.GetProperty("name").GetString(),
            Driver = gpu.GetProperty("driver").GetString(),
            IsDiscrete = gpu.GetProperty("kind").GetString() == "discrete",
            DrivesDisplay = gpu.GetProperty("drivesDisplay") is { ValueKind: not JsonValueKind.Null } drives ? drives.GetBoolean() : null,
            Displays = [.. gpu.GetProperty("displays").EnumerateArray().Select(display => display.GetString())],
            IsAutomaticChoice = gpu.GetProperty("automatic").GetBoolean()
        }).ToArray();
    }
}
