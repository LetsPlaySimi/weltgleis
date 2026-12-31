using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Variables;

namespace Weltgleis.Game.Trains;

/// <summary>
/// The signs on the outside of a train that say where it goes. All copies of a sign in the train share one picture, which is
/// only drawn again when something else has to be on it.
/// </summary>
public partial class SignView : Node
{
    private const double Rate = 0.5; // s between two looks at the variables
    private const double Reading = 3; // s that each part of a text stays that is too long to be shown at once

    private readonly VariableRegistry _registry;
    private readonly Dictionary<VehicleSign, (Sign Sign, Picture Picture, ShaderMaterial Material)?> _signs = [];
    private double _since, _reading;
    private int _part;

    public SignView(VariableRegistry registry) => _registry = registry;

    /// <summary>Lights the signs of a vehicle. Those of coupled ends stay as they are in the model, which is dark.</summary>
    /// <param name="place">Of the vehicle in the train, counted from 0 at the head.</param>
    public void Light(Node3D body, Carriage carriage, int place, int vehicles)
    {
        if (carriage.Vehicle.Info.Signs is not { Length: > 0 } signs) return;
        if (VehicleSign.Problems(signs) is [var problem, ..])
        {
            GD.PushWarning($"{carriage.Vehicle.Info.Id}: {problem}");
            return;
        }
        foreach (var mesh in body.FindChildren("sign_*", nameof(MeshInstance3D), recursive: true, owned: false).OfType<MeshInstance3D>())
        {
            var part = CabDefinition.PartOf(mesh.Name);
            if (signs.FirstOrDefault(s => s.Part == part) is not { } definition || !Sign.IsLit(part, place, vehicles, carriage.Turned)) continue;
            if (Of(definition, carriage) is { } sign) mesh.MaterialOverride = sign.Material;
        }
    }

    private (Sign Sign, Picture Picture, ShaderMaterial Material)? Of(VehicleSign definition, Carriage carriage)
    {
        if (_signs.TryGetValue(definition, out var known)) return known;
        try
        {
            var sign = new Sign(definition, _registry);
            var picture = new Picture(sign);
            AddChild(picture);
            var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sign.gdshader") };
            material.SetShaderParameter("picture", picture.GetTexture());
            if (definition.Dots) material.SetShaderParameter("dots", new Vector2(definition.Size[0], definition.Size[1]));
            return _signs[definition] = (sign, picture, material);
        }
        catch (CabException e)
        {
            GD.PushWarning($"{carriage.Vehicle.Info.Id}: the sign {definition.Part}: {e.Message}");
            return _signs[definition] = null;
        }
    }

    public void Update(double delta)
    {
        if ((_since += delta) < Rate) return;
        _since = 0;
        var next = (_reading += Rate) >= Reading;
        if (next) (_reading, _part) = (0, _part + 1);
        foreach (var known in _signs.Values)
            if (known is { } sign && (sign.Sign.Update() || next && sign.Picture.HasParts)) sign.Picture.Redraw(_part);
    }

    private partial class Picture : SubViewport
    {
        private readonly Canvas _canvas;

        public Picture(Sign sign)
        {
            Size = new Vector2I(sign.Definition.Size[0], sign.Definition.Size[1]);
            Disable3D = true;
            RenderTargetUpdateMode = UpdateMode.Once;
            AddChild(_canvas = new Canvas(sign));
        }

        /// <summary>Whether a text is so long that it is shown in parts, one after the other.</summary>
        public bool HasParts => _canvas.HasParts;

        public void Redraw(int part)
        {
            _canvas.Part = part;
            _canvas.QueueRedraw();
            RenderTargetUpdateMode = UpdateMode.Once;
        }
    }

    private partial class Canvas(Sign sign) : Node2D
    {
        // Below this share of its size a text is squeezed instead of being made smaller, so that it can still be read. Letters made
        // of lights cannot be squeezed; there it is shown in parts.
        private const double Smallest = 0.7;

        public int Part { get; set; }
        public bool HasParts { get; private set; }

        private static readonly Lazy<Font> Sharp = new(() =>
        {
            // A light is on or off, so the letters must not have soft edges.
            var font = (Font)ThemeDB.FallbackFont.Duplicate();
            if (font is FontFile file) (file.Antialiasing, file.Hinting, file.SubpixelPositioning) = (TextServer.FontAntialiasing.None, TextServer.Hinting.Normal, TextServer.SubpixelPositioning.Disabled);
            return font;
        });

        public override void _Draw()
        {
            var definition = sign.Definition;
            HasParts = false;
            DrawRect(new Rect2(0, 0, definition.Size[0], definition.Size[1]), Color.FromHtml(definition.Background));
            foreach (var line in sign.Lines) Write(line, definition.Dots ? Sharp.Value : ThemeDB.FallbackFont, definition.Dots);
        }

        private void Write(Sign.Line line, Font font, bool dots)
        {
            var text = line.Definition;
            var size = (int)Math.Round(text.Size);
            var least = Math.Max(4, (int)Math.Ceiling(text.Size * Smallest));
            var words = line.Text;
            float Wide() => font.GetStringSize(words, fontSize: size).X;
            var most = (float)(text.Width ?? double.MaxValue);
            while (size > least && Wide() > most) size--;
            if (dots && Wide() > most)
            {
                HasParts = true;
                size = (int)Math.Round(text.Size);
                var parts = Parts(line.Text, t => font.GetStringSize(t, fontSize: size).X <= most);
                words = parts[Part % parts.Count];
                while (size > least && Wide() > most) size--;
            }
            var (width, squeeze) = (Wide(), Math.Min(1, most / Math.Max(1, Wide())));
            var left = (float)text.At[0] - text.Align switch { TextAlign.Centre => width * squeeze / 2, TextAlign.Right => width * squeeze, _ => 0 };
            DrawSetTransform(new Vector2(MathF.Round(left), (float)text.At[1]), 0, new Vector2(squeeze, 1));
            DrawString(font, Vector2.Zero, words, fontSize: size, modulate: Color.FromHtml(line.Colour));
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }

        /// <summary>As many words as fit, then the next ones.</summary>
        private static List<string> Parts(string text, Func<string, bool> fits)
        {
            var parts = new List<string>();
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (parts.Count > 0 && fits($"{parts[^1]} {word}")) parts[^1] += " " + word;
                else parts.Add(word);
            return parts;
        }
    }
}
