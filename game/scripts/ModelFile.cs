using Godot;

namespace Weltgleis.Game;

/// <summary>Opens binary glTF files that somebody else has made.</summary>
internal static class ModelFile
{
    /// <summary>The model without anything that cannot be seen, and the box around it. Can be called in the background.</summary>
    /// <param name="content">Has to have passed <see cref="Geo.Packs.PackFiles.Problems"/>.</param>
    /// <returns>Null if there is nothing to see in it. Otherwise whoever asked has to free it.</returns>
    public static (Node3D Model, Aabb Bounds)? Open(byte[] content)
    {
        var (document, state) = (new GltfDocument(), new GltfState());
        // Without a folder, so that the model cannot ask for files beside it.
        if (document.AppendFromBuffer(content, "", state) != Error.Ok || document.GenerateScene(state) is not { } scene) return null;
        if (scene is not Node3D model)
        {
            scene.Free();
            return null;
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
        return null;
    }
}
