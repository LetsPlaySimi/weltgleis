using System;
using Godot;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>
/// Draws a vehicle from the side: the picture of its model, or something made up from its measures and colours alone. Its
/// front is on the left, unless it is turned. Sizes that the files do not give are typical ones, chosen by eye.
/// </summary>
internal static class VehicleDrawing
{
    /// <summary>Metres above the rails that a picture needs.</summary>
    public const float Height = VehicleFiles.PictureHeight;

    /// <summary>Behind every picture: dark wheels and white coaches both stand out from it.</summary>
    public static readonly Color Sky = new("8fa5b5");

    private const float Floor = 1, Nose = 1.9f, Eaves = 3.5f, Top = 4.05f, Inset = 0.35f; // m
    private static readonly Color Glass = new("1c252d"), Steel = new("3c4043"), Tyre = new("17181a"), Light = new("fff3c4");

    // For models whose picture is still being taken.
    private static readonly Paint Unknown = new() { Body = "#9aa0a5", Roof = "#7d8387" };

    /// <param name="origin">The end on the left at the top of the rails, in pixels.</param>
    /// <param name="scale">Pixels per metre.</param>
    public static void Draw(CanvasItem canvas, Vector2 origin, float scale, SideView view, bool turned)
    {
        if ((turned ? view.Right : view.Left) is { } picture)
        {
            var area = new Vector2((float)view.Shape.Length, Height) * scale;
            canvas.DrawTextureRect(picture, new Rect2(origin - new Vector2(0, area.Y), area), tile: false);
            return;
        }
        var (shape, kind, paint) = (view.Shape, view.Kind, view.Paint ?? Unknown);
        var (length, gear) = ((float)shape.Length, shape.RunningGear);
        var (cabInFront, cabAtRear) = (shape.Cabs != Cabs.None, shape.Cabs == Cabs.Both);
        var (body, under) = (Color.FromHtml(paint.Body), Color.FromHtml(paint.Underframe));

        Vector2 At(float along, float up) => origin + new Vector2(turned ? length - along : along, -up) * scale;
        void Box(float from, float to, float bottom, float top, Color colour)
        {
            var (a, b) = (At(from, bottom), At(to, top));
            canvas.DrawRect(new Rect2(Math.Min(a.X, b.X), b.Y, Math.Abs(b.X - a.X), a.Y - b.Y), colour);
        }
        // Ends with a cab lean back above the nose.
        float Front(float up) => Inset + (cabInFront ? Math.Max(0, up - Nose) * 0.5f : 0);
        float Rear(float up) => length - Inset - (cabAtRear ? Math.Max(0, up - Nose) * 0.5f : 0);
        void Band(float from, float to, Color colour)
        {
            var (low, high) = (Math.Clamp(from, Floor, Eaves), Math.Clamp(to, Floor, Eaves));
            foreach (var (a, b) in new[] { (low, Math.Min(high, Nose)), (Math.Max(low, Nose), high) })
                if (b - a > 0.001f) canvas.DrawColoredPolygon([At(Front(a), a), At(Front(b), b), At(Rear(b), b), At(Rear(a), a)], colour);
        }

        // ---- Below the floor
        foreach (var end in new[] { 0f, length - Inset }) Box(end, end + Inset, 0.95f, 1.2f, Steel);
        Box(Inset + 0.2f, length - Inset - 0.2f, 0.8f, Floor, under);
        var (half, radius) = ((float)gear.BogieSpacing / 2, (float)gear.WheelDiameter / 2);
        var free = half - (float)gear.AxleSpacing / 2 - radius - 0.5f;
        if (free > 0.5f) Box(length / 2 - free, length / 2 + free, 0.45f, 0.85f, under);
        foreach (var bogie in new[] { length / 2 - half, length / 2 + half })
        {
            var axle = (float)gear.AxleSpacing / 2;
            foreach (var wheel in new[] { bogie - axle, bogie + axle })
            {
                canvas.DrawCircle(At(wheel, radius), radius * scale, Tyre, antialiased: true);
                canvas.DrawCircle(At(wheel, radius), radius * 0.72f * scale, Steel, antialiased: true);
            }
            Box(bogie - axle - 0.5f, bogie + axle + 0.5f, radius * 0.85f, radius * 0.85f + 0.3f, under);
        }

        // ---- The body
        canvas.DrawColoredPolygon([At(Front(Eaves), Eaves), At(Front(Eaves) + 0.5f, Top), At(Rear(Eaves) - 0.5f, Top), At(Rear(Eaves), Eaves)], Color.FromHtml(paint.Roof));
        Band(Floor, Eaves, body);
        foreach (var band in paint.Bands) Band((float)band.From, (float)band.To, Color.FromHtml(band.Colour));
        Band(3.3f, Eaves, new Color(1, 1, 1, 0.16f));
        Band(Floor, 1.1f, new Color(0, 0, 0, 0.25f));

        void Door(float at)
        {
            Box(at, at + 0.85f, 1.15f, 3.3f, new Color(0, 0, 0, 0.16f));
            Box(at + 0.2f, at + 0.65f, 2.2f, 3.05f, Glass);
        }
        // Front to rear for one end, mirrored for the other.
        void Cab(Func<float, float> along, Func<float, float> edge, float inwards)
        {
            canvas.DrawColoredPolygon([At(edge(2.25f), 2.25f), At(edge(3.25f), 3.25f), At(edge(3.25f) + 0.3f * inwards, 3.25f), At(edge(2.25f) + 0.4f * inwards, 2.25f)], Glass);
            var (a, b) = (along(1.75f), along(2.5f));
            Box(Math.Min(a, b), Math.Max(a, b), 2.25f, 3.1f, Glass);
            canvas.DrawCircle(At(along(Inset + 0.12f), 1.55f), 0.11f * scale, Light, antialiased: true);
        }
        if (cabInFront) Cab(x => x, Front, 1);
        if (cabAtRear) Cab(x => length - x, Rear, -1);

        var (first, last) = (cabInFront ? 2.9f : 0.9f, length - (cabAtRear ? 3.75f : 1.75f));
        switch (kind)
        {
            case VehicleKind.Coach:
                Door(first);
                Door(last);
                var (from, to) = (first + 1.4f, last - 0.55f);
                var count = Math.Max(1, (int)((to - from) / 1.9f));
                var pitch = (to - from) / count;
                for (var i = 0; i < count; i++)
                {
                    var left = from + pitch * (i + 0.5f) - 0.68f;
                    Box(left, left + 1.36f, 2.15f, 3.08f, Glass);
                    Box(left, left + 1.36f, 2.9f, 3.08f, new Color(1, 1, 1, 0.12f));
                }
                break;
            case VehicleKind.Locomotive:
                if (cabInFront) Door(first);
                if (cabAtRear) Door(last);
                for (var x = first + 1.8f; x + 1.1f < last - 0.4f; x += 1.4f) Box(x, x + 1.1f, 2.85f, 3.25f, new Color(0, 0, 0, 0.35f));
                break;
            default:
                for (var x = 1.2f; x < length - 1; x += 1.3f) Box(x, x + 0.1f, Floor, Eaves, new Color(0, 0, 0, 0.2f));
                break;
        }

        if (shape.Pantograph)
        {
            var wide = Math.Max(1, 0.09f * scale);
            void Arm(params Vector2[] points) => canvas.DrawPolyline(points, Steel, wide, antialiased: true);
            // One down, one up.
            Arm(At(3.4f, Top), At(3.4f, Top + 0.25f), At(5.4f, Top + 0.3f));
            Arm(At(length - 4.4f, Top), At(length - 3.4f, Top + 0.6f), At(length - 4.4f, Top + 1.25f));
            Arm(At(length - 5f, Top + 1.25f), At(length - 3.8f, Top + 1.25f));
        }

        var size = (int)((kind == VehicleKind.Coach ? 0.55f : 0.85f) * scale);
        if (paint.Text.Length == 0 || size < 5) return;
        var font = ThemeDB.FallbackFont;
        var width = font.GetStringSize(paint.Text, fontSize: size).X;
        // Never mirrored: real ones can be read from both sides as well.
        canvas.DrawString(font, new Vector2(origin.X + (length * scale - width) / 2, At(0, kind == VehicleKind.Coach ? 1.2f : 1.6f).Y), paint.Text, fontSize: size,
            modulate: Color.FromHtml(paint.TextColour));
    }
}

/// <summary>A picture of one vehicle on a piece of track.</summary>
public partial class VehiclePicture(SideView view, float scale, bool turned = false) : Control
{
    private const float Below = 5; // pixels under the rails

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2((float)view.Shape.Length * scale + 8, VehicleDrawing.Height * scale + Below);
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
    }

    public override void _Draw()
    {
        var rail = Size.Y - Below;
        DrawRect(new Rect2(Vector2.Zero, Size), VehicleDrawing.Sky);
        DrawRect(new Rect2(0, rail, Size.X, Below), new Color("6b655d"));
        DrawRect(new Rect2(0, rail, Size.X, 2), new Color("d5d9dc"));
        VehicleDrawing.Draw(this, new Vector2((Size.X - (float)view.Shape.Length * scale) / 2, rail), scale, view, turned);
    }
}
