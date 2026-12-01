// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeBrix.Graphics3D.Cycles.Color;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Graphics3D.Cycles.Tests;

// Colour configurations (provisional ColorConfiguration; cbc_host_color_config_*): OpenColorIO's built-in configurations
// and the display test configuration native/tests/host/configs/display/config.ocio (known displays, views and looks).
// Independent of CyclesHost.ConfigureColor, which these tests never call.
public class ColorConfigurationTests
{
    internal static ColorConfiguration OpenDisplayTestConfiguration()
    {
        TestScenes.RequireNativeHost();
        return ColorConfiguration.Open(RepositoryPaths.DisplayTestConfiguration);
    }

    [Fact]
    public void OpenBuiltin_opens_the_default_configuration()
    {
        //Arrange
        TestScenes.RequireNativeHost();

        //Act
        using ColorConfiguration configuration = ColorConfiguration.OpenBuiltin();

        //Assert
        configuration.IsBuiltin.Should().BeTrue();
        configuration.Location.Should().StartWith("cg-config-");
        configuration.SceneLinearColorSpace.Should().Be("ACEScg");
        configuration.DefaultDisplay.Should().Be(configuration.Displays[0].Name);
        configuration.TryGetDisplay("sRGB - Display", out ColorDisplay display).Should().BeTrue();
        display.TryGetView("Raw", out ColorView raw).Should().BeTrue();
        raw.ColorSpace.Should().Be("Raw");
        configuration.ColorSpaces.Should().Contain("Linear Rec.709 (sRGB)");
        configuration.Roles["scene_linear"].Should().Be("ACEScg");
    }

    [Fact]
    public void OpenBuiltin_accepts_the_uri_prefix_and_the_latest_alias()
    {
        //Arrange
        TestScenes.RequireNativeHost();
        BuiltinColorConfiguration standard = ColorConfiguration.GetBuiltinConfigurations().Single(item => item.IsDefault);

        //Act
        using ColorConfiguration byAlias = ColorConfiguration.OpenBuiltin("ocio://cg-config-latest");
        using ColorConfiguration byName = ColorConfiguration.OpenBuiltin(standard.Name);

        //Assert
        byAlias.Location.Should().Be(standard.Name);
        byName.Json.Should().Be(byAlias.Json);
    }

    [Fact]
    public void OpenBuiltin_throws_not_found_naming_the_configurations()
    {
        //Arrange
        TestScenes.RequireNativeHost();
        Action open = () => ColorConfiguration.OpenBuiltin("no-such-configuration").Dispose();

        //Act
        NativeFailure failure = open.Should().Throw<NativeFailure>().Which;

        //Assert
        failure.NativeStatus.Should().Be(NativeStatus.NotFound);
        failure.Message.Should().Contain("\"no-such-configuration\"");
        failure.Message.Should().Contain("cg-config-v");
    }

    [Fact]
    public void GetBuiltinConfigurations_lists_one_default_and_recommended_configurations()
    {
        //Arrange
        TestScenes.RequireNativeHost();

        //Act
        IReadOnlyList<BuiltinColorConfiguration> builtins = ColorConfiguration.GetBuiltinConfigurations();

        //Assert
        builtins.Count(item => item.IsDefault).Should().Be(1);
        builtins.Should().Contain(item => item.IsRecommended && item.Name.StartsWith("studio-config-"));
        ColorConfiguration.OpenColorIOVersion.Should().StartWith("2.");
    }

    [Fact]
    public void Open_reads_displays_views_and_looks()
    {
        //Arrange
        using ColorConfiguration configuration = OpenDisplayTestConfiguration();

        //Act
        ColorDisplay test = configuration.Displays[0];

        //Assert
        configuration.IsBuiltin.Should().BeFalse();
        Path.IsPathRooted(configuration.Location).Should().BeTrue();
        configuration.Name.Should().Be("CodeBrix display test configuration");
        configuration.SceneLinearColorSpace.Should().Be("lin");
        configuration.DefaultDisplay.Should().Be("Test");
        configuration.Displays.Select(item => item.Name).Should().Equal("Test", "Other");
        test.DefaultView.Should().Be("Gamma");
        test.Views.Select(item => item.Name).Should().Equal("Gamma", "Graded", "Curve", "Raw");
        test.Views[1].Looks.Should().Be("+half");
        configuration.Looks.Select(item => item.Name).Should().Equal("half", "Gamma - Double");
        configuration.Looks[1].View.Should().Be("Gamma");
        configuration.Looks[1].ProcessSpace.Should().Be("log");
        configuration.Looks[0].View.Should().BeNull();
        configuration.ColorSpaces.Should().Equal("lin", "raw", "gamma", "log", "curve", "doubled");
    }

    [Fact]
    public void Open_reports_the_looks_blender_offers_for_each_view()
    {
        //Arrange
        using ColorConfiguration configuration = OpenDisplayTestConfiguration();

        //Act
        configuration.TryGetDisplay("Test", out ColorDisplay test);

        //Assert
        test.Views.Single(view => view.Name == "Gamma").OfferedLooks.Should().Equal("Gamma - Double");
        test.Views.Single(view => view.Name == "Curve").OfferedLooks.Should().Equal("half");
    }

    [Fact]
    public void Open_throws_not_found_for_a_missing_file()
    {
        //Arrange
        TestScenes.RequireNativeHost();
        string missing = Path.Combine(Path.GetDirectoryName(RepositoryPaths.DisplayTestConfiguration), "missing.ocio");
        Action open = () => ColorConfiguration.Open(missing).Dispose();

        //Act
        NativeFailure failure = open.Should().Throw<NativeFailure>().Which;

        //Assert
        failure.NativeStatus.Should().Be(NativeStatus.NotFound);
        failure.Message.Should().Contain("missing.ocio");
    }

    [Fact]
    public void Open_rejects_an_empty_path()
    {
        //Arrange
        Action open = () => ColorConfiguration.Open("").Dispose();

        //Assert
        open.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TryGetLook_finds_looks_by_full_name()
    {
        //Arrange
        using ColorConfiguration configuration = OpenDisplayTestConfiguration();

        //Act
        bool found = configuration.TryGetLook("Gamma - Double", out ColorLook look);
        bool missing = configuration.TryGetLook("Double", out ColorLook none);

        //Assert
        found.Should().BeTrue();
        look.ProcessSpace.Should().Be("log");
        missing.Should().BeFalse();
        none.Should().BeNull();
    }

    [Fact]
    public void Dispose_leaves_processors_working_and_refuses_new_ones()
    {
        //Arrange
        ColorConfiguration configuration = OpenDisplayTestConfiguration();
        using ColorProcessor processor = configuration.CreateProcessor("Test", "Gamma");
        float[] pixels = [.25f, .25f, .25f];

        //Act
        configuration.Dispose();
        configuration.Dispose();
        processor.Apply(pixels, 1, 1, 3);
        Action create = () => configuration.CreateProcessor("Test", "Gamma").Dispose();

        //Assert
        pixels[0].Should().BeApproximately(.5f, 3e-5f);
        create.Should().Throw<ObjectDisposedException>();
    }
}
