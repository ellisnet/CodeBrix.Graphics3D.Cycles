// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

namespace CodeBrix.Graphics3D.Cycles;

/// <summary>
/// On which GPUs a scene keeps its GPU to itself while it renders (provisional), set through
/// <see cref="CyclesScene.GpuLock"/>. The values equal the <c>CBC_GPU_LOCK_*</c> constants of the native host ABI.
/// </summary>
public enum GpuLockUse : uint
{
    /// <summary>
    /// On the GPUs that need it: AMD's first GCN generation (Radeon HD 7700 to 7900 and FirePro cards of that time), whose
    /// renders sometimes fail while something else uses the card.
    /// </summary>
    Automatic = 0,

    /// <summary>On every GPU.</summary>
    Always = 1,

    /// <summary>On none: renders of several scenes or programs share the GPU.</summary>
    Never = 2
}
