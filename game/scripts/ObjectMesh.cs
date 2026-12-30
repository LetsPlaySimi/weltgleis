using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;
using Weltgleis.Game.Models;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>Draws the things from <see cref="ObjectCatalog"/> , with the same materials as the landscape. Sizes that are not in the catalog are estimates.</summary>
internal sealed class ObjectMesh(NetworkData network, HeightReference heights, PackFileCache files, LookStyle look)
{
    private readonly GeoFrame _frame = GeoFrame.Of(network);

    /// <param name="Pick">The surface for clicking on it and for putting things on it, around the position of the node.</param>
    public sealed record Result(Node3D Node, TerrainView.Shape Pick)
    {
        /// <summary>A ball that everything is in, to find out quickly that a click missed it.</summary>
        public (Vector3 Centre, float Radius) Ball { get; } = BallOf(Pick.Vertices);

        private static (Vector3, float) BallOf(Vector3[] vertices)
        {
            if (vertices.Length == 0) return default;
            var (low, high) = (vertices[0], vertices[0]);
            foreach (var v in vertices) (low, high) = (low.Min(v), high.Max(v));
            return ((low + high) / 2, (high - low).Length() / 2);
        }
    }

    private const float SeenFrom = 2500, SmallSeenFrom = 600, TextSeenFrom = 300;
    private const double Fine = 4; // m between the points of a line that follows the ground
    private const float InGround = 1.5f; // m that walls reach into the ground, because it is never quite level

    private static readonly Color Steel = new(0.36f, 0.39f, 0.42f), Glass = new(0.55f, 0.65f, 0.68f), White = new(0.92f, 0.92f, 0.9f), Dark = new(0.12f, 0.12f, 0.13f);
    private static readonly Color[] Roofs = [new(0.5f, 0.21f, 0.15f), new(0.42f, 0.19f, 0.14f), new(0.25f, 0.24f, 0.25f)];

    /// <summary>Null for signals, which stand with the others, and for things that only a newer version knows.</summary>
    public Result? Make(PackObject thing)
    {
        if (ObjectCatalog.Find(thing.Kind) is not { } kind || kind.Id == ObjectCatalog.Signal) return null;
        if (kind.Shape == ObjectShape.Point) return thing.At is null ? null : AtPoint(thing, kind);
        if (thing.Points is not { } points || points.Length < (kind.Shape == ObjectShape.Area ? 3 : 2)) return null;
        var places = points.Select(p => PackLayer.ToLocal(network, p)).ToList();
        return kind.Shape == ObjectShape.Area ? Area(thing, kind, places) : Line(thing, kind, places);
    }

    /// <summary>The height that an object has at a place: what it refers to, and how far above that it is.</summary>
    public double HeightAt(PackObject thing, Point at) => (thing.On == HeightBase.Rails ? heights.Rails(at) : heights.Ground(at)) + thing.Up;

    /// <summary>What a thing is made of, besides its colour.</summary>
    private static Color Finished(Color colour, string kind) => kind switch
    {
        "building" => SceneryMesh.Walled(colour),
        "bench" => Skins.With(colour, Finish.Wood),
        "stairs" or "ramp" or "block" or "platform" => Skins.With(colour, Finish.Concrete),
        "wall" => Skins.With(colour, Finish.Stone),
        _ => colour,
    };

    /// <summary>The random numbers of the station that a place belongs to, or of the place if there is none.</summary>
    private Variation StationAt(Point at)
    {
        const double reach = 700; // m
        var nearest = network.Stations.OrderBy(s => (new Point(s.X, s.Z) - at).Length).FirstOrDefault();
        return nearest is not null && (new Point(nearest.X, nearest.Z) - at).Length < reach ? Variation.Of(nearest.Name) : _frame.At(at);
    }

    /// <summary>A tree that looks like those in the woods around it, or null if the country has none of this kind.</summary>
    private Node3D? Tree(PlantKind kind, Point at, float height)
    {
        var ((species, variant), place) = (Stand.Choose([new Plant(at.X, at.Z, kind, height, 0, 0)], _frame, look.Trees, TreeModel.Variants)[0], _frame.At(at));
        if (species < 0) return null;
        var name = look.Trees[species].Species;
        var node = TreeModel.KindOf(name, variant).Model.ToNode(TreeModel.ToLook(name, variant, (float)place.Value(5), (float)place.Value(6)));
        node.Scale = Vector3.One * (height / TreeModel.HeightOf(name, variant));
        return node;
    }

    // ---- Things at one place

    private Result AtPoint(PackObject thing, ObjectKind kind)
    {
        float Size(ObjectField field) => (float)kind.Number(thing, field);
        var (width, depth, height) = (Size(ObjectField.Width), Size(ObjectField.Depth), Size(ObjectField.Height));
        var at = PackLayer.ToLocal(network, thing.At!);
        var node = new Node3D
        {
            Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.DegToRad((float)thing.Turn)), new Vector3((float)at.X, (float)HeightAt(thing, at), (float)at.Z)),
        };
        var colour = Finished(new Color(kind.ColourOf(thing)), kind.Id);
        var mesh = new SceneryMesh.Builder();
        var foot = thing.On == HeightBase.Ground ? InGround : 0;
        // Local X runs along the width, Z to the front.
        void Box(float x, float y, float z, float w, float h, float d, Color c) => mesh.Box(Transform3D.Identity, new Vector3(x, y, z), new Vector3(w, h, d), c);
        // With a proper model. The boxes in the mesh are only for clicking on it.
        Result Furnished(Action<ModelBuilder, ModelBuilder> build)
        {
            var (solid, glass) = (new ModelBuilder(), new ModelBuilder());
            build(solid, glass);
            var state = Condition.Of(_frame.At(at), StationCharacter.Of(StationAt(at), [1]).Surroundings);
            var body = new MeshInstance3D { Mesh = solid.ToShape().ToMesh(Materials.Of("surface_long")), VisibilityRangeEnd = Graphics.Seen(1200) };
            body.SetInstanceShaderParameter("look", LodBatch.ToLook(state));
            node.AddChild(body);
            if (glass.ToShape() is { Vertices.Length: > 0 } panes)
                node.AddChild(new MeshInstance3D { Mesh = panes.ToMesh(Furniture.Pane), VisibilityRangeEnd = Graphics.Seen(600), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return new(node, Turned(mesh, node));
        }
        var seenFrom = SeenFrom;
        switch (kind.Id)
        {
            case "shelter" when Graphics.Current.Platforms:
                Box(0, height / 2, 0, width, height, depth, colour);
                return Furnished((to, glass) => Furniture.Shelter(to, glass, 1, width, depth, height, colour with { A = 1 }));
            case "bench" when Graphics.Current.Platforms:
                Box(0, 0.45f, -0.05f, width, 0.9f, 0.5f, colour);
                return Furnished((to, _) => Furniture.Bench(to, width, colour with { A = 1 }, rest: true));
            case "shelter":
                Box(0, height / 2, -depth / 2, width, height, 0.08f, Glass);
                foreach (var side in new[] { -1, 1 }) Box(side * width / 2, height / 2, 0, 0.08f, height, depth, Glass);
                Box(0, height + 0.06f, 0, width + 0.4f, 0.12f, depth + 0.4f, colour);
                break;
            case "sign":
                var words = thing.Text ?? kind.Text!;
                var letters = Write(node, words, height, 0.34f, colour.Luminance > 0.5f ? Dark : White, 0.05f);
                Box(0, height, 0, letters + 0.5f, 0.62f, 0.08f, colour);
                foreach (var side in new[] { -1, 1 }) Box(side * (letters / 2 + 0.1f), height / 2 - 0.05f, 0, 0.07f, height - 0.1f, 0.07f, Steel);
                break;
            case "bench":
                Box(0, 0.45f, 0, width, 0.06f, 0.42f, colour);
                Box(0, 0.75f, -0.22f, width, 0.35f, 0.05f, colour);
                foreach (var side in new[] { -1, 1 }) Box(side * (width / 2 - 0.2f), 0.22f, 0, 0.07f, 0.44f, 0.4f, Steel);
                seenFrom = SmallSeenFrom;
                break;
            case "clock":
                Box(0, height / 2, 0, 0.1f, height, 0.1f, Steel);
                Box(0, height, 0, 0.8f, 0.8f, 0.18f, colour);
                foreach (var side in new[] { -1, 1 })
                {
                    // Ten past ten, on both sides.
                    var face = new Transform3D(new Basis(Vector3.Up, side > 0 ? 0 : Mathf.Pi), new Vector3(0, height, 0));
                    mesh.Box(face * new Transform3D(new Basis(Vector3.Back, 1.05f), Vector3.Zero), new Vector3(0, 0.1f, 0.1f), new Vector3(0.05f, 0.22f, 0.02f), Dark);
                    mesh.Box(face * new Transform3D(new Basis(Vector3.Back, -1.05f), Vector3.Zero), new Vector3(0, 0.14f, 0.1f), new Vector3(0.04f, 0.3f, 0.02f), Dark);
                }
                seenFrom = SmallSeenFrom;
                break;
            case "lamp":
                Box(0, (height - foot) / 2, 0, 0.12f, height + foot, 0.12f, colour);
                Box(0, height, 0.35f, 0.1f, 0.08f, 0.8f, colour);
                Box(0, height - 0.05f, 0.7f, 0.22f, 0.08f, 0.5f, White);
                break;
            case "bin":
                Box(0, 0.45f, 0, 0.42f, 0.9f, 0.42f, colour);
                seenFrom = SmallSeenFrom;
                break;
            case "machine":
                Box(0, 0.95f, 0, 0.9f, 1.9f, 0.6f, colour);
                Box(0, 1.35f, 0.31f, 0.5f, 0.4f, 0.02f, Dark);
                seenFrom = SmallSeenFrom;
                break;
            case "stairs":
                var steps = Math.Clamp((int)Math.Round(height / 0.17), 1, 200);
                for (var i = 0; i < steps; i++)
                {
                    var top = height * (i + 1) / steps;
                    Box(0, (top - foot) / 2, depth / 2 - depth * (i + 0.5f) / steps, width, top + foot, depth / steps, colour);
                }
                break;
            case "ramp":
                Vector3 At(int side, float y, float z) => new(side * width / 2, y, z);
                var (front, back) = (depth / 2, -depth / 2);
                mesh.Quad(At(-1, 0, front), At(1, 0, front), At(1, height, back), At(-1, height, back), colour);
                mesh.Quad(At(1, -foot, back), At(-1, -foot, back), At(-1, height, back), At(1, height, back), colour);
                mesh.Quad(At(1, -foot, front), At(1, -foot, back), At(1, height, back), At(1, 0, front), colour);
                mesh.Quad(At(-1, -foot, back), At(-1, -foot, front), At(-1, 0, front), At(-1, height, back), colour);
                mesh.Quad(At(-1, -foot, front), At(1, -foot, front), At(1, 0, front), At(-1, 0, front), colour);
                break;
            case "building":
                Building(mesh, width, depth, height, Size(ObjectField.Roof), foot, colour, at);
                break;
            case "block":
                Box(0, height / 2, 0, width, height, depth, colour);
                break;
            case "tree" or "conifer" or "bush":
                var plant = kind.Id switch { "tree" => PlantKind.Broadleaf, "conifer" => PlantKind.Conifer, _ => PlantKind.Bush };
                var wide = height * plant switch { PlantKind.Broadleaf => 0.6f, PlantKind.Conifer => 0.36f, _ => 1 };
                if (Graphics.Current.Trees && Tree(plant, at, height) is { } grown) node.AddChild(grown);
                else node.AddChild(new MeshInstance3D { Mesh = SceneryMesh.Plant(plant), Scale = new Vector3(wide, height, wide), VisibilityRangeEnd = SeenFrom });
                var body = new SceneryMesh.Builder();
                body.Box(Transform3D.Identity, new Vector3(0, height * 0.55f, 0), new Vector3(wide * 0.8f, height * 0.9f, wide * 0.8f), colour);
                return new(node, Turned(body, node));
            case "model" when files.Model(thing.File) is { } model:
                var scale = Size(ObjectField.Scale);
                model.Scale = Vector3.One * scale;
                node.AddChild(model);
                var box = files.BoundsOf(thing.File!);
                var bounds = new SceneryMesh.Builder();
                bounds.Box(Transform3D.Identity, box.GetCenter() * scale, (box.Size * scale).Max(Vector3.One * 0.1f), colour);
                return new(node, Turned(bounds, node));
            case "picture" when files.Picture(thing.File) is { } picture:
                var material = new StandardMaterial3D
                {
                    AlbedoTexture = picture,
                    Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    Roughness = 0.9f,
                };
                node.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(width, height), Material = material }, Position = new Vector3(0, height / 2, 0), VisibilityRangeEnd = SeenFrom });
                var board = new SceneryMesh.Builder();
                board.Box(Transform3D.Identity, new Vector3(0, height / 2, 0), new Vector3(width, height, 0.04f), colour);
                return new(node, Turned(board, node));
            default:
                // A file that cannot be read: a box that nobody overlooks.
                Box(0, 0.5f, 0, 1, 1, 1, new Color(1, 0, 1));
                break;
        }
        node.AddChild(new MeshInstance3D { Mesh = mesh.ToMesh(), VisibilityRangeEnd = seenFrom });
        return new(node, Turned(mesh, node));
    }

    /// <summary>The faces turned like the node, so that picking only has to add its position.</summary>
    private static TerrainView.Shape Turned(SceneryMesh.Builder mesh, Node3D node)
    {
        var shape = mesh.ToShape();
        return shape with { Vertices = shape.Vertices.Select(v => node.Basis * v).ToArray() };
    }

    private static void Building(SceneryMesh.Builder mesh, float width, float depth, float height, float roof, float foot, Color wall, Point at)
    {
        var tiles = Skins.With(Roofs[(int)(Planting.Random((int)Math.Floor(at.X), (int)Math.Floor(at.Z), 30) * Roofs.Length)], Finish.Tiles);
        for (var side = 0; side < 4; side++)
        {
            var turn = new Basis(Vector3.Up, side * Mathf.Pi / 2);
            var (half, out_) = side % 2 == 0 ? (width / 2, depth / 2) : (depth / 2, width / 2);
            mesh.Wall(turn * new Vector3(-half, -foot, out_), turn * new Vector3(half, -foot, out_), height + foot, foot, wall);
        }
        if (roof <= 0)
        {
            mesh.Box(Transform3D.Identity, new Vector3(0, height + 0.1f, 0), new Vector3(width + 0.2f, 0.2f, depth + 0.2f), Skins.With(Roofs[2], Finish.Tar));
            return;
        }
        const float over = 0.35f; // m that the roof reaches over the walls
        var (u, v) = (width / 2 + over, depth / 2 + over);
        var eaves = height - over * roof / (depth / 2);
        mesh.Quad(new(-u, eaves, v), new(u, eaves, v), new(u, height + roof, 0), new(-u, height + roof, 0), tiles);
        mesh.Quad(new(u, eaves, -v), new(-u, eaves, -v), new(-u, height + roof, 0), new(u, height + roof, 0), tiles);
        mesh.Triangle(new(width / 2, height, depth / 2), new(width / 2, height, -depth / 2), new(width / 2, height + roof, 0), wall);
        mesh.Triangle(new(-width / 2, height, -depth / 2), new(-width / 2, height, depth / 2), new(-width / 2, height + roof, 0), wall);
    }

    /// <summary>Text on both sides of a board. Returns its width.</summary>
    private static float Write(Node3D node, string words, float middle, float size, Color colour, float inFront)
    {
        const int fontSize = 64;
        var font = ThemeDB.FallbackFont;
        var pixel = size / font.GetAscent(fontSize) * 1.35f;
        foreach (var side in new[] { 1, -1 })
            node.AddChild(new Label3D
            {
                Text = words,
                Transform = new Transform3D(new Basis(Vector3.Up, side > 0 ? 0 : Mathf.Pi), new Vector3(0, middle, side * inFront)),
                FontSize = fontSize,
                PixelSize = pixel,
                Modulate = colour,
                OutlineSize = 0,
                DoubleSided = false,
                VisibilityRangeEnd = TextSeenFrom,
            });
        return font.GetStringSize(words, fontSize: fontSize).X * pixel;
    }

    // ---- Lines

    /// <summary>A place on a line with the direction across it, to the right.</summary>
    private readonly record struct Station(Point At, Point Right, double Height, double Along);

    private List<Station> Stations(PackObject thing, List<Point> course)
    {
        var fine = new List<Point> { course[0] };
        for (var i = 1; i < course.Count; i++)
        {
            var d = course[i] - course[i - 1];
            if (d.Length < 0.01) continue;
            var count = Math.Max(1, (int)Math.Ceiling(d.Length / Fine));
            for (var k = 1; k <= count; k++) fine.Add(course[i - 1] + d * ((double)k / count));
        }
        var (result, along) = (new List<Station>(), 0.0);
        for (var i = 0; i < fine.Count; i++)
        {
            Point Unit(Point p) => p * (1 / Math.Max(p.Length, 1e-9));
            var (before, after) = (Unit(fine[i] - fine[Math.Max(i - 1, 0)]), Unit(fine[Math.Min(i + 1, fine.Count - 1)] - fine[i]));
            if (i > 0) along += (fine[i] - fine[i - 1]).Length;
            var direction = Unit(i == 0 ? after : i == fine.Count - 1 ? before : before + after);
            // Wider at a corner, so that both sides keep their distance; but not endlessly at a sharp one.
            var stretch = i == 0 || i == fine.Count - 1 ? 1 : 1 / Math.Max(0.5, before.X * direction.X + before.Z * direction.Z);
            result.Add(new(fine[i], new Point(-direction.Z, direction.X) * stretch, HeightAt(thing, fine[i]), along));
        }
        return result;
    }

    private Result? Line(PackObject thing, ObjectKind kind, List<Point> course)
    {
        var line = Stations(thing, course);
        if (line.Count < 2) return null;
        var centre = line[line.Count / 2].At;
        var node = new Node3D { Position = new Vector3((float)centre.X, 0, (float)centre.Z) };
        var colour = Finished(new Color(kind.ColourOf(thing)), kind.Id);
        var (width, height) = (kind.Number(thing, ObjectField.Width), kind.Number(thing, ObjectField.Height));
        var mesh = new SceneryMesh.Builder();

        Vector3 At(Station s, double across, double up)
        {
            var p = s.At + s.Right * across - centre;
            return new((float)p.X, (float)(s.Height + up), (float)p.Z);
        }
        void Bar(SceneryMesh.Builder to, double left, double right, double low, double high, Color top, Color sides)
        {
            for (var i = 1; i < line.Count; i++)
            {
                var (a, b) = (line[i - 1], line[i]);
                to.Quad(At(a, left, high), At(a, right, high), At(b, right, high), At(b, left, high), top);
                to.Quad(At(a, right, low), At(a, left, low), At(b, left, low), At(b, right, low), sides);
                to.Quad(At(a, left, low), At(a, left, high), At(b, left, high), At(b, left, low), sides);
                to.Quad(At(b, right, low), At(b, right, high), At(a, right, high), At(a, right, low), sides);
            }
            var (first, last) = (line[0], line[^1]);
            to.Quad(At(first, left, low), At(first, right, low), At(first, right, high), At(first, left, high), sides);
            to.Quad(At(last, right, low), At(last, left, low), At(last, left, high), At(last, right, high), sides);
        }
        void Posts(double every, float size, double low, double high)
        {
            var count = Math.Max(1, (int)Math.Round(line[^1].Along / every));
            for (var i = 0; i <= count; i++)
            {
                var at = line.MinBy(s => Math.Abs(s.Along - line[^1].Along * i / count));
                mesh.Box(new Transform3D(new Basis(Vector3.Up, (float)Math.Atan2(-at.Right.Z, at.Right.X)), At(at, 0, 0)), new Vector3(0, (float)(low + high) / 2, 0),
                    new Vector3(size, (float)(high - low), size), Steel);
            }
        }

        switch (kind.Id)
        {
            case "platform" when Graphics.Current.Platforms:
                bool Stops(Station s, int side) => width >= 2 && heights.NearestTrack(s.At + s.Right * (side * width / 2)) is { Distance: < 2.3 };
                // It looks like the others of its station, unless somebody has chosen a colour.
                var station = StationAt(centre);
                PlatformModel.Add(node, new(centre.X, 0, centre.Z), [.. line.Select(s => new PlatformModel.Section(At(s, -width / 2, 0), At(s, width / 2, 0), Stops(s, -1), Stops(s, 1)))],
                    (float)Math.Max(thing.Up, 0), _frame, StationCharacter.Of(station, [.. look.Platform.Pavings.Select(p => p.Weight)]), look.Platform, station.Value(1),
                    thing.Colour is null ? null : colour with { A = 1 });
                Bar(mesh, -width / 2, width / 2, -Math.Max(thing.Up, 0) - 1, 0, colour, colour);
                return new(node, mesh.ToShape());
            case "platform":
                Bar(mesh, -width / 2, width / 2, -Math.Max(thing.Up, 0) - 1, 0, colour, colour * 1.1f);
                // A white line along every edge that has a track beside it.
                foreach (var side in new[] { -1, 1 })
                    for (var i = 1; i < line.Count; i++)
                    {
                        var (a, b) = (line[i - 1], line[i]);
                        if (width < 2 || heights.NearestTrack(a.At + a.Right * (side * width / 2)) is not { Distance: < 2.3 }) continue;
                        var (outer, inner) = (side * (width / 2 - 0.8), side * (width / 2 - 0.92));
                        var (left, right) = side < 0 ? (outer, inner) : (inner, outer);
                        mesh.Quad(At(a, left, 0.01), At(a, right, 0.01), At(b, right, 0.01), At(b, left, 0.01), White);
                    }
                break;
            case "canopy":
                Bar(mesh, -width / 2, width / 2, height, height + 0.25, colour, colour);
                Posts(15, 0.3f, -0.2, height);
                break;
            case "fence":
                foreach (var up in new[] { 0.15, 0.55, 1 }) Bar(mesh, -0.025, 0.025, up * height - 0.05, up * height, colour, colour);
                Posts(2.5, 0.07f, -0.3, height);
                break;
            case "road":
                // The landscape draws it. This is only for clicking on it.
                var strip = new SceneryMesh.Builder();
                Bar(strip, -width / 2, width / 2, -0.3, 0.2, colour, colour);
                return new(node, strip.ToShape());
            default: // walls and hedges
                Bar(mesh, -width / 2, width / 2, -InGround, height, (colour * (kind.Id == "wall" ? 1.2f : 1.1f)) with { A = colour.A }, colour);
                break;
        }
        node.AddChild(new MeshInstance3D { Mesh = mesh.ToMesh(), VisibilityRangeEnd = SeenFrom });
        // A thin fence is hard to hit.
        if (kind.Id != "fence") return new(node, mesh.ToShape());
        var thick = new SceneryMesh.Builder();
        Bar(thick, -0.15, 0.15, 0, height, colour, colour);
        return new(node, thick.ToShape());
    }

    // ---- Areas

    private Result? Area(PackObject thing, ObjectKind kind, List<Point> corners)
    {
        const double over = 0.06; // m above the ground, which would otherwise show through
        var outline = corners.Select(c => new Vector2((float)c.X, (float)c.Z)).ToArray();
        var triangles = Geometry2D.TriangulatePolygon(outline);
        if (triangles.Length == 0) return null; // the outline crosses itself
        var centre = new Point(corners.Average(c => c.X), corners.Average(c => c.Z));
        var node = new Node3D { Position = new Vector3((float)centre.X, 0, (float)centre.Z) };
        var colour = thing.Colour is { } own ? Skins.With(new Color(own), Finish.Concrete) : thing.Surface is { } surface ? SceneryMesh.ColourOf(surface) : Skins.With(new Color(kind.Colour!), Finish.Concrete);
        var mesh = new SceneryMesh.Builder();
        Vector3 On(Vector2 p) => new(p.X - (float)centre.X, (float)(HeightAt(thing, new(p.X, p.Y)) + over), p.Y - (float)centre.Z);

        // Cut into small pieces that follow the ground.
        void Cover(Vector2 a, Vector2 b, Vector2 c, int depth)
        {
            var (ab, bc, ca) = (a.DistanceTo(b), b.DistanceTo(c), c.DistanceTo(a));
            var longest = Mathf.Max(ab, Mathf.Max(bc, ca));
            if (longest <= Fine || depth > 14)
            {
                if ((b - a).Cross(c - a) > 0) (b, c) = (c, b);
                mesh.Triangle(On(a), On(b), On(c), colour);
                return;
            }
            // Always the longest side, so that neighbours agree about where it is cut.
            if (longest == bc) (a, b, c) = (b, c, a);
            else if (longest == ca) (a, b, c) = (c, a, b);
            var middle = (a + b) / 2;
            Cover(a, middle, c, depth + 1);
            Cover(middle, b, c, depth + 1);
        }
        for (var i = 0; i < triangles.Length; i += 3) Cover(outline[triangles[i]], outline[triangles[i + 1]], outline[triangles[i + 2]], 0);
        node.AddChild(new MeshInstance3D { Mesh = mesh.ToMesh(), VisibilityRangeEnd = TerrainView.FarAway, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return new(node, mesh.ToShape());
    }
}

/// <summary>The models and pictures of a pack. Each is read once, however often it stands somewhere.</summary>
internal sealed class PackFileCache(Pack pack)
{
    private readonly Dictionary<string, (Node3D? Model, Aabb Bounds)> _models = [];
    private readonly Dictionary<string, Texture2D?> _pictures = [];

    /// <summary>A new copy of a model, or null if it cannot be used.</summary>
    public Node3D? Model(string? file)
    {
        if (file is null) return null;
        if (!_models.TryGetValue(file, out var known)) known = _models[file] = Load(file);
        return known.Model?.Duplicate() as Node3D;
    }

    public Aabb BoundsOf(string file) => _models[file].Bounds;

    public Texture2D? Picture(string? file)
    {
        if (file is null) return null;
        if (_pictures.TryGetValue(file, out var known)) return known;
        var image = new Image();
        if (Read(file) is { } content)
        {
            var error = System.IO.Path.GetExtension(file) switch
            {
                ".png" => image.LoadPngFromBuffer(content),
                ".jpg" => image.LoadJpgFromBuffer(content),
                _ => image.LoadWebpFromBuffer(content),
            };
            if (error == Error.Ok)
            {
                image.GenerateMipmaps();
                return _pictures[file] = ImageTexture.CreateFromImage(image);
            }
        }
        return _pictures[file] = null;
    }

    /// <summary>Frees the originals of the models.</summary>
    public void Free()
    {
        foreach (var (model, _) in _models.Values) model?.Free();
        _models.Clear();
        _pictures.Clear();
    }

    /// <summary>The content if the file is what it claims to be. The check on GitHub may be older than the game.</summary>
    private byte[]? Read(string file)
    {
        try
        {
            if (!PackChecker.IsFile(file)) return null;
            var content = System.IO.File.ReadAllBytes(pack.FileOf(file));
            if (PackFiles.Problems(file, content).FirstOrDefault() is not { } problem) return content;
            GD.PushWarning($"{pack.Info.Id}: {problem}");
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"{pack.Info.Id}: {e.Message}");
        }
        return null;
    }

    private (Node3D?, Aabb) Load(string file)
    {
        if (Read(file) is not { } content) return default;
        var (document, state) = (new GltfDocument(), new GltfState());
        // Without a folder, so that the model cannot ask for files beside it.
        if (document.AppendFromBuffer(content, "", state) != Error.Ok || document.GenerateScene(state) is not { } scene) return default;
        if (scene is not Node3D model)
        {
            scene.Free();
            return default;
        }
        Aabb? bounds = null;
        void Visit(Node node, Transform3D place)
        {
            foreach (var child in node.GetChildren())
            {
                // Only what can be seen: no cameras, lamps or animations.
                if (child is not Node3D part || child is Camera3D or Light3D)
                {
                    node.RemoveChild(child);
                    child.Free();
                    continue;
                }
                Visit(part, place * part.Transform);
            }
            if (node is not MeshInstance3D { Mesh: { } mesh }) return;
            var box = place * mesh.GetAabb();
            bounds = bounds?.Merge(box) ?? box;
        }
        Visit(model, model.Transform);
        if (bounds is { } all) return (model, all);
        model.Free();
        return default;
    }
}
