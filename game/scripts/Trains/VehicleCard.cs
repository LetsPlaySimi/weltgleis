using System;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Trains;

/// <summary>A vehicle in a grid: its picture from the side, its name and its livery.</summary>
/// <param name="press">Called on a click or a tap.</param>
/// <param name="drag">Whether it can be dragged onto the track with the mouse.</param>
public partial class VehicleCard(SidePictures pictures, Carriage carriage, float scale, Action<Carriage> press, bool drag = true) : PanelContainer
{
    private const float Width = 336;
    private bool _pressed, _chosen;

    /// <summary>For <see cref="TouchTest"/>: whether it is more than a box.</summary>
    internal bool HasModel => carriage.Vehicle.Model is not null;

    public Carriage Carriage => carriage;

    /// <summary>Marks the one that is shown beside the grid.</summary>
    public bool Chosen
    {
        set
        {
            _chosen = value;
            ThemeTypeVariation = value ? DesignTheme.ItemOn : DesignTheme.Item;
        }
    }

    /// <summary>A container for cards, whose edges lie on each other.</summary>
    public static HFlowContainer Grid()
    {
        var grid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", -Design.Colour.Border);
        grid.AddThemeConstantOverride("v_separation", -Design.Colour.Border);
        return grid;
    }

    public override void _Ready()
    {
        ThemeTypeVariation = _chosen ? DesignTheme.ItemOn : DesignTheme.Item;
        CustomMinimumSize = new Vector2(Width, 0);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 4);
        AddChild(column);
        column.AddChild(new VehiclePicture(pictures.Of(carriage), scale));
        column.AddChild(Line(carriage.Vehicle.Info.Name, DesignTheme.Strong));
        column.AddChild(Line(carriage.Livery.Info.Name + (carriage.Vehicle.Own ? " (yours)" : ""), DesignTheme.Note));
        TooltipText = carriage.Vehicle.Info.Description;
        MouseEntered += () => Modulate = new Color(1, 1, 1, 0.75f);
        MouseExited += () => Modulate = Colors.White;
    }

    private static Label Line(string text, string look) => new()
    {
        Text = text,
        ThemeTypeVariation = look,
        ClipText = true,
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        CustomMinimumSize = new Vector2(100, 0),
        MouseFilter = MouseFilterEnum.Ignore,
    };

    /// <summary>A finger that scrolls the catalogue does not add what it began on.</summary>
    public override void _Notification(int what)
    {
        if (what == NotificationScrollBegin) _pressed = false;
    }

    public override Variant _GetDragData(Vector2 at)
    {
        // Fingers scroll. The buttons below the catalogue change the order.
        if (TouchMode.IsOn || !drag) return default;
        _pressed = false;
        return TrainStrip.Take(this, pictures, carriage);
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;
        // On release, because pressing may begin a drag.
        if (!click.Pressed && _pressed) press(carriage);
        _pressed = click.Pressed;
    }
}

/// <summary>A figure with what it is above it.</summary>
public partial class Fact : VBoxContainer
{
    private readonly Label _value = new();
    private readonly Label _unit = new() { ThemeTypeVariation = DesignTheme.Strong, SizeFlagsVertical = SizeFlags.ShrinkEnd };

    public Fact(string name)
    {
        CustomMinimumSize = new Vector2(140, 0);
        AddThemeConstantOverride("separation", 0);
        AddChild(new Label { Text = name, ThemeTypeVariation = DesignTheme.Note });
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        _value.AddThemeFontOverride("font", Design.CondensedBold);
        _value.AddThemeFontSizeOverride("font_size", 40);
        row.AddChild(_value);
        row.AddChild(_unit);
        AddChild(row);
    }

    public void Show(string value, string unit = "") => (_value.Text, _unit.Text) = (value.Length > 0 ? value : "–", value.Length > 0 ? unit : "");
}
