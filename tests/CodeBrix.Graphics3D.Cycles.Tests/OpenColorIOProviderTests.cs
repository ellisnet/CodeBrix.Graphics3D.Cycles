// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CodeBrix.Graphics3D.Cycles.Color;
using CodeBrix.Graphics3D.Cycles.ViewTransforms;
using CodeBrix.Imaging.ViewTransforms;
using CodeBrix.Imaging.ViewTransforms.Providers;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Graphics3D.Cycles.Tests;

// The CodeBrix.Imaging colour-management provider backed by the native host's OpenColorIO: availability, explicit
// registration, request mapping (defaults, short look names, settings, refusals), the visible fallback policy of
// ColorManagement.Resolve, the output-encoding rule, caching and concurrency. Configurations: the display test
// configuration (native/tests/host/configs/display) and OpenColorIO's built-in configurations; no Blender files.
public class OpenColorIOProviderTests
{
    private static OpenColorIOProvider NewProvider()
    {
        TestScenes.RequireNativeHost();
        return new OpenColorIOProvider();
    }

    private static ColorTransformRequest TestRequest(string display = "Test", string view = "Gamma", string look = null,
        IReadOnlyDictionary<string, string> settings = null) => new()
        {
            ProviderId = OpenColorIOProvider.ProviderId,
            Source = RepositoryPaths.DisplayTestConfiguration,
            Display = display,
            View = view,
            Look = look,
            Settings = settings,
        };

    [Fact]
    public void IsAvailable_is_true_and_Detail_names_the_OpenColorIO_version()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();

        //Act
        bool available = provider.IsAvailable;
        string detail = provider.Detail;

        //Assert
        available.Should().BeTrue();
        detail.Should().Be("OpenColorIO " + ColorConfiguration.OpenColorIOVersion + " in codebrix_cycles_host");
        provider.Id.Should().Be("codebrix.cycles.ocio");
        provider.Name.Should().Contain("OpenColorIO");
    }

    [Fact]
    public void Register_is_idempotent_and_reports_the_provider_as_available()
    {
        //Arrange
        TestScenes.RequireNativeHost();

        //Act
        OpenColorIOProvider first = OpenColorIOProvider.Register();
        OpenColorIOProvider second = OpenColorIOProvider.Register();
        ColorManagementCapabilities capabilities = ColorManagement.GetCapabilities();

        //Assert
        second.Should().BeSameAs(first);
        ColorManagement.TryGetProvider(OpenColorIOProvider.ProviderId, out IColorManagementProvider registered).Should().BeTrue();
        registered.Should().BeSameAs(first);
        capabilities.IsAvailable(OpenColorIOProvider.ProviderId).Should().BeTrue();
        capabilities.HasAvailableExternalProvider.Should().BeTrue();
        capabilities.Find(OpenColorIOProvider.ProviderId).Detail.Should().StartWith("OpenColorIO ");
        ColorManagement.Providers.Count(p => p.Id == OpenColorIOProvider.ProviderId).Should().Be(1);
    }

    [Fact]
    public void CreateTransform_maps_the_request_to_a_display_view_and_source()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();

        //Act
        var transform = (OpenColorIOTransform)provider.CreateTransform(TestRequest("Other", "Gamma"));

        //Assert
        transform.ProviderId.Should().Be(OpenColorIOProvider.ProviderId);
        transform.Processor.Display.Should().Be("Other");
        transform.Processor.View.Should().Be("Gamma");
        transform.Processor.SourceColorSpace.Should().Be("lin");
        transform.ConfigurationName.Should().Be("config.ocio");
        transform.OutputEncoding.Should().Be(DisplayEncoding.Other);
        transform.Name.Should().Be("OpenColorIO " + ColorConfiguration.OpenColorIOVersion + ": config.ocio, display Other, view Gamma, source lin");
    }

    [Fact]
    public void CreateTransform_uses_the_default_display_and_view_for_null_names()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();

        //Act
        var transform = (OpenColorIOTransform)provider.CreateTransform(TestRequest(null, null));

        //Assert
        transform.Processor.Display.Should().Be("Test");
        transform.Processor.View.Should().Be("Gamma");
        transform.Processor.IsLookApplied.Should().BeFalse();
    }

    [Fact]
    public void CreateTransform_without_a_source_uses_the_default_builtin_configuration_with_a_rec709_source()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        string defaultName = ColorConfiguration.GetBuiltinConfigurations().Single(item => item.IsDefault).Name;

        //Act
        var transform = (OpenColorIOTransform)provider.CreateTransform(new ColorTransformRequest { ProviderId = OpenColorIOProvider.ProviderId });

        //Assert
        transform.ConfigurationName.Should().Be("ocio://" + defaultName);
        transform.Processor.Display.Should().Be("sRGB - Display");
        transform.Processor.SourceColorSpace.Should().Be("Linear Rec.709 (sRGB)");
        transform.OutputEncoding.Should().Be(DisplayEncoding.Srgb);
    }

    [Fact]
    public void CreateTransform_builtin_untonemapped_view_is_the_srgb_encoding_of_rec709()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        OpenColorIOTransform transform = provider.CreateTransform("ocio://default", "sRGB - Display", "Un-tone-mapped");
        float[] pixels = [.18f, .5f, 1f, .25f];

        //Act
        transform.Apply(pixels, 1, 1, 4);

        //Assert
        pixels[0].Should().BeApproximately((float)(1.055 * Math.Pow(.18, 1 / 2.4) - .055), 3e-5f);
        pixels[1].Should().BeApproximately((float)(1.055 * Math.Pow(.5, 1 / 2.4) - .055), 3e-5f);
        pixels[2].Should().BeApproximately(1f, 3e-5f);
        pixels[3].Should().Be(.25f);
    }

    [Fact]
    public void CreateTransform_throws_native_failures_that_list_the_valid_names()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        Action display = () => provider.CreateTransform(TestRequest("Nope", "Gamma"));
        Action view = () => provider.CreateTransform(TestRequest("Test", "AgX"));
        Action look = () => provider.CreateTransform(TestRequest("Test", "Gamma", "Punchy"));
        Action file = () => provider.CreateTransform(TestRequest() with { Source = RepositoryPaths.DisplayTestConfiguration + ".missing" });
        Action builtin = () => provider.CreateTransform(TestRequest() with { Source = "ocio://no-such-configuration" });

        //Assert
        display.Should().Throw<NativeFailure>().Which.Message.Should().Contain("\"Test\", \"Other\"");
        view.Should().Throw<NativeFailure>().Which.Message.Should().Contain("\"Gamma\", \"Graded\", \"Curve\", \"Raw\"");
        look.Should().Throw<NativeFailure>().Which.Message.Should().Contain("\"half\"");
        file.Should().Throw<NativeFailure>().Which.NativeStatus.Should().Be(NativeStatus.NotFound);
        builtin.Should().Throw<NativeFailure>().Which.NativeStatus.Should().Be(NativeStatus.NotFound);
    }

    [Fact]
    public void CreateTransform_resolves_a_short_look_name_to_the_views_look()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();

        //Act
        var transform = (OpenColorIOTransform)provider.CreateTransform(TestRequest("Test", "Gamma", "Double"));
        var none = (OpenColorIOTransform)provider.CreateTransform(TestRequest("Test", "Gamma", "None"));

        //Assert
        transform.Processor.Look.Should().Be("Gamma - Double");
        transform.Processor.IsLookApplied.Should().BeTrue();
        transform.Name.Should().Contain("look Gamma - Double");
        none.Processor.Look.Should().BeEmpty();
        none.Name.Should().NotContain("look");
    }

    [Fact]
    public void CreateTransform_with_offered_looks_only_refuses_a_look_the_view_does_not_offer()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        Dictionary<string, string> strict = new() { [OpenColorIOProvider.OfferedLooksOnlySetting] = "true" };
        Action notOffered = () => provider.CreateTransform(TestRequest("Test", "Gamma", "half", strict));

        //Act
        var offered = (OpenColorIOTransform)provider.CreateTransform(TestRequest("Test", "Gamma", "Gamma - Double", strict));
        var lenient = (OpenColorIOTransform)provider.CreateTransform(TestRequest("Test", "Gamma", "half"));

        //Assert
        notOffered.Should().Throw<ArgumentException>().Which.Message.Should().Contain("its looks are None, \"Gamma - Double\"");
        offered.Processor.IsLookApplied.Should().BeTrue();
        lenient.Processor.Look.Should().Be("half");
    }

    [Fact]
    public void CreateTransform_reads_the_settings_and_refuses_unknown_ones()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        Dictionary<string, string> settings = new()
        {
            [OpenColorIOProvider.SourceColorSpaceSetting] = "doubled",
            [OpenColorIOProvider.OutputEncodingSetting] = "displayp3",
        };
        Action unknown = () => provider.CreateTransform(TestRequest(settings: new Dictionary<string, string> { ["colour"] = "x" }));
        Action badEncoding = () => provider.CreateTransform(TestRequest(settings: new Dictionary<string, string> { [OpenColorIOProvider.OutputEncodingSetting] = "1" }));
        Action badFlag = () => provider.CreateTransform(TestRequest(settings: new Dictionary<string, string> { [OpenColorIOProvider.OfferedLooksOnlySetting] = "yes" }));

        //Act
        var transform = (OpenColorIOTransform)provider.CreateTransform(TestRequest(settings: settings));

        //Assert
        transform.Processor.SourceColorSpace.Should().Be("doubled");
        transform.OutputEncoding.Should().Be(DisplayEncoding.DisplayP3);
        unknown.Should().Throw<ArgumentException>().Which.Message.Should().Contain("sourceColorSpace, offeredLooksOnly, outputEncoding");
        badEncoding.Should().Throw<ArgumentException>();
        badFlag.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("sRGB", DisplayEncoding.Srgb)]
    [InlineData("sRGB - Display", DisplayEncoding.Srgb)]
    [InlineData("Display P3", DisplayEncoding.DisplayP3)]
    [InlineData("Display P3 - Display", DisplayEncoding.DisplayP3)]
    [InlineData("Display P3 HDR - Display", DisplayEncoding.Other)]
    [InlineData("P3-D65 - Display", DisplayEncoding.Other)]
    [InlineData("Rec.1886", DisplayEncoding.Other)]
    [InlineData("Filmic Log", DisplayEncoding.Other)]
    [InlineData("Non-Color", DisplayEncoding.Other)]
    [InlineData("srgb", DisplayEncoding.Other)]
    [InlineData(null, DisplayEncoding.Other)]
    public void GetOutputEncoding_maps_display_colour_space_names(string colorSpace, DisplayEncoding expected)
        => OpenColorIOProvider.GetOutputEncoding(colorSpace).Should().Be(expected);

    [Fact]
    public void GetOutputEncoding_follows_the_display_name_for_shared_views_of_builtin_configurations()
    {
        //Arrange
        TestScenes.RequireNativeHost();
        using ColorConfiguration configuration = ColorConfiguration.OpenBuiltin();

        //Act
        DisplayEncoding srgb = OpenColorIOProvider.GetOutputEncoding(configuration, "sRGB - Display", null);
        DisplayEncoding p3 = OpenColorIOProvider.GetOutputEncoding(configuration, "Display P3 - Display", "Un-tone-mapped");
        DisplayEncoding raw = OpenColorIOProvider.GetOutputEncoding(configuration, "sRGB - Display", "Raw");
        DisplayEncoding missing = OpenColorIOProvider.GetOutputEncoding(configuration, "Nope", null);

        //Assert
        srgb.Should().Be(DisplayEncoding.Srgb);
        p3.Should().Be(DisplayEncoding.DisplayP3);
        raw.Should().Be(DisplayEncoding.Other);
        missing.Should().Be(DisplayEncoding.Other);
    }

    [Fact]
    public void Resolve_under_PreferExternal_falls_back_to_builtin_agx_and_tags_it()
    {
        //Arrange
        OpenColorIOProvider.Register();
        ColorTransformRequest request = TestRequest("Test", "AgX");

        //Act
        ResolvedColorTransform resolved = ColorManagement.Resolve(request, ExternalProviderPolicy.PreferExternal);

        //Assert
        resolved.IsFallback.Should().BeTrue();
        resolved.Tag.ProviderId.Should().Be(ColorManagement.BuiltInAgxProviderId);
        resolved.Tag.RequestedProviderId.Should().Be(OpenColorIOProvider.ProviderId);
        resolved.Tag.FallbackReason.Should().Contain("\"Gamma\", \"Graded\", \"Curve\", \"Raw\"");
    }

    [Fact]
    public void Resolve_under_RequireExternal_throws_with_the_native_failure()
    {
        //Arrange
        OpenColorIOProvider.Register();
        Action resolve = () => ColorManagement.Resolve(TestRequest("Test", "AgX"), ExternalProviderPolicy.RequireExternal);

        //Act
        ColorManagementException failure = resolve.Should().Throw<ColorManagementException>().Which;

        //Assert
        failure.ProviderId.Should().Be(OpenColorIOProvider.ProviderId);
        failure.InnerException.Should().BeOfType<NativeFailure>();
    }

    [Fact]
    public void Resolve_returns_the_provider_transform_with_a_tag_that_is_not_a_fallback()
    {
        //Arrange
        OpenColorIOProvider.Register();

        //Act
        ResolvedColorTransform resolved = ColorManagement.Resolve(TestRequest(), ExternalProviderPolicy.RequireExternal);

        //Assert
        resolved.IsFallback.Should().BeFalse();
        resolved.Transform.Should().BeOfType<OpenColorIOTransform>();
        resolved.Tag.ProviderId.Should().Be(OpenColorIOProvider.ProviderId);
        resolved.Tag.TransformName.Should().Contain("display Test, view Gamma");
    }

    [Fact]
    public void CreateTransform_returns_the_cached_transform_for_equal_requests()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();

        //Act
        var first = (OpenColorIOTransform)provider.CreateTransform(TestRequest());
        var second = (OpenColorIOTransform)provider.CreateTransform(TestRequest());
        var direct = provider.CreateTransform(RepositoryPaths.DisplayTestConfiguration, "Test", "Gamma");
        var other = (OpenColorIOTransform)provider.CreateTransform(TestRequest("Test", "Graded"));

        //Assert
        second.Should().BeSameAs(first);
        direct.Should().BeSameAs(first);
        second.Processor.Should().BeSameAs(first.Processor);
        other.Processor.Should().NotBeSameAs(first.Processor);
        provider.CacheCounts.Should().Be((1, 2));
    }

    [Fact]
    public void ClearCache_empties_the_cache_and_earlier_transforms_keep_working()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        var before = (OpenColorIOTransform)provider.CreateTransform(TestRequest());
        float[] pixels = [.25f, .25f, .25f, 1f];

        //Act
        provider.ClearCache();
        var after = (OpenColorIOTransform)provider.CreateTransform(TestRequest());
        before.Apply(pixels, 1, 1, 4);

        //Assert
        after.Should().NotBeSameAs(before);
        pixels[0].Should().BeApproximately(.5f, 3e-5f);
        provider.CacheCounts.Should().Be((1, 1));
    }

    [Fact]
    public void CreateTransform_reads_a_changed_configuration_file_again()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        string folder = Path.Combine(Path.GetTempPath(), "cycles-ocio-provider-" + Guid.NewGuid().ToString("N"));
        string source = Path.GetDirectoryName(RepositoryPaths.DisplayTestConfiguration);
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "luts"));
            foreach (string file in Directory.GetFiles(Path.Combine(source, "luts")))
                File.Copy(file, Path.Combine(folder, "luts", Path.GetFileName(file)));
            string config = Path.Combine(folder, "config.ocio");
            File.Copy(RepositoryPaths.DisplayTestConfiguration, config);
            var original = (OpenColorIOTransform)provider.CreateTransform(new ColorTransformRequest { ProviderId = OpenColorIOProvider.ProviderId, Source = config, Display = "Test", View = "Graded" });
            var cached = (OpenColorIOTransform)provider.CreateTransform(new ColorTransformRequest { ProviderId = OpenColorIOProvider.ProviderId, Source = config, Display = "Test", View = "Graded" });

            //Act
            File.WriteAllText(config, File.ReadAllText(config).Replace("matrix: [0.5, 0, 0, 0, 0, 0.5, 0, 0, 0, 0, 0.5, 0, 0, 0, 0, 1]}\n\n  - !<Look>",
                "matrix: [0.25, 0, 0, 0, 0, 0.25, 0, 0, 0, 0, 0.25, 0, 0, 0, 0, 1]}\n\n  - !<Look>"));
            File.SetLastWriteTimeUtc(config, File.GetLastWriteTimeUtc(config).AddSeconds(5));
            var reread = (OpenColorIOTransform)provider.CreateTransform(new ColorTransformRequest { ProviderId = OpenColorIOProvider.ProviderId, Source = config, Display = "Test", View = "Graded" });
            float[] a = [1f, 1f, 1f, 1f], b = [1f, 1f, 1f, 1f];
            original.Apply(a, 1, 1, 4);
            reread.Apply(b, 1, 1, 4);

            //Assert
            cached.Should().BeSameAs(original);
            reread.Should().NotBeSameAs(original);
            a[0].Should().BeApproximately(MathF.Sqrt(.5f), 3e-5f);
            b[0].Should().BeApproximately(.5f, 3e-5f);
            provider.CacheCounts.Should().Be((1, 1));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void CreateTransform_from_many_threads_returns_one_transform()
    {
        //Arrange
        OpenColorIOProvider provider = NewProvider();
        IColorTransform[] results = new IColorTransform[64];

        //Act
        Parallel.For(0, results.Length, i => results[i] = provider.CreateTransform(TestRequest("Test", i % 2 == 0 ? "Gamma" : "Curve")));

        //Assert
        results.Where((_, i) => i % 2 == 0).Distinct().Count().Should().Be(1);
        results.Where((_, i) => i % 2 == 1).Distinct().Count().Should().Be(1);
        provider.CacheCounts.Should().Be((1, 2));
    }
}
