using System;
using System.Collections.Generic;
using Godot;

namespace Weltgleis.Game.Models;

/// <summary>Small text on many things. Only what can be read from where the camera is becomes a node.</summary>
internal partial class NearLabels : Node3D
{
    private const float Cell = 100, Reach = 55, Step = 6; // m

    public readonly record struct Words(Transform3D Place, string Text, float PixelSize);

    private readonly Dictionary<(int, int), List<Words>> _cells = [];
    private readonly List<Label3D> _labels = [];
    private Vector3 _lookedAt = new(float.NaN, 0, 0);

    public void Add(Words words)
    {
        var key = ((int)Math.Floor(words.Place.Origin.X / Cell), (int)Math.Floor(words.Place.Origin.Z / Cell));
        if (!_cells.TryGetValue(key, out var cell)) _cells[key] = cell = [];
        cell.Add(words);
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera) return;
        var eye = ToLocal(camera.GlobalPosition);
        if (_lookedAt.DistanceSquaredTo(eye) < Step * Step) return; // false if it is not a number
        _lookedAt = eye;
        var count = 0;
        for (var x = (int)Math.Floor((eye.X - Reach) / Cell); x <= (eye.X + Reach) / Cell; x++)
            for (var z = (int)Math.Floor((eye.Z - Reach) / Cell); z <= (eye.Z + Reach) / Cell; z++)
            {
                if (!_cells.TryGetValue((x, z), out var cell)) continue;
                foreach (var words in cell)
                {
                    if (words.Place.Origin.DistanceSquaredTo(eye) > Reach * Reach) continue;
                    if (count == _labels.Count)
                    {
                        _labels.Add(new Label3D { FontSize = 64, Modulate = new Color(0.05f, 0.05f, 0.05f), OutlineSize = 0, LineSpacing = -14, DoubleSided = false, Shaded = true });
                        AddChild(_labels[^1]);
                    }
                    var label = _labels[count++];
                    (label.Transform, label.Text, label.PixelSize, label.Visible) = (words.Place, words.Text, words.PixelSize, true);
                }
            }
        for (; count < _labels.Count; count++) _labels[count].Visible = false;
    }
}
