using System;
using System.Collections.Generic;
using Godot;

namespace Weltgleis.Game.Spikes;

/// <summary>Procedural geometry for the graphics probe.</summary>
static class Meshes
{
    /// <summary>Extrudes a cross-section (x = sideways, y = up) along a path. UVs are in metres.</summary>
    public static ArrayMesh Extrude(Vector2[] profile, Func<float, (Vector3 Position, Vector3 Right)> path,
        float from, float to, float step, Material material)
    {
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        var rows = (int)Math.Ceiling((to - from) / step) + 1;
        var around = 0f;
        for (var edge = 0; edge + 1 < profile.Length; edge++)
        {
            var a = profile[edge];
            var b = profile[edge + 1];
            var direction = (b - a).Normalized();
            var width = a.DistanceTo(b);
            var first = edge * rows * 2;
            for (var row = 0; row < rows; row++)
            {
                var s = Math.Min(from + row * step, to);
                var (position, right) = path(s);
                var normal = (right * -direction.Y + Vector3.Up * direction.X).Normalized();
                foreach (var (point, u) in new[] { (a, around), (b, around + width) })
                {
                    surface.SetNormal(normal);
                    surface.SetUV(new Vector2(u, s));
                    surface.AddVertex(position + right * point.X + Vector3.Up * point.Y);
                }
            }
            for (var row = 0; row + 1 < rows; row++)
            {
                var i = first + row * 2;
                foreach (var index in new[] { i, i + 2, i + 1, i + 1, i + 2, i + 3 }) surface.AddIndex(index);
            }
            around += width;
        }
        surface.GenerateTangents();
        surface.SetMaterial(material);
        return surface.Commit();
    }

    /// <summary>Three upright planes at 60 degrees, one metre high, standing on the origin.</summary>
    public static ArrayMesh TreeCard(Material[] views)
    {
        var mesh = new ArrayMesh();
        for (var view = 0; view < views.Length; view++)
        {
            var angle = Mathf.DegToRad(view * 60f);
            var right = new Vector3(Mathf.Cos(angle), 0, -Mathf.Sin(angle)) * 0.5f;
            var surface = new SurfaceTool();
            surface.Begin(Mesh.PrimitiveType.Triangles);
            (Vector3 Position, Vector2 Uv)[] corners =
            [
                (-right, new(0, 1)), (-right + Vector3.Up, new(0, 0)),
                (right + Vector3.Up, new(1, 0)), (right, new(1, 1)),
            ];
            foreach (var i in new[] { 0, 1, 2, 0, 2, 3 })
            {
                surface.SetUV(corners[i].Uv);
                surface.SetNormal(Vector3.Up);
                surface.AddVertex(corners[i].Position);
            }
            surface.SetMaterial(views[view]);
            surface.Commit(mesh);
        }
        return mesh;
    }

    /// <summary>A clump of thin curved blades.</summary>
    public static ArrayMesh GrassClump(Random random, Material material)
    {
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (var blade = 0; blade < 10; blade++)
        {
            var root = new Vector3((float)random.NextDouble() - 0.5f, 0, (float)random.NextDouble() - 0.5f) * 0.5f;
            var angle = (float)random.NextDouble() * Mathf.Tau;
            var side = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * 0.012f;
            var lean = new Vector3(-side.Z, 0, side.X) * (4 + (float)random.NextDouble() * 10);
            var height = 0.12f + (float)random.NextDouble() * 0.25f;
            var middle = root + lean * 0.35f + Vector3.Up * height * 0.65f;
            var tip = root + lean + Vector3.Up * height;
            (Vector3, float)[] points =
            [
                (root - side, 0), (root + side, 0), (middle + side * 0.6f, 0.65f),
                (root - side, 0), (middle + side * 0.6f, 0.65f), (middle - side * 0.6f, 0.65f),
                (middle - side * 0.6f, 0.65f), (middle + side * 0.6f, 0.65f), (tip, 1),
            ];
            foreach (var (position, up) in points)
            {
                surface.SetUV(new Vector2(0, up));
                surface.SetNormal(Vector3.Up);
                surface.AddVertex(position);
            }
        }
        surface.SetMaterial(material);
        return surface.Commit();
    }

    public static MultiMeshInstance3D Instances(Mesh mesh, IReadOnlyList<Transform3D> transforms,
        IReadOnlyList<Color>? tints = null)
    {
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = tints is not null,
            Mesh = mesh,
            InstanceCount = transforms.Count,
        };
        for (var i = 0; i < transforms.Count; i++)
        {
            multi.SetInstanceTransform(i, transforms[i]);
            if (tints is not null) multi.SetInstanceColor(i, tints[i]);
        }
        return new MultiMeshInstance3D { Multimesh = multi };
    }
}
