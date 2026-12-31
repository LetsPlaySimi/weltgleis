using System;
using Godot;

namespace Weltgleis.Game;

/// <summary>
/// Hands arrays to the engine and holds on to them until it has read them. The bindings of Godot 4.8 do not: if C# collects its
/// garbage at the wrong moment, the engine reads memory that is already free, and the game crashes. That also happens to the empty
/// collections that the bindings make for arguments that are left out, so all of them are given here.
/// </summary>
internal static class MeshArrays
{
    /// <summary>Adds triangles to a mesh. Use this instead of <see cref="ArrayMesh.AddSurfaceFromArrays"/>.</summary>
    public static void AddTriangles(this ArrayMesh mesh, Godot.Collections.Array arrays, Mesh.ArrayFormat flags = 0)
    {
        var (shapes, levels) = (new Godot.Collections.Array<Godot.Collections.Array>(), new Godot.Collections.Dictionary());
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes, levels, flags);
        GC.KeepAlive(arrays);
        GC.KeepAlive(shapes);
        GC.KeepAlive(levels);
    }

    /// <summary>The mesh with simpler versions for the distance.</summary>
    public static ArrayMesh WithDistance(ArrayMesh mesh)
    {
        var importer = ImporterMesh.FromMesh(mesh);
        var bones = new Godot.Collections.Array();
        importer.GenerateLods(60, 25, bones);
        GC.KeepAlive(bones);
        return importer.GetMesh() ?? mesh;
    }
}
