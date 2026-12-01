// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeBrix.Graphics3D.Cycles.Generated.Geometry;
using CodeBrix.Graphics3D.Cycles.Generated.Scene;
using CodeBrix.Graphics3D.Cycles.Generated.Shaders;
using CodeBrix.Graphics3D.Cycles.Rendering;
using CodeBrix.Graphics3D.Cycles.ViewTransforms;
using CodeBrix.Imaging;
using CodeBrix.Imaging.PixelFormats;
using CodeBrix.Imaging.ViewTransforms;
using CodeBrix.Imaging.ViewTransforms.Film;
using SilverAssertions;
using Xunit;
using ImagingImage = CodeBrix.Imaging.Image;

namespace CodeBrix.Graphics3D.Cycles.Tests;

// The film contract of FilmBuffer: the Combined pass is premultiplied (associated) alpha. With a transparent film, an
// emission triangle of colour E (no lighting reaches an emission shader) gives rgb = alpha * E at every pixel: alpha is
// the coverage at the antialiased edges, coverage * 0.5 for a half-transparent surface (a mix with a Transparent BSDF),
// and pixels the triangle does not cover are 0 in all four components (the background adds no colour).
// ToSceneLinearFilm wraps a colour film for CodeBrix.Imaging without copying it and refuses data films; a real render
// goes through it and the OpenColorIO provider to a display image.
public class FilmBufferTests
{
    private static readonly Vector3 Emission = new(1f, .5f, .25f);

    private static FilmBuffer RenderTransparentFilm(bool halfTransparent)
    {
        using CyclesScene scene = TestScenes.CreateCpuScene();
        IntegratorNode integrator = scene.Integrator;
        integrator.UseGuiding = false;
        integrator.UseLightTree = false;
        integrator.UseAdaptiveSampling = false;
        integrator.UseDenoise = false;
        scene.Camera.Fov = 1.1f;
        scene.Camera.Matrix = Transform3x4.CreateTranslation(0, 0, -4);
        ShaderNode material = scene.CreateShader();
        EmissionNode emission = material.Add<EmissionNode>();
        emission.Color = Emission;
        emission.Strength = 1f;
        if (halfTransparent)
        {
            TransparentBsdfNode transparent = material.Add<TransparentBsdfNode>();
            transparent.Color = Vector3.One;
            MixClosureNode mix = material.Add<MixClosureNode>();
            mix.Fac = .5f;
            material.Connect(transparent.BsdfOutput, mix.Closure1Input);
            material.Connect(emission.EmissionOutput, mix.Closure2Input);
            material.Connect(mix.ClosureOutput, material.Output.SurfaceInput);
        }
        else
        {
            material.Connect(emission.EmissionOutput, material.Output.SurfaceInput);
        }
        MeshNode mesh = scene.CreateMesh([-1.5f, -1, 0, 1.5f, -1, 0, 0, 1.5f, 0], [0, 1, 2], material);
        scene.CreateObject(mesh);
        ShaderNode world = scene.CreateShader();
        BackgroundShaderNode background = world.Add<BackgroundShaderNode>();
        background.Color = new Vector3(.2f, .8f, .3f);
        background.Strength = 1f;
        world.Connect(background.BackgroundOutput, world.Output.SurfaceInput);
        scene.Background.Shader = world;
        scene.Background.Transparent = true;
        return scene.Render(new RenderSettings(32, 24, 16));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pixels_are_premultiplied_by_alpha_with_a_transparent_film(bool halfTransparent)
    {
        //Arrange
        float fullCoverageAlpha = halfTransparent ? .5f : 1f;

        //Act
        FilmBuffer film = RenderTransparentFilm(halfTransparent);

        //Assert
        int edges = 0, empty = 0;
        float maximumAlpha = 0;
        for (int i = 0; i < film.Width * film.Height; ++i)
        {
            float alpha = film.Span[i * 4 + 3];
            maximumAlpha = float.Max(maximumAlpha, alpha);
            if (alpha > 0f && alpha < fullCoverageAlpha) ++edges;
            if (alpha == 0f) ++empty;
            film.Span[i * 4].Should().BeApproximately(alpha * Emission.X, 1e-6f);
            film.Span[i * 4 + 1].Should().BeApproximately(alpha * Emission.Y, 1e-6f);
            film.Span[i * 4 + 2].Should().BeApproximately(alpha * Emission.Z, 1e-6f);
        }
        edges.Should().BeGreaterThan(10);
        empty.Should().BeGreaterThan(10);
        maximumAlpha.Should().BeApproximately(fullCoverageAlpha, 1e-6f);
    }

    [Fact]
    public void ToSceneLinearFilm_wraps_the_pixels_without_copying()
    {
        //Arrange
        float[] pixels = new float[3 * 2 * 4];
        FilmBuffer film = new(3, 2, pixels, RenderPass.Combined);

        //Act
        SceneLinearFilm wrapped = film.ToSceneLinearFilm();

        //Assert
        Unsafe.AreSame(ref MemoryMarshal.GetReference(wrapped.Pixels.Span), ref pixels[0]).Should().BeTrue();
        wrapped.Pixels.Length.Should().Be(pixels.Length);
        wrapped.Width.Should().Be(3);
        wrapped.Height.Should().Be(2);
        wrapped.Layout.Components.Should().Be(4);
        wrapped.Layout.RowOrder.Should().Be(FilmRowOrder.BottomToTop);
        wrapped.Layout.Alpha.Should().Be(FilmAlpha.Premultiplied);
        wrapped.Layout.GetStride(3).Should().Be(film.Stride);
    }

    [Fact]
    public void ToSceneLinearFilm_accepts_a_three_component_colour_pass()
    {
        //Arrange
        FilmBuffer film = new(2, 2, new float[12], RenderPass.Named, "Emission", 3, FilmBuffer.DataKindOfPassType("emission"));

        //Act
        SceneLinearFilm wrapped = film.ToSceneLinearFilm();

        //Assert
        wrapped.Layout.Components.Should().Be(3);
        wrapped.Layout.RowOrder.Should().Be(FilmRowOrder.BottomToTop);
    }

    [Fact]
    public void ToSceneLinearFilm_refuses_one_component_and_data_films()
    {
        //Arrange
        FilmBuffer depth = new(2, 2, new float[4], RenderPass.Named, "Depth", 1, FilmBuffer.DataKindOfPassType("depth"));
        FilmBuffer normal = new(2, 2, new float[12], RenderPass.Named, "N", 3, FilmBuffer.DataKindOfPassType("normal"));
        FilmBuffer baked = new(2, 2, new float[12], RenderPass.Named, "Position", 3, FilmBuffer.DataKindOfBakeType(BakeType.Position));

        //Act
        Action wrapDepth = () => depth.ToSceneLinearFilm();
        Action wrapNormal = () => normal.ToSceneLinearFilm();
        Action wrapBaked = () => baked.ToSceneLinearFilm();

        //Assert
        wrapDepth.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("1 float per pixel");
        wrapNormal.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("normal data");
        wrapBaked.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("Position data");
        FilmBuffer.DataKindOfBakeType(BakeType.Combined).Should().BeNull();
        FilmBuffer.DataKindOfBakeType(BakeType.DiffuseColor).Should().BeNull();
    }

    [Fact]
    public void ToSceneLinearFilm_refuses_a_rendered_normal_pass()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        scene.Camera.Matrix = Transform3x4.CreateTranslation(0, 0, -4);
        ShaderNode material = scene.CreateShader();
        DiffuseBsdfNode diffuse = material.Add<DiffuseBsdfNode>();
        material.Connect(diffuse.BsdfOutput, material.Output.SurfaceInput);
        scene.CreateObject(scene.CreateMesh([-1.5f, -1, 0, 1.5f, -1, 0, 0, 1.5f, 0], [0, 1, 2], material));
        scene.AddPass(PassType.Normal, "N");
        scene.Render(new RenderSettings(8, 8, 1));

        //Act
        FilmBuffer normal = scene.ReadPass("N");
        Action wrap = () => normal.ToSceneLinearFilm();

        //Assert
        wrap.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("normal data");
        scene.ReadPass("Combined").ToSceneLinearFilm().Layout.Components.Should().Be(4);
    }

    [Fact]
    public void a_rendered_transparent_film_becomes_a_display_image_through_the_provider()
    {
        //Arrange
        FilmBuffer film = RenderTransparentFilm(false);
        OpenColorIOTransform transform = new OpenColorIOProvider().CreateTransform(RepositoryPaths.DisplayTestConfiguration, "Test", "Gamma");

        //Act
        using ImagingImage image = ViewTransform.Apply(film.ToSceneLinearFilm(), transform, new ViewTransformOptions { BitDepth = OutputBitDepth.Bits16, Dither = false });
        var rgba = (Image<Rgba64>)image;

        //Assert
        int covered = 0;
        for (int y = 0; y < film.Height; ++y)
        {
            for (int x = 0; x < film.Width; ++x)
            {
                float alpha = film.GetRow(film.Height - 1 - y)[x * 4 + 3];
                Rgba64 pixel = rgba[x, y];
                pixel.A.Should().Be((ushort)(int)(alpha * 65535f + .5f));
                if (alpha == 0f)
                {
                    pixel.R.Should().Be(0);
                    continue;
                }
                ++covered;
                ((int)pixel.R).Should().BeCloseTo(65535, 2);
                ((int)pixel.G).Should().BeCloseTo((int)Math.Round(Math.Sqrt(Emission.Y) * 65535), 2);
                ((int)pixel.B).Should().BeCloseTo((int)Math.Round(Math.Sqrt(Emission.Z) * 65535), 2);
            }
        }
        covered.Should().BeGreaterThan(50);
        image.Metadata.ColorTransformTag.ProviderId.Should().Be(OpenColorIOProvider.ProviderId);
    }
}
