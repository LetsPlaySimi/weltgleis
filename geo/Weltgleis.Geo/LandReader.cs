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
    private readonly List<Road> _roads = [];
    private readonly List<(AreaShape? Shape, List<Point> Line, double Width, string Tracks, double Height, bool? Covered)> _platforms = [];
    private readonly List<AreaShape> _roofs = [];
    private readonly List<(Point At, string Code)> _countries = [];

    /// <summary>Adds an Overpass answer with "out geom". What was in an earlier one already is skipped.</summary>
    public void Add(string answer)
    {
        using var document = JsonDocument.Parse(answer);
        Point? station = null;
        foreach (var element in document.RootElement.GetProperty("elements").EnumerateArray())
        {
            // The country of a station comes right after it, and the same one many times.
            if (OsmImporter.Type(element) == "country")
            {
                if (station is { } at && OsmImporter.Tag(element, "ISO3166-1") is { Length: 2 } code) _countries.Add((at, code));
                continue;
            }
            station = OsmImporter.Type(element) == "node" && OsmImporter.Tag(element, "railway") is "station" or "halt"
                ? WaterAreas.Project(element, originLatitude, originLongitude) : null;
            if (_seen.Add((OsmImporter.Type(element), element.GetProperty("id").GetInt64()))) Add(element);
        }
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
        else if (Tag("railway") == "platform" || Tag("public_transport") == "platform" && Tag("train") == "yes")
        {
            var line = element.TryGetProperty("geometry", out var course) ? course.EnumerateArray().Select(Project).ToList() : [];
            _platforms.Add((AreaShape.Read(element, Project), line, Number(Tag("width")) ?? LinePlatform, Tag("ref") ?? Tag("local_ref") ?? "",
                Number(Tag("height")) is < 1.5 and var height ? height : 0,
                Tag("covered") switch { null => (bool?)null, "no" => false, _ => true }));
        }
        else if (Tag("highway") is { } highway) AddRoad(element, highway, Tag, Project);
        else if (Tag("building") is { } building)
        {
            if (building is "roof" or "train_station" && AreaShape.Read(element, Project) is { } roof) _roofs.Add(roof);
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

    // ---- Roads and platforms

    private void AddRoad(JsonElement way, string kind, Func<string, string?> tag, Func<JsonElement, Point> project)
    {
        if (kind is "platform" or "corridor" or "construction" or "proposed" or "abandoned" or "razed" or "elevator" or "bus_stop"
                or "raceway" or "via_ferrata" or "no"
            || tag("tunnel") is not (null or "no") || tag("indoor") is not (null or "no") || tag("footway") is "sidewalk" or "crossing"
            || !way.TryGetProperty("geometry", out var geometry)) return;
        if (tag("area") == "yes")
        {
            if (AreaShape.Read(way, project) is { } square) _areas.Add((square, LandCover.Works, square.Size()));
            return;
        }
        var course = geometry.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object).Select(project).ToList();
        if (course.Count < 2) return;
        var surface = kind is "path" or "footway" or "steps" or "bridleway" or "cycleway" ? RoadSurface.Path
            : CrossingReader.IsUnpaved(way, kind) ? RoadSurface.Gravel : RoadSurface.Asphalt;
        _roads.Add(new(course, CrossingReader.Width(way, kind), surface, tag("bridge") is not (null or "no")));
    }

    /// <summary>
    /// Bridges are often cut into several ways, some of them above the tracks. Put together again, both ends stand on
    /// solid ground.
    /// </summary>
    private static List<Road> JoinBridges(IEnumerable<Road> roads)
    {
        var (result, bridges) = (new List<Road>(), new LinkedList<Road>());
        foreach (var road in roads)
        {
            if (road.Bridge) bridges.AddLast(road);
            else result.Add(road);
        }
        static bool Same(Point a, Point b) => (a - b).Length < 0.05;
        while (bridges.First is { } first)
        {
            bridges.RemoveFirst();
            var course = first.Value.Course.ToList();
            var width = first.Value.Width;
            for (var grown = true; grown;)
            {
                grown = false;
                for (var node = bridges.First; node is not null && !grown; node = node.Next)
                {
                    var other = node.Value.Course;
                    // A path beside the road is a bridge of its own, also when they meet at the end.
                    if (Math.Abs(node.Value.Width - width) > 2.5) continue;
                    if (Same(course[^1], other[0])) course.AddRange(other.Skip(1));
                    else if (Same(course[^1], other[^1])) course.AddRange(other.Reverse().Skip(1));
                    else if (Same(course[0], other[^1])) course.InsertRange(0, other.SkipLast(1));
                    else if (Same(course[0], other[0])) course.InsertRange(0, other.Skip(1).Reverse());
                    else continue;
                    bridges.Remove(node);
                    grown = true;
                }
            }
            result.Add(first.Value with { Course = course });
        }
        return result;
    }

    private IEnumerable<Road> RoadsNear(Func<Point, bool> isNear)
    {
        foreach (var road in JoinBridges(_roads))
        {
            if (road.Bridge)
            {
                if (road.Course.Any(isNear)) yield return road;
                continue;
            }
            // Long roads are kept only as far as they stay near the line.
            var piece = new List<Point>();
            foreach (var (a, b) in road.Course.Zip(road.Course.Skip(1)))
            {
                var steps = (int)Math.Ceiling((b - a).Length / 50);
                for (var i = 0; i < steps; i++)
                {
                    var (from, to) = (a + (b - a) * ((double)i / steps), a + (b - a) * ((i + 1.0) / steps));
                    if (isNear(from) || isNear(to))
                    {
                        if (piece.Count == 0) piece.Add(from);
                        // Straight on, the point before is not needed.
                        else if (i > 0 && piece.Count > 1) piece.RemoveAt(piece.Count - 1);
                        piece.Add(to);
                    }
                    else if (piece.Count > 0)
                    {
                        yield return road with { Course = piece };
                        piece = [];
                    }
                }
            }
            if (piece.Count > 1) yield return road with { Course = piece };
        }
    }

    private List<Platform> Platforms(NetworkData network, Func<Point, bool> isNear)
    {
        var found = new List<(List<(Point Left, Point Right)> Cuts, string Station, string Tracks, double Height, bool? Covered)>();
        foreach (var (shape, line, width, tracks, height, covered) in _platforms)
        {
            var cuts = shape is not null && Box(shape.Outline) is var (_, _, _, turn) ? shape.CutsAlong(turn, PlatformStep, Stairs)
                : shape is null && line.Count > 1 ? Widen(line, width) : [];
            if (cuts.Count < 2 || !cuts.Any(c => isNear(c.Left))) continue;
            var middle = cuts[cuts.Count / 2].Left;
            var station = network.Stations.Select(s => (s.Name, Away: (new Point(s.X, s.Z) - middle).Length))
                .Where(s => s.Away < StationReach).OrderBy(s => s.Away).Select(s => s.Name).FirstOrDefault() ?? "";
            found.Add((cuts, station, tracks, height, covered));
        }
        return found.Select(p =>
        {
            var (from, to) = (0.0, 0.0);
            var under = Enumerable.Range(0, p.Cuts.Count).Where(i => (p.Cuts[i].Left + p.Cuts[i].Right) * 0.5 is var m && _roofs.Any(r => r.Contains(m))).ToList();
            var large = found.Count(o => o.Station == p.Station) >= LargeStation && p.Cuts.Count * PlatformStep > 150;
            if (p.Covered == false) (from, to) = (0, 0);
            else if (under.Count > 1) (from, to) = ((double)under[0] / (p.Cuts.Count - 1), (double)under[^1] / (p.Cuts.Count - 1));
            else if (p.Covered == true || large) (from, to) = p.Cuts.Count * PlatformStep < 80 ? (0, 1) : (0.25, 0.75);
            var at = p.Cuts[p.Cuts.Count / 2].Left;
            var country = _countries.Count == 0 ? "" : _countries.MinBy(c => (c.At - at).Length).Code;
            return new Platform(p.Station, p.Tracks, country, p.Height, from, to, p.Cuts.Select(c => c.Left).ToList(), p.Cuts.Select(c => c.Right).ToList());
        }).ToList();
    }

    /// <summary>A platform that is only a line on the map.</summary>
    private static List<(Point Left, Point Right)> Widen(List<Point> line, double width)
    {
        var result = new List<(Point, Point)>();
        foreach (var (a, b) in line.Zip(line.Skip(1)))
        {
            var length = (b - a).Length;
            if (length < 0.5) continue;
            var forward = (b - a) * (1 / length);
            var side = new Point(-forward.Z, forward.X) * (width / 2);
            var steps = (int)Math.Ceiling(length / PlatformStep);
            for (var i = result.Count == 0 ? 0 : 1; i <= steps; i++)
                if (a + (b - a) * ((double)i / steps) is var p) result.Add((p - side, p + side));
        }
        return result;
    }

    private const double PlatformStep = 5, LinePlatform = 3, Stairs = 8; // m, stairs down are holes in a platform
    private const double StationReach = 700;                 // m from a platform to the point of its station
    private const int LargeStation = 3;                      // with so many platforms, some roof is likely (estimate)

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
        var beside = HeightImporter.Corridor(network, RoadsBeside).ToHashSet();
        static (int, int) BlockOf(Point p) => ((int)Math.Floor(p.X / block), (int)Math.Floor(p.Z / block));
        bool IsNear(Point p) => near.Contains(BlockOf(p));
        bool IsBeside(Point p) => beside.Contains(BlockOf(p));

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

        return new Scenery(terrain.MinX, terrain.MinZ, cell, columns, rows, cover, buildings, _trees.Where(IsNear).ToList())
        {
            Roads = RoadsNear(IsBeside).ToList(),
            Platforms = Platforms(network, IsBeside),
        };

        IEnumerable<Point> Around(Point at, double radius)
        {
            for (var x = -radius; x <= radius; x += cell)
                for (var z = -radius; z <= radius; z += cell)
                    if (x * x + z * z <= radius * radius) yield return new(at.X + x, at.Z + z);
        }
    }

    private const double KeptBeside = 900; // m beside the tracks, as far as the game builds its landscape
    private const double RoadsBeside = 300; // m, further away houses and trees hide them
    private const double Coarse = 40;
    private static (int, int) CoarseCell(Point p) => ((int)Math.Floor(p.X / Coarse), (int)Math.Floor(p.Z / Coarse));
}
