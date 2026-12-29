using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Weltgleis.Game.Spikes;

/// <summary>
/// Throwaway scene to judge the look: double track with catenary in a river valley.
/// Keys: 1-3 camera views, Space stops and starts, Esc quits.
/// Run with "-- --screenshots DIR" to save the three views and quit.
/// </summary>
public partial class GraphicsProbe : Node3D
{
    private const string Assets = "res://spikes/graphics/assets/";
    private const float TrackStart = -200, TrackEnd = 1800, WaterLevel = -5.5f;
    private readonly Random _random = new(1);
    private readonly Camera3D _camera = new() { Fov = 62, Far = 6000 };
    private float _travelled = 20;
    private int _view = 1;
    private bool _moving = true;
    private string? _screenshotDirectory;
    private int _frames;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        var index = Array.IndexOf(args, "--screenshots");
        if (index >= 0)
        {
            _screenshotDirectory = args[index + 1];
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        }

        GetViewport().UseTaa = true;
        BuildSky();
        BuildTerrain();
        BuildTrack();
        BuildCatenary();
        BuildVegetation();
        AddChild(_camera);
        PlaceCamera();
    }

    public override void _Process(double delta)
    {
        if (_screenshotDirectory is not null) { TakeScreenshots(); return; }
        if (_moving) _travelled = (_travelled + (float)delta * 100 / 3.6f) % 1200;
        PlaceCamera();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true } key) return;
        if (key.Keycode is >= Key.Key1 and <= Key.Key3) _view = (int)(key.Keycode - Key.Key0);
        if (key.Keycode == Key.Space) _moving = !_moving;
        if (key.Keycode == Key.Escape) GetTree().Quit();
    }

    private void TakeScreenshots()
    {
        _frames++;
        const int settle = 300;
        if (_frames % settle != 0) return;
        GetViewport().GetTexture().GetImage().SavePng($"{_screenshotDirectory}/view{_view}.png");
        GD.Print($"view {_view}: {Engine.GetFramesPerSecond()} fps");
        if (++_view > 3) GetTree().Quit();
        else PlaceCamera();
    }

    private void PlaceCamera()
    {
        var (position, right) = Path(_travelled);
        var forward = Vector3.Up.Cross(right);
        var (eye, target) = _view switch
        {
            // Driver's eye on the right-hand track.
            1 => (position + right * 2 + Vector3.Up * 3.9f, Path(_travelled + 60).Position + right * 2 + Vector3.Up * 2.2f),
            // Beside the track, low.
            2 => (position + right * 9 + Vector3.Up * 2.0f, position + forward * 25 + Vector3.Up * 1.0f),
            // Above the valley.
            _ => (position + right * 70 + Vector3.Up * 45 - forward * 40, position + forward * 220),
        };
        _camera.Position = eye;
        _camera.LookAt(target);
    }

    /// <summary>Centre line between both tracks at distance s, and the unit vector to the right.</summary>
    private static (Vector3 Position, Vector3 Right) Path(float s)
    {
        static float Offset(float s) => 45 * Mathf.Sin(s / 260f);
        var slope = (Offset(s + 0.5f) - Offset(s - 0.5f));
        var forward = new Vector3(slope, 0, -1).Normalized();
        return (new Vector3(Offset(s), 0, -s), forward.Cross(Vector3.Up));
    }

    private static ImageTexture Texture(string file, bool normal = false)
    {
        var image = GD.Load<Texture2D>(Assets + file).GetImage();
        if (image.IsCompressed()) image.Decompress();
        image.GenerateMipmaps(normal);
        return ImageTexture.CreateFromImage(image);
    }

    private static StandardMaterial3D Surface(string name, float metresPerTile, Color tint) => new()
    {
        AlbedoTexture = Texture($"textures/{name}_color.jpg"),
        AlbedoColor = tint,
        NormalEnabled = true,
        NormalTexture = Texture($"textures/{name}_normal.jpg", true),
        RoughnessTexture = Texture($"textures/{name}_roughness.jpg"),
        Uv1Scale = Vector3.One / metresPerTile,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
    };

    private void BuildSky()
    {
        var panorama = GD.Load<Texture2D>(Assets + "sky/sky.hdr");
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new PanoramaSkyMaterial { Panorama = panorama }, RadianceSize = Sky.RadianceSizeEnum.Size512 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapWhite = 6,
            TonemapExposure = 0.9f,
            SsaoEnabled = true,
            SsrEnabled = false,
            FogEnabled = true,
            FogDensity = 0.00022f,
            FogAerialPerspective = 0.85f,
            FogSkyAffect = 0,
        };
        AddChild(new WorldEnvironment { Environment = environment });

        // Point the sun where the brightest spot of the sky picture is.
        var image = panorama.GetImage();
        if (image.IsCompressed()) image.Decompress();
        var (best, bestX, bestY) = (0f, 0, 0);
        for (var y = 0; y < image.GetHeight() / 2; y += 2)
            for (var x = 0; x < image.GetWidth(); x += 2)
                if (image.GetPixel(x, y).Luminance is var l && l > best) (best, bestX, bestY) = (l, x, y);
        var azimuth = (bestX / (float)image.GetWidth() - 0.5f) * Mathf.Tau;
        var polar = bestY / (float)image.GetHeight() * Mathf.Pi;
        var towardsSun = new Vector3(Mathf.Sin(polar) * Mathf.Sin(azimuth), Mathf.Cos(polar), -Mathf.Sin(polar) * Mathf.Cos(azimuth));

        var sun = new DirectionalLight3D
        {
            LightColor = new Color(1, 0.95f, 0.86f),
            LightEnergy = 1.4f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 320,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly,
        };
        AddChild(sun);
        sun.LookAtFromPosition(towardsSun, Vector3.Zero);
    }

    // Terrain: flat railway bench, river on the left below it, steep valley side on the right.
    private static float Height(float x, float z, FastNoiseLite noise)
    {
        var side = x - Path(-z).Position.X;
        var rough = noise.GetNoise2D(x, z);
        var bench = -0.75f - 0.5f * Mathf.SmoothStep(6, 11, Math.Abs(side));
        var hill = Mathf.SmoothStep(22, 190, side) * (85 + 45 * rough);
        var bank = Mathf.SmoothStep(14, 30, -side) * -7.5f;
        var farBank = Mathf.SmoothStep(190, 215, -side) * 8.5f + Mathf.SmoothStep(240, 470, -side) * (95 + 50 * rough);
        return bench + hill + bank + farBank + noise.GetNoise2D(x * 9, z * 9) * Mathf.SmoothStep(10, 30, Math.Abs(side)) * 0.9f;
    }

    private readonly FastNoiseLite _noise = new() { Seed = 7, Frequency = 0.004f };

    private void BuildTerrain()
    {
        var noise = new NoiseTexture2D { Width = 512, Height = 512, Seamless = true, GenerateMipmaps = true, Noise = new FastNoiseLite { Seed = 3, Frequency = 0.01f } };
        var material = new ShaderMaterial { Shader = new Shader { Code = Shaders.Terrain } };
        material.SetShaderParameter("grass_color", Texture("textures/grass_color.jpg"));
        material.SetShaderParameter("grass_normal", Texture("textures/grass_normal.jpg", true));
        material.SetShaderParameter("meadow_color", Texture("textures/meadow_color.jpg"));
        material.SetShaderParameter("rubble_color", Texture("textures/rubble_color.jpg"));
        material.SetShaderParameter("noise", noise);

        const float cell = 4;
        const int columns = 351, rows = 501;
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var (x, z) = (-700 + column * cell, 200 - row * cell);
                var normal = new Vector3(Height(x - 1, z, _noise) - Height(x + 1, z, _noise), 2,
                    Height(x, z - 1, _noise) - Height(x, z + 1, _noise)).Normalized();
                surface.SetNormal(normal);
                surface.SetUV(new Vector2(x, z));
                surface.AddVertex(new Vector3(x, Height(x, z, _noise), z));
            }
        for (var row = 0; row + 1 < rows; row++)
            for (var column = 0; column + 1 < columns; column++)
            {
                var i = row * columns + column;
                foreach (var index in new[] { i, i + columns, i + 1, i + 1, i + columns, i + columns + 1 })
                    surface.AddIndex(index);
            }
        surface.GenerateTangents();
        surface.SetMaterial(material);
        AddChild(new MeshInstance3D { Mesh = surface.Commit() });

        var water = new ShaderMaterial { Shader = new Shader { Code = Shaders.Water } };
        water.SetShaderParameter("waves", new NoiseTexture2D { Width = 512, Height = 512, Seamless = true, GenerateMipmaps = true, AsNormalMap = true, BumpStrength = 6, Noise = new FastNoiseLite { Seed = 9, Frequency = 0.02f } });
        AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(1400, 2000), Material = water },
            Position = new Vector3(0, WaterLevel, -800),
        });
    }

    private void BuildTrack()
    {
        var ballast = Surface("ballast", 1.6f, new Color(0.5f, 0.47f, 0.44f));
        AddChild(new MeshInstance3D
        {
            Mesh = Meshes.Extrude([new(-6.2f, -1.0f), new(-4.3f, -0.19f), new(0, -0.215f), new(4.3f, -0.19f), new(6.2f, -1.0f)],
                Path, TrackStart, TrackEnd, 3, ballast),
        });

        // Rail cross-section, roughly profile 60E2: head 72 mm, foot 150 mm, height 172 mm. y = 0 is the railhead.
        Vector2[] rail =
        [
            new(-0.075f, -0.172f), new(-0.075f, -0.16f), new(-0.012f, -0.14f), new(-0.009f, -0.05f), new(-0.036f, -0.035f),
            new(-0.036f, -0.006f), new(-0.026f, 0), new(0.026f, 0), new(0.036f, -0.006f), new(0.036f, -0.035f),
            new(0.009f, -0.05f), new(0.012f, -0.14f), new(0.075f, -0.16f), new(0.075f, -0.172f),
        ];
        var rusty = Surface("rust", 0.6f, new Color(0.42f, 0.36f, 0.33f));
        rusty.Metallic = 0.5f;
        var polished = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.62f, 0.64f), Metallic = 1, Roughness = 0.28f };
        var sleeper = new BoxMesh { Size = new Vector3(2.6f, 0.19f, 0.26f), Material = Surface("concrete", 1.2f, new Color(0.36f, 0.33f, 0.3f)) };
        var clip = new BoxMesh { Size = new Vector3(0.1f, 0.04f, 0.16f), Material = rusty };
        var sleepers = new List<Transform3D>();
        var clips = new List<Transform3D>();

        foreach (var track in new[] { -2f, 2f })
        {
            foreach (var side in new[] { -0.7535f, 0.7535f })
            {
                (Vector3, Vector3) RailPath(float s)
                {
                    var (position, right) = Path(s);
                    return (position + right * (track + side), right);
                }
                AddChild(new MeshInstance3D { Mesh = Meshes.Extrude(rail, RailPath, TrackStart, TrackEnd, 2, rusty) });
                // The running surface is polished bright by the wheels.
                AddChild(new MeshInstance3D { Mesh = Meshes.Extrude([new(-0.026f, 0.001f), new(0.026f, 0.001f)], RailPath, TrackStart, TrackEnd, 2, polished) });
            }
            for (var s = TrackStart; s < TrackEnd; s += 0.6f)
            {
                var (position, right) = Path(s);
                var basis = new Basis(right, Vector3.Up, right.Cross(Vector3.Up));
                sleepers.Add(new Transform3D(basis, position + right * track + Vector3.Down * 0.268f));
                foreach (var side in new[] { -0.85f, -0.66f, 0.66f, 0.85f })
                    clips.Add(new Transform3D(basis, position + right * (track + side) + Vector3.Down * 0.158f));
            }
        }
        AddChild(Meshes.Instances(sleeper, sleepers));
        AddChild(Meshes.Instances(clip, clips));
    }

    private void BuildCatenary()
    {
        var steel = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.39f, 0.4f), Metallic = 0.7f, Roughness = 0.55f };
        var copper = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.1f, 0.08f), Metallic = 0.8f, Roughness = 0.5f };
        var insulator = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.09f, 0.05f), Roughness = 0.2f };
        const float span = 60;

        for (var s = TrackStart; s < TrackEnd; s += span)
        {
            var zigzag = (int)(s / span) % 2 == 0 ? 0.25f : -0.25f;
            foreach (var side in new[] { -1f, 1f })
            {
                var (position, right) = Path(s);
                var mast = position + right * side * 5.3f;
                // H-profile mast: two flanges and a web.
                foreach (var flange in new[] { -0.1f, 0.1f })
                    Beam(mast + right * flange + Vector3.Down * 0.9f, mast + right * flange + Vector3.Up * 8, 0.025f, 0.18f, steel);
                Beam(mast + Vector3.Down * 0.9f, mast + Vector3.Up * 8, 0.2f, 0.015f, steel);

                var wire = position + right * (side * 2 + zigzag);
                var top = mast + Vector3.Up * 7.2f;
                Beam(top, wire + Vector3.Up * 7.0f, 0.06f, 0.06f, steel);
                Beam(mast + Vector3.Up * 5.3f, wire + Vector3.Up * 7.0f, 0.06f, 0.06f, steel);
                Beam(mast + Vector3.Up * 5.3f, wire + Vector3.Up * 5.75f, 0.035f, 0.035f, steel);
                foreach (var height in new[] { 5.3f, 7.2f })
                {
                    var at = mast.Lerp(wire, 0.2f) + Vector3.Up * (height == 7.2f ? 7.16f : 5.64f);
                    AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = 0.28f, Material = insulator }, Position = at, Basis = new Basis(right, Vector3.Forward, Vector3.Up).Orthonormalized() });
                }

                // Contact wire at 5.5 m and the sagging messenger wire with droppers.
                var (nextPosition, nextRight) = Path(s + span);
                var next = nextPosition + nextRight * (side * 2 - zigzag);
                Beam(wire + Vector3.Up * 5.5f, next + Vector3.Up * 5.5f, 0.014f, 0.014f, copper);
                var previous = wire + Vector3.Up * 7.0f;
                for (var part = 1; part <= 10; part++)
                {
                    var t = part / 10f;
                    var point = wire.Lerp(next, t) + Vector3.Up * (7.0f - 4 * 1.1f * t * (1 - t));
                    Beam(previous, point, 0.012f, 0.012f, copper);
                    if (part < 10) Beam(point, wire.Lerp(next, t) + Vector3.Up * 5.5f, 0.007f, 0.007f, copper);
                    previous = point;
                }
            }
        }
    }

    private void Beam(Vector3 from, Vector3 to, float width, float depth, Material material)
    {
        var direction = to - from;
        var up = direction.Normalized();
        var x = up.Cross(Math.Abs(up.Z) > 0.9f ? Vector3.Right : Vector3.Back).Normalized();
        AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(width, direction.Length(), depth), Material = material },
            Transform = new Transform3D(new Basis(x, up, x.Cross(up)), from + direction / 2),
        });
    }

    private float Next(float min, float max) => min + (float)_random.NextDouble() * (max - min);

    private void BuildVegetation()
    {
        // name, smallest and largest image height in metres, share
        (string Name, float Min, float Max, int Count)[] species =
            [("broad", 14, 24, 9000), ("oak", 9, 16, 9000), ("bushy", 4, 9, 7000), ("fir", 12, 22, 3500)];
        var forest = new FastNoiseLite { Seed = 21, Frequency = 0.008f };
        foreach (var (name, min, max, count) in species)
        {
            var views = new Material[3];
            for (var view = 0; view < 3; view++)
            {
                var material = new ShaderMaterial { Shader = new Shader { Code = Shaders.Tree } };
                material.SetShaderParameter("image", Texture($"trees/{name}_{view}.png"));
                views[view] = material;
            }
            var places = new List<Transform3D>();
            var tints = new List<Color>();
            for (var tries = 0; tries < count * 3 && places.Count < count; tries++)
            {
                var s = Next(TrackStart, TrackEnd - 100);
                var side = Next(-650, 500);
                var x = Path(s).Position.X + side;
                var y = Height(x, -s, _noise);
                var wooded = forest.GetNoise2D(x, -s);
                // Keep the line and the water clear; woods on the hills, loose bushes along the banks.
                var allowed = y > WaterLevel + 0.3f && Math.Abs(side) > 10.5f
                    && (side > 30 || side < -230 ? wooded > -0.25f : (side is < -14 and > -30 || side > 14) && wooded > 0.1f);
                if (!allowed) continue;
                var size = Next(min, max) * (Math.Abs(side) < 30 ? 0.55f : 1);
                var basis = new Basis(Vector3.Up, Next(0, Mathf.Tau)).Scaled(new Vector3(size, size, size));
                places.Add(new Transform3D(basis, new Vector3(x, y - 0.3f, -s)));
                var light = Next(0.75f, 1.15f);
                tints.Add(new Color(light * Next(0.92f, 1.08f), light, light * Next(0.85f, 1.05f)));
            }
            var card = Meshes.TreeCard(views);
            foreach (var cell in Enumerable.Range(0, places.Count)
                .GroupBy(i => (X: (int)Math.Floor(places[i].Origin.X / 200), Z: (int)Math.Floor(places[i].Origin.Z / 200))))
            {
                var chunk = Meshes.Instances(card, cell.Select(i => places[i]).ToList(), cell.Select(i => tints[i]).ToList());
                var centreX = (cell.Key.X + 0.5f) * 200;
                var besideLine = Math.Abs(centreX - Path(-(cell.Key.Z + 0.5f) * 200).Position.X) < 220;
                if (!besideLine) chunk.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                AddChild(chunk);
            }
        }

        var grass = new ShaderMaterial { Shader = new Shader { Code = Shaders.Grass } };
        var clumps = new List<Transform3D>();
        var colours = new List<Color>();
        for (var i = 0; i < 60000; i++)
        {
            var s = Next(-20, 420);
            var side = Next(6.1f, 24) * (_random.Next(2) == 0 ? -1 : 1);
            var x = Path(s).Position.X + side;
            var y = Height(x, -s, _noise);
            if (y < WaterLevel + 0.2f) continue;
            var size = Next(0.6f, 1.5f);
            clumps.Add(new Transform3D(new Basis(Vector3.Up, Next(0, Mathf.Tau)).Scaled(new Vector3(size, size, size)), new Vector3(x, y - 0.03f, -s)));
            var dry = Next(0, 1);
            colours.Add(new Color(1 + dry * 0.8f, 1 + dry * 0.25f, 1));
        }

        // Blades are only worth drawing close to the camera, so they are cut into small cells with a range limit.
        var clump = Meshes.GrassClump(_random, grass);
        foreach (var cell in Enumerable.Range(0, clumps.Count).GroupBy(i => (int)Math.Floor(clumps[i].Origin.Z / 30)))
        {
            var centre = new Vector3(Path(-(cell.Key + 0.5f) * 30).Position.X, 0, (cell.Key + 0.5f) * 30);
            var local = cell.Select(i => clumps[i].Translated(-centre)).ToList();
            var tufts = Meshes.Instances(clump, local, cell.Select(i => colours[i]).ToList());
            tufts.Position = centre;
            tufts.VisibilityRangeEnd = 110;
            tufts.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            AddChild(tufts);
        }
    }
}
