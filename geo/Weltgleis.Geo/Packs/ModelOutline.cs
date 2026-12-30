using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace Weltgleis.Geo.Packs;

/// <summary>What can be read from a binary glTF file without drawing it. Only for files without <see cref="PackFiles.Problems"/>.</summary>
/// <param name="Nodes">The names of all nodes that belong to the scene.</param>
/// <param name="Materials">The names of all materials.</param>
/// <param name="Low">The smallest coordinates of everything in the scene, in metres.</param>
/// <param name="High">The largest ones.</param>
public sealed record ModelOutline(IReadOnlyList<string> Nodes, IReadOnlyList<string> Materials, Vector3 Low, Vector3 High)
{
    private const int Deepest = 100;

    public static ModelOutline Read(byte[] content)
    {
        using var document = JsonDocument.Parse(content.AsMemory(20, BinaryPrimitives.ReadInt32LittleEndian(content.AsSpan(12))));
        var root = document.RootElement;
        JsonElement[] List(string key) => root.TryGetProperty(key, out var list) ? [.. list.EnumerateArray()] : [];
        var (nodes, meshes, accessors, scenes) = (List("nodes"), List("meshes"), List("accessors"), List("scenes"));
        static string Name(JsonElement e) => e.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "";

        var names = new List<string>();
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        void Visit(int index, Matrix4x4 parent, int depth)
        {
            if (depth > Deepest) throw new JsonException("The nodes are nested too deeply.");
            var node = nodes[index];
            names.Add(Name(node));
            var place = Local(node) * parent;
            if (node.TryGetProperty("mesh", out var mesh))
                foreach (var part in meshes[mesh.GetInt32()].GetProperty("primitives").EnumerateArray())
                {
                    var positions = accessors[part.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                    var (min, max) = (Three(positions.GetProperty("min")), Three(positions.GetProperty("max")));
                    for (var corner = 0; corner < 8; corner++)
                    {
                        var point = Vector3.Transform(new((corner & 1) == 0 ? min.X : max.X, (corner & 2) == 0 ? min.Y : max.Y, (corner & 4) == 0 ? min.Z : max.Z), place);
                        (low, high) = (Vector3.Min(low, point), Vector3.Max(high, point));
                    }
                }
            if (node.TryGetProperty("children", out var children))
                foreach (var child in children.EnumerateArray()) Visit(child.GetInt32(), place, depth + 1);
        }
        if (scenes.Length > 0 && scenes[root.TryGetProperty("scene", out var chosen) ? chosen.GetInt32() : 0].TryGetProperty("nodes", out var tops))
            foreach (var top in tops.EnumerateArray()) Visit(top.GetInt32(), Matrix4x4.Identity, 0);
        return new(names, List("materials").Select(Name).ToList(), low, high);
    }

    private static Vector3 Three(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

    private static Matrix4x4 Local(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var matrix))
        {
            // Column by column there, row vectors here: the same order.
            var m = matrix.EnumerateArray().Select(v => v.GetSingle()).ToArray();
            return new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        }
        var scale = node.TryGetProperty("scale", out var s) ? Three(s) : Vector3.One;
        var turn = node.TryGetProperty("rotation", out var r) ? new Quaternion(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle(), r[3].GetSingle()) : Quaternion.Identity;
        var move = node.TryGetProperty("translation", out var t) ? Three(t) : Vector3.Zero;
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(move);
    }
}
