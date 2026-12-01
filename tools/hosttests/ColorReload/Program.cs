// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
using System.Reflection;
using System.Text.Json;
using CodeBrix.Graphics3D.Cycles.Color;
if (args.Length != 3) throw new Exception("Usage: Reload CONSUMER_DLL REFERENCES OUTPUT");
MethodInfo entry = Assembly.LoadFrom(Path.GetFullPath(args[0])).EntryPoint ?? throw new Exception("Missing consumer entry point");
// Colour management handles (ColorConfiguration, ColorProcessor) stay open across every round: the consumer's
// ConfigureColor calls (process-wide, refused only while a host exists) must not depend on them, and their results must
// not change with the process-wide configuration.
using ColorConfiguration builtin = ColorConfiguration.OpenBuiltin("default");
using ColorProcessor display = builtin.CreateProcessor("", "");
float[] probe = [.18f, .5f, 2f, 1f, .01f, .3f, .7f, .25f];
float[] expected = (float[])probe.Clone();
display.Apply(expected, 2, 1, 4);
int roundConfigurations = 0;
for (int round = 0; round < 6; ++round)
{
    string variant = ((char)('a' + round % 3)).ToString();
    string[] inputs = [Path.Combine(args[1], variant, "output"), Path.Combine(args[2], $"round.{round}")];
    try { entry.Invoke(null, [inputs]); }
    catch (TargetInvocationException error) { throw error.InnerException ?? error; }
    // The round's configuration file, opened as a colour configuration too (its Raw view leaves pixels unchanged).
    using (ColorConfiguration file = ColorConfiguration.Open(Path.Combine(inputs[0], "config.ocio")))
    using (ColorProcessor raw = file.CreateProcessor("sRGB", "Raw"))
    {
        float[] pixels = [.5f, .25f, 2f];
        raw.Apply(pixels, 1, 1, 3);
        if (!raw.IsNoOp || pixels[0] != .5f || pixels[1] != .25f || pixels[2] != 2f) throw new Exception("Raw view changed pixels");
        ++roundConfigurations;
    }
    float[] again = (float[])probe.Clone();
    display.Apply(again, 2, 1, 4);
    if (!again.AsSpan().SequenceEqual(expected)) throw new Exception("A colour processor changed with the process-wide configuration");
}
// 260 films per round, or 256 where the native host reads no image files (osx-arm64).
int films = Directory.GetFiles(Path.Combine(args[2], "round.0"), "case.*.rgba.bin").Length * 6;
Console.WriteLine(JsonSerializer.Serialize(new { passed = true, sameManagedProcess = true, configurationRounds = 6, films,
    colorHandlesAcrossRounds = true, colorConfigurationsOpened = roundConfigurations }));
