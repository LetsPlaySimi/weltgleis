using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>
/// The train from the side on a piece of track, with its front on the left. Vehicles are clicked to choose them, dragged
/// to another place, and dropped here from the catalogue.
/// </summary>
public partial class TrainStrip(SidePictures pictures) : Control
{
    /// <param name="From">Its place in the train, or -1 if it comes from the catalogue.</param>
    private sealed record Load(Carriage Carriage, int From);

    private const float Margin = 60, Below = 30, Smallest = 6, Largest = 26, Usual = 11; // pixels, and pixels per metre

    // Godot can only hand over its own types, so this is what the mouse carries.
    private static Load? _load;

    private readonly List<Carriage> _train = [];
    private int _chosen = -1, _gap = -1;
    private float _scale = Usual;
    // Until the player zooms, the whole train is shown as long as that leaves something to see.
    private bool _zoomed;

    /// <summary>Raised when the train or the choice is another one.</summary>
    public event Action? Changed;

    public IReadOnlyList<Carriage> Train => _train;
    public int Chosen => _chosen;
    public Carriage? ChosenCarriage => _chosen >= 0 ? _train[_chosen] : null;

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        FocusMode = FocusModeEnum.Click;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        GetParent<Control>().Resized += Fit;
        Fit();
    }

    /// <summary>The middle of the vehicle at a place on the screen, for <see cref="Touch.TouchTest"/>.</summary>
    internal Vector2 CentreOf(int place) => GlobalPosition + new Vector2((Left(place) + Left(place + 1)) / 2, Size.Y - Below - VehicleDrawing.Height * _scale / 2);

    // ---- Changes

    public void Show(IEnumerable<Carriage> train)
    {
        _train.Clear();
        _train.AddRange(train);
        _chosen = -1;
        _zoomed = false;
        Tell();
    }

    public void Add(Carriage carriage)
    {
        _train.Add(carriage);
        Tell();
    }

    public void Replace(Carriage carriage)
    {
        if (_chosen < 0) return;
        _train[_chosen] = carriage;
        Tell();
    }

    public void Remove()
    {
        if (_chosen < 0) return;
        _train.RemoveAt(_chosen);
        _chosen = Math.Min(_chosen, _train.Count - 1);
        Tell();
    }

    /// <param name="by">-1 brings the chosen vehicle one place forward, 1 one back.</param>
    public void Move(int by)
    {
        var to = _chosen + by;
        if (_chosen < 0 || to < 0 || to >= _train.Count) return;
        (_train[_chosen], _train[to]) = (_train[to], _train[_chosen]);
        _chosen = to;
        Tell();
    }

    private void Tell()
    {
        Fit();
        Changed?.Invoke();
    }

    // ---- Dragging

    /// <summary>What a control gives to the mouse when a vehicle is dragged away from it.</summary>
    public static Variant Take(Control from, SidePictures pictures, Carriage carriage, int place = -1)
    {
        _load = new Load(carriage, place);
        var picture = new VehiclePicture(pictures.Of(carriage), Usual, carriage.Turned) { Modulate = new Color(1, 1, 1, 0.85f) };
        from.SetDragPreview(picture);
        return "vehicle";
    }

    public override Variant _GetDragData(Vector2 at)
    {
        var place = TouchMode.IsOn ? -1 : PlaceAt(at.X);
        return place < 0 ? default : Take(this, pictures, _train[place], place);
    }

    public override bool _CanDropData(Vector2 at, Variant data)
    {
        if (_load is null || data.VariantType != Variant.Type.String) return false;
        _gap = _train.TakeWhile((_, i) => (Left(i) + Left(i + 1)) / 2 < at.X).Count();
        QueueRedraw();
        return true;
    }

    public override void _DropData(Vector2 at, Variant data)
    {
        if (_load is not { } load) return;
        var gap = _gap;
        if (load.From >= 0)
        {
            _train.RemoveAt(load.From);
            if (gap > load.From) gap--;
        }
        _train.Insert(Math.Clamp(gap, 0, _train.Count), load.Carriage);
        _chosen = gap;
        Tell();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationDragEnd) return;
        (_gap, _load) = (-1, null);
        QueueRedraw();
    }

    /// <summary>While something is dragged to an end of the visible part, the rest comes into view.</summary>
    public override void _Process(double delta)
    {
        if (_load is null || GetParent() is not ScrollContainer scroll) return;
        var x = scroll.GetLocalMousePosition().X;
        var push = x < 60 ? x - 60 : Math.Max(0, x - scroll.Size.X + 60);
        if (push != 0 && scroll.GetRect().Grow(20).HasPoint(scroll.GetParent<Control>().GetLocalMousePosition())) scroll.ScrollHorizontal += (int)(push * delta * 12);
    }

    // ---- Mouse and keys

    public override void _GuiInput(InputEvent input)
    {
        switch (input)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click:
                GrabFocus();
                _chosen = PlaceAt(click.Position.X);
                if (click.ButtonIndex == MouseButton.Right) Remove();
                else Tell();
                AcceptEvent();
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel when !wheel.ShiftPressed:
                Zoom(wheel.ButtonIndex == MouseButton.WheelUp ? 1.15f : 1 / 1.15f, wheel.Position.X);
                AcceptEvent();
                break;
            case InputEventKey { Pressed: true, Keycode: Key.Delete or Key.Backspace }:
                Remove();
                AcceptEvent();
                break;
            case InputEventKey { Pressed: true, Keycode: Key.Left or Key.Right } key when _train.Count > 0:
                _chosen = Math.Clamp(_chosen + (key.Keycode == Key.Left ? -1 : 1), 0, _train.Count - 1);
                Tell();
                AcceptEvent();
                break;
        }
    }

    private void Zoom(float factor, float at)
    {
        var before = _scale;
        (_scale, _zoomed) = (Math.Clamp(_scale * factor, Smallest, Largest), true);
        Fit();
        // The place under the mouse stays there.
        if (GetParent() is ScrollContainer scroll) scroll.SetDeferred(ScrollContainer.PropertyName.ScrollHorizontal, (int)(scroll.ScrollHorizontal + (at - Margin) * (_scale / before - 1)));
    }

    // ---- Drawing

    private float Length => (float)_train.Sum(c => c.Definition.Length);

    private void Fit()
    {
        if (!_zoomed && _train.Count > 0) _scale = Math.Clamp((GetParent<Control>().Size.X - 2 * Margin) / Length, 8, 18);
        CustomMinimumSize = new Vector2(Length * _scale + 2 * Margin, 0);
        QueueRedraw();
    }

    /// <summary>Where the vehicle at a place begins, in pixels.</summary>
    private float Left(int place) => Margin + (float)_train.Take(place).Sum(c => c.Definition.Length) * _scale;

    private int PlaceAt(float x) => Enumerable.Range(0, _train.Count).Where(i => x >= Left(i) && x < Left(i + 1)).DefaultIfEmpty(-1).First();

    public override void _Draw()
    {
        var rail = Size.Y - Below;
        // White in both looks, so that dark wheels stand out.
        DrawRect(new Rect2(Vector2.Zero, Size), Colors.White);
        DrawRect(new Rect2(0, rail, Size.X, 6), Colors.Black);
        for (var x = 8f; x < Size.X; x += 24) DrawRect(new Rect2(x, rail + 6, 10, 10), Colors.Black);
        DrawRect(new Rect2(0, rail + 16, Size.X, 4), Colors.Black);

        for (var i = 0; i < _train.Count; i++)
        {
            var (carriage, left) = (_train[i], Left(i));
            if (i == _chosen)
            {
                var frame = new Rect2(left + 1, rail - VehicleDrawing.Height * _scale - 4, Left(i + 1) - left - 2, VehicleDrawing.Height * _scale + 8);
                DrawRect(frame.Grow(-3), Design.Colour.Accent, filled: false, width: 7);
            }
            VehicleDrawing.Draw(this, new Vector2(left, rail), _scale, pictures.Of(carriage), carriage.Turned);
        }
        if (_gap >= 0) DrawRect(new Rect2(Left(_gap) - 4, rail - VehicleDrawing.Height * _scale, 8, VehicleDrawing.Height * _scale), Design.Colour.Accent);
        if (_train.Count == 0)
            DrawString(Design.SemiBold, new Vector2(Margin, rail - 40), TouchMode.IsOn ? "Tap a vehicle above to put it on the track." : "Click a vehicle above, or drag it onto the track.", fontSize: DesignTheme.ButtonText, modulate: Colors.Black);
    }
}

/// <summary>Shows above the track which way the train will go.</summary>
public partial class DirectionArrow : Control
{
    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(260, 40);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
    }

    public override void _Draw()
    {
        var colour = Design.Colour.Paper == Colors.Black ? Design.Colour.Accent : Design.Colour.Ink;
        var font = Design.Bold;
        var middle = Size.Y / 2;
        DrawString(Design.Icons, new Vector2(0, middle + 10), Glyph.Back, fontSize: 28, modulate: colour);
        DrawString(font, new Vector2(42, middle + 8), "Direction of travel", fontSize: DesignTheme.Text, modulate: colour);
    }
}
