using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Packs;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>
/// The models of vehicles, ready to be put into a train. A model is read once, however often it is in the train, and its
/// liveries share everything but the textures that they replace.
/// </summary>
public sealed class VehicleModels
{
    /// <summary>One vehicle in the world. Everything faces -Z. The bogies are null if the model has none that can turn.</summary>
    /// <param name="Body">With its origin between the bogies at the top of the rails.</param>
    /// <param name="Bogies">Front and rear, each with its origin at the pivot at the top of the rails.</param>
    /// <param name="Wheelsets">Turned about X, they roll.</param>
    /// <param name="Form">Where dirt collects on it.</param>
    public sealed record Parts(Node3D Body, Node3D[]? Bogies, IReadOnlyList<Node3D> Wheelsets, VehicleForm Form);

    private sealed record Original(Node3D Body, Node3D[]? Bogies, VehicleForm Form)
    {
        public void Free()
        {
            Body.Free();
            foreach (var bogie in Bogies ?? []) bogie.Free();
        }
    }

    private const string Wheelset = "Wheelset";
    private readonly object _lock = new();
    private readonly Dictionary<string, Original?> _liveries = [];

    private static string KeyOf(Carriage c) => $"{c.Vehicle.Folder}\n{c.Livery.Folder}";

    /// <summary>Whether everything for a train has been read.</summary>
    public bool Has(IEnumerable<Carriage> train)
    {
        lock (_lock) return train.All(c => c.Vehicle.Model is null || _liveries.ContainsKey(KeyOf(c)));
    }

    /// <summary>Reads the models of a train and forgets all others. Takes seconds, so it belongs into the background.</summary>
    public void Prepare(IReadOnlyList<Carriage> train)
    {
        lock (_lock)
        {
            var wanted = train.Where(c => c.Vehicle.Model is not null).DistinctBy(KeyOf).ToList();
            foreach (var gone in _liveries.Keys.Except(wanted.Select(KeyOf)).ToList())
            {
                _liveries[gone]?.Free();
                _liveries.Remove(gone);
            }
            foreach (var vehicle in wanted.Where(c => !_liveries.ContainsKey(KeyOf(c))).GroupBy(c => c.Vehicle.Folder).ToList())
            {
                var model = Read(vehicle.First());
                VehicleForm? form = null;
                foreach (var carriage in vehicle)
                {
                    if (model is null)
                    {
                        _liveries[KeyOf(carriage)] = null;
                        continue;
                    }
                    var (body, bogies) = Split(Paint(model, carriage), carriage.Definition);
                    // All liveries have the same shape.
                    form ??= WearView.FormOf(body);
                    _liveries[KeyOf(carriage)] = new(body, bogies, form.Value);
                }
                model?.Free();
            }
        }
    }

    /// <summary>Frees everything. What is in the world stays.</summary>
    public void Clear() => Prepare([]);

    /// <summary>A new copy of a vehicle, or null if it has no model or a broken one.</summary>
    public Parts? Make(Carriage carriage)
    {
        Original? original;
        lock (_lock) original = _liveries.GetValueOrDefault(KeyOf(carriage));
        if (original is null) return null;
        var bogies = original.Bogies?.Select(b => (Node3D)b.Duplicate()).ToArray();
        return new((Node3D)original.Body.Duplicate(), bogies,
            (bogies ?? []).SelectMany(b => b.GetChildren()).OfType<Node3D>().Where(n => n.Name.ToString().StartsWith(Wheelset, StringComparison.Ordinal)).ToList(), original.Form);
    }

    // ---- Reading

    private static Node3D? Read(Carriage carriage)
    {
        var file = carriage.Vehicle.Model!;
        if (Content(file) is not { } content) return null;
        if (ModelFile.Open(content) is not var (model, _))
        {
            GD.PushWarning($"{file} cannot be opened.");
            return null;
        }
        foreach (var part in Meshes(model))
        {
            if (part.Mesh is not ArrayMesh mesh) continue;
            part.Mesh = WithDistance(mesh);
            // The sun shines through windows, but what is transparent would cast a shadow like any wall.
            var materials = Materials(part).Select(m => m.Material).ToList();
            // Fine textures repeat, but shadows need a place of their own for everything: the second UV map. Godot does not read this
            // from the file.
            foreach (var (surface, material) in Materials(part))
                if (mesh.SurfaceGetFormat(surface).HasFlag(Mesh.ArrayFormat.FormatTexUV2)) material.AOOnUV2 = true;
            if (materials.Count > 0 && materials.All(m => m.Transparency is BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass)) part.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (var material in Meshes(model).SelectMany(Materials).Select(m => m.Material).Distinct())
        {
            // In the colours, sharp from the side as well: most of a train is seen at a flat angle.
            material.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
            foreach (var (slot, kind) in new[]
                     {
                         (BaseMaterial3D.TextureParam.Albedo, Image.CompressSource.Srgb), (BaseMaterial3D.TextureParam.Normal, Image.CompressSource.Normal),
                         (BaseMaterial3D.TextureParam.Metallic, Image.CompressSource.Generic), (BaseMaterial3D.TextureParam.Roughness, Image.CompressSource.Generic),
                         (BaseMaterial3D.TextureParam.AmbientOcclusion, Image.CompressSource.Generic), (BaseMaterial3D.TextureParam.Emission, Image.CompressSource.Srgb),
                     })
                if (material.GetTexture(slot) is ImageTexture texture && !texture.HasMeta(Done)) material.SetTexture(slot, Fit(texture, kind));
        }
        return model;
    }

    // Roughness, metal and shade are usually one picture, which must not be made three times.
    private const string Done = "fitted";

    private static ImageTexture Fit(ImageTexture texture, Image.CompressSource kind)
    {
        texture.SetImage(Fit(texture.GetImage(), kind));
        texture.SetMeta(Done, true);
        return texture;
    }

    // The export templates of Godot cannot compress, so an exported game keeps its textures as they are. Under the renderer
    // "Compatibility" the compressor of the editor makes Godot 4.8 crash.
    private static readonly bool CanCompress = OS.HasFeature("editor") && RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility";

    /// <summary>As large as the settings allow, with smaller versions for the distance, and in a quarter of the memory where possible.</summary>
    private static Image Fit(Image image, Image.CompressSource kind)
    {
        if (image.IsCompressed()) image.Decompress();
        image.ClearMipmaps();
        for (var i = 0; i < Models.Materials.Halvings && Math.Min(image.GetWidth(), image.GetHeight()) > 256; i++) image.Resize(image.GetWidth() / 2, image.GetHeight() / 2, Image.Interpolation.Lanczos);
        image.GenerateMipmaps(renormalize: kind == Image.CompressSource.Normal);
        // Blocks of 4 x 4 pixels.
        if (CanCompress && image.GetWidth() % 4 == 0 && image.GetHeight() % 4 == 0)
        {
            var small = (Image)image.Duplicate();
            if (small.Compress(Image.CompressMode.S3Tc, kind) == Error.Ok) return small;
        }
        return image;
    }

    /// <summary>The mesh with simpler versions for the distance.</summary>
    private static ArrayMesh WithDistance(ArrayMesh mesh)
    {
        var importer = ImporterMesh.FromMesh(mesh);
        importer.GenerateLods(60, 25, []);
        return importer.GetMesh() ?? mesh;
    }

    private static byte[]? Content(string file)
    {
        try
        {
            var content = System.IO.File.ReadAllBytes(file);
            if (PackFiles.Problems(Path.GetFileName(file), content, VehicleFiles.LargestFile).FirstOrDefault() is not { } problem) return content;
            GD.PushWarning($"{file}: {problem}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"{file}: {e.Message}");
        }
        return null;
    }

    // ---- Liveries

    /// <summary>A copy of the model with the textures of a livery.</summary>
    private static Node3D Paint(Node3D model, Carriage carriage)
    {
        var copy = (Node3D)model.Duplicate();
        var place = carriage.Livery.Folder is { } folder ? Path.Combine(folder, VehicleFiles.Textures) : "";
        if (!Directory.Exists(place)) return copy;
        var painted = new Dictionary<string, StandardMaterial3D?>();
        foreach (var part in Meshes(copy))
            foreach (var (surface, material) in Materials(part))
            {
                var name = material.ResourceName;
                if (!painted.TryGetValue(name, out var other))
                {
                    var file = Directory.GetFiles(place).FirstOrDefault(f => VehicleFiles.MaterialOf($"{VehicleFiles.Textures}/{Path.GetFileName(f)}") == name);
                    if (file is not null && Picture(file) is { } image)
                    {
                        other = (StandardMaterial3D)material.Duplicate();
                        other.AlbedoTexture = ImageTexture.CreateFromImage(Fit(image, Image.CompressSource.Srgb));
                    }
                    painted[name] = other;
                }
                if (other is not null) part.SetSurfaceOverrideMaterial(surface, other);
            }
        return copy;
    }

    /// <summary>A picture from a file, or null if it is not one.</summary>
    internal static Image? Picture(string file)
    {
        if (Content(file) is not { } content) return null;
        var image = new Image();
        var error = Path.GetExtension(file) switch
        {
            ".png" => image.LoadPngFromBuffer(content),
            ".jpg" => image.LoadJpgFromBuffer(content),
            _ => image.LoadWebpFromBuffer(content),
        };
        return error == Error.Ok ? image : null;
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node node) =>
        node.GetChildren().SelectMany(Meshes).Concat(node is MeshInstance3D { Mesh: not null } mesh ? [mesh] : []);

    private static IEnumerable<(int Surface, StandardMaterial3D Material)> Materials(MeshInstance3D part) =>
        Enumerable.Range(0, part.Mesh.GetSurfaceCount()).Select(i => (i, part.Mesh.SurfaceGetMaterial(i) as StandardMaterial3D)).Where(m => m.Item2 is not null).Select(m => (m.i, m.Item2!));

    // ---- Taking it apart

    /// <summary>
    /// Separates the bogies from the body and the wheelsets from the bogies, because each of them moves by itself. The
    /// front of a glTF model faces +Z, that of a train here -Z.
    /// </summary>
    private static (Node3D Body, Node3D[]? Bogies) Split(Node3D model, VehicleDefinition vehicle)
    {
        var turn = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);
        var half = (float)vehicle.RunningGear.BogieSpacing / 2;
        Node3D? Find(string name) => model.FindChild(name, recursive: true, owned: false) as Node3D;
        Node3D[]? bogies = null;
        if (Find(VehicleFiles.FrontBogie) is { } front && Find(VehicleFiles.RearBogie) is { } rear)
            bogies = [Loose(front, -half), Loose(rear, half)];
        var body = new Node3D { Name = "Body" };
        body.AddChild(model);
        model.Transform = turn * model.Transform;
        return (body, bogies);

        // Where a part is in the whole vehicle. The model is in no scene yet, so nobody else could say it.
        Transform3D PlaceOf(Node3D part)
        {
            var place = part.Transform;
            for (var above = part.GetParent(); above is Node3D node; above = above.GetParent()) place = node.Transform * place;
            return turn * place;
        }

        Node3D Loose(Node3D bogie, float pivot)
        {
            var place = new Transform3D(Basis.Identity, new Vector3(0, 0, -pivot)) * PlaceOf(bogie);
            var root = new Node3D();
            var axles = bogie.FindChildren(VehicleFiles.Axle + "*", "", recursive: true, owned: false).OfType<Node3D>()
                .Select(a => (Node: a, Place: new Transform3D(Basis.Identity, new Vector3(0, 0, -pivot)) * PlaceOf(a))).ToList();
            Move(bogie, root, place);
            for (var i = 0; i < axles.Count; i++)
            {
                // Rolls about its own middle, however it is turned in the model.
                var wheelset = new Node3D { Name = Wheelset + i, Position = axles[i].Place.Origin };
                root.AddChild(wheelset);
                Move(axles[i].Node, wheelset, new Transform3D(axles[i].Place.Basis, Vector3.Zero));
            }
            return root;
        }

        static void Move(Node3D part, Node3D to, Transform3D place)
        {
            part.GetParent().RemoveChild(part);
            part.Owner = null;
            to.AddChild(part);
            part.Transform = place;
        }
    }
}
