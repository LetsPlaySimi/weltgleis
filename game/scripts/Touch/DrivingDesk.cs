using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Physics;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Style;

namespace Weltgleis.Game.Touch;

/// <summary>
/// What a tablet has instead of the keys: a row of buttons for the views, and levers and buttons for the train. The levers in a cab work
/// as well, so inside they stay away until the player asks for them. Like every input, it operates the train only through the registry.
/// </summary>
public partial class DrivingDesk : Control
{
    /// <summary>Things outside the train that buttons can do.</summary>
    public sealed record Actions(Action Menu, Action Map, Action Camera, Action Values, Action Help, Action HoldNextSignal, Func<bool> IsInCab);

    private const float KeyWidth = 124, KeyHeight = 76, Gap = 6, Edge = 20, View = 72;
    private const float LeverWidth = 96, LeverHeight = 430;

    private readonly VariableRegistry _registry;
    private readonly Actions _actions;
    private readonly List<Part> _views = [], _keys = [], _levers = [], _protection = [];
    // For the view from outside and for the cab.
    private bool _shownOutside = true, _shownInside;

    public DrivingDesk(VariableRegistry registry, ITrainProtection protection, Actions actions)
    {
        (_registry, _actions) = (registry, actions);
        // The fingers find their way without the mouse, see Fingers.
        MouseFilter = MouseFilterEnum.Ignore;

        _views.Add(new Key("Values", actions.Values) { Sign = Glyph.List });
        _views.Add(new Key("Help", actions.Help) { Sign = Glyph.Question });
        _views.Add(new Key("Map", actions.Map) { Sign = Glyph.Map });
        _views.Add(new Key("Camera", actions.Camera) { Sign = Glyph.Camera });
        _views.Add(new Key("Desk", Toggle) { Sign = Glyph.Keys, IsLit = () => IsShown });
        _views.Add(new Key("Menu", actions.Menu) { Sign = Glyph.Pause });

        _keys.Add(Held("Horn", "cab.horn.low"));
        _keys.Add(Held("High horn", "cab.horn.high"));
        _keys.Add(Switch("Main switch", "cab.main_switch"));
        _keys.Add(Switch("Compressor", "cab.compressor"));
        _keys.Add(Switch("Doors left", "cab.doors.release_left"));
        _keys.Add(Switch("Doors right", "cab.doors.release_right"));
        _keys.Add(Held("Open doors", "cab.doors.open"));
        _keys.Add(new Key("", () => Set("cab.wiper", (Get("cab.wiper") + 1) % 4)) { Text = () => $"Wipers: {((WiperMode)(int)Get("cab.wiper")).ToString().ToLowerInvariant()}", IsLit = () => Get("cab.wiper") > 0 });
        _keys.Add(new Key("", () => Set("cab.key", (Get("cab.key") + 1) % 3))
        {
            Text = () => (DriverKey)(int)Get("cab.key") switch { DriverKey.Out => "Key: out", DriverKey.Inserted => "Key: in", _ => "Key: on" },
            IsLit = () => Get("cab.key") == (int)DriverKey.On,
            CanUse = () => CanWrite("cab.key"),
        });
        _keys.Add(Switch("Park brake", "cab.parking_brake"));
        _keys.Add(Switch("Sand", "cab.sander"));
        _keys.Add(new Key("", () => Set("world.rail_condition", (Get("world.rail_condition") + 1) % 3)) { Text = () => $"Rails: {((RailCondition)(int)Get("world.rail_condition")).ToString().ToLowerInvariant()}" });
        foreach (var (text, direction) in new[] { ("Back", -1), ("Neutral", 0), ("Forward", 1) })
            _keys.Add(new Key(text, () => Set("cab.reverser", direction)) { IsLit = () => Get("cab.reverser") == direction, CanUse = () => CanWrite("cab.reverser") && Get("cab.key") == (int)DriverKey.On });
        _keys.Add(new Key("Signal", actions.HoldNextSignal));
        _keys.Add(new Key("AFB -10", () => Set("cab.afb.speed_kmh", Get("cab.afb.speed_kmh") - 10)));
        _keys.Add(new Key("AFB +10", () => Set("cab.afb.speed_kmh", Get("cab.afb.speed_kmh") + 10)));
        _keys.Add(new Key("Emergency brake", () => Set("cab.brake_lever", DriverControls.LeverEmergency))
        {
            IsWide = true,
            Colour = Design.Red,
            IsLit = () => Get("cab.brake_lever") == DriverControls.LeverEmergency,
        });

        _levers.Add(new Lever("Loco brake", registry["cab.direct_brake"], 0, 1, [0], v => $"{v * 100:0} %"));
        _levers.Add(new Lever("Train brake", registry["cab.brake_lever"], DriverControls.LeverFill, DriverControls.LeverEmergency, [0, 1],
            v => v <= -0.5 ? "fill" : v >= 1.5 ? "emergency" : v < 0.01 ? "released" : $"{Math.Min(v, 1) * 100:0} %")
        { SpringsUpTo = 0 });
        _levers.Add(new Lever("Power", registry["cab.combined_lever"], -1, 1, [0], v => v < 0 ? $"brake {-v * 100:0} %" : $"{v * 100:0} %"));

        foreach (var control in protection.Controls)
            _protection.Add(new Key(control.Name, () => Set(control.Variable, 1))
            {
                Release = () => Set(control.Variable, 0),
                IsLit = () => protection.Notice?.Action == control.Action || Get(control.Variable) != 0,
            });

        foreach (var part in Parts) AddChild(part);
    }

    private IEnumerable<Part> Parts => _views.Concat(_keys).Concat(_levers).Concat(_protection);

    private double Get(string name) => _registry[name].Value;
    private void Set(string name, double value) => _registry[name].TryWrite(value);
    private bool CanWrite(string name) => _registry[name].CanWrite;

    private Key Switch(string text, string variable) =>
        new(text, () => Set(variable, Get(variable) == 0 ? 1 : 0)) { IsLit = () => Get(variable) != 0, CanUse = () => CanWrite(variable) };

    private Key Held(string text, string variable) => new(text, () => Set(variable, 1)) { Release = () => Set(variable, 0), IsLit = () => Get(variable) != 0 };

    private bool IsShown => _actions.IsInCab() ? _shownInside : _shownOutside;

    private void Toggle()
    {
        if (_actions.IsInCab()) _shownInside = !_shownInside;
        else _shownOutside = !_shownOutside;
    }

    public override void _Ready() => SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

    /// <summary>What a finger takes hold of at a place, if there is something.</summary>
    public IHeld? Take(Vector2 place) =>
        IsVisibleInTree() ? Parts.FirstOrDefault(p => p.Visible && p.GetRect().Grow(Gap / 2).HasPoint(place))?.Take(place) : null;

    /// <summary>The middle of a part, for <see cref="TouchTest"/>.</summary>
    public Vector2 PlaceOf(string name) => Parts.First(p => p.Label == name).GetRect().GetCenter();

    public override void _Process(double delta)
    {
        var margins = TouchMode.Margins(GetWindow());
        var (left, top) = (margins.Left + Edge, margins.Top + Edge);
        var (right, bottom) = (Size.X - margins.Right - Edge, Size.Y - margins.Bottom - Edge);

        const float apart = 8;
        for (var i = 0; i < _views.Count; i++)
            Place(_views[i], right - (_views.Count - i) * (View + apart) + apart, top, View, View);

        var shown = IsShown;
        foreach (var part in _keys.Concat(_levers)) part.Visible = shown;
        const int columns = 4;
        var rows = (_keys.Sum(k => k is Key { IsWide: true } ? 2 : 1) + columns - 1) / columns;
        var place = 0;
        foreach (var key in _keys)
        {
            var wide = key is Key { IsWide: true };
            Place(key, left + place % columns * (KeyWidth + Gap), bottom - (rows - place / columns) * (KeyHeight + Gap) + Gap, wide ? 2 * KeyWidth + Gap : KeyWidth, KeyHeight);
            place += wide ? 2 : 1;
        }
        // Always there: a driver who cannot answer is stopped. Above the other buttons, or alone in the corner.
        for (var i = 0; i < _protection.Count; i++)
            Place(_protection[i], left + i * (KeyWidth + Gap), bottom - (shown ? rows + 1 : 1) * (KeyHeight + Gap) + Gap, KeyWidth, KeyHeight);
        for (var i = 0; i < _levers.Count; i++)
            Place(_levers[i], right - (_levers.Count - i) * (LeverWidth + Gap) + Gap, bottom - LeverHeight, LeverWidth, LeverHeight);
    }

    private static void Place(Part part, float x, float y, float width, float height)
    {
        (part.Position, part.Size) = (new Vector2(x, y), new Vector2(width, height));
        part.QueueRedraw();
    }

    // ---- The parts

    private abstract partial class Part : Control
    {
        protected static readonly Color Usual = new(0, 0, 0, 0.55f), Lit = new(1, 1, 1, 0.92f);
        private const int TextSize = 20;

        protected Part() => MouseFilter = MouseFilterEnum.Ignore;

        public abstract string Label { get; }
        public abstract IHeld? Take(Vector2 place);

        protected void Write(string text, float middle, Color colour, int size = TextSize)
        {
            var font = Design.SemiBold;
            while (size > 12 && font.GetStringSize(text, fontSize: size).X > Size.X - 8) size--;
            DrawString(font, new Vector2(4, middle + (font.GetAscent(size) - font.GetDescent(size)) / 2), text, HorizontalAlignment.Center, Size.X - 8, size, colour);
        }
    }

    /// <summary>A button. It works when the finger comes down, as in a cab.</summary>
    private sealed partial class Key(string text, Action press) : Part, IHeld
    {
        private bool _down;

        public override string Label => text;
        public Func<string> Text { get; init; } = () => text;
        public Func<bool> IsLit { get; init; } = () => false;
        public Func<bool> CanUse { get; init; } = () => true;
        public Color Colour { get; init; } = Usual;
        public bool IsWide { get; init; }
        /// <summary>When the finger goes up again.</summary>
        public Action? Release { get; init; }
        /// <summary>A sign of the icon font that stands for the text.</summary>
        public string Sign { get; init; } = "";

        public override IHeld Take(Vector2 place)
        {
            _down = true;
            if (CanUse()) press();
            return this;
        }

        public void MoveTo(Vector2 place) { }
        public void LetGo()
        {
            _down = false;
            Release?.Invoke();
        }

        public override void _Draw()
        {
            var lit = IsLit();
            var colour = !lit ? Colour : Colour == Usual ? Lit : Colour.Lightened(0.35f);
            DrawRect(new Rect2(Vector2.Zero, Size), _down ? colour.Lightened(0.25f) : colour);
            var ink = lit && Colour == Usual ? Colors.Black : CanUse() || lit ? Colors.White : new Color(1, 1, 1, 0.4f);
            if (Sign.Length == 0)
            {
                Write(Text(), Size.Y / 2, ink);
                return;
            }
            const int size = 28;
            var font = Design.Icons;
            DrawString(font, new Vector2(0, Size.Y / 2 + (font.GetAscent(size) - font.GetDescent(size)) / 2), Sign, HorizontalAlignment.Center, Size.X, size, ink);
        }
    }

    /// <summary>A lever that a finger pushes up and down from wherever it touches it.</summary>
    /// <param name="notches">Where it stays when it is let go close by.</param>
    private sealed partial class Lever(string name, Variable variable, double low, double high, double[] notches, Func<double, string> say) : Part
    {
        private const float Head = 40, Foot = 48, Knob = 52, Catch = 0.04f; // points, and a share of the way

        public override string Label => name;
        /// <summary>From below, it comes back to this value by itself.</summary>
        public double SpringsUpTo { get; init; } = double.MinValue;

        private float Way => Size.Y - Head - Foot - Knob;
        private float HeightOf(double value) => Head + Knob / 2 + Way * (float)((high - value) / (high - low));

        public override IHeld Take(Vector2 place) => new Grip(this, place.Y, variable.Value);

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero, Size), Usual);
            Write(name, Head / 2 + 2, Colors.White, 18);
            Write(say(variable.Value), Size.Y - Foot / 2, Colors.White, 22);
            DrawRect(new Rect2(Size.X / 2 - 3, Head + Knob / 2, 6, Way), new Color(1, 1, 1, 0.35f));
            foreach (var notch in notches) DrawRect(new Rect2(Size.X / 2 - 26, HeightOf(notch) - 1.5f, 52, 3), new Color(1, 1, 1, 0.55f));
            // From the middle of the travel to the knob, where it stands away from it.
            var (zero, at) = (HeightOf(0), HeightOf(variable.Value));
            DrawRect(new Rect2(Size.X / 2 - 3, Math.Min(zero, at), 6, Math.Abs(zero - at)), Colors.White);
            DrawRect(new Rect2(10, at - Knob / 2, Size.X - 20, Knob), Colors.White);
        }

        private sealed class Grip(Lever lever, float start, double from) : IHeld
        {
            public void MoveTo(Vector2 place)
            {
                var wanted = Math.Clamp(from + (start - place.Y) / lever.Way * (lever.High - lever.Low), lever.Low, lever.High);
                var notch = lever.Notches.MinBy(n => Math.Abs(n - wanted));
                lever.Variable.TryWrite(Math.Abs(notch - wanted) < (lever.High - lever.Low) * Catch ? notch : wanted);
            }

            public void LetGo()
            {
                if (lever.Variable.Value < lever.SpringsUpTo) lever.Variable.TryWrite(lever.SpringsUpTo);
            }
        }

        private Variable Variable => variable;
        private double Low => low;
        private double High => high;
        private double[] Notches => notches;
    }
}
