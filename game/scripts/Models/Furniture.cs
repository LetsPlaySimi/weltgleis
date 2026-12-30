using System;
using Godot;

namespace Weltgleis.Game.Models;

/// <summary>What stands on platforms. The station and the editor use the same. Sizes are estimates from photos.</summary>
internal static class Furniture
{
    public static readonly Color RoofSheet = new(0.5f, 0.52f, 0.52f), Frame = new(0.42f, 0.45f, 0.47f), SeatWood = new(0.5f, 0.36f, 0.22f);

    private static StandardMaterial3D? _pane;

    /// <summary>Glass that things can be seen through.</summary>
    public static StandardMaterial3D Pane => _pane ??= new()
    {
        AlbedoColor = new Color(0.72f, 0.82f, 0.82f, 0.22f),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        Roughness = 0.06f,
        MetallicSpecular = 0.6f,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>Glass in a frame of steel, with a bench. Local X runs along the back.</summary>
    /// <param name="open">1 or -1, the side of local Z that is open.</param>
    public static void Shelter(ModelBuilder to, ModelBuilder glass, int open, float length, float depth, float height, Color roof)
    {
        var back = -depth / 2 * open;
        to.Use(Mat.Paint, Frame, 0.35f);
        var panes = Math.Max(1, Mathf.RoundToInt(length / 1.35f));
        for (var i = 0; i <= panes; i++) to.Box(new Vector3(-length / 2 + length * i / panes, height / 2, back), new Vector3(0.06f, height, 0.06f), 0.005f);
        foreach (var x in new[] { -length / 2, length / 2 }) to.Box(new Vector3(x, height / 2, -back), new Vector3(0.06f, height, 0.06f), 0.005f);
        foreach (var y in new[] { 0.18f, height - 0.04f })
        {
            to.Box(new Vector3(0, y, back), new Vector3(length, 0.05f, 0.05f), 0.004f);
            foreach (var x in new[] { -length / 2, length / 2 }) to.Box(new Vector3(x, y, 0), new Vector3(0.05f, 0.05f, depth), 0.004f);
        }
        to.Use(Mat.Zinc, roof, 0.2f);
        to.Box(new Vector3(0, height + 0.06f, 0), new Vector3(length + 0.4f, 0.1f, depth + 0.5f), 0.012f);
        if (length > 1.6f)
        {
            var place = to.Place;
            to.Place = place * new Transform3D(new Basis(Vector3.Up, open > 0 ? 0 : Mathf.Pi), new Vector3(-0.1f * length, 0, back + 0.27f * open));
            Bench(to, 0.65f * length, SeatWood, rest: false);
            to.Place = place;
        }
        glass.Box(new Vector3(0, height / 2 + 0.07f, back), new Vector3(length - 0.06f, height - 0.28f, 0.01f));
        foreach (var x in new[] { -length / 2, length / 2 }) glass.Box(new Vector3(x, height / 2 + 0.07f, 0), new Vector3(0.01f, height - 0.28f, depth - 0.06f));
    }

    /// <summary>Boards on brackets of steel. The front is towards local Z.</summary>
    /// <param name="rest">Whether there is something to lean on.</param>
    public static void Bench(ModelBuilder to, float length, Color wood, bool rest)
    {
        to.Use(Mat.Wood, wood);
        foreach (var z in new[] { -0.13f, 0, 0.13f }) to.Box(new Vector3(0, 0.46f, z), new Vector3(length, 0.035f, 0.11f), 0.006f);
        if (rest)
            foreach (var y in new[] { 0.66f, 0.82f }) to.Box(new Vector3(0, y, -0.23f), new Vector3(length, 0.11f, 0.03f), 0.006f);
        to.Use(Mat.Zinc, Frame, 0.3f);
        foreach (var side in new[] { -1, 1 })
        {
            var x = side * Math.Max(length / 2 - 0.25f, 0.1f);
            to.Box(new Vector3(x, 0.42f, -0.01f), new Vector3(0.05f, 0.04f, 0.42f), 0.004f);
            to.Box(new Vector3(x, 0.21f, -0.01f), new Vector3(0.05f, 0.42f, 0.05f), 0.004f);
            if (rest) to.Box(new Vector3(x, 0.64f, -0.26f), new Vector3(0.05f, 0.48f, 0.03f), 0.004f);
        }
    }
}
