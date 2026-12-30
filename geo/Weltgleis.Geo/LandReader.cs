using System.Globalization;
using System.Text.Json;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Geo;

/// <summary>
/// Collects from OpenStreetMap what stands and grows along a route: woods, parks, fields, towns, beaches, buildings and
/// single trees. Where a place has no buildings on the map, it gets some that are made up.
/// </summary>
public sealed class LandReader(double originLatitude, double originLongitude)
{
    // Estimates, all in metres.
    private const double Storey = 3;
    private const double SmallestBuilding = 15;                      // m2
    private const double FromBuildings = 120, BetweenHouses = 24;    // for made up houses
    private const double Village = 200, Hamlet = 90, FromTown = 300; // for places that are only a name on the map
    private const double BetweenTrees = 9;                           // in a row of trees

    private readonly List<(AreaShape Shape, LandCover Cover, double Size)> _areas = [];
    private readonly List<Building> _buildings = [];
    private readonly List<Point> _trees = [];
    private readonly List<(Point At, double Radius)> _places = [];
    private readonly HashSet<(string, long)> _seen = [];

    /// <summary>Adds an Overpass answer with "out geom". What was in an earlier one already is skipped.</summary>
    public void Add(string answer)
    {
        using var document = JsonDocument.Parse(answer);
        foreach (var element in document.RootElement.GetProperty("elements").EnumerateArray())
            if (_seen.Add((OsmImporter.Type(element), element.GetProperty("id").GetInt64()))) Add(element);
    }

    private void Add(JsonElement element)
    {
        Point Project(JsonElement point) => WaterAreas.Project(point, originLatitude, originLongitude);
        string? Tag(string key) => OsmImporter.Tag(element, key);

        if (OsmImporter.Type(element) == "node")
        {
            if (Tag("natural") == "tree") _trees.Add(Project(element));
            else if (Tag("place") is "town" or "village") _places.Add((Project(element), Village));
            else if (Tag("place") is "hamlet") _places.Add((Project(element), Hamlet));
        }
        else if (Tag("building") is { } building)
        {
            if (building is not ("no" or "roof" or "carport" or "bridge" or "ruins" or "construction" or "tent")
                && Tag("location") != "underground" && AreaShape.Read(element, Project) is { } shape)
                AddBuilding(shape, building, Tag);
        }
        else if (Tag("natural") == "tree_row")
        {
            if (element.TryGetProperty("geometry", out var row)) AddRow(row.EnumerateArray().Select(Project).ToList());
        }
        else if (CoverOf(Tag) is { } cover && AreaShape.Read(element, Project) is { } area)
            _areas.Add((area, cover, area.Size()));
    }

    /// <summary>What the tags of an area say about the ground, or null if nothing that can be drawn.</summary>
    private static LandCover? CoverOf(Func<string, string?> tag)
    {
        var woods = tag("leaf_type") switch
        {
            "broadleaved" => LandCover.BroadleafForest,
            "needleleaved" => LandCover.ConiferForest,
            _ => LandCover.MixedForest,
        };
        return tag("natural") switch
        {
            "wood" => woods,
            "scrub" or "shrubbery" => LandCover.Scrub,
            "heath" => LandCover.Heath,
            "wetland" => LandCover.Wetland,
            "grassland" or "fell" => LandCover.Meadow,
            "beach" or "sand" or "dune" or "shoal" => LandCover.Sand,
            "bare_rock" or "scree" or "shingle" => LandCover.Rock,
            _ => (LandCover?)null,
        } ?? tag("landuse") switch
        {
            "forest" => woods,
            "farmland" => LandCover.Field,
            "meadow" or "grass" or "greenfield" or "animal_keeping" => LandCover.Meadow,
            "village_green" or "recreation_ground" or "cemetery" or "greenery" => LandCover.Park,
            "allotments" or "flowerbed" or "plant_nursery" => LandCover.Gardens,
            "orchard" => LandCover.Orchard,
            "vineyard" => LandCover.Vineyard,
            "residential" or "farmyard" or "education" or "religious" => LandCover.Town,
            "industrial" or "commercial" or "retail" or "construction" or "brownfield" or "landfill" or "quarry" or "railway"
                or "garages" or "depot" or "port" => LandCover.Works,
            _ => (LandCover?)null,
        } ?? tag("leisure") switch
        {
            "park" or "golf_course" => LandCover.Park,
            "garden" => LandCover.Gardens,
            "pitch" => LandCover.Meadow,
            _ => (LandCover?)null,
        };
    }

    private void AddRow(List<Point> points)
    {
        var left = 0.0;
        foreach (var (a, b) in points.Zip(points.Skip(1)))
        {
            var length = (b - a).Length;
            for (; left < length; left += BetweenTrees) _trees.Add(a + (b - a) * (left / length));
            left -= length;
        }
    }

    // ---- Buildings

    private void AddBuilding(AreaShape shape, string kind, Func<string, string?> tag)
    {
        var size = shape.Size();
        if (size < SmallestBuilding || Box(shape.Outline) is not var (middle, width, depth, turn)) return;
        // Most buildings are not boxes. One of the same size is a better neighbour than one that holds all corners.
        if (width * depth is var box && size < 0.85 * box)
        {
            var scale = Math.Sqrt(size / box);
            (width, depth) = (width * scale, depth * scale);
        }

        var use = kind switch
        {
            "church" or "cathedral" or "chapel" => BuildingUse.Church,
            "garage" or "garages" or "shed" or "hut" or "allotment_house" or "service" or "greenhouse" or "transformer_tower"
                or "farm_auxiliary" when size < 400 => BuildingUse.Shed,
            "industrial" or "warehouse" or "retail" or "commercial" or "supermarket" or "sports_hall" or "sports_centre" or "hangar"
                or "barn" or "farm_auxiliary" or "greenhouse" or "garages" or "stable" or "cowshed" or "parking" => BuildingUse.Hall,
            "apartments" or "office" or "hotel" or "hospital" or "school" or "university" or "civic" or "public" or "dormitory"
                or "train_station" or "government" => BuildingUse.Block,
            "house" or "detached" or "semidetached_house" or "terrace" or "bungalow" or "farm" or "residential" or "cabin" => BuildingUse.House,
            _ => size < 35 ? BuildingUse.Shed : size < 350 ? BuildingUse.House : size < 1200 ? BuildingUse.Block : BuildingUse.Hall,
        };

        var levels = Number(tag("building:levels"));
        // The same building must not change from one import to the next, so chance comes from where it is.
        var chance = Math.Abs(Math.Round(middle.X * 7.3) + Math.Round(middle.Z * 3.1)) % 10 / 10;
        var flat = tag("roof:shape") is "flat" || use is BuildingUse.Hall || size > 700 && use != BuildingUse.Church
            || tag("roof:shape") is null && use switch { BuildingUse.Shed => chance < 0.7, BuildingUse.Block => chance < 0.5, _ => chance < 0.05 };
        var roof = flat ? 0 : use == BuildingUse.Church ? depth * 0.7 : Math.Min(depth * 0.42, 6);
        // "height" goes to the ridge, "building:levels" to where the roof begins.
        var walls = Number(tag("height")) is { } height ? Math.Max(height - roof, height * 0.5)
            : levels is { } count ? count * Storey + 0.5
            : use switch
            {
                BuildingUse.Shed => 2.6,
                BuildingUse.House => kind == "bungalow" ? 3 : chance < 0.6 ? 2 * Storey : chance < 0.9 ? 3 * Storey : Storey + 0.5,
                BuildingUse.Block => (3 + Math.Floor(chance * 3)) * Storey,
                BuildingUse.Church => 9,
                _ => 7,
            };
        _buildings.Add(new(middle.X, middle.Z, width, depth, turn, Math.Clamp(walls, 2, 300), roof, use));
    }

    private static double? Number(string? text) =>
        double.TryParse(text?.Replace("m", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is > 0 and < 400 ? v : null;

    /// <summary>The smallest box around some points: one of its sides always lies along a side of the outline.</summary>
    private static (Point Middle, double Width, double Depth, double Turn)? Box(IReadOnlyList<Point> outline)
    {
        (Point, double, double, double)? best = null;
        var smallest = double.PositiveInfinity;
        foreach (var (a, b) in outline.Zip(outline.Skip(1)))
        {
            if ((b - a).Length < 0.5) continue;
            var turn = Math.Atan2(b.Z - a.Z, b.X - a.X);
            var (sin, cos) = Math.SinCos(turn);
            var (minU, maxU, minV, maxV) = (double.PositiveInfinity, double.NegativeInfinity, double.PositiveInfinity, double.NegativeInfinity);
            foreach (var p in outline)
            {
                var (u, v) = (p.X * cos + p.Z * sin, p.Z * cos - p.X * sin);
                (minU, maxU, minV, maxV) = (Math.Min(minU, u), Math.Max(maxU, u), Math.Min(minV, v), Math.Max(maxV, v));
            }
            var (width, depth) = (maxU - minU, maxV - minV);
            if (width * depth >= smallest) continue;
            smallest = width * depth;
            var (mu, mv) = ((minU + maxU) / 2, (minV + maxV) / 2);
            var middle = new Point(mu * cos - mv * sin, mu * sin + mv * cos);
            // The ridge runs along the longer side.
            best = width >= depth ? (middle, width, depth, turn) : (middle, depth, width, turn + Math.PI / 2);
        }
        return best;
    }

    // ---- The result

    /// <summary>Puts everything on the grid of a landscape. Far from the tracks nothing is kept.</summary>
    public Scenery Build(NetworkData network, TerrainGrid terrain)
    {
        var cell = Math.Max(10, terrain.Cell);
        var (columns, rows) = ((int)Math.Ceiling((terrain.MaxX - terrain.MinX) / cell), (int)Math.Ceiling((terrain.MaxZ - terrain.MinZ) / cell));
        var cover = new LandCover[columns * rows];
        void Paint(AreaShape shape, LandCover kind) => shape.Fill(terrain.MinX + cell / 2, terrain.MinZ + cell / 2, cell, columns, rows,
            (column, row) => cover[row * columns + column] = kind);
        // The smaller an area, the more it says about the place: a wood in a park, a park in a town.
        foreach (var (shape, kind, _) in _areas.OrderByDescending(a => a.Size)) Paint(shape, kind);
        LandCover At(Point p) => (int)Math.Floor((p.X - terrain.MinX) / cell) is var c && (int)Math.Floor((p.Z - terrain.MinZ) / cell) is var r
            && c >= 0 && r >= 0 && c < columns && r < rows ? cover[r * columns + c] : LandCover.Unknown;

        const double block = 100;
        var near = HeightImporter.Corridor(network, KeptBeside).ToHashSet();
        bool IsNear(Point p) => near.Contains(((int)Math.Floor(p.X / block), (int)Math.Floor(p.Z / block)));

        var buildings = _buildings.Where(b => IsNear(new(b.X, b.Z))).ToList();
        var taken = buildings.Select(b => CoarseCell(new(b.X, b.Z))).ToHashSet();
        bool HasBuildings(Point p)
        {
            var (x, z) = CoarseCell(p);
            var reach = (int)(FromBuildings / Coarse);
            for (var dx = -reach; dx <= reach; dx++)
                for (var dz = -reach; dz <= reach; dz++)
                    if (taken.Contains((x + dx, z + dz))) return true;
            return false;
        }

        // Villages that are neither drawn as an area nor as buildings.
        foreach (var (at, radius) in _places)
        {
            if (HasBuildings(at) || Around(at, FromTown).Any(p => At(p) == LandCover.Town)) continue;
            foreach (var p in Around(at, radius))
                if (At(p) is LandCover.Unknown or LandCover.Meadow or LandCover.Field
                    && (int)Math.Floor((p.X - terrain.MinX) / cell) is var c && (int)Math.Floor((p.Z - terrain.MinZ) / cell) is var r
                    && c >= 0 && r >= 0 && c < columns && r < rows)
                    cover[r * columns + c] = LandCover.Town;
        }

        // Towns without buildings.
        foreach (var (bx, bz) in near)
            for (var column = (int)Math.Ceiling(bx * block / BetweenHouses); column * BetweenHouses < (bx + 1) * block; column++)
                for (var row = (int)Math.Ceiling(bz * block / BetweenHouses); row * BetweenHouses < (bz + 1) * block; row++)
                {
                    var place = new Point(column * BetweenHouses, row * BetweenHouses);
                    if (At(place) != LandCover.Town || terrain.IsWater(place.X, place.Z) || HasBuildings(place)) continue;
                    // Every fourth place stays free; neighbours face the same way, as along a street.
                    var chance = Planting.Random(column, row, 10);
                    if (chance < 0.25) continue;
                    var street = Planting.Random((int)Math.Floor(place.X / 150), (int)Math.Floor(place.Z / 150), 11) * Math.PI;
                    buildings.Add(new(place.X, place.Z, 10 + 4 * chance, 9, street, chance < 0.7 ? 2 * Storey : Storey + 0.5, 3.8, BuildingUse.House));
                }

        return new Scenery(terrain.MinX, terrain.MinZ, cell, columns, rows, cover, buildings, _trees.Where(IsNear).ToList());

        IEnumerable<Point> Around(Point at, double radius)
        {
            for (var x = -radius; x <= radius; x += cell)
                for (var z = -radius; z <= radius; z += cell)
                    if (x * x + z * z <= radius * radius) yield return new(at.X + x, at.Z + z);
        }
    }

    private const double KeptBeside = 900; // m beside the tracks, as far as the game builds its landscape
    private const double Coarse = 40;
    private static (int, int) CoarseCell(Point p) => ((int)Math.Floor(p.X / Coarse), (int)Math.Floor(p.Z / Coarse));
}
