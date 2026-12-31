using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>How a vehicle looks from both sides: pictures of its model, or else its paint.</summary>
public sealed record SideView(VehicleShape Shape, VehicleKind Kind, Paint? Paint, Texture2D? Left, Texture2D? Right);

/// <summary>
/// The pictures of vehicles from the side. They lie beside the livery. For vehicles that somebody is working on they are
/// taken here, whenever the model or a texture is newer than they are.
/// </summary>
public sealed class SidePictures
{
    private readonly Dictionary<string, (DateTime Time, Texture2D? Picture)> _pictures = [];

    public SideView Of(Carriage carriage)
    {
        var (folder, hasModel) = (carriage.Livery.Folder, carriage.Vehicle.Model is not null);
        return new(VehicleShape.Of(carriage.Definition), carriage.Vehicle.Info.Kind, carriage.Livery.Info.Paint,
            hasModel && folder is not null ? Load(Path.Combine(folder, VehicleFiles.Left)) : null, hasModel && folder is not null ? Load(Path.Combine(folder, VehicleFiles.Right)) : null);
    }

    /// <summary>For something on the list of downloads.</summary>
    public SideView Of(TrainStore store, VehicleEntry vehicle, LiveryEntry livery) =>
        new(vehicle.Shape, vehicle.Kind, livery.Paint, store.PictureOf(livery) is { } file ? Load(file) : null, null);

    private Texture2D? Load(string file)
    {
        if (!File.Exists(file)) return null;
        var time = File.GetLastWriteTimeUtc(file);
        if (_pictures.TryGetValue(file, out var known) && known.Time == time) return known.Picture;
        Texture2D? picture = null;
        if (VehicleModels.Picture(file) is { } image)
        {
            image.GenerateMipmaps();
            picture = ImageTexture.CreateFromImage(image);
        }
        _pictures[file] = (time, picture);
        return picture;
    }

    // ---- Taking them

    private const int Extra = 2; // pixels on a side for each one of the finished picture

    /// <summary>The own vehicles whose pictures are missing or older than what they show.</summary>
    public static IReadOnlyList<Carriage> Missing(IEnumerable<StockVehicle> stock) => stock.Where(v => v is { Own: true, Model: not null })
        .SelectMany(v => v.Liveries.Select(l => new Carriage(v, l))).Where(IsMissing).ToList();

    private static bool IsMissing(Carriage carriage)
    {
        var folder = carriage.Livery.Folder!;
        var textures = Path.Combine(folder, VehicleFiles.Textures);
        var newest = new[] { carriage.Vehicle.Model!, Path.Combine(carriage.Vehicle.Folder!, VehicleInfo.PhysicsName) }
            .Concat(Directory.Exists(textures) ? Directory.GetFiles(textures) : []).Max(File.GetLastWriteTimeUtc);
        return new[] { VehicleFiles.Left, VehicleFiles.Right }.Select(p => Path.Combine(folder, p)).Any(p => !File.Exists(p) || File.GetLastWriteTimeUtc(p) < newest);
    }

    /// <summary>Takes the pictures of one vehicle and writes them beside its livery.</summary>
    public static async Task Take(Node parent, Carriage carriage)
    {
        var models = new VehicleModels();
        await Background.Run(() => models.Prepare([carriage], Background.Ending));
        if (!GodotObject.IsInstanceValid(parent) || models.Make(carriage) is not { } parts)
        {
            models.Clear();
            return;
        }
        var length = (float)carriage.Definition.Length;
        var size = new Vector2I(Mathf.RoundToInt(length * VehicleFiles.PictureScale), VehicleFiles.PictureHeight * VehicleFiles.PictureScale);
        var studio = new SubViewport
        {
            Size = size * Extra,
            OwnWorld3D = true,
            TransparentBg = true,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        studio.AddChild(parts.Body);
        for (var i = 0; i < parts.Bogies?.Length; i++)
        {
            parts.Bogies[i].Position = new Vector3(0, 0, (i == 0 ? -1 : 1) * (float)carriage.Definition.RunningGear.BogieSpacing / 2);
            studio.AddChild(parts.Bogies[i]);
        }
        studio.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.8f, 0.85f, 0.9f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = Colors.White,
                AmbientLightEnergy = 0.6f,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Bg,
            },
        });
        var light = new DirectionalLight3D { LightEnergy = 0.8f };
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = VehicleFiles.PictureHeight, Near = 0.1f, Far = 60, Current = true };
        studio.AddChild(light);
        studio.AddChild(camera);
        parent.AddChild(studio);
        // The vehicle faces -Z. Seen from its left side, at -X, that is on the left.
        foreach (var (side, file) in new[] { (-1, VehicleFiles.Left), (1, VehicleFiles.Right) })
        {
            camera.LookAtFromPosition(new Vector3(side * 30, VehicleFiles.PictureHeight / 2f, 0), new Vector3(0, VehicleFiles.PictureHeight / 2f, 0), Vector3.Up);
            light.LookAtFromPosition(new Vector3(side * 10, 12, side * -4), Vector3.Zero, Vector3.Up);
            for (var i = 0; i < 3; i++) await parent.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = studio.GetTexture().GetImage();
            image.Convert(Image.Format.Rgba8);
            image.Resize(size.X, size.Y, Image.Interpolation.Lanczos);
            image.SavePng(Path.Combine(carriage.Livery.Folder!, file));
        }
        studio.QueueFree();
        models.Clear();
    }
}
