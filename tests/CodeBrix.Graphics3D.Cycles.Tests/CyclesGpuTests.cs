// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Graphics3D.Cycles.Tests;

// Choosing the GPU a scene renders on (cbc_host_gpus_json, cbc_host_create_on_gpus). The rule for the automatic choice
// has its own native test (native/tests/gpu_selection_test.cpp). Nothing here renders.
public class CyclesGpuTests
{
    private const string TwoCards = """
        {"schemaVersion":1,"gpus":[
        {"address":"0000:06:00.0","name":"Card","driver":"D","kind":"discrete","vendorId":4098,"deviceId":1,"drivesDisplay":true,"displays":["DP-10"],"automatic":false},
        {"address":"0000:02:00.0","name":"Card","driver":"D","kind":"discrete","vendorId":4098,"deviceId":1,"drivesDisplay":false,"displays":[],"automatic":true},
        {"address":null,"name":"Phone GPU","driver":"","kind":"integrated","vendorId":0,"deviceId":0,"drivesDisplay":null,"displays":[],"automatic":false}]}
        """;

    [Fact]
    public void the_native_list_is_parsed()
    {
        //Act
        IReadOnlyList<CyclesGpu> gpus = CyclesGpu.Parse(TwoCards);

        //Assert
        gpus.Select(gpu => gpu.Address).Should().Equal("0000:06:00.0", "0000:02:00.0", null);
        gpus.Select(gpu => gpu.DrivesDisplay).Should().Equal(true, false, null);
        gpus.Select(gpu => gpu.IsAutomaticChoice).Should().Equal(false, true, false);
        gpus.Select(gpu => gpu.IsDiscrete).Should().Equal(true, true, false);
        gpus[0].Displays.Should().Equal("DP-10");
        gpus[1].Displays.Should().BeEmpty();
        gpus[1].ToString().Should().Be("0000:02:00.0 (Card)");
        gpus[2].ToString().Should().Be("Phone GPU");
    }

    [Fact]
    public void at_most_one_gpu_of_this_machine_is_the_automatic_choice()
    {
        //Arrange
        TestScenes.RequireNativeHost();

        //Act
        IReadOnlyList<CyclesGpu> gpus = CyclesGpu.GetGpus();

        //Assert
        gpus.Count(gpu => gpu.IsAutomaticChoice).Should().Be(gpus.Count == 0 ? 0 : 1);
        gpus.Where(gpu => gpu.Address != null).Select(gpu => gpu.Address).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void every_gpu_can_be_chosen_by_its_address_and_the_device_report_names_it()
    {
        //Arrange
        IReadOnlyList<CyclesGpu> gpus = AddressedGpus();

        foreach (CyclesGpu gpu in gpus)
        {
            //Act
            using CyclesScene scene = new(CyclesBackend.Gpu, 1, HostFlags.None, [gpu.Address]);

            //Assert
            (string address, string choice) = ReportedGpu(scene);
            address.Should().Be(gpu.Address);
            choice.Should().Be("requested");
        }
    }

    [Fact]
    public void a_scene_without_a_named_gpu_uses_the_automatic_choice()
    {
        //Arrange
        IReadOnlyList<CyclesGpu> gpus = AddressedGpus();
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODEBRIX_CYCLES_GPU"))) Assert.Skip("CODEBRIX_CYCLES_GPU names a GPU.");

        //Act
        using CyclesScene scene = new(CyclesBackend.Gpu);

        //Assert
        ReportedGpu(scene).Address.Should().Be(gpus.Single(gpu => gpu.IsAutomaticChoice).Address);
    }

    [Fact]
    public void an_unknown_address_is_refused_and_the_message_lists_the_gpus()
    {
        //Arrange
        IReadOnlyList<CyclesGpu> gpus = AddressedGpus();

        //Act
        NativeFailure failure = Assert.Throws<NativeFailure>(() => new CyclesScene(CyclesBackend.Gpu, 1, HostFlags.None, ["ffff:ff:1f.7"]));

        //Assert
        failure.Status.Should().Be((int)NativeStatus.NotFound);
        foreach (CyclesGpu gpu in gpus) failure.Message.Should().Contain(gpu.Address);
    }

    [Fact]
    public void several_gpus_for_one_scene_are_not_supported_yet()
    {
        //Arrange
        TestScenes.RequireNativeHost();
        if (CyclesHost.ResolveBackend(Backend.Gpu) != Backend.WebGpu) Assert.Skip("The GPU backend is not WebGPU.");

        //Act
        NativeFailure failure = Assert.Throws<NativeFailure>(() => new CyclesScene(CyclesBackend.Gpu, 1, HostFlags.None, ["02:00.0", "06:00.0"]));

        //Assert
        failure.Status.Should().Be((int)NativeStatus.Unsupported);
        failure.Message.Should().Contain("one host for each GPU");
    }

    [Fact]
    public void a_gpu_cannot_be_named_for_the_cpu()
    {
        //Arrange
        TestScenes.RequireNativeHost();

        //Act
        NativeFailure failure = Assert.Throws<NativeFailure>(() => new CyclesScene(CyclesBackend.CpuReference, 1, HostFlags.None, ["02:00.0"]));

        //Assert
        failure.Status.Should().Be((int)NativeStatus.Invalid);
    }

    // The GPUs that have an address, or a skipped test: without a GPU, or on a machine whose GPU has no address.
    private static IReadOnlyList<CyclesGpu> AddressedGpus()
    {
        TestScenes.RequireNativeHost();
        CyclesGpu[] gpus = CyclesGpu.GetGpus().Where(gpu => gpu.Address != null).ToArray();
        if (gpus.Length == 0) Assert.Skip("This machine has no GPU that is chosen by an address.");
        return gpus;
    }

    private static (string Address, string Choice) ReportedGpu(CyclesScene scene)
    {
        using JsonDocument report = JsonDocument.Parse(scene.Host.DeviceReportJson());
        JsonElement gpu = report.RootElement.GetProperty("webgpu").GetProperty("gpu");
        return (gpu.GetProperty("address").GetString(), gpu.GetProperty("choice").GetString());
    }
}
