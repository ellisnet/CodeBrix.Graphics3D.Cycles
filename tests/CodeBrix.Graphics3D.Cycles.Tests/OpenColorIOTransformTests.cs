// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading.Tasks;
using CodeBrix.Graphics3D.Cycles.Color;
using CodeBrix.Graphics3D.Cycles.Rendering;
using CodeBrix.Graphics3D.Cycles.ViewTransforms;
using CodeBrix.Imaging;
using CodeBrix.Imaging.PixelFormats;
using CodeBrix.Imaging.ViewTransforms;
using SilverAssertions;
using Xunit;
using ImagingImage = CodeBrix.Imaging.Image;

namespace CodeBrix.Graphics3D.Cycles.Tests;

// The OpenColorIO view transform inside CodeBrix.Imaging's pipeline: a FilmBuffer (premultiplied, rows bottom to top)
// through ViewTransform.Apply with the display test configuration's Gamma view (the square root) gives top-down rows,
// unpremultiplied colour and the alpha unchanged; direct creation from a configuration; the Apply contract.
public class OpenColorIOTransformTests
{
    private static ColorConfiguration OpenTestConfiguration() => ColorConfigurationTests.OpenDisplayTestConfiguration();

    private static ushort Code(double value) => (ushort)Math.Floor(Math.Clamp(value, 0, 1) * 65535 + .5);

    [Fact]
    public void Apply_through_ViewTransform_flips_rows_unpremultiplies_and_keeps_alpha()
    {
        //Arrange
        using ColorConfiguration configuration = OpenTestConfiguration();
        OpenColorIOTransform transform = OpenColorIOTransform.Create(configuration, "Test", "Gamma");
        float[] pixels =
        [
            // Row 0: the BOTTOM row of the picture.
            .25f * .5f, .0625f * .5f, .81f * .5f, .5f,   0f, 0f, 0f, 0f,
            // Row 1: the top row.
            4f, .16f, .01f, 1f,                          .09f * .25f, .36f * .25f, .49f * .25f, .25f,
        ];
        FilmBuffer film = new(2, 2, pixels, RenderPass.Combined);

        //Act
        using ImagingImage image = ViewTransform.Apply(film.ToSceneLinearFilm(), transform, new ViewTransformOptions { BitDepth = OutputBitDepth.Bits16, Dither = false });
        var rgba = (Image<Rgba64>)image;

        //Assert
        ushort[][] expected =
        [
            [Code(2), Code(.4), Code(.1), 65535], [Code(.3), Code(.6), Code(.7), Code(.25)],
            [Code(.5), Code(.25), Code(.9), Code(.5)], [0, 0, 0, 0],
        ];
        for (int i = 0; i < 4; ++i)
        {
            Rgba64 pixel = rgba[i % 2, i / 2];
            ((int)pixel.R).Should().BeCloseTo(expected[i][0], 1);
            ((int)pixel.G).Should().BeCloseTo(expected[i][1], 1);
            ((int)pixel.B).Should().BeCloseTo(expected[i][2], 1);
            pixel.A.Should().Be(expected[i][3]);
        }
        image.Metadata.ColorTransformTag.ProviderId.Should().Be(OpenColorIOProvider.ProviderId);
        image.Metadata.ColorTransformTag.TransformName.Should().Be(transform.Name);
        image.Metadata.ColorTransformTag.OutputEncoding.Should().Be(DisplayEncoding.Other);
    }

    [Fact]
    public void Apply_leaves_alpha_and_row_padding_untouched()
    {
        //Arrange
        using ColorConfiguration configuration = OpenTestConfiguration();
        OpenColorIOTransform transform = OpenColorIOTransform.Create(configuration, "Test", "Gamma");
        const int width = 2, height = 2, stride = width * 4 + 3;
        float[] pixels = new float[stride * height];
        Array.Fill(pixels, -5f);
        for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x)
            {
                for (int c = 0; c < 3; ++c) pixels[y * stride + x * 4 + c] = .25f;
                pixels[y * stride + x * 4 + 3] = .125f * (x + 1);
            }

        //Act
        transform.Apply(pixels.AsSpan(0, stride * (height - 1) + width * 4), width, height, stride);

        //Assert
        for (int y = 0; y < height; ++y)
        {
            for (int x = 0; x < width; ++x)
            {
                for (int c = 0; c < 3; ++c) pixels[y * stride + x * 4 + c].Should().BeApproximately(.5f, 3e-5f);
                pixels[y * stride + x * 4 + 3].Should().Be(.125f * (x + 1));
            }
            for (int i = width * 4; i < stride; ++i) pixels[y * stride + i].Should().Be(-5f);
        }
    }

    [Fact]
    public void Create_keeps_working_after_the_configuration_is_disposed()
    {
        //Arrange
        ColorConfiguration configuration = OpenTestConfiguration();
        OpenColorIOTransform transform = OpenColorIOTransform.Create(configuration, "Test", "Curve");
        float[] pixels = [.25f, .25f, .25f, 1f];

        //Act
        configuration.Dispose();
        transform.Apply(pixels, 1, 1, 4);

        //Assert
        transform.ConfigurationName.Should().Be("config.ocio");
        transform.Processor.View.Should().Be("Curve");
        pixels[0].Should().BeApproximately(.1f, 3e-5f);
    }

    [Fact]
    public void constructor_wraps_a_callers_processor()
    {
        //Arrange
        using ColorConfiguration configuration = OpenTestConfiguration();
        using ColorProcessor processor = configuration.CreateProcessor("Test", "Gamma", "Gamma - Double");

        //Act
        OpenColorIOTransform transform = new(processor, DisplayEncoding.Srgb);

        //Assert
        transform.Processor.Should().BeSameAs(processor);
        transform.OutputEncoding.Should().Be(DisplayEncoding.Srgb);
        transform.ConfigurationName.Should().BeNull();
        transform.Name.Should().Be("OpenColorIO " + ColorConfiguration.OpenColorIOVersion + ": display Test, view Gamma, look Gamma - Double, source lin");
    }

    [Fact]
    public void Apply_through_ViewTransform_is_independent_of_parallelism()
    {
        //Arrange
        using ColorConfiguration configuration = OpenTestConfiguration();
        OpenColorIOTransform transform = OpenColorIOTransform.Create(configuration, "Test", "Graded");
        const int width = 64, height = 48;
        float[] pixels = new float[width * height * 4];
        for (int i = 0; i < width * height; ++i)
        {
            float alpha = i % 7 / 6f;
            pixels[i * 4] = i % 101 / 25f * alpha;
            pixels[i * 4 + 1] = i % 37 / 10f * alpha;
            pixels[i * 4 + 2] = i % 13 / 13f * alpha;
            pixels[i * 4 + 3] = alpha;
        }
        FilmBuffer film = new(width, height, pixels, RenderPass.Combined);
        Configuration single = new() { MaxDegreeOfParallelism = 1 };

        //Act
        using ImagingImage serial = ViewTransform.Apply(film.ToSceneLinearFilm(), transform, new ViewTransformOptions { BitDepth = OutputBitDepth.Bits16, Configuration = single });
        ImagingImage[] parallel = new ImagingImage[4];
        Parallel.For(0, parallel.Length, i => parallel[i] = ViewTransform.Apply(film.ToSceneLinearFilm(), transform, new ViewTransformOptions { BitDepth = OutputBitDepth.Bits16 }));

        //Assert
        var expected = (Image<Rgba64>)serial;
        foreach (ImagingImage image in parallel)
        {
            using ImagingImage owned = image;
            var actual = (Image<Rgba64>)owned;
            for (int y = 0; y < height; ++y)
                for (int x = 0; x < width; ++x) actual[x, y].Should().Be(expected[x, y]);
        }
    }
}
