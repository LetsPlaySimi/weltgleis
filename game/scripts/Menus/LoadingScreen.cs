using System.Collections.Generic;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Game.Trains;

namespace Weltgleis.Game;

/// <summary>
/// What is seen while a route opens: its name on a station sign, and its stations on a line along which the own train
/// runs as far as the loading has got.
/// </summary>
public partial class LoadingScreen : CanvasLayer
{
    private const float Side = 120, Panel = 328; // pixels: air at the sides, and the black part below

    private readonly Label _percent = new() { Text = "0 %" };
    private readonly Label _stage = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
    private readonly IconButton _skip = new(Glyph.Forward, "Go on without it") { Visible = false };
    private readonly Control _lines = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly SideView? _train;
    private WayLine _line = null!;
    // Written in the background.
    private double _progress;
    private string _text = "";
    private volatile bool _canSkip;

    /// <summary>The player does not want to wait for a download.</summary>
    public event System.Action? Skipped;

    /// <param name="train">The vehicle in front of the train, or null if that is not decided yet.</param>
    public LoadingScreen(string name, SideView? train = null)
    {
        (Layer, _train) = (10, train);
        var background = new Backdrop();
        AddChild(background);
        background.Ready += () => background.Dim(page: false);

        var deep = new ColorRect { Color = Colors.Black };
        AddChild(deep);
        deep.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        deep.OffsetTop = -Panel;

        var logo = Backdrop.Logo(96);
        AddChild(logo);
        logo.Position = new Vector2(Side, 52);

        var sign = new PanelContainer { ThemeTypeVariation = DesignTheme.Sign };
        AddChild(sign);
        var words = new VBoxContainer();
        words.AddThemeConstantOverride("separation", 0);
        sign.AddChild(words);
        words.AddChild(White(new Label { Text = "Loading", ThemeTypeVariation = DesignTheme.Note }));
        words.AddChild(White(new Label { Text = name, ThemeTypeVariation = DesignTheme.Title }));
        sign.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        (sign.OffsetLeft, sign.OffsetBottom, sign.GrowVertical) = (Side, -(Panel - 24), Control.GrowDirection.Begin);

        AddChild(_lines);
        _lines.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        (_lines.OffsetLeft, _lines.OffsetRight, _lines.OffsetTop) = (Side, -Side, -(Panel - 36));
        Stops = [];

        var below = new HBoxContainer();
        below.AddThemeConstantOverride("separation", 28);
        AddChild(below);
        below.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        (below.OffsetLeft, below.OffsetRight, below.OffsetTop, below.OffsetBottom) = (Side, -Side, -116, -40);
        White(_percent).AddThemeFontOverride("font", Design.CondensedBold);
        _percent.AddThemeFontSizeOverride("font_size", 64);
        _percent.CustomMinimumSize = new Vector2(150, 0);
        below.AddChild(_percent);
        below.AddChild(White(_stage));
        _skip.Pressed += () => Skipped?.Invoke();
        below.AddChild(_skip);
    }

    /// <summary>The stations of the route, once they are known.</summary>
    public IReadOnlyList<string> Stops
    {
        set
        {
            _line?.QueueFree();
            _line = new WayLine([.. value], 14, DesignTheme.ButtonText) { Progress = _progress, Train = _train };
            _lines.AddChild(_line);
            _line.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
            // The rails stay at the same height, with or without a train above them.
            _line.Position = new Vector2(0, _train is null ? 56 : 0);
        }
    }

    private static Label White(Label label)
    {
        label.AddThemeColorOverride("font_color", Colors.White);
        return label;
    }

    /// <summary>From 0 to 1. May be called from any thread.</summary>
    public void Report(double progress) => System.Threading.Volatile.Write(ref _progress, progress);

    /// <summary>Says what takes so long, with a button to go on without it. May be called from any thread.</summary>
    public void Say(string text, bool canSkip)
    {
        System.Threading.Volatile.Write(ref _text, text);
        _canSkip = canSkip;
    }

    public override void _Process(double delta)
    {
        var progress = System.Threading.Volatile.Read(ref _progress);
        _line.Progress = progress;
        _percent.Text = $"{progress * 100:0} %";
        _stage.Text = System.Threading.Volatile.Read(ref _text);
        _skip.Visible = _canSkip;
    }
}
