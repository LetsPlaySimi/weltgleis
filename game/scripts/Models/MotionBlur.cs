using System;
using Godot;
using Weltgleis.Core.Looks;

namespace Weltgleis.Game.Models;

/// <summary>
/// Blurs the picture where it moves. The engine has no such effect, but tells for every pixel where it was in the last picture. That is
/// used here, so that the cab stays sharp although the camera drives with it. The displays above the picture are drawn later and are not
/// touched at all. How far it blurs is in <see cref="Shutter"/>; what moves because the player looks around counts much less than the ride.
/// Runs on the thread that draws.
/// </summary>
internal partial class MotionBlur : CompositorEffect
{
    private const float Jump = 30; // m, a camera that is so far away from the last picture has been put there

    /// <summary>What carries the camera, in the coordinates of the world: the train. Null if only the player moves it.</summary>
    public static Transform3D? Carrier { get; set; }

    private readonly Shutter _shutter;
    private readonly RenderingDevice? _device;
    private Rid _shader, _pipeline, _sampler;
    private (Transform3D Eye, Transform3D? Carrier)? _before;
    private double _picture = 1 / 60.0; // s since the last one

    /// <summary>The effect that the player wants, or null.</summary>
    public static MotionBlur? Of(GraphicsSettings settings) => settings.MotionBlur > 0 && Graphics.HasForwardPlus ? new(Shutter.Of(settings.MotionBlur)) : null;

    // The engine makes an empty one of each class.
    public MotionBlur() : this(Shutter.Of(50)) { }

    private MotionBlur(Shutter shutter)
    {
        _shutter = shutter;
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        (NeedsMotionVectors, AccessResolvedColor, AccessResolvedDepth) = (true, true, true);
        _device = RenderingServer.GetRenderingDevice();
        if (_device is null) return;
        using var file = GD.Load<RDShaderFile>("res://shaders/motion_blur.glsl");
        _shader = _device.ShaderCreateFromSpirV(file.GetSpirV());
        if (!_shader.IsValid) return;
        _pipeline = _device.ComputePipelineCreate(_shader);
        _sampler = _device.SamplerCreate(new RDSamplerState { MinFilter = RenderingDevice.SamplerFilter.Linear, MagFilter = RenderingDevice.SamplerFilter.Linear });
    }

    /// <summary>Tells the effect how much time passes between two pictures. It has to be in the tree.</summary>
    public Node Clock() => new Watch(this);

    private sealed partial class Watch(MotionBlur blur) : Node
    {
        public override void _Process(double delta) => blur._picture = delta;
    }

    /// <summary>Gives back what it has on the graphics card. The engine waits until no picture needs it any more.</summary>
    public void Release()
    {
        if (_device is null) return;
        Enabled = false;
        if (_sampler.IsValid) _device.FreeRid(_sampler);
        // The pipeline goes with its shader.
        if (_shader.IsValid) _device.FreeRid(_shader);
        (_sampler, _shader, _pipeline) = (default, default, default);
    }

    public override void _RenderCallback(int type, RenderData data)
    {
        if (!_pipeline.IsValid || data.GetRenderSceneBuffers() is not RenderSceneBuffersRD buffers) return;
        var size = buffers.GetInternalSize();
        if (size.X == 0 || size.Y == 0) return;
        var scene = data.GetRenderSceneData();
        var (eye, projection) = (scene.GetCamTransform(), scene.GetCamProjection());
        var (before, carrier) = (_before, Carrier);
        _before = (eye, carrier);
        // In the first picture, after a jump of the camera and when the world was moved back there is no way that would make sense.
        if (before is not { } last || last.Eye.Origin.DistanceTo(eye.Origin) > Jump || last.Carrier.HasValue != carrier.HasValue) return;

        const string context = "weltgleis", name = "blurred";
        if (!buffers.HasTexture(context, name))
            buffers.CreateTexture(context, name, RenderingDevice.DataFormat.R16G16B16A16Sfloat,
                (uint)(RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit), RenderingDevice.TextureSamples.Samples1, size, 1, 1, true, false);
        // By name, because the shorter ways to them give those with several samples for each pixel.
        const string own = "render_buffers";
        if (!buffers.HasTexture(own, "velocity")) return;
        var (picture, blurred) = (buffers.GetTexture(own, "color"), buffers.GetTexture(context, name));
        var (ways, depths) = (buffers.GetTexture(own, "velocity"), buffers.GetTexture(own, "depth"));
        if (!ways.IsValid || !depths.IsValid) return;

        var move = last.Eye.AffineInverse() * eye;
        // The same for a train that stands: only what the player has done to the view.
        var turn = carrier is { } now && last.Carrier is { } then ? (then.AffineInverse() * last.Eye).AffineInverse() * (now.AffineInverse() * eye) : move;
        var share = (float)_shutter.Share(_picture);
        var device = _device!;
        static float[] Rows(Transform3D t) =>
        [
            t.Basis.X.X, t.Basis.Y.X, t.Basis.Z.X, t.Origin.X,
            t.Basis.X.Y, t.Basis.Y.Y, t.Basis.Z.Y, t.Origin.Y,
            t.Basis.X.Z, t.Basis.Y.Z, t.Basis.Z.Z, t.Origin.Z,
        ];
        void Pass(Rid from, Rid to, float turning)
        {
            // 128 bytes, which is all that every graphics card takes in this way.
            float[] numbers =
            [
                .. Rows(move), .. Rows(turn),
                1 / Math.Abs(projection.X.X), 1 / Math.Abs(projection.Y.Y), projection.Z.Z, projection.W.Z,
                share, (float)_shutter.Longest, (float)_shutter.LongestTurn, turning,
            ];
            var bytes = new byte[numbers.Length * sizeof(float)];
            Buffer.BlockCopy(numbers, 0, bytes, 0, bytes.Length);
            RDUniform Read(int binding, Rid texture)
            {
                var uniform = new RDUniform { UniformType = RenderingDevice.UniformType.SamplerWithTexture, Binding = binding };
                uniform.AddId(_sampler);
                uniform.AddId(texture);
                return uniform;
            }
            var target = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 3 };
            target.AddId(to);
            var set = UniformSetCacheRD.GetCache(_shader, 0, [Read(0, from), Read(1, ways), Read(2, depths), target]);
            var list = device.ComputeListBegin();
            device.ComputeListBindComputePipeline(list, _pipeline);
            device.ComputeListBindUniformSet(list, set, 0);
            device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
            device.ComputeListDispatch(list, (uint)(size.X + 7) / 8, (uint)(size.Y + 7) / 8, 1);
            device.ComputeListEnd();
        }
        Pass(picture, blurred, (float)Shutter.Turning);
        Pass(blurred, picture, 0);
    }
}
