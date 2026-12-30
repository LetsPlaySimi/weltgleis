using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Terrain;

namespace Weltgleis.Game;

/// <summary>
/// Platforms with a roof or a shelter, and in countries that have a style for it signs with the name of the station. In the plain look
/// they are blocks; StationView.Detailed.cs has the other one.
/// </summary>
public partial class StationView : Node3D
{
    // All in metres. Estimates.
    private const float SeenFrom = 2500, SignsSeenFrom = 500;
    private const float BelowRails = 1, LineFromEdge = 0.8f, LineWidth = 0.12f;
    /// <summary>From the surface of the platform to the underside of the roof.</summary>
    internal const float RoofHeight = 3.5f;
    private const float RoofThickness = 0.25f, RoofInset = 0.4f;
    private const double BetweenPosts = 15, BetweenSigns = 60, ShelterFrom = 30;
    private const float SignMiddle = 2.7f, SignHeight = 0.62f, SignThickness = 0.08f, TextHeight = 0.34f;

    private static readonly Color Paving = new(0.52f, 0.51f, 0.49f), Concrete = new(0.6f, 0.59f, 0.56f), Line = new(0.92f, 0.92f, 0.9f);
    private static readonly Color Roof = new(0.4f, 0.42f, 0.44f), Steel = new(0.36f, 0.39f, 0.42f), Glass = new(0.55f, 0.65f, 0.68f);

    private readonly IReadOnlyList<StationStyle> _styles;
    // Platforms that have a roof somewhere. The map often cuts one into several.
    private readonly HashSet<(string, string)> _covered;

    public StationView(IReadOnlyList<PlatformPiece> platforms, IReadOnlyList<StationStyle> styles, GeoFrame frame)
    {
        (_styles, _frame) = (styles, frame);
        _covered = platforms.Where(p => p.Covered.Contains(true)).Select(p => (p.Platform.Station, p.Platform.Tracks)).ToHashSet();
        foreach (var piece in platforms)
            if (Graphics.Current.Platforms) AddDetailed(piece);
            else Add(piece);
    }

    /// <summary>Height of a platform above the rails.</summary>
    internal static double SurfaceHeight(Platform platform, StationStyle style) => platform.Height > 0 ? platform.Height : style.PlatformHeight;

    private void Add(PlatformPiece piece)
    {
        var (platform, cuts) = (piece.Platform, piece.Cuts);
        var style = StationStyle.For(platform.Country, _styles);
        var height = SurfaceHeight(platform, style);
        var centre = cuts[cuts.Count / 2].Middle;
        var site = new Node3D { Position = new Vector3((float)centre.X, 0, (float)centre.Z) };
        AddChild(site);
        var mesh = new SceneryMesh.Builder();

        // Across is 0 at the left edge and 1 at the right one, up is measured from the surface of the platform.
        Vector3 At(PlatformCut cut, double across, double up)
        {
            var p = cut.Left + (cut.Right - cut.Left) * across;
            return new((float)(p.X - centre.X), (float)(cut.LeftHeight + (cut.RightHeight - cut.LeftHeight) * across + height + up), (float)(p.Z - centre.Z));
        }
        // A bar between two cuts, given by its left and right side and its lower and upper face at both ends.
        void Bar(PlatformCut a, PlatformCut b, double leftA, double rightA, double leftB, double rightB, double low, double high,
            Color top, Color sides, bool start, bool end)
        {
            mesh.Quad(At(a, leftA, high), At(a, rightA, high), At(b, rightB, high), At(b, leftB, high), top);
            mesh.Quad(At(a, rightA, low), At(a, leftA, low), At(b, leftB, low), At(b, rightB, low), sides);
            mesh.Quad(At(a, leftA, low), At(a, leftA, high), At(b, leftB, high), At(b, leftB, low), sides);
            mesh.Quad(At(b, rightB, low), At(b, rightB, high), At(a, rightA, high), At(a, rightA, low), sides);
            if (start) mesh.Quad(At(a, leftA, low), At(a, rightA, low), At(a, rightA, high), At(a, leftA, high), sides);
            if (end) mesh.Quad(At(b, rightB, low), At(b, leftB, low), At(b, leftB, high), At(b, rightB, high), sides);
        }

        var along = new double[cuts.Count];
        for (var i = 1; i < cuts.Count; i++)
        {
            var (a, b) = (cuts[i - 1], cuts[i]);
            along[i] = along[i - 1] + (b.Middle - a.Middle).Length;
            Bar(a, b, 0, 1, 0, 1, -height - BelowRails, 0, Paving, Concrete, i == 1, i == cuts.Count - 1);
            foreach (var (track, right) in new[] { (a.LeftTrack && b.LeftTrack, false), (a.RightTrack && b.RightTrack, true) })
            {
                if (!track || Math.Min(a.Width, b.Width) < 2) continue;
                double From(PlatformCut c, double metres) => right ? 1 - metres / c.Width : metres / c.Width;
                var (outer, inner) = right ? (LineFromEdge + LineWidth, LineFromEdge) : (LineFromEdge, LineFromEdge + LineWidth);
                mesh.Quad(At(a, From(a, outer), 0.01), At(a, From(a, inner), 0.01), At(b, From(b, inner), 0.01), At(b, From(b, outer), 0.01), Line);
            }
            if (!piece.Covered[i - 1] || !piece.Covered[i]) continue;
            double Inset(PlatformCut c) => Math.Min(0.4, RoofInset / c.Width);
            Bar(a, b, Inset(a), 1 - Inset(a), Inset(b), 1 - Inset(b), RoofHeight, RoofHeight + RoofThickness, Roof, Roof,
                i == 1 || !piece.Covered[i - 2], i == cuts.Count - 1 || !piece.Covered[i + 1]);
        }
        var length = along[^1];

        // Something standing at a distance along the platform. Local X runs along it, Z across it to the right.
        (PlatformCut Cut, Transform3D Place) Stand(double distance, double across)
        {
            var i = Math.Clamp(Array.FindIndex(along, s => s >= distance), 1, cuts.Count - 1);
            var cut = distance - along[i - 1] < along[i] - distance ? cuts[i - 1] : cuts[i];
            var direction = cuts[i].Middle - cuts[i - 1].Middle;
            return (cut, new Transform3D(new Basis(Vector3.Up, (float)Math.Atan2(-direction.Z, direction.X)), At(cut, across, 0)));
        }

        for (var s = BetweenPosts / 2; s < length; s += BetweenPosts)
        {
            var i = Math.Clamp(Array.FindIndex(along, a => a >= s), 0, cuts.Count - 1);
            if (piece.Covered[i]) mesh.Box(Stand(s, 0.5).Place, new Vector3(0, RoofHeight / 2, 0), new Vector3(0.3f, RoofHeight, 0.3f), Steel);
        }

        // Things to look at stand in the middle of an island platform and at the back of one with a single track.
        double Back(PlatformCut cut, double metres) => cut.LeftTrack == cut.RightTrack ? 0.5
            : cut.LeftTrack ? Math.Max(0.5, 1 - metres / cut.Width) : Math.Min(0.5, metres / cut.Width);
        if (!_covered.Contains((platform.Station, platform.Tracks)) && length > ShelterFrom)
        {
            var (cut, _) = Stand(length * 0.4, 0.5);
            // The open side is towards the track.
            var open = cut.RightTrack ? 1 : -1;
            var (_, place) = Stand(length * 0.4, Back(cut, 1.1));
            mesh.Box(place, new Vector3(0, 1.2f, -0.65f * open), new Vector3(4, 2.4f, 0.08f), Glass);
            foreach (var end in new[] { -2, 2 }) mesh.Box(place, new Vector3(end, 1.2f, 0), new Vector3(0.08f, 2.4f, 1.3f), Glass);
            mesh.Box(place, new Vector3(0, 2.45f, 0), new Vector3(4.4f, 0.12f, 1.8f), Roof);
        }

        if (style.Sign is { } sign && platform.Station.Length > 0)
        {
            var count = Math.Max(1, (int)Math.Round(length / BetweenSigns));
            for (var i = 0; i < count; i++)
            {
                var distance = length * (i + 0.5) / count;
                var (cut, _) = Stand(distance, 0.5);
                AddSign(site, mesh, Stand(distance, Back(cut, 0.4)).Place, platform, sign);
            }
        }
        site.AddChild(new MeshInstance3D { Mesh = mesh.ToMesh(), VisibilityRangeEnd = Graphics.Seen(SeenFrom) });
    }

    private static void AddSign(Node3D site, SceneryMesh.Builder mesh, Transform3D place, Platform platform, SignStyle style)
    {
        var width = 0f;
        AddWords(site, place, platform, style, (middle, size, background) =>
        {
            mesh.Box(place, new Vector3(0, middle, 0), new Vector3(size.X, size.Y, SignThickness), background);
            if (width == 0) width = size.X; // the name comes first
        });
        foreach (var side in new[] { -1, 1 })
            mesh.Box(place, new Vector3(side * (width / 2 - 0.15f), SignMiddle / 2, 0), new Vector3(0.07f, SignMiddle, 0.07f), Steel);
    }

    /// <summary>The name of the station and the numbers of the tracks. The boards behind them are for others to draw.</summary>
    /// <param name="board">Called with the middle, the size and the colour of each.</param>
    private static void AddWords(Node3D site, Transform3D place, Platform platform, SignStyle style, Action<float, Vector2, Color> board)
    {
        const int fontSize = 64;
        var font = ThemeDB.FallbackFont;
        var pixel = TextHeight / font.GetAscent(fontSize) * 1.35f;
        var width = font.GetStringSize(platform.Station, fontSize: fontSize).X * pixel + 0.5f;
        var (background, text) = (new Color(style.Background), new Color(style.Text));

        void Board(string words, float middle, Vector2 size)
        {
            board(middle, size, background);
            foreach (var side in new[] { 1, -1 })
                site.AddChild(new Label3D
                {
                    Text = words,
                    Transform = place * new Transform3D(new Basis(Vector3.Up, side > 0 ? 0 : Mathf.Pi), new Vector3(0, middle, side * (SignThickness / 2 + 0.01f))),
                    FontSize = fontSize,
                    PixelSize = pixel,
                    Modulate = text,
                    OutlineSize = 0,
                    DoubleSided = false,
                    VisibilityRangeEnd = SignsSeenFrom,
                });
        }

        Board(platform.Station, SignMiddle, new Vector2(width, SignHeight));
        // The numbers of the tracks, for example "6 | 7".
        if (platform.Tracks.Length is > 0 and < 8)
        {
            var numbers = platform.Tracks.Replace(" ", "").Replace(";", " | ");
            Board(numbers, SignMiddle + SignHeight + 0.04f, new Vector2(font.GetStringSize(numbers, fontSize: fontSize).X * pixel + 0.3f, SignHeight - 0.08f));
        }
    }
}
