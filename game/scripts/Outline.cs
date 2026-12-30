using System.Linq;
using Godot;
using Weltgleis.Core.Geometry;

namespace Weltgleis.Game;

/// <summary>
/// Lines along the edges of a thing, equally wide from near and far. They show what is selected and leave its colours
/// as they are.
/// </summary>
internal static class Outline
{
    // Every line is a flat strip that the graphics card turns towards the camera.
    private static readonly ShaderMaterial Material = new()
    {
        Shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, cull_disabled, shadows_disabled;
                const float WIDTH = 3.0; // pixels
                const float NEARER = 1.002; // lies on the faces, so it has to win against them

                void vertex() {
                    // NORMAL is the direction of the line, UV.x the side of it.
                    vec4 here = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
                    vec4 ahead = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX + NORMAL, 1.0);
                    vec2 along = (ahead.xy * here.w - here.xy * ahead.w) * VIEWPORT_SIZE;
                    along = length(along) > 1e-6 ? normalize(along) : vec2(1.0, 0.0);
                    here.xy += vec2(-along.y, along.x) * UV.x * WIDTH / VIEWPORT_SIZE * here.w;
                    here.z *= NEARER;
                    POSITION = here;
                }

                void fragment() {
                    ALBEDO = vec3(1.0, 0.32, 0.0); // orange, like the knobs
                }
                """,
        },
    };

    /// <param name="shape">Around the given place.</param>
    public static MeshInstance3D? Of(TerrainView.Shape shape, Vector3 place)
    {
        var edges = SharpEdges.Of([.. shape.Vertices.Select(v => new System.Numerics.Vector3(v.X, v.Y, v.Z))], shape.Indices);
        if (edges.Count == 0) return null;
        var (vertices, normals, sides, indices) = (new Vector3[edges.Count * 4], new Vector3[edges.Count * 4], new Vector2[edges.Count * 4], new int[edges.Count * 6]);
        for (var i = 0; i < edges.Count; i++)
        {
            var (from, to) = (new Vector3(edges[i].From.X, edges[i].From.Y, edges[i].From.Z), new Vector3(edges[i].To.X, edges[i].To.Y, edges[i].To.Z));
            for (var k = 0; k < 4; k++)
            {
                vertices[i * 4 + k] = k < 2 ? from : to;
                normals[i * 4 + k] = (to - from).Normalized();
                sides[i * 4 + k] = new(k % 2 == 0 ? -1 : 1, 0);
            }
            int[] strip = [0, 1, 2, 2, 1, 3];
            for (var k = 0; k < 6; k++) indices[i * 6 + k] = i * 4 + strip[k];
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = sides;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, Material);
        return new() { Mesh = mesh, Position = place, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }
}
