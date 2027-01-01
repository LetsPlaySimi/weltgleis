using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Models;

/// <summary>
/// Blurs the landscape a little when the train is fast, see <see cref="Shutter"/>. The way of every pixel follows from the speed of the train
/// and the place that the pixel shows, and from nothing else: not from the last picture and not from the motion vectors of the engine. So
/// turning the view blurs nothing, and no single picture can get out of step. Pixels of the train are left out by where they are. Glass,
/// writing and smoke are drawn after this and are not touched either. Runs on the thread that draws.
/// </summary>
internal partial class MotionBlur : CompositorEffect
{
    private const int MostVehicles = 64;
    private const int VehicleSize = 5 * 4 * sizeof(float); // as in motion_blur_ways.glsl

    /// <param name="Place">Where the vehicle is in the world.</param>
    /// <param name="Box">What it fills, in its own coordinates.</param>
    public readonly record struct Hull(Transform3D Place, Aabb Box);

    /// <param name="Direction">Where the train goes, in the world. It has the length 1.</param>
    /// <param name="Speed">m/s</param>
    public sealed record Ride(Vector3 Direction, double Speed, IReadOnlyList<Hull> Train);

    /// <summary>The ride that the camera takes part in. Null if it does not move with a train, then nothing is blurred.</summary>
    public static Ride? Current { get; set; }

    private readonly int _percent;
    private readonly RenderingDevice? _device;
    private readonly Rid _ways, _waysOfMany, _mix, _put; // shaders
    private readonly Rid _waysPipeline, _waysOfManyPipeline, _mixPipeline;
    private readonly Rid _sampler, _vehicles;
    private readonly Dictionary<long, Rid> _putPipelines = []; // for each kind of picture
    private bool _ready;

    /// <summary>The effect that the player wants, or null.</summary>
    public static MotionBlur? Of(GraphicsSettings settings) => settings.MotionBlur > 0 && Graphics.HasForwardPlus ? new(settings.MotionBlur) : null;

    // The engine makes an empty one of each class.
    public MotionBlur() : this(0) { }

    private MotionBlur(int percent)
    {
        _percent = percent;
        // Before glass and everything else that is transparent, which would be smeared with what is behind it.
        EffectCallbackType = EffectCallbackTypeEnum.PreTransparent;
        AccessResolvedColor = true;
        _device = RenderingServer.GetRenderingDevice();
        if (_device is null || percent == 0) return;
        _ways = Shader("motion_blur_ways", "one");
        _waysOfMany = Shader("motion_blur_ways", "many");
        _mix = Shader("motion_blur");
        _put = Shader("motion_blur_put");
        if (!_ways.IsValid || !_waysOfMany.IsValid || !_mix.IsValid || !_put.IsValid) return;
        (_waysPipeline, _waysOfManyPipeline, _mixPipeline) = (_device.ComputePipelineCreate(_ways), _device.ComputePipelineCreate(_waysOfMany), _device.ComputePipelineCreate(_mix));
        _sampler = _device.SamplerCreate(new RDSamplerState { MinFilter = RenderingDevice.SamplerFilter.Linear, MagFilter = RenderingDevice.SamplerFilter.Linear });
        _vehicles = _device.StorageBufferCreate(MostVehicles * VehicleSize);
        _ready = true;
    }

    private Rid Shader(string name, string version = "")
    {
        using var file = GD.Load<RDShaderFile>($"res://shaders/{name}.glsl");
        return _device!.ShaderCreateFromSpirV(file.GetSpirV(version));
    }

    /// <summary>Gives back what it has on the graphics card. The engine waits until no picture needs it any more.</summary>
    public void Release()
    {
        (Enabled, _ready) = (false, false);
        if (_device is null) return;
        // The pipelines go with their shaders.
        foreach (var rid in new[] { _sampler, _vehicles, _ways, _waysOfMany, _mix, _put })
            if (rid.IsValid) _device.FreeRid(rid);
        _putPipelines.Clear();
    }

    public override void _RenderCallback(int type, RenderData data)
    {
        if (!_ready || Current is not { } ride || Shutter.Of(_percent, ride.Speed) is not { IsOpen: true } shutter) return;
        if (data.GetRenderSceneBuffers() is not RenderSceneBuffersRD buffers) return;
        var size = buffers.GetInternalSize();
        if (size.X == 0 || size.Y == 0) return;
        var scene = data.GetRenderSceneData();
        var (eye, projection) = (scene.GetCamTransform(), scene.GetCamProjection());

        // By name, because the shorter ways to them do not tell whether they have several samples for each pixel.
        const string own = "render_buffers", context = "weltgleis";
        var isMany = buffers.HasTexture(own, "depth_msaa");
        var picture = buffers.GetTexture(own, "color");
        var drawn = isMany ? buffers.GetTexture(own, "color_msaa") : picture;
        var depths = buffers.GetTexture(own, isMany ? "depth_msaa" : "depth");
        if (!picture.IsValid || !drawn.IsValid || !depths.IsValid) return;
        Rid Own(string name)
        {
            if (!buffers.HasTexture(context, name))
                buffers.CreateTexture(context, name, RenderingDevice.DataFormat.R16G16B16A16Sfloat,
                    (uint)(RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit), RenderingDevice.TextureSamples.Samples1, size, 1, 1, true, false);
            return buffers.GetTexture(context, name);
        }
        var (ways, blurred) = (Own("ways"), Own("blurred"));

        var device = _device!;
        var train = ride.Train.Count <= MostVehicles ? ride.Train : ride.Train.OrderBy(h => h.Place.Origin.DistanceSquaredTo(eye.Origin)).Take(MostVehicles).ToArray();
        if (train.Count > 0)
        {
            var hulls = Bytes(train.SelectMany(h => Numbers(h, eye)).ToArray());
            device.BufferUpdate(_vehicles, 0, (uint)hulls.Length, hulls);
        }
        // What is at this place now was further ahead when the shutter opened.
        var way = eye.Basis.Inverse() * (ride.Direction * (float)shutter.Way);
        var numbers = new byte[12 * sizeof(float)];
        // The projection is already the one of the graphics card, where the depth is 1 close to the eye and 0 far away.
        Buffer.BlockCopy(Bytes([1 / Math.Abs(projection.X.X), 1 / Math.Abs(projection.Y.Y), projection.Z.Z, projection.W.Z, way.X, way.Y, way.Z, (float)shutter.Longest]), 0, numbers, 0, 8 * sizeof(float));
        BitConverter.TryWriteBytes(numbers.AsSpan(8 * sizeof(float)), train.Count);
        BitConverter.TryWriteBytes(numbers.AsSpan(9 * sizeof(float)), isMany ? 1 << (int)device.TextureGetFormat(depths).Samples : 1);

        var hullBuffer = new RDUniform { UniformType = RenderingDevice.UniformType.StorageBuffer, Binding = 2 };
        hullBuffer.AddId(_vehicles);
        var waysShader = isMany ? _waysOfMany : _ways;
        Compute(isMany ? _waysOfManyPipeline : _waysPipeline, UniformSetCacheRD.GetCache(waysShader, 0, [Read(0, depths), Write(1, ways), hullBuffer]), numbers);
        Compute(_mixPipeline, UniformSetCacheRD.GetCache(_mix, 0, [Read(0, picture), Read(1, ways), Write(2, blurred)]), []);

        var frame = FramebufferCacheRD.GetCacheMultipass([drawn], [], 1);
        var list = device.DrawListBegin(frame);
        device.DrawListBindRenderPipeline(list, PutPipeline(frame, drawn));
        device.DrawListBindUniformSet(list, UniformSetCacheRD.GetCache(_put, 0, [Read(0, blurred)]), 0);
        device.DrawListDraw(list, false, 1, 3);
        device.DrawListEnd();

        RDUniform Read(int binding, Rid texture)
        {
            var uniform = new RDUniform { UniformType = RenderingDevice.UniformType.SamplerWithTexture, Binding = binding };
            uniform.AddId(_sampler);
            uniform.AddId(texture);
            return uniform;
        }
        static RDUniform Write(int binding, Rid texture)
        {
            var uniform = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = binding };
            uniform.AddId(texture);
            return uniform;
        }
        void Compute(Rid pipeline, Rid set, byte[] constants)
        {
            var step = device.ComputeListBegin();
            device.ComputeListBindComputePipeline(step, pipeline);
            device.ComputeListBindUniformSet(step, set, 0);
            if (constants.Length > 0) device.ComputeListSetPushConstant(step, constants, (uint)constants.Length);
            device.ComputeListDispatch(step, (uint)(size.X + 7) / 8, (uint)(size.Y + 7) / 8, 1);
            device.ComputeListEnd();
        }
    }

    private Rid PutPipeline(Rid frame, Rid drawn)
    {
        var format = _device!.FramebufferGetFormat(frame);
        if (_putPipelines.TryGetValue(format, out var known)) return known;
        var colour = new RDPipelineColorBlendState();
        colour.Attachments.Add(new RDPipelineColorBlendStateAttachment { WriteA = false });
        return _putPipelines[format] = _device.RenderPipelineCreate(_put, format, RenderingDevice.InvalidFormatId, RenderingDevice.RenderPrimitive.Triangles,
            new RDPipelineRasterizationState(), new RDPipelineMultisampleState { SampleCount = _device.TextureGetFormat(drawn).Samples }, new RDPipelineDepthStencilState(), colour);
    }

    private static float[] Numbers(Hull hull, Transform3D eye)
    {
        var (t, middle, half) = (hull.Place.AffineInverse() * eye, hull.Box.GetCenter(), hull.Box.Size / 2);
        return
        [
            t.Basis.X.X, t.Basis.Y.X, t.Basis.Z.X, t.Origin.X,
            t.Basis.X.Y, t.Basis.Y.Y, t.Basis.Z.Y, t.Origin.Y,
            t.Basis.X.Z, t.Basis.Y.Z, t.Basis.Z.Z, t.Origin.Z,
            middle.X, middle.Y, middle.Z, 0,
            half.X, half.Y, half.Z, 0,
        ];
    }

    private static byte[] Bytes(float[] numbers)
    {
        var bytes = new byte[numbers.Length * sizeof(float)];
        Buffer.BlockCopy(numbers, 0, bytes, 0, bytes.Length);
        return bytes;
    }
}
