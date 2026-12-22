// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CodeBrix.Graphics3D.Cycles.Diagnostics;
using CodeBrix.Graphics3D.Cycles.Generated.Geometry;
using CodeBrix.Graphics3D.Cycles.Generated.Lights;
using CodeBrix.Graphics3D.Cycles.Generated.Scene;
using CodeBrix.Graphics3D.Cycles.Generated.Shaders;
using CodeBrix.Graphics3D.Cycles.Nodes;
using CodeBrix.Graphics3D.Cycles.Rendering;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Graphics3D.Cycles.Tests;

// Exercises the typed facade against the native host built in this working tree on the CPU
// reference backend. Skips (never fails) when that build is absent.
public class CyclesSceneTests
{
    private static readonly RenderSettings Small = new(32, 24, 8);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void ResolveBackend_maps_cpu_reference_explicitly()
        => CyclesScene.ResolveBackend(CyclesBackend.CpuReference).Should().Be(Backend.CpuReference);

    [Fact]
    public void ResolveBackend_maps_gpu_to_webgpu_or_metal_by_platform()
    {
        //Arrange
        TestScenes.RequireNativeHost();
        bool appleSilicon = OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;

        //Act
        Backend backend = CyclesScene.ResolveBackend(CyclesBackend.Gpu);

        //Assert
        backend.Should().Be(appleSilicon ? Backend.Metal : Backend.WebGpu);
    }

    [Fact]
    public void ResolveBackend_maps_cpu_to_the_embree_cpu_backend()
    {
        //Arrange
        TestScenes.RequireNativeHost();

        //Act
        Backend backend = CyclesScene.ResolveBackend(CyclesBackend.Cpu);

        //Assert
        backend.Should().Be(Backend.Cpu);
    }

    [Fact]
    public void Render_on_the_embree_cpu_backend_agrees_with_the_cpu_reference()
    {
        //Arrange
        using CyclesScene reference = TestScenes.CreateCpuScene();
        using CyclesScene embree = new(CyclesBackend.Cpu);
        TestScenes.BuildTyped(reference);
        TestScenes.BuildTyped(embree);

        //Act
        float[] expected = reference.Render(Small).Span.ToArray();
        float[] actual = embree.Render(Small).Span.ToArray();

        //Assert
        embree.Backend.Should().Be(Backend.Cpu);
        embree.GetCapabilities().IsGpu.Should().BeFalse();
        actual.Should().HaveCount(expected.Length);
        actual.All(float.IsFinite).Should().BeTrue();
        for (int i = 0; i < expected.Length; i++)
            Math.Abs(actual[i] - expected[i]).Should().BeLessThanOrEqualTo(5e-5f + 2e-4f * Math.Abs(expected[i]), $"component {i}");
    }

    [Fact]
    public void Render_of_a_typed_scene_is_finite_and_bit_identical_across_runs()
    {
        //Arrange
        using CyclesScene first = TestScenes.CreateCpuScene();
        using CyclesScene second = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(first);
        TestScenes.BuildTyped(second);

        //Act
        FilmBuffer a = first.Render(Small);
        FilmBuffer b = first.Render(Small);
        FilmBuffer c = second.Render(Small);

        //Assert
        a.Span.ToArray().All(float.IsFinite).Should().BeTrue();
        a.Span.ToArray().Any(value => value > 0).Should().BeTrue();
        a.Span.SequenceEqual(b.Span).Should().BeTrue();
        a.Span.SequenceEqual(c.Span).Should().BeTrue();
        a.Width.Should().Be(32);
        a.Height.Should().Be(24);
        a.Stride.Should().Be(32 * 4);
        a.Pass.Should().Be(RenderPass.Combined);
    }

    [Fact]
    public void Render_of_a_typed_scene_matches_the_by_name_host_bitwise()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        using CyclesHost host = new(Backend.CpuReference);
        TestScenes.BuildByName(host);
        float[] byName = new float[Small.FloatCount];

        //Act
        FilmBuffer typed = scene.Render(Small);
        host.Render(Small.Width, Small.Height, Small.Samples, byName);

        //Assert
        typed.Span.SequenceEqual(byName).Should().BeTrue();
    }

    [Fact]
    public async Task RenderAsync_matches_the_synchronous_render_and_reports_progress()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        FilmBuffer expected = scene.Render(Small);
        ConcurrentQueue<RenderProgress> reports = new();

        //Act
        FilmBuffer film = await scene.RenderAsync(Small, new SynchronousProgress(reports), Token);

        //Assert
        film.Span.SequenceEqual(expected.Span).Should().BeTrue();
        reports.First().Stage.Should().Be(RenderStage.Starting);
        reports.Last().Stage.Should().Be(RenderStage.Completed);
        reports.Last().Fraction.Should().Be(1);
    }

    [Fact]
    public async Task RenderAsync_cancels_promptly_and_leaves_the_destination_untouched()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        float[] pixels = Enumerable.Repeat(-99f, (int)Small.FloatCount).ToArray();
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        ConcurrentQueue<RenderProgress> reports = new();

        //Act
        Task render = scene.RenderAsync(Small with { Samples = 1_000_000 }, pixels, new SynchronousProgress(reports), cancellation.Token);
        Stopwatch wait = Stopwatch.StartNew();
        while (!scene.IsRendering && !render.IsCompleted && wait.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(1, Token);
        Stopwatch cancelled = Stopwatch.StartNew();
        cancellation.Cancel();
        Func<Task> awaiting = () => render;

        //Assert
        await awaiting.Should().ThrowAsync<OperationCanceledException>();
        cancelled.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        pixels.All(value => value == -99f).Should().BeTrue();
        reports.Last().Stage.Should().Be(RenderStage.Cancelled);
        scene.Render(Small).Span.ToArray().All(float.IsFinite).Should().BeTrue();
    }

    [Fact]
    public async Task RenderAsync_cancelled_during_a_batch_stops_it_and_reports_only_the_samples_completed_before()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        float[] pixels = Enumerable.Repeat(-99f, (int)Small.FloatCount).ToArray();
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        ConcurrentQueue<RenderProgress> reports = new();

        //Act
        // Cycles renders one sample first; the headless scheduler sizes the next batch to about 30 seconds of samples
        // and counts them when it schedules them, so 300 ms after the first count that batch is running, far from done.
        Task render = scene.RenderAsync(Small with { Samples = 1_000_000 }, pixels, new SynchronousProgress(reports), cancellation.Token);
        Stopwatch wait = Stopwatch.StartNew();
        while (!reports.Any(report => report.Stage == RenderStage.Rendering && report.CompletedSamples >= 1) && !render.IsCompleted &&
               wait.Elapsed < TimeSpan.FromSeconds(30))
            await Task.Delay(1, Token);
        await Task.Delay(300, Token);
        uint before = reports.Last(report => report.Stage == RenderStage.Rendering).CompletedSamples ?? 0;
        Stopwatch cancelled = Stopwatch.StartNew();
        cancellation.Cancel();
        Func<Task> awaiting = () => render;

        //Assert
        await awaiting.Should().ThrowAsync<OperationCanceledException>();
        cancelled.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        before.Should().BeGreaterThan(0u);
        pixels.All(value => value == -99f).Should().BeTrue();
        reports.Last().Stage.Should().Be(RenderStage.Cancelled);
        reports.Last().CompletedSamples.Should().Be(before);
        reports.Where(report => report.Stage == RenderStage.Rendering).Select(report => report.CompletedSamples ?? 0).Max().Should().Be(before);
        scene.Render(Small).Span.ToArray().All(float.IsFinite).Should().BeTrue();
    }

    [Fact]
    public async Task RenderAsync_with_a_cancelled_token_does_not_start()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        //Act
        Func<Task> render = () => scene.RenderAsync(Small, null, cancellation.Token);

        //Assert
        await render.Should().ThrowAsync<OperationCanceledException>();
        scene.IsRendering.Should().BeFalse();
    }

    public static TheoryData<ImageFormat> AllImageFormats => new(Enum.GetValues<ImageFormat>());

    [Theory]
    [MemberData(nameof(AllImageFormats))]
    public void CreateImage_uploads_and_renders_every_image_format(ImageFormat format)
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        (ShaderNode material, DiffuseBsdfNode diffuse, MeshNode mesh) = TestScenes.BuildTyped(scene);
        mesh.SetAttribute("uv", AttributeValue.Point2, AttributeDomain.Corner, AttributeFlags.Standard, [-.3f, -.2f, 1.7f, .1f, .1f, 1.4f]);
        ImageTextureNode texture = material.Add<ImageTextureNode>();
        UvmapNode uv = material.Add<UvmapNode>();
        material.Connect(uv.UvOutput, texture.VectorInput);
        material.Connect(texture.ColorOutput, diffuse.ColorInput);
        texture.Interpolation = ImageTextureInterpolation.Closest;
        int components = 7 * 5 * CyclesScene.Channels(format);

        //Act
        using CyclesImage image = format switch
        {
            ImageFormat.Float or ImageFormat.Float4 => scene.CreateImage(7, 5, format, Ramp(components, i => i / (float)components)),
            ImageFormat.Half or ImageFormat.Half4 => scene.CreateImage(7, 5, format, Ramp(components, i => (Half)(i / (float)components))),
            ImageFormat.Byte or ImageFormat.Byte4 => scene.CreateImage(7, 5, format, Ramp(components, i => (byte)(i * 255 / components))),
            _ => scene.CreateImage(7, 5, format, Ramp(components, i => (ushort)(i * 65535 / components)))
        };
        texture.Bind(image);
        FilmBuffer textured = scene.Render(Small);
        texture.Unbind();
        FilmBuffer unbound = scene.Render(Small);

        //Assert
        image.Format.Should().Be(format);
        textured.Span.ToArray().All(float.IsFinite).Should().BeTrue();
        textured.Span.SequenceEqual(unbound.Span).Should().BeFalse();
    }

    [Fact]
    public void CreateImage_rejects_a_component_type_that_does_not_match_the_format()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();

        //Act
        Action upload = () => scene.CreateImage<float>(2, 2, ImageFormat.Half4, new float[8]);

        //Assert
        upload.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void CreateImage_reports_a_wrong_byte_count_as_a_native_failure()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();

        //Act
        Action upload = () => scene.CreateImage<byte>(2, 2, ImageFormat.Byte4, new byte[15]);

        //Assert
        upload.Should().Throw<CyclesException>().Which.NativeStatus.Should().Be(NativeStatus.Invalid);
    }

    [Fact]
    public void Wrap_returns_the_same_typed_node_for_a_handle()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        Node meshHandle = scene.Host.CreateNode("mesh");

        //Act
        CyclesNode wrapped = scene.Wrap(meshHandle);
        CyclesNode again = scene.Wrap(meshHandle);

        //Assert
        wrapped.Should().BeOfType<MeshNode>();
        again.Should().BeSameAs(wrapped);
        scene.Camera.Should().BeSameAs(scene.Wrap<CameraNode>(scene.Host.SceneNode("camera")));
        wrapped.TypeInfo.Name.Should().Be("mesh");
    }

    [Fact]
    public void node_reference_properties_return_the_typed_nodes_that_were_assigned()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        PointLightNode light = scene.CreateLight<PointLightNode>();
        ShaderNode emission = scene.CreateShader();

        //Act
        ObjectNode instance = scene.CreateObject(light, Transform3x4.CreateTranslation(1, 2, 3));
        light.UsedShaders = [emission];

        //Assert
        instance.Geometry.Should().BeSameAs(light);
        instance.Tfm.Should().Be(Transform3x4.CreateTranslation(1, 2, 3));
        light.UsedShaders.Should().Equal(emission);
    }

    [Fact]
    public void Create_rejects_types_the_host_does_not_create_in_the_scene()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();

        //Act
        Action singleton = () => scene.Create<CameraNode>();
        Action shaderNode = () => scene.Create<DiffuseBsdfNode>();

        //Assert
        singleton.Should().Throw<ArgumentException>();
        shaderNode.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_link_into_a_boolean_input_is_refused_and_the_node_classes_offer_none()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        ShaderNode shader = scene.CreateShader();
        MathNode math = shader.Add<MathNode>();
        MapRangeNode range = shader.Add<MapRangeNode>();
        UvmapNode map = shader.Add<UvmapNode>();

        //Act
        Action clamp = () => scene.Host.Connect(math.Handle, "Value", range.Handle, "Clamp");
        Action fromDupli = () => scene.Host.Connect(math.Handle, "Value", map.Handle, "from dupli");

        //Assert
        foreach (Action link in new[] { clamp, fromDupli })
        {
            NativeFailure error = link.Should().Throw<NativeFailure>().Which;
            error.NativeStatus.Should().Be(NativeStatus.Unsupported);
            error.Message.Should().Contain("A Boolean input cannot be linked");
        }
        typeof(MapRangeNode).GetProperty("ClampInput").Should().BeNull();
        typeof(UvmapNode).GetProperty("FromDupliInput").Should().BeNull();
    }

    [Fact]
    public void Connect_rejects_sockets_from_another_graph()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        ShaderNode first = scene.CreateShader(), second = scene.CreateShader();
        DiffuseBsdfNode diffuse = second.Add<DiffuseBsdfNode>();

        //Act
        Action connect = () => first.Connect(diffuse.BsdfOutput, first.Output.SurfaceInput);

        //Assert
        connect.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void GetCapabilities_reports_the_cpu_reference_backend()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();

        //Act
        ICapabilityReport report = scene.GetCapabilities();

        //Assert
        report.Backend.Should().Be(Backend.CpuReference);
        report.BackendName.Should().Be("cpu");
        report.IsGpu.Should().BeFalse();
        report.PipelineTier.Should().BeNull();
        report.AbiVersion.Should().Be(CyclesVersion.ExpectedAbi);
    }

    [Fact]
    public void CyclesVersion_reports_the_loaded_abi()
    {
        //Arrange
        TestScenes.RequireNativeHost();

        //Act
        uint abi = CyclesVersion.Abi;

        //Assert
        abi.Should().Be(CyclesVersion.ExpectedAbi);
        CyclesVersion.IsAbiCompatible.Should().BeTrue();
        CyclesVersion.ManagedVersion.Should().NotBeNull();
    }

    [Fact]
    public void instance_disposed_correctly()
    {
        //Arrange
        CyclesScene scene = TestScenes.CreateCpuScene();
        CameraNode camera = scene.Camera;
        CyclesImage image = scene.CreateImage<byte>(1, 1, ImageFormat.Byte4, [1, 2, 3, 4]);

        //Act
        scene.Dispose();
        Action secondDispose = scene.Dispose;
        Action useScene = () => _ = scene.Integrator;
        Action useNode = () => camera.Fov = 1;
        Action releaseImage = image.Dispose;

        //Assert
        secondDispose.Should().NotThrow();
        useScene.Should().Throw<ObjectDisposedException>();
        useNode.Should().Throw<ObjectDisposedException>();
        releaseImage.Should().NotThrow();
    }

    [Fact]
    public async Task DisposeAsync_cancels_an_active_render()
    {
        //Arrange
        CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        float[] pixels = Enumerable.Repeat(-99f, (int)Small.FloatCount).ToArray();
        Task render = scene.RenderAsync(Small with { Samples = 1_000_000 }, pixels, null, Token);
        Stopwatch wait = Stopwatch.StartNew();
        while (!scene.IsRendering && !render.IsCompleted && wait.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(1, Token);

        //Act
        await scene.DisposeAsync();
        Func<Task> awaiting = () => render;

        //Assert
        (await awaiting.Should().ThrowAsync<CyclesException>()).Which.NativeStatus.Should().Be(NativeStatus.Cancelled);
        pixels.All(value => value == -99f).Should().BeTrue();
        Action use = () => _ = scene.Camera;
        use.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void image_dispose_keeps_the_bound_pixels()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        (ShaderNode material, DiffuseBsdfNode diffuse, MeshNode _) = TestScenes.BuildTyped(scene);
        ImageTextureNode texture = material.Add<ImageTextureNode>();
        material.Connect(texture.ColorOutput, diffuse.ColorInput);
        CyclesImage image = scene.CreateImage<float>(1, 1, ImageFormat.Float4, [.9f, .1f, .1f, 1]);
        texture.Bind(image);
        FilmBuffer before = scene.Render(Small);

        //Act
        image.Dispose();
        FilmBuffer after = scene.Render(Small);
        Action rebind = () => texture.Bind(image);

        //Assert
        image.IsReleased.Should().BeTrue();
        after.Span.SequenceEqual(before.Span).Should().BeTrue();
        rebind.Should().Throw<ObjectDisposedException>();
    }

    private static T[] Ramp<T>(int count, Func<int, T> value) => Enumerable.Range(0, count).Select(value).ToArray();

    [Fact]
    public void Backend_is_the_concrete_backend_the_native_host_reports()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();

        //Act
        Backend backend = scene.Backend;

        //Assert
        backend.Should().Be(Backend.CpuReference);
        scene.Host.GetBackend().Should().Be(Backend.CpuReference);
        scene.IsFaulted.Should().BeFalse();
    }

    [Fact]
    public async Task RenderAsync_reports_native_sample_progress()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        ConcurrentQueue<RenderProgress> reports = new();

        //Act
        await scene.RenderAsync(Small, new SynchronousProgress(reports), Token);

        //Assert
        RenderProgress[] rendering = reports.Where(report => report.Stage == RenderStage.Rendering).ToArray();
        rendering.Should().NotBeEmpty();
        rendering.All(report => report.CompletedSamples.HasValue && report.Fraction.HasValue).Should().BeTrue();
        rendering.Last().CompletedSamples.Should().Be(Small.Samples);
        rendering.Last().Fraction.Should().Be(1);
        rendering.Select(report => report.Fraction.Value).Should().BeInAscendingOrder();
        reports.Last().Stage.Should().Be(RenderStage.Completed);
    }

    [Fact]
    public void RenderEventReceived_raises_native_status_and_progress_events()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        ConcurrentQueue<RenderEvent> events = new();
        scene.RenderEventReceived += (sender, e) => events.Enqueue(e);

        //Act
        scene.Render(Small);

        //Assert
        events.Should().Contain(e => e.Kind == RenderEventKind.Status && e.Message.Length > 0);
        events.Should().Contain(e => e.Kind == RenderEventKind.Progress && e.SamplesTotal == Small.Samples);
        events.Should().NotContain(e => e.Kind == RenderEventKind.Error);
    }

    [Fact]
    public async Task RenderAsync_cancels_through_the_event_callback_return_value()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        float[] pixels = Enumerable.Repeat(-99f, (int)Small.FloatCount).ToArray();
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        // Cancel from inside the first progress event: the native host refuses re-entrant calls, so only
        // the callback's return value can stop the render here.
        scene.RenderEventReceived += (sender, e) =>
        {
            if (e.Kind == RenderEventKind.Progress) cancellation.Cancel();
        };

        //Act
        Func<Task> render = () => scene.RenderAsync(Small with { Samples = 1_000_000 }, pixels, null, cancellation.Token);

        //Assert
        await render.Should().ThrowAsync<OperationCanceledException>();
        pixels.All(value => value == -99f).Should().BeTrue();
    }

    [Fact]
    public void RenderEventReceived_handler_exception_cancels_the_render_and_is_rethrown()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        float[] pixels = Enumerable.Repeat(-99f, (int)Small.FloatCount).ToArray();
        scene.RenderEventReceived += (sender, e) => throw new FormatException("handler failure");

        //Act
        Action render = () => scene.Render(Small with { Samples = 1_000_000 }, pixels);

        //Assert
        render.Should().Throw<FormatException>().WithMessage("handler failure");
        pixels.All(value => value == -99f).Should().BeTrue();
        scene.IsFaulted.Should().BeFalse();
    }

    [Fact]
    public void Remove_refuses_a_referenced_node_and_restores_the_render_after_removal()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        (ShaderNode material, DiffuseBsdfNode _, MeshNode _) = TestScenes.BuildTyped(scene);
        FilmBuffer baseline = scene.Render(Small);
        MeshNode extra = scene.CreateMesh([-1, 0, -1, 1, 0, -1, 0, 1, -1], [0, 1, 2], material);
        ObjectNode holder = scene.CreateObject(extra, Transform3x4.CreateTranslation(.5f, .5f, 0));
        FilmBuffer changed = scene.Render(Small);

        //Act
        Action removeReferenced = () => scene.Remove(extra);
        removeReferenced.Should().Throw<InvalidOperationException>();
        extra.IsRemoved.Should().BeFalse();
        scene.Remove(holder);
        scene.Remove(extra);
        FilmBuffer restored = scene.Render(Small);

        //Assert
        changed.Span.SequenceEqual(baseline.Span).Should().BeFalse();
        restored.Span.SequenceEqual(baseline.Span).Should().BeTrue();
        extra.IsRemoved.Should().BeTrue();
        holder.IsRemoved.Should().BeTrue();
        Action readRemoved = () => _ = extra.Triangles;
        readRemoved.Should().Throw<ObjectDisposedException>();
        Action removeTwice = () => scene.Remove(extra);
        removeTwice.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void Remove_of_a_shader_graph_removes_its_nodes_and_singletons_cannot_be_removed()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        ShaderNode graph = scene.CreateShader();
        DiffuseBsdfNode diffuse = graph.Add<DiffuseBsdfNode>();
        graph.Connect(diffuse.BsdfOutput, graph.Output.SurfaceInput);

        //Act
        scene.Remove(graph);
        Action removeCamera = () => scene.Remove(scene.Camera);

        //Assert
        graph.IsRemoved.Should().BeTrue();
        diffuse.IsRemoved.Should().BeTrue();
        removeCamera.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Node_names_light_group_passes_and_cryptomatte_flag_sets_reach_the_cpu_film()
    {
        //Arrange: a named object and material, a light group pass, and object plus material
        //cryptomatte (a flag set of the film's cryptomatte_passes).
        using CyclesScene scene = TestScenes.CreateCpuScene();
        (ShaderNode material, _, MeshNode mesh) = TestScenes.BuildTyped(scene);
        ObjectNode holder = scene.CreateObject(mesh);
        holder.Name = "triangle";
        holder.Lightgroup = "group";
        material.Name = "material";
        scene.AddPass(PassType.Combined, "Group").Lightgroup = "group";
        scene.Film.CryptomattePasses = FilmCryptomattePasses.Object | FilmCryptomattePasses.Material;
        scene.Film.CryptomatteDepth = 1;
        scene.AddPass(PassType.Cryptomatte, "CryptoObject00");
        scene.AddPass(PassType.Cryptomatte, "CryptoMaterial00");

        //Act
        scene.Render(Small);
        RenderPassInfo[] passes = scene.GetRenderedPasses().ToArray();
        float[] objects = scene.ReadPass("CryptoObject00").Span.ToArray(), materials = scene.ReadPass("CryptoMaterial00").Span.ToArray();

        //Assert
        holder.Name.Should().Be("triangle");
        material.Name.Should().Be("material");
        scene.Film.CryptomattePasses.Should().Be(FilmCryptomattePasses.Object | FilmCryptomattePasses.Material);
        passes.Select(pass => pass.Name).Should().Contain(["Group", "CryptoObject00", "CryptoMaterial00"]);
        scene.ReadPass("Group").Components.Should().Be(3);
        // The ids are the hashes of the names: the object and material ids differ and are not zero.
        int objectId = objects.Where((_, i) => i % 2 == 0).Select(BitConverter.SingleToInt32Bits).First(id => id != 0);
        int materialId = materials.Where((_, i) => i % 2 == 0).Select(BitConverter.SingleToInt32Bits).First(id => id != 0);
        objectId.Should().NotBe(materialId);
    }

    [Fact]
    public void ReadPass_returns_combined_bitwise_and_the_enabled_cpu_passes()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        scene.AddPass(PassType.Depth, "Depth");
        scene.AddPass(PassType.Normal, "Normal");
        Action early = () => scene.ReadPass("Combined");
        early.Should().Throw<InvalidOperationException>();

        //Act
        FilmBuffer film = scene.Render(Small);
        RenderPassInfo[] passes = scene.GetRenderedPasses().ToArray();
        FilmBuffer combined = scene.ReadPass("Combined");
        FilmBuffer depth = scene.ReadPass("Depth");
        FilmBuffer normal = scene.ReadPass("Normal");

        //Assert
        passes.Select(pass => (pass.Name, pass.Type, pass.Components, pass.Written)).Should().Equal(
            ("Combined", "combined", 4, true), ("Depth", "depth", 1, true), ("Normal", "normal", 3, true));
        combined.Span.SequenceEqual(film.Span).Should().BeTrue();
        combined.Pass.Should().Be(RenderPass.Combined);
        depth.Pass.Should().Be(RenderPass.Named);
        depth.PassName.Should().Be("Depth");
        depth.Components.Should().Be(1);
        depth.Stride.Should().Be(32);
        depth.Span.Length.Should().Be(32 * 24);
        depth.Span.ToArray().All(float.IsFinite).Should().BeTrue();
        normal.Components.Should().Be(3);
        normal.Span.Length.Should().Be(32 * 24 * 3);
        Action unknown = () => scene.ReadPass("NoSuchPass");
        unknown.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(CurveShape.Ribbon)]
    [InlineData(CurveShape.Thick)]
    [InlineData(CurveShape.ThickLinear)]
    public void CreateHair_renders_each_shape_and_an_edited_shape_matches_a_scene_built_with_it(CurveShape shape)
    {
        //Arrange
        using CyclesScene edited = TestScenes.CreateCpuScene();
        using CyclesScene fresh = TestScenes.CreateCpuScene();
        using CyclesScene empty = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(empty);
        TestScenes.BuildTyped(edited);
        TestScenes.BuildTyped(fresh);
        HairNode late = edited.CreateHair(Strand, StrandRadii, StrandFirstKeys);
        edited.CreateObject(late);
        fresh.CreateObject(fresh.CreateHair(Strand, StrandRadii, StrandFirstKeys, shape));
        edited.Render(Small);

        //Act
        late.SetShape(shape);
        FilmBuffer a = edited.Render(Small);
        FilmBuffer b = fresh.Render(Small);
        FilmBuffer none = empty.Render(Small);

        //Assert
        a.Span.SequenceEqual(b.Span).Should().BeTrue();
        a.Span.SequenceEqual(none.Span).Should().BeFalse();
    }

    [Fact]
    public void SetCurveSubdivisions_edited_after_a_render_matches_a_scene_built_with_them()
    {
        //Arrange
        using CyclesScene edited = TestScenes.CreateCpuScene();
        using CyclesScene fresh = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(edited);
        TestScenes.BuildTyped(fresh);
        edited.CreateObject(edited.CreateHair(Strand, StrandRadii, StrandFirstKeys));
        fresh.CreateObject(fresh.CreateHair(Strand, StrandRadii, StrandFirstKeys));
        fresh.SetCurveSubdivisions(0);
        FilmBuffer before = edited.Render(Small);

        //Act
        edited.SetCurveSubdivisions(0);
        FilmBuffer a = edited.Render(Small);
        FilmBuffer b = fresh.Render(Small);

        //Assert
        a.Span.SequenceEqual(b.Span).Should().BeTrue();
        a.Span.SequenceEqual(before.Span).Should().BeFalse();
    }

    [Fact]
    public void CreateHair_validates_its_arrays_and_carries_curve_attributes()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        HairNode hair = scene.CreateHair(Strand, StrandRadii, StrandFirstKeys, CurveShape.Thick);

        //Act
        Action partialKey = () => hair.SetCurves(Strand.AsSpan(0, 5), StrandRadii, StrandFirstKeys);
        Action badStart = () => hair.SetCurves(Strand, StrandRadii, [1u]);
        Action negative = () => hair.SetCurves(Strand, [.1f, -.1f, .1f, .1f], StrandFirstKeys);
        Action badSubdivisions = () => scene.SetCurveSubdivisions(5);

        //Assert
        partialKey.Should().Throw<ArgumentException>();
        badStart.Should().Throw<NativeFailure>();
        negative.Should().Throw<NativeFailure>();
        badSubdivisions.Should().Throw<NativeFailure>();
        scene.SetCurveSubdivisions(2);
        hair.CurveFirstKey.Should().Equal(0);
        hair.SetAttribute("curve_intercept", AttributeValue.Float, AttributeDomain.CurveKey, AttributeFlags.Standard, [0f, .3f, .6f, 1f]);
        hair.SetAttribute("curve_length", AttributeValue.Float, AttributeDomain.Curve, AttributeFlags.Standard, [1.5f]);
        hair.SetAttribute("curve_random", AttributeValue.Float, AttributeDomain.Curve, AttributeFlags.Standard, [.25f]);
        Action wrongDomain = () => hair.SetAttribute("curve_random", AttributeValue.Float, AttributeDomain.CurveKey, AttributeFlags.Standard, [0f, 0f, 0f, 0f]);
        wrongDomain.Should().Throw<NativeFailure>();
    }

    [Fact]
    public void CreatePointCloud_validates_its_arrays_and_carries_point_attributes()
    {
        //Arrange
        using CyclesScene scene = TestScenes.CreateCpuScene();
        TestScenes.BuildTyped(scene);
        float[] positions = [0f, 0f, 0f, 1f, 0f, 0f];
        float[] radii = [.1f, .2f];
        PointCloudNode points = scene.CreatePointCloud(positions, radii);

        //Act
        Action partial = () => points.SetPoints(positions.AsSpan(0, 5), radii);
        Action negative = () => points.SetPoints(positions, [.1f, -.2f]);
        Action wrongMotion = () => points.SetMotion(3, [0f, 0f, 1f, 1f, 0f, 1f, 0f, 0f, 2f, 1f, 0f, 2f, 0f, 0f, 3f, 1f, 0f, 3f], [.1f, .2f, .1f, .2f, .1f, .2f]);
        Action evenSteps = () => points.SetMotion(2, positions, radii);

        //Assert
        partial.Should().Throw<ArgumentException>();
        negative.Should().Throw<NativeFailure>();
        wrongMotion.Should().Throw<NativeFailure>();
        evenSteps.Should().Throw<NativeFailure>();
        points.Shader.Should().Equal(0, 0);
        points.SetMotion(3, [0f, 0f, 1f, 1f, 0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, -1f, 1f, 0f, -1f], [.1f, .2f, .1f, .2f, .2f, .2f]);
        points.RemoveMotion();
        points.SetAttribute("point_random", AttributeValue.Float, AttributeDomain.Vertex, AttributeFlags.Standard, [.25f, .75f]);
        Action wrongCount = () => points.SetAttribute("point_random", AttributeValue.Float, AttributeDomain.Vertex, AttributeFlags.Standard, [.25f]);
        wrongCount.Should().Throw<NativeFailure>();
    }

    [Fact]
    public void particle_info_reads_the_particle_an_object_names()
    {
        //Arrange
        static FilmBuffer Render(float age, bool linked)
        {
            using CyclesScene scene = TestScenes.CreateCpuScene();
            TestScenes.BuildTyped(scene);
            ParticleSystemNode system = scene.CreateParticleSystem([new Particle(3, age, 1f, Vector3.One, Vector4.UnitW, .25f, Vector3.UnitX, Vector3.UnitY)]);
            ShaderNode material = scene.CreateShader();
            ParticleInfoNode info = material.Add<ParticleInfoNode>();
            EmissionNode emission = material.Add<EmissionNode>();
            material.Connect(info.AgeOutput, emission.StrengthInput);
            material.Connect(emission.EmissionOutput, material.Output.SurfaceInput);
            ObjectNode placed = scene.CreateObject(scene.CreatePointCloud([0f, 0f, 0f], [.5f], material));
            if (linked) placed.ParticleSystem = system;
            return scene.Render(new RenderSettings(16, 16, 1));
        }

        //Act
        FilmBuffer young = Render(.5f, true);
        FilmBuffer old = Render(2f, true);
        FilmBuffer repeated = Render(.5f, true);
        FilmBuffer unlinkedYoung = Render(.5f, false);
        FilmBuffer unlinkedOld = Render(2f, false);

        //Assert
        young.Span.SequenceEqual(repeated.Span).Should().BeTrue();
        young.Span.SequenceEqual(old.Span).Should().BeFalse();
        unlinkedYoung.Span.SequenceEqual(unlinkedOld.Span).Should().BeTrue();
    }

    [Fact]
    public void SetMotionPositions_after_the_first_render_matches_a_scene_built_with_motion()
    {
        //Arrange
        float[] steps = [.. SmallTriangle.Select(v => v - .1f), .. SmallTriangle, .. SmallTriangle.Select(v => v + .1f)];
        using CyclesScene edited = TestScenes.CreateCpuScene();
        using CyclesScene fresh = TestScenes.CreateCpuScene();
        MeshNode late = MotionBlurScene(edited).Mesh;
        MotionBlurScene(fresh).Mesh.SetMotionPositions(3, steps);
        edited.Render(Small);

        //Act
        late.SetMotionPositions(3, steps);
        FilmBuffer a = edited.Render(Small);
        FilmBuffer b = fresh.Render(Small);

        //Assert
        late.MotionSteps.Should().Be(3u);
        a.Span.SequenceEqual(b.Span).Should().BeTrue();
        late.ClearMotionPositions();
        Action malformed = () => edited.CreateMesh(SmallTriangle, TestScenes.TriangleIndices).SetMotionPositions(2, steps);
        malformed.Should().Throw<NativeFailure>();
    }

    [Fact]
    public void SetMotionKeys_after_the_first_render_matches_a_scene_built_with_motion()
    {
        //Arrange
        float[] keys = [.. Strand.Select(v => v - .1f), .. Strand, .. Strand.Select(v => v + .1f)];
        float[] radii = [.. StrandRadii.Select(r => r * .5f), .. StrandRadii, .. StrandRadii.Select(r => r * 1.5f)];
        using CyclesScene edited = TestScenes.CreateCpuScene();
        using CyclesScene fresh = TestScenes.CreateCpuScene();
        (CyclesScene scene, MeshNode _, ObjectNode _) = MotionBlurScene(edited);
        HairNode late = scene.CreateHair(Strand, StrandRadii, StrandFirstKeys);
        edited.CreateObject(late);
        (CyclesScene other, MeshNode _, ObjectNode _) = MotionBlurScene(fresh);
        HairNode built = other.CreateHair(Strand, StrandRadii, StrandFirstKeys);
        fresh.CreateObject(built);
        built.SetMotionKeys(3, keys, radii);
        edited.Render(Small);

        //Act
        late.SetMotionKeys(3, keys, radii);
        FilmBuffer a = edited.Render(Small);
        FilmBuffer b = fresh.Render(Small);
        late.ClearMotionKeys();
        FilmBuffer cleared = edited.Render(Small);

        //Assert
        late.MotionSteps.Should().Be(3u);
        a.Span.SequenceEqual(b.Span).Should().BeTrue();
        a.Span.SequenceEqual(cleared.Span).Should().BeFalse();
        Action wrongSteps = () => late.SetMotionKeys(2, keys);
        wrongSteps.Should().Throw<NativeFailure>();
        Action wrongCenter = () => late.SetMotionKeys(3, [.. keys.Reverse()]);
        wrongCenter.Should().Throw<NativeFailure>();
        Action partial = () => late.SetMotionKeys(3, keys[..^1]);
        partial.Should().Throw<ArgumentException>();
        Action wrongRadii = () => late.SetMotionKeys(3, keys, radii[..^1]);
        wrongRadii.Should().Throw<ArgumentException>();
    }

    // Cycles skips the shaders no node references when it compiles the shaders of a render; a shader that becomes referenced
    // after a render (a mesh's used_shaders, a light's emission shader, the world) is compiled for the next one.
    [Fact]
    public void Shaders_first_referenced_after_a_render_match_a_scene_built_with_them()
    {
        //Arrange
        static (MeshNode Mesh, ShaderNode Material, ShaderNode Green, ShaderNode Glow, ShaderNode Sky, PointLightNode Lamp) Build(CyclesScene scene)
        {
            (ShaderNode material, _, MeshNode mesh) = TestScenes.BuildTyped(scene);
            mesh.SetTriangles([-1.5f, -1, 0, 1.5f, -1, 0, 0, 1.5f, 0, 1.5f, 1.5f, 0], [0, 1, 2, 1, 3, 2]);
            ShaderNode green = scene.CreateShader();
            DiffuseBsdfNode diffuse = green.Add<DiffuseBsdfNode>();
            diffuse.Color = new Vector3(.1f, .6f, .2f);
            green.Connect(diffuse.BsdfOutput, green.Output.SurfaceInput);
            green.EmissionSamplingMethod = ShaderEmissionSamplingMethod.None;
            ShaderNode glow = scene.CreateShader();
            EmissionNode emission = glow.Add<EmissionNode>();
            emission.Color = new Vector3(1f, .7f, .4f);
            emission.Strength = 1f;
            glow.Connect(emission.EmissionOutput, glow.Output.SurfaceInput);
            ShaderNode sky = scene.CreateShader();
            BackgroundShaderNode background = sky.Add<BackgroundShaderNode>();
            background.Color = new Vector3(.5f, .3f, .2f);
            background.Strength = .6f;
            sky.Connect(background.BackgroundOutput, sky.Output.SurfaceInput);
            sky.EmissionSamplingMethod = ShaderEmissionSamplingMethod.None;
            PointLightNode lamp = scene.CreateLight<PointLightNode>();
            lamp.Strength = new Vector3(40f, 40f, 40f);
            lamp.Radius = .2f;
            scene.CreateObject(lamp, Transform3x4.CreateTranslation(1f, 1.5f, -2f));
            return (mesh, material, green, glow, sky, lamp);
        }
        static void Edit((MeshNode Mesh, ShaderNode Material, ShaderNode Green, ShaderNode Glow, ShaderNode Sky, PointLightNode Lamp) parts, CyclesScene scene)
        {
            parts.Mesh.UsedShaders = [parts.Material, parts.Green];
            parts.Mesh.Shader = [0, 1];
            parts.Lamp.UsedShaders = [parts.Glow];
            scene.Background.Shader = parts.Sky;
        }
        using CyclesScene edited = TestScenes.CreateCpuScene();
        var editedParts = Build(edited);
        FilmBuffer first = edited.Render(Small);
        using CyclesScene fresh = TestScenes.CreateCpuScene();
        Edit(Build(fresh), fresh);

        //Act
        Edit(editedParts, edited);
        FilmBuffer after = edited.Render(Small);

        //Assert
        after.Span.SequenceEqual(fresh.Render(Small).Span).Should().BeTrue();
        after.Span.SequenceEqual(first.Span).Should().BeFalse();
    }

    [Fact]
    public void ObjectNode_Tfm_edited_after_a_render_matches_a_scene_built_with_it()
        => RenderAfterEdit(scene => scene.Object.Tfm = Moved).Should().BeTrue();

    [Fact]
    public void ObjectNode_Motion_added_after_a_render_matches_a_scene_built_with_it()
        => RenderAfterEdit(scene => scene.Object.Motion = [Transform3x4.CreateTranslation(-.3f, 0, 0), Transform3x4.Identity, Transform3x4.CreateTranslation(.3f, .1f, 0)]).Should().BeTrue();

    [Fact]
    public void CameraNode_Motion_added_after_a_render_matches_a_scene_built_with_it()
        => RenderAfterEdit(scene => scene.Scene.Camera.Motion = [Transform3x4.CreateTranslation(-.2f, 0, -4), Transform3x4.CreateTranslation(0, 0, -4), Transform3x4.CreateTranslation(.2f, 0, -4)]).Should().BeTrue();

    private static readonly float[] SmallTriangle = [-.5f, -.5f, -.5f, .5f, -.5f, -.5f, 0, .6f, -.5f];

    private static readonly Transform3x4 Moved = new(.8f, 0, .3f, .4f, 0, 1.2f, 0, -.2f, -.3f, 0, .8f, .1f);

    // A scene with motion blur and a second, single-user mesh object that the static BVH bakes.
    private static readonly float[] Strand = [-.5f, -.5f, 0f, -.1f, -.1f, 0f, .1f, .1f, 0f, .5f, .5f, 0f];
    private static readonly float[] StrandRadii = [.2f, .15f, .15f, .1f];
    private static readonly uint[] StrandFirstKeys = [0u];

    private static (CyclesScene Scene, MeshNode Mesh, ObjectNode Object) MotionBlurScene(CyclesScene scene)
    {
        TestScenes.BuildTyped(scene);
        scene.Integrator.MotionBlur = true;
        scene.Camera.Shuttertime = .6f;
        MeshNode mesh = scene.CreateMesh(SmallTriangle, TestScenes.TriangleIndices);
        return (scene, mesh, scene.CreateObject(mesh));
    }

    // Renders, applies the edit, renders again and compares with a fresh scene that applies the
    // same edit before its first render. True when the films are bit-identical (CPU reference).
    private static bool RenderAfterEdit(Action<(CyclesScene Scene, MeshNode Mesh, ObjectNode Object)> edit)
    {
        using CyclesScene edited = TestScenes.CreateCpuScene();
        using CyclesScene fresh = TestScenes.CreateCpuScene();
        var target = MotionBlurScene(edited);
        var reference = MotionBlurScene(fresh);
        FilmBuffer before = edited.Render(Small);
        edit(target);
        edit(reference);
        FilmBuffer after = edited.Render(Small);
        FilmBuffer expected = fresh.Render(Small);
        return !after.Span.SequenceEqual(before.Span) && after.Span.SequenceEqual(expected.Span);
    }

    // Records reports on the reporting thread, so the last report is known when the task completes.
    private sealed class SynchronousProgress(ConcurrentQueue<RenderProgress> reports) : IProgress<RenderProgress>
    {
        public void Report(RenderProgress value) => reports.Enqueue(value);
    }
}
