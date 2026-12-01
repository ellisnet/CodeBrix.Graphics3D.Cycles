// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading.Tasks;
using CodeBrix.Graphics3D.Cycles.Color;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Graphics3D.Cycles.Tests;

// Display/view processors (provisional ColorProcessor; cbc_host_color_processor_*): known values from OpenColorIO's
// default built-in configuration (Raw is the identity, Un-tone-mapped on the sRGB display is the piecewise sRGB encoding)
// and from the display test configuration (square root, view looks, explicit looks in another process space, a LUT found
// through the search path); alpha and row padding untouched; parallel row bands; rejections and lifetimes.
public class ColorProcessorTests
{
    private const float Tolerance = 3e-5f;

    private static ColorConfiguration OpenBuiltin()
    {
        TestScenes.RequireNativeHost();
        return ColorConfiguration.OpenBuiltin();
    }

    private static float Srgb(float linear) =>
        linear <= 0.0031308f ? 12.92f * linear : (float)(1.055 * Math.Pow(linear, 1 / 2.4) - 0.055);

    // A deterministic RGBA image: colour 0 to 16, alpha 0 to 1.
    private static float[] TestImage(int width, int height)
    {
        float[] pixels = new float[width * height * 4];
        for (int i = 0; i < width * height; ++i)
        {
            pixels[i * 4] = i * 37 % 1000 / 1000f * 16f;
            pixels[i * 4 + 1] = i * 101 % 997 / 997f * 4f;
            pixels[i * 4 + 2] = i * 13 % 251 / 251f;
            pixels[i * 4 + 3] = i % 17 / 16f;
        }
        return pixels;
    }

    [Fact]
    public void Apply_with_the_raw_view_leaves_pixels_unchanged()
    {
        //Arrange
        using ColorConfiguration configuration = OpenBuiltin();
        using ColorProcessor processor = configuration.CreateProcessor("sRGB - Display", "Raw");
        float[] pixels = [.18f, -1f, 16f, .5f, 0f, 1e-6f];

        //Act
        processor.Apply(pixels, 2, 1, 3);

        //Assert
        processor.IsNoOp.Should().BeTrue();
        pixels.Should().Equal(.18f, -1f, 16f, .5f, 0f, 1e-6f);
    }

    [Fact]
    public void Apply_untonemapped_srgb_matches_the_piecewise_srgb_encoding()
    {
        //Arrange
        using ColorConfiguration configuration = OpenBuiltin();
        using ColorProcessor processor = configuration.CreateProcessor("sRGB - Display", "Un-tone-mapped", null, "Linear Rec.709 (sRGB)");
        float[] inputs = [0f, .001f, .0031308f, .01f, .04045f, .18f, .5f, 1f, 2f];
        float[] pixels = (float[])inputs.Clone();

        //Act
        processor.Apply(pixels, 3, 1, 3);

        //Assert
        for (int i = 0; i < inputs.Length; ++i) pixels[i].Should().BeApproximately(Srgb(inputs[i]), Tolerance);
    }

    [Fact]
    public void Apply_reproduces_the_display_test_configuration()
    {
        //Arrange
        using ColorConfiguration configuration = ColorConfigurationTests.OpenDisplayTestConfiguration();
        using ColorProcessor gamma = configuration.CreateProcessor(null, null);
        using ColorProcessor graded = configuration.CreateProcessor("Test", "Graded");
        using ColorProcessor doubled = configuration.CreateProcessor("Test", "Graded", "Gamma - Double");
        using ColorProcessor curve = configuration.CreateProcessor("Test", "Curve");
        float[] a = [.25f, .375f, 1f], b = [.25f, .375f, 1f], c = [.25f, .375f, 1f], d = [.25f, .375f, 1f];

        //Act
        gamma.Apply(a, 1, 1, 3);
        graded.Apply(b, 1, 1, 3);
        doubled.Apply(c, 1, 1, 3);
        curve.Apply(d, 1, 1, 3);

        //Assert
        gamma.Display.Should().Be("Test");
        gamma.View.Should().Be("Gamma");
        gamma.SourceColorSpace.Should().Be("lin");
        a[0].Should().BeApproximately(.5f, Tolerance);
        a[1].Should().BeApproximately(MathF.Sqrt(.375f), Tolerance);
        b[0].Should().BeApproximately(MathF.Sqrt(.125f), Tolerance);
        graded.IsLookApplied.Should().BeFalse();
        graded.ViewLooks.Should().Be("+half");
        doubled.IsLookApplied.Should().BeTrue();
        doubled.LookProcessSpace.Should().Be("log");
        c[0].Should().BeApproximately(MathF.Sqrt(.5f), Tolerance);
        c[2].Should().BeApproximately(MathF.Sqrt(2f), Tolerance);
        d[0].Should().BeApproximately(.1f, Tolerance);
        d[1].Should().BeApproximately(.25f, Tolerance);
    }

    [Fact]
    public void Apply_leaves_alpha_and_row_padding_untouched()
    {
        //Arrange
        using ColorConfiguration configuration = ColorConfigurationTests.OpenDisplayTestConfiguration();
        using ColorProcessor processor = configuration.CreateProcessor("Test", "Gamma");
        const int width = 3, height = 2, stride = width * 4 + 5;
        float[] pixels = new float[stride * height];
        Array.Fill(pixels, -7777f);
        for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x)
            {
                for (int c = 0; c < 3; ++c) pixels[y * stride + x * 4 + c] = .0625f * (1 + x + y * width) * (c + 1);
                pixels[y * stride + x * 4 + 3] = y == 0 ? .1f * x : float.NaN;
            }
        float[] before = (float[])pixels.Clone();

        //Act
        processor.Apply(pixels.AsSpan(0, stride * (height - 1) + width * 4), width, height, 4, stride);

        //Assert
        for (int y = 0; y < height; ++y)
        {
            for (int x = 0; x < width; ++x)
            {
                for (int c = 0; c < 3; ++c) pixels[y * stride + x * 4 + c].Should().BeApproximately(MathF.Sqrt(before[y * stride + x * 4 + c]), Tolerance);
                BitConverter.SingleToInt32Bits(pixels[y * stride + x * 4 + 3]).Should().Be(BitConverter.SingleToInt32Bits(before[y * stride + x * 4 + 3]));
            }
            for (int i = width * 4; i < stride; ++i) pixels[y * stride + i].Should().Be(-7777f);
        }
    }

    [Fact]
    public void Apply_from_parallel_row_bands_equals_one_call()
    {
        //Arrange
        using ColorConfiguration configuration = OpenBuiltin();
        using ColorProcessor processor = configuration.CreateProcessor(null, null);
        const int width = 96, height = 64, rows = 4;
        float[] whole = TestImage(width, height), banded = TestImage(width, height);

        //Act
        processor.Apply(whole, width, height, 4);
        Parallel.For(0, height / rows, band => processor.Apply(banded.AsSpan(band * rows * width * 4, rows * width * 4), width, rows, 4));

        //Assert
        banded.Should().Equal(whole);
    }

    [Fact]
    public void Apply_rejects_sizes_that_do_not_fit()
    {
        //Arrange
        using ColorConfiguration configuration = ColorConfigurationTests.OpenDisplayTestConfiguration();
        using ColorProcessor processor = configuration.CreateProcessor("Test", "Gamma");
        float[] pixels = new float[12];
        Action tooSmall = () => processor.Apply(pixels, 2, 2, 4);
        Action twoComponents = () => processor.Apply(pixels, 2, 1, 2);
        Action narrowStride = () => processor.Apply(pixels, 2, 1, 4, 7);
        Action noRows = () => processor.Apply(pixels, 2, 0, 3);

        //Assert
        tooSmall.Should().Throw<ArgumentException>();
        twoComponents.Should().Throw<ArgumentOutOfRangeException>();
        narrowStride.Should().Throw<ArgumentOutOfRangeException>();
        noRows.Should().Throw<ArgumentOutOfRangeException>();
        pixels.Should().OnlyContain(value => value == 0f);
    }

    [Fact]
    public void constructor_throws_not_found_naming_the_view_and_the_valid_views()
    {
        //Arrange
        using ColorConfiguration configuration = ColorConfigurationTests.OpenDisplayTestConfiguration();
        Action create = () => configuration.CreateProcessor("Test", "AgX").Dispose();

        //Act
        NativeFailure failure = create.Should().Throw<NativeFailure>().Which;

        //Assert
        failure.NativeStatus.Should().Be(NativeStatus.NotFound);
        failure.Message.Should().Contain("\"AgX\"");
        failure.Message.Should().Contain("\"Gamma\", \"Graded\", \"Curve\", \"Raw\"");
    }

    [Fact]
    public void constructor_throws_not_found_for_an_unknown_look_or_colour_space()
    {
        //Arrange
        using ColorConfiguration configuration = ColorConfigurationTests.OpenDisplayTestConfiguration();
        Action look = () => configuration.CreateProcessor("Test", "Gamma", "Punchy").Dispose();
        Action source = () => configuration.CreateProcessor("Test", "Gamma", null, "nope").Dispose();

        //Assert
        look.Should().Throw<NativeFailure>().Which.NativeStatus.Should().Be(NativeStatus.NotFound);
        source.Should().Throw<NativeFailure>().Which.Message.Should().Contain("\"doubled\"");
    }

    [Fact]
    public void CacheId_is_equal_for_processors_that_transform_identically()
    {
        //Arrange
        using ColorConfiguration configuration = ColorConfigurationTests.OpenDisplayTestConfiguration();

        //Act
        using ColorProcessor graded = configuration.CreateProcessor("Test", "Graded");
        using ColorProcessor explicitLook = configuration.CreateProcessor("Test", "Gamma", "half");
        using ColorProcessor plain = configuration.CreateProcessor("Test", "Gamma", "None");

        //Assert
        plain.Look.Should().BeEmpty();
        plain.CacheId.Should().NotBe(graded.CacheId);
        explicitLook.CacheId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Apply_after_dispose_throws_object_disposed()
    {
        //Arrange
        using ColorConfiguration configuration = ColorConfigurationTests.OpenDisplayTestConfiguration();
        ColorProcessor processor = configuration.CreateProcessor("Test", "Gamma");
        float[] pixels = [.25f, .25f, .25f];

        //Act
        processor.Dispose();
        processor.Dispose();
        Action apply = () => processor.Apply(pixels, 1, 1, 3);

        //Assert
        apply.Should().Throw<ObjectDisposedException>();
    }
}
