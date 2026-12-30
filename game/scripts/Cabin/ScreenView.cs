using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Cabin;

namespace Weltgleis.Game.Cabin;

/// <summary>Draws a screen of a cab into a picture of its own, which then lies on a part of the model.</summary>
public partial class ScreenView : SubViewport
{
    private readonly Canvas _canvas;

    /// <param name="pictures">The pictures of the vehicle by their names in the description.</param>
    public ScreenView(Cab.Screen screen, IReadOnlyDictionary<string, Texture2D> pictures)
    {
        Screen = screen;
        Size = new Vector2I(screen.Definition.Size[0], screen.Definition.Size[1]);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        Disable3D = true;
        AddChild(_canvas = new Canvas(screen, pictures));
    }

    public Cab.Screen Screen { get; }

    /// <summary>Draws it again once.</summary>
    public void Redraw()
    {
        _canvas.QueueRedraw();
        RenderTargetUpdateMode = UpdateMode.Once;
    }

    private partial class Canvas(Cab.Screen screen, IReadOnlyDictionary<string, Texture2D> pictures) : Node2D
    {
        private static Vector2 At(double[] place) => new((float)place[0], (float)place[1]);

        public override void _Draw()
        {
            var on = screen.IsOn;
            DrawRect(new Rect2(0, 0, screen.Definition.Size[0], screen.Definition.Size[1]), on ? Color.FromHtml(screen.Definition.Background) : Colors.Black);
            var dark = Time.GetTicksMsec() % 1000 >= 500;
            foreach (var element in screen.Shown)
                if (!element.Definition.Blink || !dark) Element(element);
        }

        private void Element(Cab.Element element)
        {
            var (at, colour) = (At(element.Definition.At), Color.FromHtml(element.Definition.Colour));
            switch (element.Definition)
            {
                case TextElement text:
                    Write(element.Text(), at, text.Size, text.Align, colour);
                    break;
                case BoxElement box:
                    Box(new Rect2(at, At(box.Size)), colour, box.Line, box.Round);
                    break;
                case LineElement { Filled: true } area:
                    DrawColoredPolygon(area.Points.Select(p => at + At(p)).ToArray(), colour);
                    break;
                case LineElement line:
                    DrawPolyline(line.Points.Select(p => at + At(p)).ToArray(), colour, (float)line.Line, antialiased: true);
                    break;
                case BarElement bar:
                    var span = element.Max() - bar.Min;
                    var share = span <= 0 ? 0 : (float)Math.Clamp((element.Value() - bar.Min) / span, 0, 1);
                    var size = At(bar.Size);
                    var full = bar.Across ? new Vector2(size.X * share, size.Y) : new Vector2(size.X, size.Y * share);
                    // Upwards and to the right, unless it is turned round.
                    var from = bar.Across ? new Vector2(bar.Reverse ? size.X - full.X : 0, 0) : new Vector2(0, bar.Reverse ? 0 : size.Y - full.Y);
                    DrawRect(new Rect2(at + from, full), colour);
                    break;
                case DialElement dial:
                    Dial(dial, element, at, colour);
                    break;
                case PictureElement picture:
                    if (pictures.TryGetValue(picture.File, out var texture)) DrawTextureRect(texture, new Rect2(at, At(picture.Size)), tile: false, modulate: colour);
                    break;
                case ButtonElement button:
                    var back = Color.FromHtml(button.Background);
                    Box(new Rect2(at, At(button.Size)), screen.Pressed == element ? back.Lightened(0.3f) : back, 0, 4);
                    Write(element.Text(), at + At(button.Size) / 2 + new Vector2(0, (float)button.TextSize * 0.36f), button.TextSize, TextAlign.Centre, colour);
                    break;
            }
        }

        private void Write(string text, Vector2 at, double size, TextAlign align, Color colour)
        {
            var (font, height) = (ThemeDB.FallbackFont, (int)Math.Round(size));
            var width = align == TextAlign.Left ? 0 : font.GetStringSize(text, fontSize: height).X;
            DrawString(font, at - new Vector2(align switch { TextAlign.Centre => width / 2, TextAlign.Right => width, _ => 0 }, 0), text, fontSize: height, modulate: colour);
        }

        private void Box(Rect2 area, Color colour, double line, double round)
        {
            if (round <= 0)
            {
                if (line > 0) DrawRect(area, colour, filled: false, (float)line);
                else DrawRect(area, colour);
                return;
            }
            var style = new StyleBoxFlat { BgColor = colour, BorderColor = colour, DrawCenter = line <= 0 };
            style.SetCornerRadiusAll((int)round);
            if (line > 0) style.SetBorderWidthAll((int)Math.Ceiling(line));
            DrawStyleBox(style, area);
        }

        private void Dial(DialElement dial, Cab.Element element, Vector2 middle, Color colour)
        {
            var radius = (float)dial.Radius;
            // 0 degrees is up, and they run clockwise.
            Vector2 Towards(double value)
            {
                var share = Math.Clamp((value - dial.Min) / (dial.Max - dial.Min), 0, 1);
                return Vector2.Up.Rotated((float)Mathf.DegToRad(dial.From + (dial.To - dial.From) * share));
            }
            IEnumerable<double> Every(double step)
            {
                if (step <= 0) yield break;
                for (var i = 0; dial.Min + i * step <= dial.Max + step * 1e-6; i++) yield return dial.Min + i * step;
            }
            foreach (var value in Every(dial.Step)) DrawLine(middle + Towards(value) * radius * 0.93f, middle + Towards(value) * radius, colour, Math.Max(1, radius * 0.008f), antialiased: true);
            foreach (var value in Every(dial.Numbers))
            {
                DrawLine(middle + Towards(value) * radius * 0.87f, middle + Towards(value) * radius, colour, Math.Max(2, radius * 0.018f), antialiased: true);
                Write(value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), middle + Towards(value) * (radius * 0.84f - (float)dial.NumberSize * 0.8f) + new Vector2(0, (float)dial.NumberSize * 0.36f),
                    dial.NumberSize, TextAlign.Centre, colour);
            }
            foreach (var (mark, value, isShown) in element.Marks)
            {
                if (!isShown()) continue;
                var out_ = Towards(value());
                var side = out_.Orthogonal() * radius * 0.05f;
                DrawColoredPolygon([middle + out_ * radius * 0.92f, middle + out_ * radius * 1.03f + side, middle + out_ * radius * 1.03f - side], Color.FromHtml(mark.Colour));
            }
            var needle = Towards(element.Value());
            var wide = needle.Orthogonal() * radius * 0.025f;
            DrawColoredPolygon([middle - needle * radius * 0.12f + wide, middle + needle * radius * 0.86f, middle - needle * radius * 0.12f - wide], Color.FromHtml(dial.NeedleColour));
            DrawCircle(middle, radius * 0.06f, Color.FromHtml(dial.NeedleColour), antialiased: true);
        }
    }
}
